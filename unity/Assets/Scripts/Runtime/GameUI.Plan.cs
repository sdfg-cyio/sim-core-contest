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
            .Select(c => new CastSpec { Name = c.Name, ArchetypeId = c.ArchetypeId, Role = c.Role }).ToList();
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

        private static readonly string[] RoleNames = { "主角", "主要角色", "配角" };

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
            VisualElement elements = Row("wrap");
            elements.Add(Label("题材", "dim"));
            foreach (ElementDef element in d.Elements)
            {
                string id = element.Id;
                elements.Add(Toggle(element.Name, p.Elements.Contains(id), on =>
                {
                    p.Elements.Remove(id);
                    if (on) p.Elements.Add(id);
                    p.Forecast = null;
                }));
            }

            info.Add(elements);
            page.Add(info);

            VisualElement cast = Panel("角色");
            List<string> archetypeNames = d.Archetypes.Select(a => a.Name).ToList();
            for (int i = 0; i < p.Cast.Count; i++)
            {
                CastSpec member = p.Cast[i];
                VisualElement row = Row();
                TextField name = Text("", member.Name, v => member.Name = v);
                name.style.width = 160;
                row.Add(name);
                int archetype = d.Archetypes.FindIndex(a => a.Id == member.ArchetypeId);
                row.Add(Dropdown("", archetypeNames, archetype, k => member.ArchetypeId = d.Archetypes[k].Id));
                row.Add(Dropdown("", RoleNames.ToList(), (int)member.Role, k => member.Role = (CastRole)k));
                int at = i;
                row.Add(Button("删除", () => { p.Cast.RemoveAt(at); Refresh(); }));
                cast.Add(row);
            }

            if (p.Cast.Count < 6)
            {
                cast.Add(Button("+ 角色", () =>
                {
                    p.Cast.Add(new CastSpec { Name = $"角色{p.Cast.Count + 1}", ArchetypeId = d.Archetypes[0].Id, Role = CastRole.Support });
                    Refresh();
                }));
            }

            cast.Add(Label("主角 1 名；主角和主要角色会轮流拿到角色回。配角不会自动拿角色回。", "dim", "small"));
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
            }));
            schedule.Add(airLabel);

            VisualElement buttons = Row();
            buttons.Add(Button("试跑预测", () => { RunForecast(p); Refresh(); }));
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

            if (p.Forecast != null)
            {
                schedule.Add(BuildForecast(p.Forecast));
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

        private static VisualElement BuildForecast(ScheduleForecast f)
        {
            VisualElement box = Col();
            box.style.marginTop = 8;
            string List(List<int> eps) => eps.Count == 0 ? "无" : "第 " + string.Join("、", eps) + " 话";
            box.Add(Label($"预测（按现在的团队试跑 {f.WeeksSimulated} 周{(f.Completed ? "" : "，没播完")}）", "panel-title"));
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
