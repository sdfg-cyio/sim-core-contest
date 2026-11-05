using System.Collections.Generic;
using System.Linq;
using AnimeStudio.Core.Data;
using AnimeStudio.Core.Model;
using AnimeStudio.Core.Rules;
using AnimeStudio.Core.Sim;
using Newtonsoft.Json;
using Xunit;

namespace AnimeStudio.Core.Tests;

/// <summary>
/// v0.44 大事记（docs/versions/v0.44-大事记.md）：各钩子写下的条目、两个计数原子、新 compare 字段、当事员工、对手条目截断。
/// </summary>
public class ChronicleTests
{
    /// <summary>标准团队跑完一季：开播 / 完结各一条（完结带评价），延期一次记一条，存档往返不变。</summary>
    [Fact]
    public void Season_RecordsPremiereFinaleAndDelays()
    {
        var state = new GameState(2003, 20260926UL, TestEnv.LoadRealData());
        ScenarioSetup.AddStandardTeam(state);
        AnimeWork work = ScenarioSetup.CreateSeason(state, "大事记", ScenarioSetup.StandardPreweeks);
        var sim = new Simulation(state);
        int delays = 0;
        for (int i = 0; i < 80 && !work.Evaluated; i++)
        {
            while (state.PendingDecisions.Count > 0)
            {
                sim.ApplyCommand(new ResolveDeadlineCommand { DecisionId = state.PendingDecisions[0].Id, Option = DropOption.Delay });
                delays++;
            }

            sim.AdvanceWeek();
            state.PendingEvents.Clear();
        }

        Assert.True(work.Evaluated);
        List<ChronicleEntry> mine = state.Chronicle.Where(e => e.WorkId == work.Id).ToList();
        ChronicleEntry premiere = Assert.Single(mine, e => e.Type == ChronicleTypes.Premiere);
        Assert.Equal(work.Episodes.First(e => e.EpisodeNo == 1).BroadcastWeekIndex, premiere.Week);
        ChronicleEntry finale = Assert.Single(mine, e => e.Type == ChronicleTypes.Finale);
        Assert.Equal(work.Evaluation, finale.Value);
        Assert.Equal(delays, mine.Count(e => e.Type == ChronicleTypes.Delay));
        Assert.All(mine, e => Assert.Equal(work.Title, e.Title));

        // 按周升序（Count 靠这个提前停）。
        Assert.True(state.Chronicle.Zip(state.Chronicle.Skip(1), (a, b) => a.Week <= b.Week).All(x => x));

        GameState back = GameState.Restore(JsonConvert.DeserializeObject<GameSnapshot>(JsonConvert.SerializeObject(state.Capture()))!, TestEnv.LoadRealData());
        Assert.Equal(JsonConvert.SerializeObject(state.Chronicle), JsonConvert.SerializeObject(back.Chronicle));
    }

    /// <summary>对手业界跑几年：对手立项 / 开播 / 完结、工作室开张等都记了，带社名快照；旧作品清掉后条目跟着删（霸权留着）。</summary>
    [Fact]
    public void Rivals_AreRecorded_AndPrunedWithOldWorks()
    {
        var state = new GameState(2003, 7UL, TestEnv.LoadRealData());
        var sim = new Simulation(state);
        RivalSystem.EnsureInitialized(state);
        for (int i = 0; i < 6 * GameClock.WeeksPerYear; i++)
        {
            sim.AdvanceWeek();
            state.PendingEvents.Clear();
        }

        RivalMarket market = state.Market!;
        Assert.Contains(state.Chronicle, e => e.Type == ChronicleTypes.Greenlit && e.RivalWorkId > 0);
        Assert.Contains(state.Chronicle, e => e.Type == ChronicleTypes.Premiere && e.RivalWorkId > 0 && e.StudioName.Length > 0);
        Assert.Contains(state.Chronicle, e => e.Type == ChronicleTypes.Finale && e.RivalWorkId > 0);
        var alive = new HashSet<int>(market.Works.Select(w => w.Id));
        Assert.All(state.Chronicle.Where(e => e.RivalWorkId > 0 && e.Type != ChronicleTypes.Hegemon), e => Assert.Contains(e.RivalWorkId, alive));
        Assert.All(state.Chronicle.Where(e => e.Type.StartsWith("market.", System.StringComparison.Ordinal)),
            e => Assert.NotNull(state.Data.GetElement(e.Arg)));
        Assert.Equal(market.Hegemons.Count(h => !h.IsPlayer), state.Chronicle.Count(e => e.Type == ChronicleTypes.Hegemon && e.RivalWorkId > 0));
    }

    /// <summary>chronicleCount：work / studio / all 三种范围、最近 N 周（含本周）、对手条目不算本社。</summary>
    [Fact]
    public void ChronicleCount_FiltersByScopeAndWeeks()
    {
        var state = new GameState(2003, 1UL, TestEnv.LoadRealData());
        ScenarioSetup.AddStandardTeam(state);
        AnimeWork a = ScenarioSetup.CreateSeason(state, "甲", 4);
        AnimeWork b = ScenarioSetup.CreateSeason(state, "乙", 4);
        state.Chronicle.Add(new ChronicleEntry { Week = -60, Type = ChronicleTypes.Delay, WorkId = a.Id });
        state.Chronicle.Add(new ChronicleEntry { Week = -5, Type = ChronicleTypes.Delay, WorkId = a.Id });
        state.Chronicle.Add(new ChronicleEntry { Week = 0, Type = ChronicleTypes.Delay, WorkId = b.Id });
        state.Chronicle.Add(new ChronicleEntry { Week = 0, Type = ChronicleTypes.Delay, RivalWorkId = 3, StudioId = 2 });

        var ctx = new RuleContext(state) { Work = a };
        bool Holds(string scope, int weeks, int atLeast) => RuleEngine.Evaluate(ctx, new ConditionDef
        {
            Type = BuiltInAtoms.ChronicleCount, Id = ChronicleTypes.Delay, Scope = scope, Weeks = weeks, Op = ">=", Value = atLeast,
        });

        Assert.True(Holds("work", 0, 2) && !Holds("work", 0, 3));
        Assert.True(Holds("work", 10, 1) && !Holds("work", 5, 1)); // 第 -5 周：最近 6 周含，最近 5 周不含
        Assert.True(Holds("work", 6, 1));
        Assert.True(Holds("", 0, 3) && !Holds("", 0, 4)); // 默认 studio：对手那条不算
        Assert.True(Holds("all", 0, 4));
        Assert.True(Holds("", 1, 1) && !Holds("", 1, 2));
        Assert.False(RuleEngine.Evaluate(new RuleContext(state), new ConditionDef
        {
            Type = BuiltInAtoms.ChronicleCount, Id = ChronicleTypes.Delay, Scope = "work", Op = ">=", Value = 0,
        })); // 没有当前作品
    }

    /// <summary>incidentCount：已处理 + 待处理都算；给了 choice 只数选了它的；work 范围按事件的作品。</summary>
    [Fact]
    public void IncidentCount_CountsLogAndPending_AndChoice()
    {
        var state = new GameState(2003, 1UL, TestEnv.LoadRealData());
        ScenarioSetup.AddStandardTeam(state);
        AnimeWork a = ScenarioSetup.CreateSeason(state, "甲", 4);
        state.IncidentLog.Add(new PendingIncident { Id = 1, IncidentId = "core:author_notes", WorkId = a.Id, ChoiceId = "argue", WeekIndex = 0 });
        state.IncidentLog.Add(new PendingIncident { Id = 2, IncidentId = "core:author_notes", WorkId = a.Id + 99, ChoiceId = "all", WeekIndex = 0 });
        state.PendingIncidents.Add(new PendingIncident { Id = 3, IncidentId = "core:author_notes", WorkId = a.Id, WeekIndex = 0 });

        var ctx = new RuleContext(state) { Work = a };
        int Count(string choice, string scope)
        {
            for (int n = 0; ; n++)
            {
                if (!RuleEngine.Evaluate(ctx, new ConditionDef { Type = BuiltInAtoms.IncidentCount, Id = "core:author_notes", Choice = choice, Scope = scope, Op = ">", Value = n }))
                {
                    return n;
                }
            }
        }

        Assert.Equal(3, Count("", ""));
        Assert.Equal(2, Count("", "work"));
        Assert.Equal(1, Count("argue", "work"));
        Assert.Equal(0, Count("all", "work"));
    }

    /// <summary>校验：未知类型 / scope / 事件 / 选项、incidentCount 不许 all、market.trend 题材要存在。</summary>
    [Trait("Data", "Full")]
    [Fact]
    public void Validate_RejectsBadArguments()
    {
        GameData data = TestEnv.LoadRealData();
        List<string> Errors(ConditionDef c)
        {
            var errors = new List<string>();
            RuleEngine.Validate(new[] { c }, data, "测试", errors);
            return errors;
        }

        Assert.Empty(Errors(new ConditionDef { Type = BuiltInAtoms.ChronicleCount, Id = ChronicleTypes.Delay, Scope = "all", Weeks = 52, Op = ">=", Value = 1 }));
        Assert.NotEmpty(Errors(new ConditionDef { Type = BuiltInAtoms.ChronicleCount, Id = "work.nope", Op = ">=", Value = 1 }));
        Assert.NotEmpty(Errors(new ConditionDef { Type = BuiltInAtoms.ChronicleCount, Id = ChronicleTypes.Delay, Scope = "rival", Op = ">=", Value = 1 }));
        Assert.Empty(Errors(new ConditionDef { Type = BuiltInAtoms.IncidentCount, Id = "core:collapse", Weeks = 52, Op = ">=", Value = 2 }));
        Assert.NotEmpty(Errors(new ConditionDef { Type = BuiltInAtoms.IncidentCount, Id = "core:collapse", Choice = "nope", Op = ">=", Value = 1 }));
        Assert.NotEmpty(Errors(new ConditionDef { Type = BuiltInAtoms.IncidentCount, Id = "core:collapse", Scope = "all", Op = ">=", Value = 1 }));
        Assert.NotEmpty(Errors(new ConditionDef { Type = BuiltInAtoms.IncidentCount, Id = "core:nope", Op = ">=", Value = 1 }));
        Assert.Empty(Errors(new ConditionDef { Type = "compare", Field = "market.trend.mecha", Op = ">=", Value = 700 }));
        Assert.NotEmpty(Errors(new ConditionDef { Type = "compare", Field = "market.trend.nope", Op = ">=", Value = 700 }));
        Assert.Empty(Errors(new ConditionDef { Type = "compare", Field = "work.hype", Op = ">=", Value = 1 }));
        Assert.Empty(Errors(new ConditionDef { Type = "compare", Field = "work.saveTechniques", Op = ">=", Value = 3 }));
    }

    /// <summary>新 compare 字段：题材热度、开播期待、白名单省工技法（空镜留白不算）。</summary>
    [Fact]
    public void CompareFields_ReadTrendHypeAndSaveTechniques()
    {
        GameState state = NewGame.Create(TestEnv.LoadRealData(), 7UL, 2003, StartType.Mid);
        AnimeWork work = ScenarioSetup.CreateSeason(state, "省工", 4);
        work.Hype = 1234;
        work.TechniqueIds.AddRange(new[] { "core:still-pan", "core:bank-shots", "core:empty-shots" });
        state.Market!.Trends["core:mecha"] = 810;
        var ctx = new RuleContext(state) { Work = work };
        bool Is(string field, int value) => RuleEngine.Evaluate(ctx, new ConditionDef { Type = "compare", Field = field, Op = "==", Value = value });

        Assert.True(Is("work.hype", 1234));
        Assert.True(Is("work.saveTechniques", 2));
        Assert.True(Is("market.trend.mecha", 810) && Is("market.trend.core:mecha", 810));
    }

    /// <summary>当事员工：那道工序出力最多的人；外包出力最多 = 0；没有崩坏的话没有「最崩的工序」。</summary>
    [Fact]
    public void TopEmployee_IsTopContributor_OrZeroWhenOutsourced()
    {
        var episode = new Episode();
        episode.Processes.Add(new ProcessState
        {
            ProcessId = "animation", Breakdowns = 2,
            Contributions = { new Contribution { EmployeeId = 5, Points = 300 }, new Contribution { EmployeeId = 3, Points = 300 }, new Contribution { EmployeeId = 9, Points = 100 } },
        });
        episode.Processes.Add(new ProcessState
        {
            ProcessId = "visual", Breakdowns = 1,
            Contributions = { new Contribution { OutsourcerId = "core:overseas", Points = 500 }, new Contribution { EmployeeId = 4, Points = 200 } },
        });

        Assert.Equal("animation", ChronicleSystem.MostBrokenProcess(episode));
        Assert.Equal(3, ChronicleSystem.TopEmployee(episode, "animation")); // 同点数取 Id 小
        Assert.Equal(0, ChronicleSystem.TopEmployee(episode, "visual"));
        Assert.Equal(0, ChronicleSystem.TopEmployee(episode, null));
        Assert.Null(ChronicleSystem.MostBrokenProcess(new Episode()));
    }

    /// <summary>bait_switch：只在宣传定位判成骗错的那一周成立（原来要求第 3 话以内，和第 6 话才判永远对不上）。</summary>
    [Trait("Data", "Full")]
    [Fact]
    public void BaitSwitch_HoldsOnlyInTheJudgedWeek()
    {
        var state = new GameState(2003, 1UL, TestEnv.LoadRealData());
        ScenarioSetup.AddStandardTeam(state);
        AnimeWork work = ScenarioSetup.CreateSeason(state, "货不对板", 4);
        work.Promotion = new PromotionPlan { Judgement = PromoJudgements.DeceivedBad };
        IncidentDef bait = state.Data.GetIncident("core:bait_switch")!;
        var ctx = new RuleContext(state) { Work = work, Episode = work.Episodes.First(e => e.EpisodeNo == 6) };

        Assert.False(RuleEngine.Evaluate(ctx, bait.Conditions));
        state.Chronicle.Add(new ChronicleEntry { Week = state.WeekIndex, Type = ChronicleTypes.Deceived, WorkId = work.Id, Value = 6 });
        Assert.True(RuleEngine.Evaluate(ctx, bait.Conditions));
        state.Chronicle[0].Week = state.WeekIndex - 1; // 判定是上周的事
        Assert.False(RuleEngine.Evaluate(ctx, bait.Conditions));
    }
}
