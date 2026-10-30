using System;
using System.Linq;
using AnimeStudio.Core.Data;
using AnimeStudio.Core.Model;
using AnimeStudio.Core.Sim;
using Xunit;

namespace AnimeStudio.Core.Tests;

/// <summary>
/// v0.13 外包：按比例推进、质量向外包公司靠拢、班长拉动减半、按点数计费、整话外包、命令校验；
/// 小作坊靠外包做完一季；不用外包时结果与 v0.12 完全相同。
/// </summary>
public class OutsourcingTests
{
    private const ulong Seed = 20260926UL;

    [Fact]
    public void Order_DoesAtMostItsShare_TeamDoesTheRest_AndIsBilledPerPoint()
    {
        GameState state = NewState();
        ScenarioSetup.AddStandardTeam(state);
        AnimeWork work = ScenarioSetup.CreateSeason(state, "外包", ScenarioSetup.StandardPreweeks);
        new SetOutsourcingCommand { WorkId = work.Id, ProcessId = "animation", OutsourcerId = "veteran", SharePermille = 300 }.Apply(state);
        OutsourcerDef veteran = state.Data.GetOutsourcer("veteran")!;

        RunToEnd(state, work);

        long outsourcedPoints = 0;
        foreach (Episode ep in work.Episodes.Where(e => e.EpisodeNo > 0))
        {
            ProcessState animation = ep.Processes.Find(p => p.ProcessId == "animation")!;
            int outsourced = animation.Contributions.Where(c => c.OutsourcerId == veteran.Id).Sum(c => c.Points);
            Assert.True(outsourced <= animation.WorkloadTotal * 300 / 1000, $"第 {ep.EpisodeNo} 话外包超出比例");
            Assert.Contains(animation.Contributions, c => !c.IsOutsourced); // 其余由本社团队做
            Assert.True(animation.Contributions[0].IsOutsourced); // 外包排在员工前面
            outsourcedPoints += outsourced;
        }

        Assert.True(outsourcedPoints > 0);
        long expectedBill = 0;
        foreach (Episode ep in work.Episodes)
        {
            foreach (Contribution c in ep.Processes.SelectMany(p => p.Contributions).Where(c => c.IsOutsourced))
            {
                expectedBill += c.Points;
            }
        }

        // 分周计费、每周向下取整，总额不超过按总点数算的费用。
        Assert.InRange(TotalOutsourceSpend, expectedBill * veteran.PricePer100Points / 100 - 30, expectedBill * veteran.PricePer100Points / 100);
    }

    [Fact]
    public void OutsourcedQuality_ConvergesToTheOutsourcer_AndLeaderPullIsHalved()
    {
        GameState state = NewState();
        AnimeWork work = ProductionSetup.CreateWork(state, "质量", 0, EpisodeTypeIds.Climax);
        ScenarioSetup.AddStandardTeam(state);
        Employee leader = state.Employees.Find(e => e.JobId == "key-animator")!;
        leader.Skills.Set(Dimensions.Animation, 90);
        state.Teams[0].LeaderId = leader.Id;
        ProcessState animation = work.Episodes[0].Processes.Find(p => p.ProcessId == "animation")!;
        OutsourcerDef veteran = state.Data.GetOutsourcer("veteran")!;

        // v0.31 累加制：外包每点的分 = 技能分值(外包水平 + 波动，班长 90 只拉一半) ÷ 100。
        for (int i = 0; i < 10; i++)
        {
            QualitySystem.ContributeOutsourced(state, work, animation, veteran, 100);
        }

        BalanceDef b = state.Data.Balance;
        int amp = (1000 - veteran.Stability) * b.QualityVariance / 1000;
        int Pull(int skill, int pull) => skill + (90 - skill) * pull / 1000;
        Assert.InRange(animation.Score,
            1000 * QualitySystem.SkillValue(b, Pull(veteran.Quality - amp, b.LeaderPull / 2)) / 100,
            1000 * QualitySystem.SkillValue(b, Pull(veteran.Quality + amp, b.LeaderPull / 2)) / 100);
        Assert.True(animation.Score < 1000 * QualitySystem.SkillValue(b, Pull(veteran.Quality, b.LeaderPull)) / 100, "班长对外包的拉动应该减半");
    }

    [Fact]
    public void GrossOutsourcing_TeamDoesNotTouchThatEpisode()
    {
        GameState state = NewState();
        ScenarioSetup.AddStandardTeam(state);
        AnimeWork work = ScenarioSetup.CreateSeason(state, "整话外包", ScenarioSetup.StandardPreweeks);
        Episode tenth = work.Episodes[9];
        var sim = new Simulation(state);
        sim.ApplyCommand(new GrossOutsourceEpisodeCommand { EpisodeId = tenth.EpisodeId, OutsourcerId = "overseas" });

        RunToEnd(state, work, sim);

        // 本社团队完全不碰这两道工序，全部由外包公司做。
        // （高潮回负担 4、海外周产能 450，来不及做完会强行交片——这是整话外包给便宜公司的真实代价。）
        foreach (string processId in new[] { "animation", "visual" })
        {
            ProcessState p = tenth.Processes.Find(x => x.ProcessId == processId)!;
            Assert.All(p.Contributions, c => Assert.Equal("core:overseas", c.OutsourcerId));
        }

        ProcessState tenthAnimation = tenth.Processes.Find(x => x.ProcessId == "animation")!;
        Assert.True(tenthAnimation.WorkloadDone > 0,
            $"整话外包的作画应有进度：{string.Join(" ", tenth.Processes.Select(p => $"{p.ProcessId}={p.WorkloadDone}/{p.WorkloadTotal}"))}，" +
            $"状态 {tenth.DeliveryStatus}，强行 {tenth.ForcedDelivery}，未完成 {tenth.Unfinished}");

        Assert.Contains(tenth.Processes.Find(p => p.ProcessId == "script")!.Contributions, c => !c.IsOutsourced); // 脚本仍是本社
        var ctx = new Rules.RuleContext(state) { Work = work, Episode = tenth };
        Assert.True(Rules.RuleEngine.Evaluate(ctx, new Rules.ConditionDef { Type = "episodeFlag", Id = "gross" }));
        Assert.True(Rules.RuleEngine.Evaluate(ctx, new Rules.ConditionDef { Type = "episodeFlag", Id = "outsourced" }));
    }

    [Fact]
    public void Commands_AreValidated()
    {
        GameState state = NewState();
        ScenarioSetup.AddStandardTeam(state);
        AnimeWork work = ScenarioSetup.CreateSeason(state, "校验", ScenarioSetup.StandardPreweeks);

        void Rejected(Command c) => Assert.Throws<ArgumentException>(() => c.Apply(state));
        Rejected(new SetOutsourcingCommand { WorkId = work.Id, ProcessId = "animation", OutsourcerId = "nobody", SharePermille = 500 });
        Rejected(new SetOutsourcingCommand { WorkId = work.Id, ProcessId = "visual", OutsourcerId = "veteran", SharePermille = 500 }); // 老牌只接作画
        Rejected(new SetOutsourcingCommand { WorkId = work.Id, ProcessId = "animation", OutsourcerId = "overseas", SharePermille = 0 });
        Rejected(new SetOutsourcingCommand { WorkId = 99, ProcessId = "animation", OutsourcerId = "overseas", SharePermille = 500 });
        Rejected(new GrossOutsourceEpisodeCommand { EpisodeId = 99999, OutsourcerId = "overseas" });

        new SetOutsourcingCommand { WorkId = work.Id, ProcessId = "animation", OutsourcerId = "overseas", SharePermille = 500 }.Apply(state);
        new SetOutsourcingCommand { WorkId = work.Id, ProcessId = "animation", OutsourcerId = "veteran", SharePermille = 200 }.Apply(state);
        OutsourcingOrder order = Assert.Single(work.Outsourcing); // 同一工序只有一张订单
        Assert.Equal("core:veteran", order.OutsourcerId);
        new SetOutsourcingCommand { WorkId = work.Id, ProcessId = "animation" }.Apply(state);
        Assert.Empty(work.Outsourcing);
    }

    [Fact]
    public void TinyStudio_FinishesASeasonOnlyWithOutsourcing()
    {
        (GameState withOut, AnimeWork tiny) = RunTiny(outsource: true);
        (GameState _, AnimeWork solo) = RunTiny(outsource: false);

        Assert.True(tiny.Episodes.Count(e => e.EpisodeNo > 0 && (e.ForcedDelivery || e.Unfinished)) <= 4, "外包后小作坊能按时做完大部分话");
        Assert.True(solo.Episodes.Count(e => e.EpisodeNo > 0 && (e.ForcedDelivery || e.Unfinished)) >= 8, "不外包做不完");
        Assert.True(EconomySystem.ProjectedProfit(tiny) > EconomySystem.ProjectedProfit(solo));
        Assert.True(tiny.Cost > 0);
        Assert.Equal(6, withOut.Employees.Count);
    }

    [Fact]
    public void WithoutOutsourcing_SnapshotHasNoOutsourcingFields()
    {
        GameState state = NewState();
        ScenarioSetup.AddMinimumTeam(state);
        ScenarioSetup.CreateSeason(state, "无外包", 12);
        var sim = new Simulation(state);
        for (int i = 0; i < 10; i++)
        {
            sim.AdvanceWeek();
        }

        string json = Newtonsoft.Json.JsonConvert.SerializeObject(state.Capture());
        Assert.DoesNotContain("OutsourcerId", json);
        Assert.DoesNotContain("GrossOutsourcerId", json);
        Assert.DoesNotContain("\"Outsourcing\"", json);
    }

    // ---- 工具 ----

    private long TotalOutsourceSpend { get; set; }

    private static GameState NewState() => new(2003, Seed, TestEnv.LoadRealData());

    private (GameState, AnimeWork) RunTiny(bool outsource)
    {
        GameState state = NewState();
        ScenarioSetup.AddTinyStudio(state);
        AnimeWork work = ScenarioSetup.CreateSeason(state, "小作坊", ScenarioSetup.TinyPreweeks);
        if (outsource)
        {
            ScenarioSetup.ApplyTinyStudioOutsourcing(state, work);
        }

        RunToEnd(state, work);
        return (state, work);
    }

    private void RunToEnd(GameState state, AnimeWork work, Simulation? sim = null)
    {
        sim ??= new Simulation(state);
        for (int i = 0; i < 150 && !work.Evaluated; i++)
        {
            sim.AdvanceWeek();
            foreach (Common.GameEvent e in state.PendingEvents)
            {
                if (e is WeeklyFinanceEvent f)
                {
                    TotalOutsourceSpend += f.Outsourcing;
                }
            }

            state.PendingEvents.Clear();
            while (state.PendingDecisions.Count > 0)
            {
                sim.ApplyCommand(new ResolveDeadlineCommand { DecisionId = state.PendingDecisions[0].Id, Option = DropOption.Delay });
            }
        }

        Assert.True(work.Evaluated);
    }
}
