using System;
using System.Collections.Generic;
using System.Linq;
using AnimeStudio.Core.Common;
using AnimeStudio.Core.Data;
using AnimeStudio.Core.Model;
using AnimeStudio.Core.Sim;
using Xunit;

namespace AnimeStudio.Core.Tests;

/// <summary>
/// v0.28 事件第一批：正式事件的格式（标题 / 插图 / 正文 / 时间刻 / 选项条件）、节奏（每周名额、风味一局一次、perWork）、
/// 时间刻不消耗随机数、新效果（hold / assist / delay / hype / pay / payAll / star / standing）。
/// </summary>
public class IncidentPaceTests
{
    private const ulong Seed = 20260926UL;

    [Trait("Data", "Full")]
    [Fact]
    public void RealIncidents_HaveTitleArtBodyTimeAndSafeDefaults()
    {
        GameData data = TestEnv.LoadRealData();
        Assert.Equal(29, data.Incidents.Count); // v0.37 +2：戏仿致敬的版权事件（单张 / 连着放）；v0.44 +2：原作者发声、匿名爆料（炎上占位）
        Assert.Equal(9, data.Incidents.Count(i => i.OncePerGame)); // 风味事件（开发者 2026-10-23：一局一次）
        foreach (IncidentDef def in data.Incidents)
        {
            Assert.StartsWith("core:", def.Id, StringComparison.Ordinal);
            Assert.False(string.IsNullOrWhiteSpace(def.Title));
            Assert.False(string.IsNullOrWhiteSpace(def.Art.Scene), def.Id);
            Assert.False(string.IsNullOrWhiteSpace(def.Art.Prompt), def.Id);
            Assert.NotEmpty(def.Body);
            Assert.InRange(def.Choices.Count, 2, 3);
            IncidentChoiceDef fallback = def.Choices.Single(c => c.Id == def.Default);
            Assert.Empty(fallback.Requires); // 不处理时总能走
            Assert.All(def.Choices, c => Assert.False(string.IsNullOrWhiteSpace(c.Cost), $"{def.Id}.{c.Id} 缺代价说明"));
        }

        // 场景图 id 各不相同（每个事件一张插图）。
        Assert.Equal(data.Incidents.Count, data.Incidents.Select(i => i.Art.Scene).Distinct().Count());
    }

    [Trait("Data", "Full")]
    [Fact]
    public void FlavorIncident_FiresOncePerGame_EvenWhenConditionsHoldAgain()
    {
        GameData data = TestEnv.LoadRealData();
        data.Incidents.RemoveAll(i => i.Id != "core:year_end_party");
        data.Incidents[0].Chance = 1000;
        GameState state = Studio(data);
        var sim = new Simulation(state);

        // 跑 3 年：12 月每周条件都成立，但只出一次。
        for (int i = 0; i < GameClock.WeeksPerYear * 3; i++)
        {
            sim.AdvanceWeek();
        }

        PendingIncident party = Assert.Single(state.IncidentLog.Concat(state.PendingIncidents));
        Assert.Equal(12, GameClock.GetDate(party.WeekIndex, state.StartYear).Month);
        Assert.Equal(GameClock.GetDate(party.WeekIndex, state.StartYear).Year + " 年要结束了。有人在群里问：今年办不办忘年会？", party.Body);
        Assert.Equal("忘年会", party.Title);
        Assert.InRange(party.Tick, 0, IncidentTime.TicksPerWeek - 1);
    }

    [Trait("Data", "Full")]
    [Fact]
    public void WeeklyCap_LimitsHowManyFire_AndFlavorTakesAtMostOne()
    {
        GameData data = TestEnv.LoadRealData();
        data.Incidents.RemoveAll(i => i.Id != "core:raise_talk");
        data.Incidents[0].Chance = 1000;
        GameState state = Studio(data);
        foreach (Employee e in state.Employees)
        {
            e.SalarySkill = 1; // 人人都「练出来了」
        }

        new IncidentSystem(state).RunWeek();
        Assert.Equal(data.Balance.Incidents.PerWeek, state.PendingIncidents.Count);
        Assert.True(state.Employees.Count(e => e.JobId != "president") > data.Balance.Incidents.PerWeek);
    }

    [Trait("Data", "Full")]
    [Fact]
    public void Tick_IsStableHash_InRange_AndDoesNotConsumeEventRng()
    {
        // 时间刻只管本周画面里的先后：0～27、同种子可复现、不吃 EventRng（概率 1000 时随机流只被概率判定推进）。
        (List<int> ticks, RngState rng) Run(int chance)
        {
            GameData data = TestEnv.LoadRealData();
            data.Incidents.RemoveAll(i => i.Id != "core:raise_talk");
            data.Incidents[0].Chance = chance;
            data.Balance.Incidents.PerWeek = 99;
            GameState state = Studio(data);
            state.Employees.ForEach(e => e.SalarySkill = 1);
            new IncidentSystem(state).RunWeek();
            return (state.PendingIncidents.Select(p => p.Tick).ToList(), state.EventRng.Capture());
        }

        (List<int> a, RngState rngA) = Run(1000);
        (List<int> b, RngState rngB) = Run(1000);
        Assert.True(a.Count > 1);
        Assert.Equal(a, b);
        Assert.All(a, t => Assert.InRange(t, 0, IncidentTime.TicksPerWeek - 1));
        Assert.Equal(rngA, rngB);

        // 命中与否不影响随机流：概率 0 时同样每个候选抽一次概率，抽完状态一样 → 时间刻没有额外抽数。
        (List<int> none, RngState rngNone) = Run(0);
        Assert.Empty(none);
        Assert.Equal(rngA, rngNone);
    }

    [Trait("Data", "Full")]
    [Fact]
    public void ChoiceRequires_BlockPlayerButNotDefault()
    {
        GameData data = TestEnv.LoadRealData();
        GameState state = Studio(data);
        Employee worker = state.Employees.First(e => e.JobId != "president");
        var incident = new PendingIncident
        {
            Id = 1, IncidentId = "core:collapse", EmployeeId = worker.Id, TeamId = worker.TeamId, TargetKey = $"e:{worker.Id}",
        };
        state.PendingIncidents.Add(incident);
        IncidentChoiceDef push = data.GetIncident("core:collapse")!.Choices.Single(c => c.Id == "push");

        worker.Loyalty = 500;
        Assert.Equal(push.RequiresText, IncidentSystem.Unavailable(state, incident, push));
        var sim = new Simulation(state);
        var error = Assert.Throws<ArgumentException>(() => sim.ApplyCommand(new ResolveIncidentCommand { IncidentId = 1, ChoiceId = "push" }));
        Assert.Contains(push.RequiresText, error.Message);

        worker.Loyalty = 700;
        Assert.Null(IncidentSystem.Unavailable(state, incident, push));
        sim.ApplyCommand(new ResolveIncidentCommand { IncidentId = 1, ChoiceId = "push" });
        Assert.Equal(700 - 80, worker.Loyalty);
    }

    [Trait("Data", "Full")]
    [Fact]
    public void NewEffects_HoldAssistDelayHypePay()
    {
        GameData data = TestEnv.LoadRealData();
        var state = new GameState(2003, Seed, data);
        ScenarioSetup.AddStandardTeam(state);
        AnimeWork work = ScenarioSetup.CreateSeason(state, "效果", ScenarioSetup.StandardPreweeks);
        Episode ep = work.Episodes.First(e => e.EpisodeNo == 1);
        ProcessState animation = ep.Processes.Single(p => p.ProcessId == "animation");
        long funds = state.Funds;
        int broadcast = ep.BroadcastWeekIndex;

        Apply(state, work, ep, "animation", "process.hold:2", "process.assist:500", "work.delay:1", "work.hype:30", "studio.payAll:2");

        Assert.Equal(2, animation.HoldWeeks);
        Assert.True(animation.WorkloadDone > 0 && !animation.IsCompleted);
        OutsourcerDef freelance = data.GetOutsourcer(data.Balance.Incidents.AssistOutsourcer)!;
        Assert.Equal(animation.WorkloadDone, animation.Contributions.Single(c => c.OutsourcerId == freelance.Id).Points);
        Assert.Equal(broadcast + 1, ep.BroadcastWeekIndex);
        Assert.Equal(30, work.IncidentHype);
        Assert.Contains(HeatSystem.HypeFactors(state, work), f => f.Id == ScoreFactorIds.Incident && f.Value == 30);
        long assistCost = EraSystem.Cost(state, (long)animation.WorkloadDone * freelance.PricePer100Points / 100);
        Assert.Equal(funds - assistCost - 2L * state.Employees.Count, state.Funds);

        // 暂停的工序流水线不做，每周减 1。
        var pipeline = new PipelineSystem(state);
        int done = animation.WorkloadDone;
        pipeline.RunWeek();
        Assert.Equal(done, animation.WorkloadDone);
        Assert.Equal(1, animation.HoldWeeks);
    }

    [Trait("Data", "Full")]
    [Fact]
    public void RealIncidents_FireAcrossACareer_WithReadableTextAndTicks()
    {
        CareerStrategy strategy = CareerSimulation.Strategies.First(s => s.Id == "new-mid-self");
        CareerRun run = CareerSimulation.Run(TestEnv.LoadRealData(), strategy, 1, works: 3);

        Assert.True(run.IncidentCounts.Count >= 5, string.Join(" ", run.IncidentCounts.Keys));
        Assert.All(run.IncidentCounts, p => Assert.True(
            p.Value == 1 || TestEnv.LoadRealData().GetIncident(p.Key)!.OncePerGame == false, $"风味事件 {p.Key} 出了 {p.Value} 次"));
        Assert.InRange(run.FinalMorale, 40, 70); // 默认项不会让士气只降不升
    }

    /// <summary>
    /// 事件清单 docs/事件/事件清单.md 是从数据生成的：改了 incidents.json 没重写清单就失败
    /// （`dotnet run --project src/AnimeStudio.Tools -- incidents`）。条件字段都有中文名，清单里不会漏出英文字段。
    /// </summary>
    [Trait("Data", "Full")]
    [Fact]
    public void Catalog_MatchesData_AndEveryFieldHasAChineseName()
    {
        GameData data = TestEnv.LoadRealData();
        string path = System.IO.Path.Combine(TestEnv.FindRepoRoot(), Content.IncidentCatalog.DefaultPath);
        string onDisk = System.IO.File.ReadAllText(path).Replace("\r\n", "\n");
        Assert.True(Content.IncidentCatalog.Render(data) == onDisk, "事件清单和 data/incidents.json 不一致：跑 `dotnet run --project src/AnimeStudio.Tools -- incidents` 重写");

        foreach (IncidentDef def in data.Incidents)
        {
            var all = new List<Rules.ConditionDef>(def.Conditions);
            def.Choices.ForEach(c => all.AddRange(c.Requires));
            foreach (Rules.ConditionDef c in Flatten(all))
            {
                if (c.Type == "compare")
                {
                    Assert.NotEqual(c.Field, Content.IncidentCatalog.FieldName(data, c.Field));
                }
            }
        }
    }

    private static IEnumerable<Rules.ConditionDef> Flatten(IEnumerable<Rules.ConditionDef> list)
    {
        foreach (Rules.ConditionDef c in list)
        {
            yield return c;
            foreach (Rules.ConditionDef sub in Flatten((c.All ?? new()).Concat(c.Any ?? new()).Concat(c.Not is null ? new() : new List<Rules.ConditionDef> { c.Not })))
            {
                yield return sub;
            }
        }
    }

    [Trait("Data", "Full")]
    [Fact]
    public void Loader_RejectsUnknownPlaceholders_AndPlaceholdersInChoiceText()
    {
        string temp = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "anime-placeholders-" + Guid.NewGuid().ToString("N"));
        System.IO.Directory.CreateDirectory(temp);
        try
        {
            foreach (string file in System.IO.Directory.GetFiles(System.IO.Path.Combine(TestEnv.FindRepoRoot(), "data"), "*.json"))
            {
                System.IO.File.Copy(file, System.IO.Path.Combine(temp, System.IO.Path.GetFileName(file)));
            }

            string path = System.IO.Path.Combine(temp, "incidents.json");
            var root = Newtonsoft.Json.Linq.JObject.Parse(System.IO.File.ReadAllText(path));
            var incidents = (Newtonsoft.Json.Linq.JArray)root["incidents"]!;
            incidents[0]!["body"] = new Newtonsoft.Json.Linq.JArray("《{work}》被 {boss} 骂了");
            incidents[1]!["choices"]![0]!["cost"] = "{employee} 士气 −3";
            incidents[2]!["art"] = new Newtonsoft.Json.Linq.JObject();
            System.IO.File.WriteAllText(path, root.ToString());

            DataLoadResult result = DataLoader.Load(temp);
            Assert.False(result.Ok);
            Assert.Contains(result.Errors, e => e.Contains("{boss}"));
            Assert.Contains(result.Errors, e => e.Contains("不能用占位"));
            Assert.Contains(result.Errors, e => e.Contains("插图必填"));
        }
        finally
        {
            System.IO.Directory.Delete(temp, recursive: true);
        }
    }

    /// <summary>中等开局（社长 + 一个团队），第 0 周。</summary>
    // v0.29：空转几年没收入会破产；这里只测事件节奏，关掉银行。
    private static GameState Studio(GameData data)
    {
        GameState s = NewGame.Create(data, Seed, 2003, StartType.Mid);
        s.BankEnabled = false;
        return s;
    }

    /// <summary>借一个正式事件的定义（只在这份内存数据里改它的选项），对指定的话 / 工序结算给定效果。</summary>
    private static void Apply(GameState state, AnimeWork work, Episode ep, string processId, params string[] effects)
    {
        IncidentDef def = state.Data.GetIncident("core:location_hunt")!;
        def.Choices.Clear();
        def.Choices.Add(new IncidentChoiceDef { Id = "go", Text = "go" });
        def.Choices[0].Effects.AddRange(effects);
        def.Default = "go";
        var incident = new PendingIncident
        {
            Id = 1, IncidentId = def.Id, WorkId = work.Id, TeamId = work.TeamId, EpisodeId = ep.EpisodeId, ProcessId = processId,
        };
        state.PendingIncidents.Add(incident);
        IncidentSystem.Resolve(state, incident, "go", autoResolved: false);
    }
}
