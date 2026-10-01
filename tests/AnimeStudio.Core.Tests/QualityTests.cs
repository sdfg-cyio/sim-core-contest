using System;
using System.Linq;
using AnimeStudio.Core.Data;
using AnimeStudio.Core.Model;
using AnimeStudio.Core.Sim;
using Xunit;

namespace AnimeStudio.Core.Tests;

/// <summary>v0.6 五维质量：工序质量、班长拉动、单话结算、惩罚与崩坏、整季统计。</summary>
public class QualityTests
{
    private const int Seeds = 20;

    private static ProcessState Process(Episode episode, string processId) =>
        episode.Processes.Single(p => p.ProcessId == processId);

    private static ProcessDef Def(GameState state, string processId) => state.Data.GetProcess(processId)!;

    /// <summary>一个员工（稳定性 1000 = 无波动）独立完成一道工序。</summary>
    private static (GameState state, AnimeWork work, ProcessState process) SingleContributor(int skill, int stability = 1000)
    {
        var state = new GameState(2003, 42, TestEnv.LoadLegacyScoreData());
        var employee = new Employee { Id = 1, Name = "原画", JobId = "key-animator", Stability = stability };
        employee.Skills.Animation = skill;
        state.AddEmployee(employee);
        AnimeWork work = ProductionSetup.CreateWork(state, "作品", 0, "climax");
        ProcessState process = Process(work.Episodes[0], "animation");
        process.Contributions.Add(new Contribution { EmployeeId = 1, Points = 100 });
        return (state, work, process);
    }

    [Fact]
    public void ProcessQuality_FullStability_EqualsSkill_AndConsumesNoVariance()
    {
        var (state, work, process) = SingleContributor(skill: 73);
        Assert.Equal(73, QualitySystem.ProcessQuality(state, work, process, Def(state, "animation")));
    }

    [Fact]
    public void ProcessQuality_LowStability_VariesWithinAmplitude()
    {
        var (state, work, process) = SingleContributor(skill: 50, stability: 0);
        int amplitude = state.Data.Balance.QualityVariance;
        var seen = new System.Collections.Generic.HashSet<int>();
        for (int i = 0; i < 200; i++)
        {
            int q = QualitySystem.ProcessQuality(state, work, process, Def(state, "animation"));
            Assert.InRange(q, 50 - amplitude, 50 + amplitude);
            seen.Add(q);
        }

        Assert.True(seen.Count > 5, "低稳定性应产生波动");
    }

    [Fact]
    public void ProcessQuality_WeightedByContributionPoints()
    {
        var state = new GameState(2003, 42, TestEnv.LoadLegacyScoreData());
        var a = new Employee { Id = 1, Name = "甲", JobId = "key-animator", Stability = 1000 };
        var b = new Employee { Id = 2, Name = "乙", JobId = "key-animator", Stability = 1000 };
        a.Skills.Animation = 90;
        b.Skills.Animation = 30;
        state.AddEmployee(a);
        state.AddEmployee(b);
        AnimeWork work = ProductionSetup.CreateWork(state, "作品", 0, "climax");
        ProcessState process = Process(work.Episodes[0], "animation");
        process.Contributions.Add(new Contribution { EmployeeId = 1, Points = 300 });
        process.Contributions.Add(new Contribution { EmployeeId = 2, Points = 100 });

        Assert.Equal((90 * 300 + 30 * 100) / 400, QualitySystem.ProcessQuality(state, work, process, Def(state, "animation")));
    }

    [Fact]
    public void ProcessQuality_NoContribution_OutsourcedUsesBalance_InternalIsZero()
    {
        var state = new GameState(2003, 42, TestEnv.LoadLegacyScoreData());
        AnimeWork work = ProductionSetup.CreateWork(state, "作品", 0, "climax");
        Episode episode = work.Episodes[0];

        Assert.Equal(state.Data.Balance.OutsourcedQuality,
            QualitySystem.ProcessQuality(state, work, Process(episode, "dubbing"), Def(state, "dubbing")));
        Assert.Equal(0, QualitySystem.ProcessQuality(state, work, Process(episode, "animation"), Def(state, "animation")));
    }

    [Fact]
    public void Leader_PullsQualityTowardHisBestSkill_OnlyWhenInTeam()
    {
        var (state, work, process) = SingleContributor(skill: 60);
        var leader = new Employee { Id = 2, Name = "班长", JobId = "director", Stability = 1000 };
        leader.Skills.Direction = 90;
        state.AddEmployee(leader);
        var sim = new Simulation(state);
        sim.ApplyCommand(new SetTeamLeaderCommand { TeamId = Team.StartingTeamId, EmployeeId = 2 });

        int expected = 60 + (90 - 60) * state.Data.Balance.LeaderPull / 1000;
        Assert.Equal(expected, QualitySystem.ProcessQuality(state, work, process, Def(state, "animation")));

        // 班长调离 → 撤销班长，不再拉动。
        sim.ApplyCommand(new CreateTeamCommand { TeamName = "二号", RoomCapacity = 5 });
        sim.ApplyCommand(new MoveEmployeeToTeamCommand { EmployeeId = 2, TeamId = 2 });
        Assert.Equal(60, QualitySystem.ProcessQuality(state, work, process, Def(state, "animation")));
    }

    /// <summary>climax（演出 2 / 作画 2 / 声音 1）：全部工序完工并写入给定质量。</summary>
    private static (GameState state, AnimeWork work, Episode episode) CompletedClimax(params int[] quality)
    {
        var state = new GameState(2003, 42, TestEnv.LoadLegacyScoreData());
        AnimeWork work = ProductionSetup.CreateWork(state, "作品", 0, "climax");
        Episode episode = work.Episodes[0];
        foreach (ProcessDef def in state.Data.Processes)
        {
            ProcessState process = Process(episode, def.Id);
            process.WorkloadDone = process.WorkloadTotal;
            process.Phase = ProcessPhase.Completed;
            process.Quality = quality[Array.IndexOf(Dimensions.All.ToArray(), def.SkillDimension)];
        }

        return (state, work, episode);
    }

    [Fact]
    public void Settle_WeightedOverall_AndGodAnimation()
    {
        var (state, work, episode) = CompletedClimax(10, 80, 90, 10, 50);

        QualitySystem.SettleEpisode(state, work, episode);

        Assert.True(episode.QualitySettled);
        Assert.Equal(new[] { 10, 80, 90, 10, 50 }, episode.Quality);
        Assert.Equal((80 * 2 + 90 * 2 + 50) / 5, episode.OverallQuality);
        Assert.False(episode.Breakdown);
        Assert.True(episode.GodAnimation);
        Assert.Contains(state.PendingEvents, e => e is EpisodeQualitySettledEvent);

        // 已结算不重复结算。
        state.PendingEvents.Clear();
        QualitySystem.SettleEpisode(state, work, episode);
        Assert.Empty(state.PendingEvents);
    }

    [Fact]
    public void Settle_ForcedDelivery_PenaltyAndHighLoadBreakdown()
    {
        var (state, work, episode) = CompletedClimax(10, 80, 90, 10, 50);
        state.Data.Balance.BreakdownChanceHighLoad = 1000; // climax 负担 4 ≥ 高负担阈值 → 必崩
        episode.ForcedDelivery = true;

        QualitySystem.SettleEpisode(state, work, episode);

        int animation = 90 * state.Data.Balance.BreakdownAnimationFactor / 1000;
        Assert.True(episode.Breakdown);
        Assert.False(episode.GodAnimation);
        Assert.Equal(animation, episode.Quality[2]);
        Assert.Equal((80 * 2 + animation * 2 + 50) / 5 - state.Data.Balance.ForcedDeliveryPenalty, episode.OverallQuality);
    }

    [Fact]
    public void Settle_Unfinished_NoBreakdownWhenChanceZero()
    {
        var (state, work, episode) = CompletedClimax(10, 80, 90, 10, 50);
        state.Data.Balance.BreakdownChanceHighLoad = 0;
        episode.Unfinished = true;

        QualitySystem.SettleEpisode(state, work, episode);

        Assert.False(episode.Breakdown);
        Assert.Equal((80 * 2 + 90 * 2 + 50) / 5 - state.Data.Balance.UnfinishedPenalty, episode.OverallQuality);
    }

    [Fact]
    public void Settle_BelowThreshold_AlwaysBreaksDown()
    {
        var (state, work, episode) = CompletedClimax(10, 10, 10, 10, 10);

        QualitySystem.SettleEpisode(state, work, episode);

        Assert.True(episode.Breakdown);
        Assert.Equal(10 * state.Data.Balance.BreakdownAnimationFactor / 1000, episode.Quality[2]);
    }

    [Fact]
    public void Settle_UnfinishedProcess_ScaledByCompletion()
    {
        var (state, work, episode) = CompletedClimax(60, 60, 60, 60, 60);
        var employee = new Employee { Id = 1, Name = "原画", JobId = "key-animator", Stability = 1000 };
        employee.Skills.Animation = 80;
        state.AddEmployee(employee);
        ProcessState animation = Process(episode, "animation");
        animation.WorkloadDone = animation.WorkloadTotal / 2;
        animation.Phase = ProcessPhase.InProgress;
        animation.Contributions.Add(new Contribution { EmployeeId = 1, Points = animation.WorkloadDone });

        QualitySystem.SettleEpisode(state, work, episode);

        Assert.Equal(80 * animation.Completion / 1000, episode.Quality[2]);
    }

    [Fact]
    public void Settle_Recap_NoQuality()
    {
        var state = new GameState(2003, 42, TestEnv.LoadLegacyScoreData());
        AnimeWork work = ProductionSetup.CreateWork(state, "作品", 0, "recap");
        Episode episode = work.Episodes[0];
        episode.QualitySettled = false;

        QualitySystem.SettleEpisode(state, work, episode);

        Assert.True(episode.QualitySettled);
        Assert.Empty(episode.Quality);
        Assert.Empty(state.PendingEvents);
    }

    /// <summary>标准团队整季（落下选 Delay），可覆盖全员技能。</summary>
    private static AnimeWork RunSeason(ulong seed, int? skill = null)
    {
        var state = new GameState(2003, seed, TestEnv.LoadLegacyScoreData());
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
        for (ulong seed = 1; seed <= Seeds; seed++)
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
