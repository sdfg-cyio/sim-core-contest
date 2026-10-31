using System;
using System.Collections.Generic;
using System.Linq;
using AnimeStudio.Core.Content;
using AnimeStudio.Core.Data;
using AnimeStudio.Core.Model;
using AnimeStudio.Core.Sim;
using UnityEngine.UIElements;
using static AnimeStudio.Unity.UiKit;

namespace AnimeStudio.Unity
{
    /// <summary>标题 / 开局、工作室总览。</summary>
    public sealed partial class GameUI
    {
        private string _newStudioName = "白垩纪动画";
        private StartType _newStart = StartType.Mid; // v0.24：中等工作室为默认
        private string _newSeed = ((ulong)DateTime.Now.Ticks % 100000000UL).ToString();
        private int _newYear = 2003;
        private string? _newSpecialty; // v0.27.2：开局擅长题材（null = 不选）

        private static readonly (StartType Type, string Name, string Desc)[] Starts =
        {
            (StartType.Mid, "中等工作室", "8 人 + 2 人宣传部，3000 万，15 个座位。自己做不完一季：作画外包、提前开工，攒了钱再去人才市场招人。"),
            (StartType.Rich, "资金开局", "1 亿、30 个座位的空办公室，名气 0。去人才市场招兵买马——钱买得到中坚和骨干，买不到大佬。"),
            (StartType.Standard, "老牌工作室", "19 人，自带一点名气。不靠外包也能做完一季，最轻松。"),
            (StartType.Tiny, "小作坊", "6 人。必须把作画、上色外包出去才做得完。"),
            (StartType.Minimum, "最小团队", "8 人。原画不够，一季会落下好几话——挑战用。"),
        };

        private VisualElement BuildTitle()
        {
            VisualElement screen = Col("title-screen");
            VisualElement box = Col("title-box");
            box.Add(Label("ACGN Studio", "game-title"));
            box.Add(Label("动画工作室经营 · W9 原型", "dim"));
            box.style.alignItems = Align.Stretch;

            VisualElement panel = Panel("新的工作室");
            panel.Add(Text("工作室名", _newStudioName, v => _newStudioName = v));
            int index = Array.FindIndex(Starts, s => s.Type == _newStart);
            panel.Add(Dropdown("开局", Starts.Select(s => s.Name).ToList(), index, i => { _newStart = Starts[i].Type; Refresh(); }));
            panel.Add(Label(Starts[index].Desc, "dim", "small", "wrap-text")); // 1280×720 下中等开局的说明会被截 3px，改成换行

            // v0.27.2：擅长题材（直接 1 档熟练度，做这个题材员工发挥略好、更稳）。
            List<ElementDef> genres = _session.Data.Elements.ToList();
            var names = new List<string> { "不选" };
            names.AddRange(genres.Select(e => e.Name));
            int pick = _newSpecialty is null ? 0 : genres.FindIndex(e => e.Id == _newSpecialty) + 1;
            panel.Add(Dropdown("擅长题材", names, Math.Max(0, pick), i => _newSpecialty = i <= 0 ? null : genres[i - 1].Id));
            panel.Add(Label("开局送这个题材 1 档熟练度（★）。其他题材第一次立项也是 1 档；做得越久升得越高（★★ / ★★★）。", "dim", "small", "wrap-text"));
            panel.Add(Slider("开局年份", 1995, 2015, _newYear, v => _newYear = v));
            panel.Add(Text("种子", _newSeed, v => _newSeed = v));
            panel.Add(Label("同一个种子 + 同样的操作 = 同样的结果。", "dim", "small"));

            VisualElement buttons = Row();
            buttons.style.marginTop = 10;
            buttons.Add(Button("开始！", StartNew, "primary"));
            Button load = Button("读取存档", () => { _session.Load(); Refresh(); });
            load.SetEnabled(GameSession.HasSave);
            buttons.Add(load);
            panel.Add(buttons);
            box.Add(panel);
            screen.Add(box);
            return screen;
        }

        private void StartNew()
        {
            ulong seed = ulong.TryParse(_newSeed.Trim(), out ulong parsed) ? parsed : (ulong)_newSeed.GetHashCode();
            _session.NewGame(_newStudioName, _newStart, seed, _newYear, _newSpecialty);
            _plan = null;
            _page = Page.Dashboard;
            Refresh();
        }

        /// <summary>特殊房间（v0.27，rooms.json）：建造费、每周维护、效果说明；建好的标「已建」。</summary>
        private VisualElement BuildRooms(GameState s)
        {
            VisualElement panel = Panel("特殊房间");
            if (s.Data.Rooms.Count == 0)
            {
                panel.Add(Label("还没有可以建的房间。", "dim"));
                return panel;
            }

            foreach (RoomDef room in s.Data.Rooms)
            {
                string id = room.Id;
                VisualElement row = Row();
                VisualElement info = Col();
                long cost = EraSystem.Cost(s, room.BuildCost);
                long upkeep = EraSystem.Cost(s, room.WeeklyUpkeep);
                info.Add(Label($"{room.Name} · 建造 {cost} 万 · 维护 {upkeep} 万/周", "panel-title"));
                info.Add(Label(room.Description, "dim", "small", "wrap-text"));
                row.Add(info);
                row.Add(Spacer());
                if (RoomSystem.Has(s, id))
                {
                    row.Add(Label("已建", "good"));
                }
                else
                {
                    string? invalid = RoomSystem.Validate(s, id);
                    Button build = Button($"建{room.Name}", () => { _session.Apply(new BuildRoomCommand { RoomId = id }); Refresh(); });
                    build.name = "build-room-" + id;
                    build.SetEnabled(invalid == null);
                    row.Add(build);
                }

                panel.Add(row);
            }

            return panel;
        }

        private VisualElement BuildDashboard()
        {
            GameState s = _session.State;
            VisualElement page = Col();
            page.Add(Label("工作室", "h1"));
            if (s.Bankrupt)
            {
                // v0.29 破产结局（占位：一块面板 + 一句话；正式结局画面等美术）
                VisualElement end = Panel("破产");
                end.Add(Label($"欠银行 {BankSystem.Debt(s):N0}万，连续 {s.Data.Balance.Bank.BankruptWeeks} 周超出额度。工作室倒闭了。", "warn", "wrap-text"));
                end.Add(Label($"经营到 {GameClock.GetDate(s.WeekIndex, s.StartYear)}，做了 {s.Works.Count} 部作品。存档还能看，但不能再推进。", "dim", "wrap-text"));
                page.Add(end);
            }
            else if (BankSystem.OverLimit(s))
            {
                page.Add(Label("⚠ " + EventText.Bank(s) + "。先等回款，或者解雇人手减开销。", "warn", "wrap-text"));
            }

            if (_stage != null)
            {
                // F1.5 占位舞台：同一个元素跨重建复用（冒字、平滑不因整页重建中断）
                _stage.Rebuild();
                page.Add(_stage.Root);
            }

            VisualElement works = Panel("作品");
            if (s.Works.Count == 0)
            {
                works.Add(Label("还没有作品。", "dim"));
                works.Add(Button("立项第一部作品 →", () => Go(Page.Plan), "primary"));
            }

            foreach (AnimeWork work in s.Works)
            {
                VisualElement row = Row();
                row.Add(Cell($"《{work.Title}》", 300, "left"));
                row.Add(Cell(WorkStatus(work), 260, "left"));
                row.Add(Cell(work.Hype > 0 ? $"观众 {ScoreText.Viewers(work.Viewers)}" : "", 130)); // v0.20
                row.Add(Cell($"成本 {work.Cost}万", 110));
                row.Add(Cell($"预计利润 {EconomySystem.ProjectedProfit(work)}万", 150));
                int id = work.Id;
                row.Add(Button("看板", () => { _boardWorkId = id; Go(Page.Board); }));
                works.Add(row);
            }

            page.Add(works);

            VisualElement teams = Panel("团队与部门");
            foreach (Team team in s.Teams)
            {
                List<Employee> members = s.Employees.Where(e => e.TeamId == team.Id).ToList();
                int fatigue = members.Count == 0 ? 0 : members.Sum(e => e.Fatigue) / members.Count;
                string doing = team.IsDepartment
                    ? (s.DepartmentJobs.Any(j => j.TeamId == team.Id && !j.Completed) ? "工程包进行中" : "空闲")
                    : string.Join("、", s.Works.Where(w => w.TeamId == team.Id && !w.Evaluated).Select(w => $"《{w.Title}》"));
                VisualElement row = Row();
                row.Add(Cell(team.Name, 160, "left"));
                row.Add(Cell($"{members.Count}/{team.RoomCapacity} 人", 90));
                row.Add(Cell(doing.Length == 0 ? "空闲" : doing, 330, "left"));
                row.Add(Label("疲劳", "dim"));
                row.Add(Bar(fatigue, 120, fatigue > 700 ? "fill-bad" : fatigue > 400 ? "fill-warn" : "fill-good"));
                teams.Add(row);
            }

            page.Add(teams);

            // v0.24：工作室名气（决定谁愿意来、外单多不多）。
            if (TalentSystem.Enabled(s))
            {
                page.Add(Label((StudioRatingSystem.Enabled(s) ? string.Empty : $"业界名气：{TalentSystem.ReputationName(s)} · ") + $"人才市场 {s.Candidates.Count} 人" +
                    (s.ContractOffers.Count > 0 ? $" · 外单 {s.ContractOffers.Count} 张" : ""), "dim"));
            }

            // v0.27：工作室评级进度条（只升不降；每档至少待满半年）。
            if (StudioRatingSystem.Enabled(s))
            {
                int bar = StudioRatingSystem.Bar(s);
                string next = bar <= 0
                    ? (StudioRatingSystem.Stars(s) < s.Data.Balance.StudioRating.Names.Count ? "（更高的「" + StudioRatingSystem.Name(s, StudioRatingSystem.Stars(s) + 1) + "」以后开放）" : "（已是最高）")
                    : $"→ {StudioRatingSystem.Stars(s) + 1}★「{StudioRatingSystem.Name(s, StudioRatingSystem.Stars(s) + 1)}」进度 {s.StarProgress} / {bar}";
                page.Add(Label($"工作室评级：{StudioRatingSystem.Stars(s)}★「{StudioRatingSystem.Name(s)}」 {next}", "dim"));
                if (s.StarLog.Count > 0)
                {
                    StarGain last = s.StarLog[s.StarLog.Count - 1];
                    page.Add(Label($"  最近：{last.Source} +{last.Points}", "dim"));
                }
            }

            page.Add(BuildRooms(s));

            VisualElement todo = Panel("待办");
            int incidents = s.PendingIncidents.Count;
            int offers = s.ExternalOffers.Count + s.ContractOffers.Count;
            int unsigned = s.Works.Where(w => !CardSystem.HasAired(w)).Sum(w => w.Cast.Count(m => m.VoiceActorId == null));
            if (incidents > 0) todo.Add(Label($"【事件】{incidents} 件事件等你处理", "lv-Alert"));
            if (s.ExternalOffers.Count > 0) todo.Add(Button($"【外单】{s.ExternalOffers.Count} 份部门外单待回复 →", () => Go(Page.Department)));
            if (ResearchSystem.HasDepartment(s) && s.Research != null && s.Research.Queue.Count == 0 && !s.Research.AutoNext) todo.Add(Button("【研究】研究部闲着，队列是空的 →", () => Go(Page.Research)));
            if (s.ContractOffers.Count > 0) todo.Add(Button($"【外单】{s.ContractOffers.Count} 张别家的整话外包待回复 →", () => Go(Page.Talent)));
            if (unsigned > 0) todo.Add(Button($"【声优】{unsigned} 名角色还没签声优（开播时由免费的无名声优配音：配音质量最低，人气没有加成）→", () => Go(Page.Voice)));
            if (incidents + offers + unsigned == 0) todo.Add(Label("没有待办。按「播到有事」推进时间。", "dim"));
            page.Add(todo);
            return page;
        }

        private string WorkStatus(AnimeWork work)
        {
            GameState s = _session.State;
            if (work.Evaluated)
            {
                return $"已完结 · 评价 {EventText.Grade(work.Evaluation)}（{work.Evaluation}）";
            }

            int aired = work.Episodes.Count(e => e.DeliveryStatus == DeliveryStatus.Aired && e.EpisodeNo > 0);
            int done = work.Episodes.Count(e => e.CompletedNotified || e.DeliveryStatus != DeliveryStatus.InProduction);
            int regular = work.Episodes.Count(e => e.EpisodeNo > 0);
            if (aired > 0 || s.WeekIndex >= work.AirStartWeekIndex)
            {
                return $"播出中 {aired}/{regular} · 存稿 {Math.Max(0, done - aired)}";
            }

            return $"制作中 · 距开播 {work.AirStartWeekIndex - s.WeekIndex} 周 · 完成 {done}/{regular}";
        }
    }
}
