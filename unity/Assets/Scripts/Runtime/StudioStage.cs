using System;
using System.Collections.Generic;
using System.Linq;
using AnimeStudio.Core.Model;
using AnimeStudio.Core.Sim;
using UnityEngine;
using UnityEngine.UIElements;
using static AnimeStudio.Unity.UiKit;

namespace AnimeStudio.Unity
{
    /// <summary>
    /// 占位演出舞台（F1.5）：方框代替房间，只验证节奏与手感；有演示美术时换成楼背景 + 人物立绘，没有就是色块。
    /// 房间 = 每个团队 / 部门一间（座位数 = RoomCapacity）+ 玄关（待命的人）；座位按团队成员顺序固定，班长坐第一个。
    /// 画面全部由 Session.State + LastWeekReport + Timeline 推出，不写任何状态。
    /// </summary>
    public sealed class StudioStage
    {
        private sealed class Actor
        {
            public int EmployeeId;
            public int TeamId;
            public VisualElement Seat = null!;
            public VisualElement Body = null!;
            public VisualElement Glow = null!;
            public Label Tag = null!;
            public float SlumpUntil, NextRoll;
        }

        private sealed class Room
        {
            public int TeamId;
            public VisualElement Box = null!;
            public Label Total = null!;
            public VisualElement Tv = null!;
            public Label TvText = null!;
            public int TotalPending;
            public float TotalShowUntil;
        }

        private sealed class Pop
        {
            public Label Label = null!;
            public float Age;
            public int TeamId;
        }

        private static readonly Color[] JobColors =
        {
            new Color32(0x56, 0xB4, 0xE9, 0xFF), new Color32(0xE6, 0x9F, 0x00, 0xFF), new Color32(0x4F, 0xC7, 0x9A, 0xFF),
            new Color32(0xCC, 0x79, 0xA7, 0xFF), new Color32(0xF0, 0xE4, 0x42, 0xFF), new Color32(0xFF, 0x8A, 0x5B, 0xFF),
            new Color32(0x9A, 0x8F, 0xE0, 0xFF), new Color32(0xB8, 0xBC, 0xC6, 0xFF),
        };

        private readonly GameSession _s;
        private readonly Timeline _t;
        private readonly Dictionary<int, Actor> _actors = new Dictionary<int, Actor>();
        private readonly Dictionary<int, Room> _rooms = new Dictionary<int, Room>();
        private readonly List<Pop> _pops = new List<Pop>();
        private readonly System.Random _visual = new System.Random(7); // 表现层随机：趴桌时机
        private readonly VisualElement _popLayer;
        private string _key = string.Empty;
        private float _clock;

        public StudioStage(GameSession session, Timeline timeline)
        {
            _s = session;
            _t = timeline;
            Root = El("stage");
            Root.style.minHeight = timeline.Config.StageHeight;
            if (Art(Root, "stage-bg")) Root.AddToClassList("stage-art"); // 演示美术：侧视楼当背景，房间卡片半透明叠在上面
            Floors = El("stage-floors");
            Root.Add(Floors);
            _popLayer = El("stage-pops");
            _popLayer.pickingMode = PickingMode.Ignore;
            Root.Add(_popLayer);
        }

        public VisualElement Root { get; }

        private VisualElement Floors { get; }

        /// <summary>结构变了（人员、团队、作品挂靠）才重建房间；否则只更新画面。</summary>
        public void Rebuild()
        {
            GameState s = _s.State;
            string key = string.Join(";", s.Teams.Select(t => $"{t.Id}:{t.RoomCapacity}:{t.Name}")) + "|" +
                         string.Join(",", s.Employees.Select(e => $"{e.Id}@{e.TeamId}")) + "|" +
                         string.Join(",", s.Works.Where(w => !w.Evaluated).Select(w => $"{w.Id}@{w.TeamId}"));
            if (key == _key)
            {
                return;
            }

            _key = key;
            Floors.Clear();
            _actors.Clear();
            _rooms.Clear();
            foreach (Pop p in _pops) p.Label.RemoveFromHierarchy();
            _pops.Clear();

            foreach (Team team in s.Teams)
            {
                List<Employee> members = s.Employees.Where(e => e.TeamId == team.Id).OrderBy(e => e.Id == team.LeaderId ? 0 : 1).ThenBy(e => e.Id).ToList();
                Floors.Add(BuildRoom(team.Id, team.Name, Math.Max(team.RoomCapacity, members.Count), members, team.IsDepartment));
            }

            List<Employee> idle = s.Employees.Where(e => e.TeamId == Team.NoTeam).OrderBy(e => e.Id).ToList();
            Floors.Add(BuildRoom(Team.NoTeam, "玄关 · 待命", Math.Max(2, idle.Count), idle, true));
        }

        private VisualElement BuildRoom(int teamId, string name, int seats, List<Employee> members, bool noTv)
        {
            var room = new Room { TeamId = teamId };
            room.Box = El("room");
            room.Box.style.width = Math.Max(3, Math.Min(seats, 10)) * (_t.Config.SeatWidth + 8) + 24;
            room.Box.style.maxWidth = Length.Percent(98);
            room.Box.style.flexGrow = teamId == Team.NoTeam ? 0 : 1;

            VisualElement head = Row("room-head");
            head.Add(Label(name, "room-name"));
            head.Add(Spacer());
            room.Total = Label(string.Empty, "room-total");
            head.Add(room.Total);
            room.Box.Add(head);
            room.Box.Add(Label(string.Empty, "room-info"));

            VisualElement desks = Row("desks", "wrap");
            for (int i = 0; i < seats; i++)
            {
                VisualElement seat = El("seat");
                seat.style.width = _t.Config.SeatWidth + 8;
                seat.Add(El("desk-light"));
                seat.Add(El("desk-top"));
                seat.Add(El("desk-monitor"));
                if (i < members.Count)
                {
                    Employee e = members[i];
                    var actor = new Actor { EmployeeId = e.Id, TeamId = teamId, Seat = seat };
                    actor.Body = El("body");
                    int jobIndex = Math.Abs(StableHash(e.JobId)) % JobColors.Length;
                    Color job = JobColors[jobIndex];
                    actor.Body.AddToClassList($"job-tone-{jobIndex}");
                    actor.Glow = El("actor-glow");
                    actor.Glow.pickingMode = PickingMode.Ignore;
                    actor.Body.Add(actor.Glow);
                    // 演示美术：四个借用人物按员工轮换坐姿立绘，职种色退成脚下一条色带；没有图时还是色块
                    if (Art(actor.Body, $"char-{"abcd"[e.Id % 4]}-sit"))
                    {
                        actor.Body.AddToClassList("body-art");
                        actor.Body.style.borderBottomColor = job;
                    }
                    else
                    {
                        actor.Body.style.backgroundColor = job;
                    }

                    seat.Add(actor.Body);
                    seat.Add(Label(ShortName(e.Name), "actor-name"));
                    actor.Tag = Label(string.Empty, "actor-tag");
                    seat.Add(actor.Tag);
                    actor.NextRoll = (float)_visual.NextDouble() * 3f;
                    _actors[e.Id] = actor;
                }
                else
                {
                    seat.AddToClassList("seat-empty");
                }

                desks.Add(seat);
            }

            room.Box.Add(desks);
            room.Tv = El("tv");
            room.TvText = Label(string.Empty, "tv-text");
            room.Tv.Add(room.TvText);
            room.Tv.style.display = noTv ? DisplayStyle.None : DisplayStyle.Flex;
            room.Box.Add(room.Tv);
            _rooms[teamId] = room;
            return room.Box;
        }

        /// <summary>每帧：姿态、空座、加班灯、门牌、电视、冒字。</summary>
        public void Tick(float dt)
        {
            if (Root.panel == null)
            {
                _t.Pops.Clear(); // 不在主界面：字照样记账（Timeline 已守恒自检），只是不画
                return;
            }

            _clock += dt;
            GameState s = _s.State;
            WeekReport? report = _t.Report;
            var staff = report?.Staff.ToDictionary(x => x.EmployeeId) ?? new Dictionary<int, StaffWeek>();
            var roomWeek = report?.Rooms.ToDictionary(x => x.TeamId) ?? new Dictionary<int, RoomWeek>();

            foreach (Room room in _rooms.Values)
            {
                bool overtime = room.TeamId != Team.NoTeam && s.Employees.Any(e => e.TeamId == room.TeamId && staff.TryGetValue(e.Id, out StaffWeek w) && w.Overtime);
                room.Box.EnableInClassList("room-night", overtime);
                Label info = room.Box.Q<Label>(className: "room-info");
                info.text = RoomInfo(s, room.TeamId, roomWeek.TryGetValue(room.TeamId, out RoomWeek rw) ? rw : null, overtime);

                bool tvOn = _t.TvRemaining > 0 && s.Works.Any(w => w.TeamId == room.TeamId && _t.TvWorkIds.Contains(w.Id));
                room.Tv.EnableInClassList("tv-on", tvOn);
                room.TvText.text = tvOn ? "播出中" : "电视";
                if (room.TotalShowUntil < _clock) room.Total.text = string.Empty;
            }

            foreach (Actor a in _actors.Values)
            {
                TickActor(a, staff.TryGetValue(a.EmployeeId, out StaffWeek w) ? w : null, dt);
            }

            foreach (PopEvent e in _t.Pops) SpawnPop(e);
            _t.Pops.Clear();
            TickPops(dt);
        }

        private void TickActor(Actor a, StaffWeek? week, float dt)
        {
            Presence presence = week?.Presence ?? Presence.Working;
            bool away = presence == Presence.Leave || presence == Presence.External;
            a.Seat.EnableInClassList("seat-away", away);
            a.Seat.EnableInClassList("desk-idle", presence == Presence.Idle || away);
            a.Seat.EnableInClassList("desk-late", week?.Overtime == true);
            a.Body.style.display = away ? DisplayStyle.None : DisplayStyle.Flex;
            a.Tag.text = presence switch
            {
                Presence.Leave => "请假",
                Presence.External => "外派",
                Presence.Training => "培养",
                Presence.Idle => "待命",
                Presence.Polishing => "精修",
                _ => week?.Overtime == true ? "加班" : string.Empty,
            };
            if (away)
            {
                return;
            }

            // 15.3：困的概率跟疲劳走；士气低垂头（变暗），高则轻轻弹跳；同房间播出时「转头」看电视
            Vector2 shown = _t.Shown(a.EmployeeId);
            PresentationConfig c = _t.Config;
            float tired = Mathf.Clamp01((shown.x - c.TiredFrom) / Math.Max(1, c.TiredSpan));
            if (_clock >= a.NextRoll)
            {
                a.NextRoll = _clock + 2f + (float)_visual.NextDouble() * 2f;
                if (_visual.NextDouble() < tired) a.SlumpUntil = _clock + 1.5f;
            }

            bool slump = _clock < a.SlumpUntil;
            bool art = a.Body.ClassListContains("body-art");
            if (!art) a.Body.style.height = slump ? 18 : 34; // 立绘不压扁：趴桌改成往下沉
            float bounce = shown.y > c.MoraleHigh && presence == Presence.Working ? Mathf.Abs(Mathf.Sin(_clock * 4f + a.EmployeeId)) * -4f : 0f;
            if (art && presence == Presence.Working) bounce += 1.7f * Mathf.Sin(_clock * 3f + a.EmployeeId);
            if (art && slump) bounce = 8f;
            bool watch = _t.TvRemaining > 0 && _rooms.TryGetValue(a.TeamId, out Room r) && r.Tv.ClassListContains("tv-on");
            a.Body.style.translate = new Translate(new Length(watch ? 6f : 0f), new Length(bounce));
            a.Body.style.opacity = shown.y < c.MoraleLow ? 0.55f : 1f;
            a.Glow.EnableInClassList("glow-active", presence == Presence.Working || presence == Presence.Polishing);
            a.Glow.EnableInClassList("glow-overtime", week?.Overtime == true);
            a.Glow.style.opacity = away ? 0f : 0.45f + Mathf.Abs(Mathf.Sin(_clock * 2.2f + a.EmployeeId)) * 0.45f;
        }

        private void SpawnPop(PopEvent e)
        {
            if (!_actors.TryGetValue(e.EmployeeId, out Actor a) || !_rooms.TryGetValue(a.TeamId, out Room room))
            {
                return;
            }

            int floating = _pops.Count(p => p.TeamId == a.TeamId);
            if (floating >= _t.Config.MaxPopsPerRoom && e.Polish)
            {
                return; // 「修」字只是提示，房间字太多时不冒（不进门牌合计：合计只算本周贡献分）
            }

            if (floating >= _t.Config.MaxPopsPerRoom)
            {
                // 同房间字太多：合并到门牌上的房间合计
                room.TotalPending += e.Normal + e.Overtime;
                room.Total.text = $"+{PopEvent.Format(room.TotalPending)}";
                room.TotalShowUntil = _clock + _t.Config.PopRiseSeconds;
                return;
            }

            if (room.TotalShowUntil < _clock) room.TotalPending = 0;
            Vector2 at = a.Seat.ChangeCoordinatesTo(Root, new Vector2(a.Seat.layout.width / 2f, 0));
            // v0.31：冒的是贡献分。v0.32：精修修掉崩坏冒「修」字（不写处数，没有质量部看不到准确数）；只加分时冒淡色的分。
            string text = e.Polish
                ? (e.Repaired > 0 ? "修" : "") + (e.Normal > 0 ? $"{(e.Repaired > 0 ? " " : "")}+{PopEvent.Format(e.Normal)}" : "")
                : e.Overtime > 0 && e.Normal > 0 ? $"+{PopEvent.Format(e.Normal)} +{PopEvent.Format(e.Overtime)}" : $"+{PopEvent.Format(e.Normal + e.Overtime)}";
            Label label = Label(text, "pop",
                e.Polish ? (e.Repaired > 0 ? "pop-normal" : "pop-polish") : e.Normal == 0 ? "pop-ot" : e.Overtime > 0 ? "pop-mix" : "pop-normal");
            label.style.left = at.x - 20;
            label.style.top = at.y;
            _popLayer.Add(label);
            _pops.Add(new Pop { Label = label, TeamId = a.TeamId });
        }

        private void TickPops(float dt)
        {
            for (int i = _pops.Count - 1; i >= 0; i--)
            {
                Pop p = _pops[i];
                p.Age += dt;
                float k = p.Age / _t.Config.PopRiseSeconds;
                if (k >= 1f)
                {
                    p.Label.RemoveFromHierarchy();
                    _pops.RemoveAt(i);
                    continue;
                }

                p.Label.style.translate = new Translate(new Length(0f), new Length(-28f * k));
                p.Label.style.opacity = 1f - k * k;
            }
        }

        private static string RoomInfo(GameState s, int teamId, RoomWeek? rw, bool overtime)
        {
            if (teamId == Team.NoTeam)
            {
                return "没分到团队的人在这里";
            }

            var parts = new List<string>();
            string works = string.Join("、", s.Works.Where(w => w.TeamId == teamId && !w.Evaluated).Select(w => $"《{w.Title}》"));
            parts.Add(works.Length > 0 ? works : rw?.Activity != null ? "工程包 / 外单" : "空闲");
            if (rw?.NextDeliveryWeeks is int weeks) parts.Add(weeks == 0 ? "本周交片" : $"交片 {weeks} 周");
            if (rw?.AtRisk == true) parts.Add("有落下风险");
            if (overtime) parts.Add("加班中");
            return string.Join(" · ", parts);
        }

        private static string ShortName(string name)
        {
            int space = name.IndexOf(' ');
            string family = space > 0 ? name.Substring(0, space) : name;
            return family.Length > 3 ? family.Substring(0, 3) : family;
        }

        private static int StableHash(string text)
        {
            unchecked
            {
                int h = 17;
                foreach (char ch in text) h = h * 31 + ch;
                return h;
            }
        }
    }
}
