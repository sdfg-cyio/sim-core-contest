using System.Collections.Generic;
using System.Linq;
using AnimeStudio.Core.Data;
using AnimeStudio.Core.Model;
using AnimeStudio.Core.Sim;
using UnityEngine.UIElements;
using static AnimeStudio.Unity.UiKit;

namespace AnimeStudio.Unity
{
    /// <summary>企划草稿：在界面上编辑，点「开工」时变成一条 CreateWorkCommand。</summary>
    public sealed class PlanDraft
    {
        public string Title = "放学后，霸王龙在天台等我";
        public List<string> Elements = new List<string>(ScenarioSetup.DefaultElements);
        public List<CastSpec> Cast = ScenarioSetup.DefaultCast
            .Select((c, i) => new CastSpec { Name = c.Name, ArchetypeId = c.ArchetypeId, Role = c.Role, Position = DefaultPositions[i % DefaultPositions.Length] }).ToList();

        /// <summary>默认演员表（纪子 / 黑羽学姐 / 小霸 / 阿绫）对应的定位。</summary>
        private static readonly CharacterPosition[] DefaultPositions =
        {
            CharacterPosition.FemaleLead, CharacterPosition.FemaleLead, CharacterPosition.Mascot, CharacterPosition.FemaleSupport,
        };

        public bool ShowForecastDetail;
        public List<string> Episodes = new List<string>(ScenarioSetup.DefaultSeason);
        public int Preweeks = 10;
        public int TeamId = Team.StartingTeamId;
        public ScheduleForecast? Forecast;
        public string? Error;

        public CreateWorkCommand ToCommand(int currentWeek) => new CreateWorkCommand
        {
            Title = Title.Trim(),
            ElementIds = Elements.ToArray(),
            Cast = Cast.ToArray(),
            EpisodeTypeIds = Episodes.ToArray(),
            AirStartWeekIndex = currentWeek + Preweeks + 1,
            TeamId = TeamId,
        };
    }

    /// <summary>企划：作品 + 角色 + 系列构成 → 交给团队 + 定档（含试跑预测）。</summary>
    public sealed partial class GameUI
    {
        private PlanDraft? _plan;
        private System.Action? _scheduleHint;

        private static readonly string[] RoleNames = { "主角", "主要角色", "配角" };

        /// <summary>定位显示名与色块颜色（顺序 = CharacterPosition，0 = 未指定）。</summary>
        private static readonly (string Name, string Color)[] Positions =
        {
            ("未指定", "#777777"), ("男主", "#4a90e2"), ("女主", "#e25b8f"), ("男配", "#7fa7d6"),
            ("女配", "#e0a0bd"), ("吉祥物", "#e2b84a"), ("反派", "#9b59b6"),
        };

        private static VisualElement Swatch(CharacterPosition position)
        {
            VisualElement swatch = El("swatch");
            swatch.style.backgroundColor = UnityEngine.ColorUtility.TryParseHtmlString(Positions[(int)position].Color, out UnityEngine.Color c) ? c : UnityEngine.Color.gray;
            return swatch;
        }

        private VisualElement BuildPlan()
        {
            GameState s = _session.State;
            GameData d = s.Data;
            if (_plan == null)
            {
                _plan = new PlanDraft { Preweeks = NewGame.SuggestedPreweeks(_session.StartType) };
                if (s.Works.Count > 0)
                {
                    _plan.Title = $"新企划 {s.Works.Count + 1}";
                }
            }

            PlanDraft p = _plan;
            VisualElement page = Col();
            page.Add(Label("企划", "h1"));

            VisualElement info = Panel("作品");
            info.Add(Text("作品名", p.Title, v => p.Title = v));
            // 主题材 = Elements[0]（必选）；副题材最多 MaxSubElements 个。
            if (p.Elements.Count == 0 && d.Elements.Count > 0) p.Elements.Add(d.Elements[0].Id);
            int main = d.Elements.FindIndex(e => e.Id == p.Elements[0]);
            info.Add(Dropdown("主题材", d.Elements.Select(e => e.Name).ToList(), main, k =>
            {
                string id = d.Elements[k].Id;
                p.Elements.Remove(id);
                p.Elements[0] = id;
                p.Forecast = null;
                Refresh();
            }));
            VisualElement subs = Row("wrap");
            subs.Add(Cell($"副题材（最多 {CreateWorkCommand.MaxSubElements} 个）", 170, "left", "dim"));
            int subCount = p.Elements.Count - 1;
            foreach (ElementDef element in d.Elements.Where(e => e.Id != p.Elements[0]))
            {
                string id = element.Id;
                bool on0 = p.Elements.Contains(id);
                Toggle t = Toggle(element.Name, on0, on =>
                {
                    p.Elements.Remove(id);
                    if (on) p.Elements.Add(id);
                    p.Forecast = null;
                    Refresh();
                });
                t.SetEnabled(on0 || subCount < CreateWorkCommand.MaxSubElements);
                subs.Add(t);
            }

            info.Add(subs);
            info.Add(Label("主题材决定这部作品「是什么番」，副题材是调味。", "dim", "small"));
            page.Add(info);

            VisualElement cast = Panel("角色");
            List<string> archetypeNames = d.Archetypes.Select(a => a.Name).ToList();
            List<string> positionNames = Positions.Skip(1).Select(x => x.Name).ToList();
            VisualElement castHdr = Row();
            foreach ((string n, int w) in new[] { ("", 16), ("名字", 160), ("定位", 140), ("人设", 130), ("戏份", 150) })
            {
                castHdr.Add(Cell(n, w, "hdr"));
            }

            cast.Add(castHdr);
            for (int i = 0; i < p.Cast.Count; i++)
            {
                CastSpec member = p.Cast[i];
                VisualElement row = Row();
                row.Add(Swatch(member.Position));
                TextField name = Text("", member.Name, v => member.Name = v);
                name.style.width = 160;
                row.Add(name);
                DropdownField position = Dropdown("", positionNames, (int)member.Position - 1, k =>
                {
                    member.Position = (CharacterPosition)(k + 1);
                    if (member.Role != CastRole.Lead) member.Role = CastSpec.DefaultRole(member.Position);
                    Refresh();
                });
                position.style.width = 140;
                row.Add(position);
                int archetype = d.Archetypes.FindIndex(a => a.Id == member.ArchetypeId);
                DropdownField arche = Dropdown("", archetypeNames, archetype, k => member.ArchetypeId = d.Archetypes[k].Id);
                arche.style.width = 130;
                row.Add(arche);
                DropdownField role = Dropdown("", RoleNames.ToList(), (int)member.Role, k => { member.Role = (CastRole)k; Refresh(); });
                role.style.width = 150;
                row.Add(role);
                int at = i;
                row.Add(Button("删除", () => { p.Cast.RemoveAt(at); Refresh(); }));
                cast.Add(row);
            }

            if (p.Cast.Count < 6)
            {
                cast.Add(Button("+ 角色", () =>
                {
                    p.Cast.Add(new CastSpec { Name = $"角色{p.Cast.Count + 1}", ArchetypeId = d.Archetypes[0].Id, Position = CharacterPosition.FemaleSupport, Role = CastRole.Support });
                    Refresh();
                }));
            }

            int leads = p.Cast.Count(m => m.Role == CastRole.Lead);
            if (leads != 1) cast.Add(Label($"需要正好 1 名主角（现在 {leads} 名）。", "warn"));
            cast.Add(Label("定位决定默认戏份：男主 / 女主默认是主要角色，其余是配角；戏份可以手动改。" +
                "主角和主要角色会轮流拿到角色回，配角不会。人设决定观众喜欢什么、哪位声优演得好。", "dim", "small", "wrap-text"));
            page.Add(cast);

            page.Add(BuildSeries(p, d));
            page.Add(BuildSchedule(p, s));
            return page;
        }

        private VisualElement BuildSeries(PlanDraft p, GameData d)
        {
            VisualElement series = Panel($"系列构成（{p.Episodes.Count} 话）");
            VisualElement presets = Row();
            presets.Add(Button("12 话季番", () => { p.Episodes = new List<string>(ScenarioSetup.DefaultSeason); p.Forecast = null; Refresh(); }));
            presets.Add(Button("3 话短片", () => { p.Episodes = new List<string>(ScenarioSetup.ShortFilm); p.Forecast = null; Refresh(); }));
            series.Add(presets);

            List<EpisodeTypeDef> cards = d.EpisodeTypes.Where(t => t.Id != EpisodeTypeIds.Recap).ToList();
            List<string> cardNames = cards.Select(t => $"{t.Name}（负担{t.Load}）").ToList();
            VisualElement grid = Row("wrap");
            for (int i = 0; i < p.Episodes.Count; i++)
            {
                int at = i;
                VisualElement slot = Col();
                slot.style.width = 210;
                slot.style.marginRight = 6;
                slot.Add(Label($"第 {i + 1} 话", "dim", "small"));
                slot.Add(Dropdown("", cardNames, cards.FindIndex(t => t.Id == p.Episodes[at]), k => { p.Episodes[at] = cards[k].Id; p.Forecast = null; }));
                grid.Add(slot);
            }

            series.Add(grid);
            VisualElement edit = Row();
            edit.Add(Button("+ 一话", () => { p.Episodes.Add(EpisodeTypeIds.Daily); p.Forecast = null; Refresh(); }));
            if (p.Episodes.Count > 1)
            {
                edit.Add(Button("− 最后一话", () => { p.Episodes.RemoveAt(p.Episodes.Count - 1); p.Forecast = null; Refresh(); }));
            }

            series.Add(edit);
            series.Add(Label("负担越高的话越费工。分镜开工后这一话的卡就锁定了；开工前可以在看板上换卡。", "dim", "small"));
            return series;
        }

        private VisualElement BuildSchedule(PlanDraft p, GameState s)
        {
            VisualElement schedule = Panel("交给团队 · 定档");
            List<Team> teams = s.Teams.Where(t => !t.IsDepartment).ToList();
            schedule.Add(Dropdown("团队", teams.Select(t => $"{t.Name}（{s.Employees.Count(e => e.TeamId == t.Id)} 人）").ToList(),
                teams.FindIndex(t => t.Id == p.TeamId), k => { p.TeamId = teams[k].Id; p.Forecast = null; }));

            int airWeek = s.WeekIndex + p.Preweeks + 1;
            Label airLabel = Label($"开播：{GameClock.GetDate(airWeek, s.StartYear)}（W{airWeek}）");
            schedule.Add(Slider("开播前周数", 1, 40, p.Preweeks, v =>
            {
                p.Preweeks = v;
                p.Forecast = null;
                int w = s.WeekIndex + v + 1;
                airLabel.text = $"开播：{GameClock.GetDate(w, s.StartYear)}（W{w}）";
                _scheduleHint?.Invoke();
            }));
            schedule.Add(airLabel);

            // 粗略提示（总是显示，只给区间）：不看详细试跑的玩家也知道开播前大概能做完几话。
            Label hint = Label("");
            void UpdateHint()
            {
                if (p.Forecast == null) RunForecast(p);
                hint.RemoveFromClassList("good");
                hint.RemoveFromClassList("warn");
                if (p.Forecast == null)
                {
                    hint.text = "";
                    return;
                }

                int banked = System.Math.Max(0, p.Forecast.BankedAtAirStart);
                bool risky = p.Forecast.DroppedEpisodeNos.Count > 0 || p.Forecast.ForcedEpisodeNos.Count > 0;
                hint.text = $"按这个团队，开播前大约能做完 {System.Math.Max(0, banked - 1)}～{banked + 1} 话" + (risky ? "，播出途中可能赶不上" : "，节奏宽裕");
                hint.AddToClassList(risky ? "warn" : "good");
            }

            _scheduleHint = UpdateHint;
            UpdateHint();
            schedule.Add(hint);

            VisualElement buttons = Row();
            buttons.Add(Button(p.ShowForecastDetail ? "收起详细试跑" : "详细试跑", () => { p.ShowForecastDetail = !p.ShowForecastDetail; Refresh(); }));
            buttons.Add(Button("开工！", () =>
            {
                string? error = _session.Apply(p.ToCommand(s.WeekIndex));
                if (error == null)
                {
                    _boardWorkId = s.Works[s.Works.Count - 1].Id;
                    _plan = null;
                    Go(Page.Board);
                    return;
                }

                p.Error = error;
                Refresh();
            }, "primary"));
            schedule.Add(buttons);

            if (p.Error != null)
            {
                schedule.Add(Label(p.Error, "bad"));
            }

            if (p.Forecast != null && p.ShowForecastDetail)
            {
                schedule.Add(BuildForecast(p.Forecast, p.Preweeks));
            }

            return schedule;
        }

        /// <summary>在状态副本上立项并试跑（不影响本局、不推进本局随机流）。</summary>
        private void RunForecast(PlanDraft p)
        {
            GameState clone = ForecastSystem.Clone(_session.State);
            var sim = new Simulation(clone);
            p.Error = sim.TryApplyCommand(p.ToCommand(clone.WeekIndex));
            p.Forecast = p.Error == null ? ForecastSystem.Run(clone, clone.Works[clone.Works.Count - 1].Id) : null;
        }

        private static VisualElement BuildForecast(ScheduleForecast f, int preweeks)
        {
            VisualElement box = Col();
            box.style.marginTop = 8;
            string List(List<int> eps) => eps.Count == 0 ? "无" : "第 " + string.Join("、", eps) + " 话";
            box.Add(Label("详细试跑", "panel-title"));
            box.Add(Label($"在存档副本上按现在的团队真跑一遍：开播前 {preweeks} 周 + 播出到收尾，共 {f.WeeksSimulated} 周" +
                $"{(f.Completed ? "" : "（没播完）")}。不加班、不外包、不发生事件。", "dim", "small", "wrap-text"));
            box.Add(Label($"开播时存稿约 {System.Math.Max(0, f.BankedAtAirStart)} 话", f.BankedAtAirStart >= 3 ? "good" : "warn"));
            box.Add(Label($"会落下：{List(f.DroppedEpisodeNos)}", f.DroppedEpisodeNos.Count == 0 ? "good" : "bad"));
            box.Add(Label($"强行交片：{List(f.ForcedEpisodeNos)}", f.ForcedEpisodeNos.Count == 0 ? "good" : "warn"));
            box.Add(Label($"预计评价 {AnimeStudio.Core.Content.EventText.Grade(f.Evaluation)}（{f.Evaluation}）"));
            box.Add(Label($"预计成本 ¥{f.Cost:N0}万 · 预计利润 ¥{f.ProjectedProfit:N0}万 · 资金最低 ¥{f.LowestFunds:N0}万",
                f.LowestFunds < 0 ? "warn" : "dim"));
            box.Add(Label("预测不含之后的事件和你的操作（加班、外包、声优），只是参考。", "dim", "small"));
            return box;
        }
    }
}
