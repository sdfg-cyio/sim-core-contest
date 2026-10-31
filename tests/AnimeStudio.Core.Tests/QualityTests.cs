using System;
using System.Linq;
using AnimeStudio.Core.Data;
using AnimeStudio.Core.Model;
using AnimeStudio.Core.Sim;
using Xunit;

namespace AnimeStudio.Core.Tests;

/// <summary>
/// v0.31 累加制：贡献分当场算、人多只是快、技能决定每点值多少分、基准立项定死、班长拉动、
/// 单话在比值上合成、崩坏按处数、缺工作量折算、神作画、重做不白送分、自动精修、整季统计。
/// </summary>
public class QualityTests
{
    private const int Seeds = 20;

    private static ProcessState Process(Episode episode, string processId) =>
        episode.Processes.Single(p => p.ProcessId == processId);

    private static ProcessDef Def(GameState state, string processId) => state.Data.GetProcess(processId)!;

    private static Employee Animator(GameState state, int id, int skill, int stability = 1000)
    {
        var e = new Employee { Id = id, Name = "原画" + id, JobId = "key-animator", Stability = stability };
        e.Skills.Animation = skill;
        state.AddEmployee(e);
        return e;
    }

    /// <summary>n 个同水平的人（稳定性 1000 = 无波动）每周各做 perWeek 点，把一话作画做完；返回工序和用了几周。</summary>
    private static (ProcessState process, int weeks) Finish(int people, int skill, int perWeek = 100)
    {
        var state = new GameState(2003, 42, TestEnv.LoadRealData());
        var staff = Enumerable.Range(1, people).Select(i => Animator(state, i, skill)).ToList();
        AnimeWork work = ProductionSetup.CreateWork(state, "作品", 0, "climax");
        ProcessState process = Process(work.Episodes[0], "animation");
        int weeks = 0;
        while (!process.IsCompleted)
        {
            weeks++;
            foreach (Employee e in staff)
            {
                int alloc = Math.Min(perWeek, process.WorkloadTotal - process.WorkloadDone);
                if (alloc <= 0)
                {
                    break;
                }

                process.WorkloadDone += alloc;
                QualitySystem.Contribute(state, work, process, Def(state, "animation"), e, alloc);
            }
        }

        return (process, weeks);
    }

    [Fact]
    public void Contribution_IsPointsTimesSkillValue_RecordedOnTheSpot()
    {
        var state = new GameState(2003, 42, TestEnv.LoadRealData());
        Employee e = Animator(state, 1, 60);
        AnimeWork work = ProductionSetup.CreateWork(state, "作品", 0, "climax");
        ProcessState process = Process(work.Episodes[0], "animation");
        QualitySystem.Contribute(state, work, process, Def(state, "animation"), e, 100);
        int expected = 100 * QualitySystem.SkillValue(state.Data.Balance, 60) / state.Data.Balance.Score.ContributionDivisor;
        Assert.Equal(expected, process.Score);
        Assert.Equal(expected, Assert.Single(process.Contributions).Score);

        // 之后技能涨了，已经记下的分不变；新做的按新技能算。
        e.Skills.Animation = 80;
        QualitySystem.Contribute(state, work, process, Def(state, "animation"), e, 100);
        Assert.Equal(expected + 100 * QualitySystem.SkillValue(state.Data.Balance, 80) / 100, process.Score);
    }

    [Fact]
    public void MorePeople_SameScore_JustFaster_HigherSkill_MorePerPoint()
    {
        (ProcessState two, int twoWeeks) = Finish(2, 60);
        (ProcessState ten, int tenWeeks) = Finish(10, 60);
        (ProcessState strong, _) = Finish(2, 80);
        Assert.InRange(ten.Score, two.Score - 10, two.Score + 10); // 同水平：人多不加分
        Assert.True(tenWeeks * 3 < twoWeeks, $"10 人应快得多：{twoWeeks} 周 → {tenWeeks} 周");
        Assert.True(strong.Score > two.Score * 15 / 10, "技能高的人每点值更多分");
    }

    [Fact]
    public void BenchmarkSkill_FullWorkload_IsQuality50_AndExtraWorkloadRaisesIt()
    {
        var state = new GameState(2003, 42, TestEnv.LoadRealData());
        AnimeWork work = ProductionSetup.CreateWork(state, "作品", 0, "climax");
        ProcessState process = Process(work.Episodes[0], "animation");
        int bench = QualitySystem.ProcessBenchmark(state, work, process);
        Assert.Equal((long)process.BenchmarkLoad * QualitySystem.BenchmarkSkillValue(state, work) / 100, bench);
        Assert.Equal(50, QualitySystem.Rating(state.Data.Balance, bench, bench));

        // 工程包加了工作量：基准不变（立项定死），做满后分更高。
        process.WorkloadTotal = process.WorkloadTotal * 3 / 2;
        Assert.Equal(bench, QualitySystem.ProcessBenchmark(state, work, process));
        Assert.Equal(75, QualitySystem.Rating(state.Data.Balance, bench * 3 / 2, bench));
    }

    [Fact]
    public void Leader_PullsEachContribution_OnlyWhenInTeam()
    {
        var state = new GameState(2003, 42, TestEnv.LoadRealData());
        Employee e = Animator(state, 1, 60);
        var leader = new Employee { Id = 2, Name = "班长", JobId = "director", Stability = 1000 };
        leader.Skills.Direction = 90;
        state.AddEmployee(leader);
        var sim = new Simulation(state);
        sim.ApplyCommand(new SetTeamLeaderCommand { TeamId = Team.StartingTeamId, EmployeeId = 2 });
        AnimeWork work = ProductionSetup.CreateWork(state, "作品", 0, "climax");
        ProcessState process = Process(work.Episodes[0], "animation");
        QualitySystem.Contribute(state, work, process, Def(state, "animation"), e, 100);
        int pulled = 60 + (90 - 60) * state.Data.Balance.LeaderPull / 1000;
        // v0.33：班长演出 90 超门槛 30 点 → 加分 = 30 × leaderBonusPerPoint‰（起点 150‰）。
        int bonus = QualitySystem.LeaderBonus(state.Data.Balance, leader);
        Assert.Equal(150, bonus);
        Assert.Equal(100 * QualitySystem.SkillValue(state.Data.Balance, pulled) / 100 * (1000 + bonus) / 1000, process.Score);
    }

    /// <summary>climax（演出 2 / 作画 2 / 声音 1）：全部工序完工，各维分 = 基准 × ratio‰。</summary>
    private static (GameState state, AnimeWork work, Episode episode) CompletedClimax(params int[] ratios)
    {
        var state = new GameState(2003, 42, TestEnv.LoadRealData());
        AnimeWork work = ProductionSetup.CreateWork(state, "作品", 0, "climax");
        Episode episode = work.Episodes[0];
        foreach (ProcessDef def in state.Data.Processes)
        {
            ProcessState process = Process(episode, def.Id);
            process.WorkloadDone = process.WorkloadTotal;
            process.Phase = ProcessPhase.Completed;
            process.Score = (int)((long)QualitySystem.ProcessBenchmark(state, work, process) * ratios[Array.IndexOf(Dimensions.All.ToArray(), def.SkillDimension)] / 1000);
        }

        return (state, work, episode);
    }

    [Fact]
    public void Settle_CombinesRatios_ThenRates_AndGodAnimation()
    {
        var (state, work, episode) = CompletedClimax(400, 1500, 2000, 400, 1000);

        QualitySystem.SettleEpisode(state, work, episode);

        Assert.True(episode.QualitySettled);
        Assert.Equal(new[] { 10, 75, 90, 10, 50 }, episode.Quality);
        // 在比值上按实际权重平均：底 1 + 卡上权重 × 2 → 剧本 1 / 演出 5 / 作画 5 / 画面 1 / 声音 3（各维比值取整，可能差 1‰）
        int expected = (400 * 1 + 1500 * 5 + 2000 * 5 + 400 * 1 + 1000 * 3) / 15;
        Assert.InRange(episode.CraftScore, expected - 1, expected);
        Assert.Equal(QualitySystem.RatingOfRatio(state.Data.Balance, episode.Score), episode.OverallQuality);
        Assert.Equal(5, episode.DimensionBenchmarks.Count);
        Assert.False(episode.Breakdown);
        Assert.True(episode.GodAnimation);
        Assert.Contains(state.PendingEvents, e => e is EpisodeQualitySettledEvent);

        // 已结算不重复结算。
        state.PendingEvents.Clear();
        QualitySystem.SettleEpisode(state, work, episode);
        Assert.Empty(state.PendingEvents);
    }

    [Fact]
    public void Settle_Shortfall_BecomesBreakdowns_InThatDimension()
    {
        var (state, work, episode) = CompletedClimax(1000, 1000, 1000, 1000, 1000);
        ProcessState animation = Process(episode, "animation");
        animation.WorkloadDone = animation.WorkloadTotal / 2;
        animation.Score /= 2; // 只做了一半，分也只有一半
        episode.ForcedDelivery = true;

        QualitySystem.SettleEpisode(state, work, episode);

        ScoreBalanceDef s = state.Data.Balance.Score;
        int checks = animation.WorkloadTotal / s.BreakdownCheckPoints;
        int missing = checks - animation.WorkloadDone / s.BreakdownCheckPoints;
        Assert.Equal(missing * s.ShortfallBreakdownPermille / 1000, animation.Breakdowns); // 没做的判定次数 × 40%
        Assert.Equal(animation.Breakdowns, episode.BreakdownCount);
        Assert.True(episode.MajorBreakdown); // 作画缺一半远超大崩坏门槛
        Assert.True(episode.Breakdown); // Breakdown = 大崩坏
        Assert.False(episode.GodAnimation);
        Assert.Equal(animation.Score, episode.DimensionScores[2]); // 维度分不扣崩坏
        Assert.Equal(50, episode.Quality[0]); // 别的维不受影响
        // 崩坏是整话修正：完成度层按全话比例扣
        int penalty = QualitySystem.EpisodeBreakdownPenalty(state.Data.Balance, episode);
        Assert.True(penalty > 0);
        Assert.Contains(episode.ScoreFactors, f => f.Id == ScoreFactorIds.Breakdown && f.Layer == ScoreLayers.Finish && f.Value == -penalty);
        Assert.DoesNotContain(episode.ScoreFactors, f => f.Id == ScoreFactorIds.Forced); // 不再固定扣 ‰
    }

    /// <summary>提前交片一定比做完的崩得多：缺 10% 折算的处数 ≥ 那部分正常判定的期望。</summary>
    [Fact]
    public void Shortfall_IsWorseThanFinishing()
    {
        var (state, work, episode) = CompletedClimax(1000, 1000, 1000, 1000, 1000);
        BalanceDef b = state.Data.Balance;
        ProcessState animation = Process(episode, "animation");
        animation.WorkloadDone = animation.WorkloadTotal * 9 / 10;
        int missingChecks = QualitySystem.CheckCount(b, animation) - animation.WorkloadDone / b.Score.BreakdownCheckPoints;
        int normalChance = QualitySystem.BreakdownChance(b, 50, 500, 0, false, QualitySystem.DefaultLoad);
        Assert.True(QualitySystem.ShortfallBreakdowns(b, animation) > (long)missingChecks * normalChance / 1_000_000 * 5);
    }

    [Fact]
    public void BreakdownPenalty_FollowsWholeEpisodeRatio_AndCaps()
    {
        var (state, work, episode) = CompletedClimax(1000, 1000, 2000, 1000, 1000);
        BalanceDef b = state.Data.Balance;
        ProcessState animation = Process(episode, "animation");
        ProcessState visual = Process(episode, "visual");
        (_, int checks) = QualitySystem.EpisodeBreakdowns(b, episode);

        // 崩在哪一维都一样：同样的处数放在作画或上色，扣分相同
        animation.Breakdowns = checks * 5 / 100; // 约 5%（处数取整，比例略低于 50‰）
        int onAnimation = QualitySystem.EpisodeBreakdownPenalty(b, episode);
        Assert.InRange(onAnimation, 70, 80);
        (visual.Breakdowns, animation.Breakdowns) = (animation.Breakdowns, 0);
        Assert.Equal(onAnimation, QualitySystem.EpisodeBreakdownPenalty(b, episode));
        visual.Breakdowns = checks; // 100%
        Assert.Equal(400, QualitySystem.EpisodeBreakdownPenalty(b, episode)); // 封顶 40%
        visual.Breakdowns = 0;
        Assert.Equal(0, QualitySystem.EpisodeBreakdownPenalty(b, episode));
    }

    /// <summary>每一维至少有底权重：日常回（卡上画面、声音为 0）上色做烂了也会掉制作分。</summary>
    [Fact]
    public void EveryDimension_HasBaseWeight()
    {
        var state = new GameState(2003, 42, TestEnv.LoadRealData());
        ScoreBalanceDef s = state.Data.Balance.Score;
        EpisodeTypeDef daily = state.Data.GetEpisodeType(EpisodeTypeIds.Daily)!;
        foreach (string dim in Dimensions.All)
        {
            Assert.True(QualitySystem.DimensionWeight(s, daily, dim) >= 1);
        }

        Assert.True(QualitySystem.DimensionWeight(s, daily, Dimensions.Direction) > QualitySystem.DimensionWeight(s, daily, Dimensions.Visual)); // 偏重仍在
    }

    [Fact]
    public void MajorBreakdown_IsJustALabel_AndMinorIsNotBreakdown()
    {
        var (state, work, episode) = CompletedClimax(1000, 1000, 2000, 1000, 1000);
        ProcessState animation = Process(episode, "animation");
        animation.Breakdowns = 2; // 小崩坏

        QualitySystem.SettleEpisode(state, work, episode);

        Assert.Equal(2, episode.BreakdownCount);
        Assert.False(episode.MajorBreakdown);
        Assert.False(episode.Breakdown); // 小崩坏不触发「作画崩坏」的观众 / 评论 / 事件
        // 神作画看作画崩坏比例（< 1%），不是「0 处」。
        bool clean = QualitySystem.BreakdownRatio(state.Data.Balance, animation) < state.Data.Balance.Score.GodAnimationMaxBreakdownPermille;
        Assert.Equal(clean, episode.GodAnimation);
    }

    [Fact]
    public void BreakdownChance_Anchors()
    {
        BalanceDef b = TestEnv.LoadRealData().Balance;
        int normal = QualitySystem.BreakdownChance(b, 50, 500, 0, false, 2);
        Assert.Equal(b.Score.BreakdownBaseChance, normal); // 行业平均、稳定 500、不累、不加班、日常 = 基础
        int rushed = QualitySystem.BreakdownChance(b, 40, 500, b.MaxFatigue, true, 4);
        Assert.Equal((long)normal * 1800 / 1000 * 3 * 1500 / 1000 * 1400 / 1000, rushed); // 新手 × 累到顶 × 加班 × 战斗回
        Assert.True(QualitySystem.BreakdownChance(b, 75, 900, 0, false, 2) < normal / 5); // 高手又稳
        Assert.Equal(0, QualitySystem.BreakdownChance(new BalanceDef(), 50, 500, 0, false, 2)); // 基础 0 = 不判
    }

    [Fact]
    public void Contribute_JudgesBreakdowns_PerCheckPoints()
    {
        var state = new GameState(2003, 42, TestEnv.LoadRealData());
        Employee e = Animator(state, 1, 30);
        e.Fatigue = state.Data.Balance.MaxFatigue;
        AnimeWork work = ProductionSetup.CreateWork(state, "作品", 0, "climax");
        ProcessState process = Process(work.Episodes[0], "animation");
        process.WorkloadDone = process.WorkloadTotal;
        QualitySystem.Contribute(state, work, process, Def(state, "animation"), e, process.WorkloadTotal, load: 4, overtime: true);

        Assert.Equal(process.WorkloadTotal / state.Data.Balance.Score.BreakdownCheckPoints, process.BreakdownChecks);
        Assert.True(process.Breakdowns > 0); // 新手累到顶加班扛高负担，一整话不可能 0 处
    }

    [Fact]
    public void BonusPoints_AddedAfterPercentages()
    {
        var (state, work, episode) = CompletedClimax(1000, 1000, 1000, 1000, 1000);
        ProcessState animation = Process(episode, "animation");
        animation.Breakdowns = 5;
        QualitySystem.AddBonus(state, work, animation, 10);
        int bench = QualitySystem.ProcessBenchmark(state, work, animation);

        QualitySystem.SettleEpisode(state, work, episode);

        long expected = (long)animation.Score + QualitySystem.PointsToScore(state.Data.Balance, 10, bench); // 崩坏改在完成度层扣
        Assert.Equal(expected, episode.DimensionScores[2]);
        Assert.Contains(episode.ScoreFactors, f => f.Id == ScoreFactorIds.Breakdown && f.Value < 0);
    }

    [Fact]
    public void Settle_Recap_NoQuality()
    {
        var state = new GameState(2003, 42, TestEnv.LoadRealData());
        AnimeWork work = ProductionSetup.CreateWork(state, "作品", 0, "recap");
        Episode episode = work.Episodes[0];
        episode.QualitySettled = false;

        QualitySystem.SettleEpisode(state, work, episode);

        Assert.True(episode.QualitySettled);
        Assert.Empty(episode.Quality);
        Assert.Empty(state.PendingEvents);
    }

    [Fact]
    public void AutoPolish_IdleStaffRaiseFinishedEpisode_UpToCap()
    {
        var state = new GameState(2003, 42, TestEnv.LoadRealData());
        ScenarioSetup.AddStandardTeam(state);
        AnimeWork work = ScenarioSetup.CreateSeason(state, "精修", 40); // 前置很长：做完的话要等很久才交片
        var sim = new Simulation(state);
        Episode? done = null;
        for (int i = 0; i < 60 && done is null; i++)
        {
            sim.AdvanceWeek();
            state.PendingEvents.Clear();
            done = work.Episodes.FirstOrDefault(e => e.EpisodeNo > 0 && e.Processes.Any(p => p.PolishScore > 0));
        }

        Assert.NotNull(done);
        Assert.All(done!.Processes, p => Assert.True(p.IsCompleted)); // 只修做完的话
        for (int i = 0; i < 60 && !done.QualitySettled; i++)
        {
            sim.AdvanceWeek();
            state.PendingEvents.Clear();
        }

        ScoreBalanceDef s = state.Data.Balance.Score;
        foreach (ProcessState p in done.Processes)
        {
            int cap = QualitySystem.ProcessBenchmark(state, work, p) * s.AutoPolishCap / 1000;
            // 同季竞品的浮动开播前还会动一点，上限跟着差 1% 以内。
            Assert.True(p.PolishScore <= cap + cap / 100 + 1, $"{p.ProcessId} 精修 {p.PolishScore} 超过上限 {cap}");
        }
    }

    /// <summary>标准团队整季（落下选 Delay），可覆盖全员技能。</summary>
    private static AnimeWork RunSeason(ulong seed, int? skill = null)
    {
        var state = new GameState(2003, seed, TestEnv.LoadRealData());
        ScenarioSetup.AddStandardTeam(state);
        if (skill is int value)
        {
            foreach (Employee employee in state.Employees)
            {
                foreach (string dimension in Dimensions.All)
                {
                    if (employee.Skills.Get(dimension) > 0)
                    {
                        employee.Skills.Set(dimension, value);
                    }
                }
            }
        }

        AnimeWork work = ScenarioSetup.CreateSeason(state, "季番", ScenarioSetup.StandardPreweeks);
        var sim = new Simulation(state);
        for (int i = 0; i < ScenarioSetup.StandardPreweeks + 80; i++)
        {
            sim.AdvanceWeek();
            state.PendingEvents.Clear();
            while (state.PendingDecisions.Count > 0)
            {
                sim.ApplyCommand(new ResolveDeadlineCommand { DecisionId = state.PendingDecisions[0].Id, Option = DropOption.Delay });
            }

            if (work.Episodes.All(e => e.DeliveryStatus == DeliveryStatus.Aired))
            {
                break;
            }
        }

        return work;
    }

    [Fact]
    public void Season_EveryEpisodeHasFiveDimensionQuality()
    {
        for (ulong seed = 1; seed <= 5; seed++)
        {
            AnimeWork work = RunSeason(seed);
            Assert.All(work.Episodes, e =>
            {
                Assert.Equal(DeliveryStatus.Aired, e.DeliveryStatus);
                Assert.True(e.QualitySettled);
                Assert.Equal(e.EpisodeTypeId == EpisodeTypeIds.Recap ? 0 : Dimensions.All.Count, e.Quality.Count);
            });
        }
    }

    [Fact]
    public void Season_SkilledTeam_ScoresClearlyHigher()
    {
        int better = 0;
        for (ulong seed = 1; seed <= Seeds; seed++)
        {
            double Average(AnimeWork w) => w.Episodes.Where(e => e.Quality.Count > 0).Average(e => e.OverallQuality);
            double low = Average(RunSeason(seed, skill: 40));
            double high = Average(RunSeason(seed, skill: 80));
            if (high - low >= 20)
            {
                better++;
            }
        }

        Assert.True(better * 10 >= Seeds * 9, $"技能 80 比 40 平均总质量高 ≥20 的种子仅 {better}/{Seeds}");
    }
}
