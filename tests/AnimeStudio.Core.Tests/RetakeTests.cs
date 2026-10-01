using System.Linq;
using AnimeStudio.Core.Model;
using AnimeStudio.Core.Sim;
using Xunit;

namespace AnimeStudio.Core.Tests;

/// <summary>v0.20.1 返工：只花工时、回退一半、下游回等待、换强人重做更好、不能返工的情况。</summary>
public class RetakeTests
{
    private const ulong Seed = 20261003UL;

    [Fact]
    public void Retake_RollsBackHalf_CostsNoMoney_AndBetterStaffRaisesQuality()
    {
        (GameState state, Simulation sim, Episode ep, ProcessState process) = FirstCompleted("animation");
        int oldScore = process.Score;
        long funds = state.Funds;
        int total = process.WorkloadTotal;

        sim.ApplyCommand(new RetakeCommand { EpisodeId = ep.EpisodeId, ProcessId = "animation" });
        Assert.Equal(funds, state.Funds); // 不额外花钱
        Assert.False(process.IsCompleted);
        Assert.Equal(total - total * state.Data.Balance.RetakePermille / 1000, process.WorkloadDone);
        Assert.InRange(process.Contributions.Sum(c => c.Points), process.WorkloadDone - 30, process.WorkloadDone);
        Assert.Equal(0, process.Score);
        Assert.Equal(1, process.Retakes);

        // 下游（还没完工的）工序不会在本工序重做完之前推进。
        ProcessState downstream = ep.Processes.First(p => p.ProcessId == "visual");
        int downstreamDone = downstream.WorkloadDone;

        // 原画全员技能拉满后重做：重做部分的质量更高。
        foreach (Employee e in state.Employees.Where(e => e.JobId == "key-animator" || e.JobId == "inbetweener"))
        {
            e.Skills.Set(Data.Dimensions.Animation, 95);
        }

        for (int i = 0; i < 12 && !process.IsCompleted; i++)
        {
            sim.AdvanceWeek();
            ResolveDrops(sim, state);
            if (!process.IsCompleted && downstream.WorkloadDone > downstreamDone)
            {
                Assert.True(downstream.IsCompleted, "下游未完工的工序在返工期间不应推进");
            }
        }

        Assert.True(process.IsCompleted);
        Assert.True(process.Score > oldScore, $"换强人返工后分数应更高：{oldScore} → {process.Score}");
    }

    [Fact]
    public void Retake_IsRejected_ForUnfinishedOutsourcedAndDelivered()
    {
        (GameState state, _, Episode ep, _) = FirstCompleted("animation");
        Assert.NotNull(RetakeCommand.Validate(state, ep.EpisodeId, "dubbing")); // 纯外包工序
        ProcessState? unfinished = ep.Processes.FirstOrDefault(p => !p.IsCompleted);
        if (unfinished is not null)
        {
            Assert.NotNull(RetakeCommand.Validate(state, ep.EpisodeId, unfinished.ProcessId));
        }

        Episode delivered = state.Works[0].Episodes.FirstOrDefault(e => e.DeliveryStatus != DeliveryStatus.InProduction)!;
        if (delivered is not null)
        {
            Assert.NotNull(RetakeCommand.Validate(state, delivered.EpisodeId, "animation"));
        }

        Assert.Null(RetakeCommand.Validate(state, ep.EpisodeId, "animation"));
    }

    /// <summary>标准团队跑到第一话的某道工序完工（还没交片）为止。</summary>
    private static (GameState, Simulation, Episode, ProcessState) FirstCompleted(string processId)
    {
        var state = new GameState(2003, Seed, TestEnv.LoadRealData());
        ScenarioSetup.AddStandardTeam(state);
        AnimeWork work = ScenarioSetup.CreateSeason(state, "返工", ScenarioSetup.StandardPreweeks);
        var sim = new Simulation(state);
        for (int i = 0; i < 40; i++)
        {
            sim.AdvanceWeek();
            ResolveDrops(sim, state);
            Episode? ep = work.Episodes.FirstOrDefault(e => e.DeliveryStatus == DeliveryStatus.InProduction && e.EpisodeNo > 0
                && e.Processes.Any(p => p.ProcessId == processId && p.IsCompleted));
            if (ep is not null)
            {
                return (state, sim, ep, ep.Processes.First(p => p.ProcessId == processId));
            }
        }

        throw new Xunit.Sdk.XunitException("没跑到工序完工");
    }

    private static void ResolveDrops(Simulation sim, GameState state)
    {
        while (state.PendingDecisions.Count > 0)
        {
            sim.ApplyCommand(new ResolveDeadlineCommand { DecisionId = state.PendingDecisions[0].Id, Option = DropOption.Delay });
        }
    }
}
