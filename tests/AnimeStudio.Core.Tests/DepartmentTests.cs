using System;
using System.Linq;
using AnimeStudio.Core.Data;
using AnimeStudio.Core.Model;
using AnimeStudio.Core.Sim;
using Newtonsoft.Json;
using Xunit;

namespace AnimeStudio.Core.Tests;

/// <summary>
/// v0.14 专业部门与工程包：下单付费与占人、按时结算、成功度随技能、效果落在正确的话上、已交片落空、
/// BD 修正与原声带收益、部门资产让续作更省、命令校验、部门不参与作品排班、存档往返。
/// </summary>
public class DepartmentTests
{
    private const ulong Seed = 20260926UL;

    [Fact]
    public void Package_ChargesUpfront_OccupiesStaff_AndCompletesAfterItsWeeks()
    {
        (GameState state, AnimeWork work, var depts) = Setup();
        long funds = state.Funds;
        new StartPackageCommand { TeamId = depts.Visual, PackageId = "art-settings", WorkId = work.Id }.Apply(state);

        DepartmentJob job = Assert.Single(state.DepartmentJobs);
        Assert.Equal(funds - 180, state.Funds);
        Assert.Equal(180, work.Cost);
        Assert.Equal(2, job.StaffIds.Count);
        Assert.All(job.StaffIds, id => Assert.True(DepartmentSystem.IsBusy(state, id)));
        Assert.Throws<ArgumentException>(() =>
            new StartPackageCommand { TeamId = depts.Visual, PackageId = "art-settings", WorkId = work.Id }.Apply(state)); // 同一个包不能重复下

        var sim = new Simulation(state);
        sim.AdvanceWeek();
        sim.AdvanceWeek();
        Assert.False(job.Completed);
        sim.AdvanceWeek();
        Assert.True(job.Completed);
        Assert.InRange(job.Power, 700, 1300); // 技能 60 ≈ 1000‰，稳定性 500 的波动
        Assert.False(DepartmentSystem.IsBusy(state, job.StaffIds[0]));
        Assert.True(state.GetTeam(depts.Visual)!.Reputation > 0);
    }

    [Fact]
    public void ArtSettings_ReducesVisualWorkloadOfUnstartedEpisodes()
    {
        (GameState state, AnimeWork work, var depts) = Setup();
        int[] before = work.Episodes.Select(e => Visual(e).WorkloadTotal).ToArray();
        new StartPackageCommand { TeamId = depts.Visual, PackageId = "art-settings", WorkId = work.Id }.Apply(state);
        RunWeeks(state, 3);

        DepartmentJob job = state.DepartmentJobs[0];
        for (int i = 0; i < work.Episodes.Count; i++)
        {
            // 每话按自己的工作量减少（画面还没开工的话都受益）。
            Assert.Equal(before[i] + before[i] * (-150 * job.Power / 1000) / 1000, Visual(work.Episodes[i]).WorkloadTotal);
        }

        // 画面开工后就不能再下单。
        RunWeeks(state, 12);
        Assert.Contains(work.Episodes, e => Visual(e).WorkloadDone > 0);
        Assert.NotNull(DepartmentSystem.Validate(state, depts.Visual, "art-settings", work.Id, Array.Empty<int>()));
    }

    [Fact]
    public void Polish_RaisesAnimationOfTargetEpisodes_AndIsWastedIfTheEpisodeIsAlreadyDelivered()
    {
        (GameState state, AnimeWork work, var depts) = Setup();
        Episode climax = work.Episodes[9];
        Episode other = work.Episodes[10];
        new StartPackageCommand { TeamId = depts.Animation, PackageId = "polish", WorkId = work.Id, EpisodeIds = new[] { climax.EpisodeId } }.Apply(state);
        RunWeeks(state, 2);

        DepartmentJob job = state.DepartmentJobs[0];
        Assert.True(job.Completed);
        ProcessState anim = climax.Processes.Find(p => p.ProcessId == "animation")!;
        Assert.Equal(10 * job.Power / 1000, anim.BonusPoints); // v0.31 固定加点：交片时在百分比之后加
        Assert.Equal(0, other.Processes.Find(p => p.ProcessId == "animation")!.BonusPoints);

        // 已交片的话：效果落空。
        (GameState late, AnimeWork lateWork, var lateDepts) = Setup();
        RunWeeks(late, 14);
        Episode delivered = lateWork.Episodes.First(e => e.DeliveryStatus != DeliveryStatus.InProduction);
        Episode inProduction = lateWork.Episodes.Last(e => e.DeliveryStatus == DeliveryStatus.InProduction);
        new StartPackageCommand { TeamId = lateDepts.Animation, PackageId = "polish", WorkId = lateWork.Id, EpisodeIds = new[] { inProduction.EpisodeId } }.Apply(late);
        Assert.Throws<ArgumentException>(() => new StartPackageCommand
        {
            TeamId = lateDepts.Animation, PackageId = "sakuga-push", WorkId = lateWork.Id, EpisodeIds = new[] { delivered.EpisodeId },
        }.Apply(late));
    }

    [Fact]
    public void Power_ScalesWithDepartmentSkill_AndSakugaPushIsMoreVolatile()
    {
        // 取 4 个种子的平均：成功度带波动，单个种子会随随机流（v0.31 崩坏判定也抽 PipelineRng）漂移。
        int low = (int)Enumerable.Range(1, 4).Average(s => PowerWithSkill(40, "polish", (ulong)s));
        int high = (int)Enumerable.Range(1, 4).Average(s => PowerWithSkill(90, "polish", (ulong)s));
        Assert.True(high > low * 2, $"{low} vs {high}");

        // 同样技能、不同种子：名场面冲刺（波动 ×2）的成功度离散度更大。
        int[] polish = Enumerable.Range(1, 12).Select(s => PowerWithSkill(60, "polish", (ulong)s)).ToArray();
        int[] push = Enumerable.Range(1, 12).Select(s => PowerWithSkill(60, "sakuga-push", (ulong)s)).ToArray();
        Assert.True(push.Max() - push.Min() > polish.Max() - polish.Min());
    }

    [Fact]
    public void Soundtrack_AndBdFix_AddCompletionRevenue()
    {
        (GameState state, AnimeWork work, var depts) = Setup();
        new StartPackageCommand { TeamId = depts.Sound, PackageId = "original-soundtrack", WorkId = work.Id }.Apply(state);
        RunToEnd(state, work);
        DepartmentJob ost = state.DepartmentJobs[0];
        Assert.True(ost.Completed);
        Assert.Equal(0, work.PackageRevenueBonus); // 评价时已并入
        Assert.Equal(150 * ost.Power / 1000, work.SoundtrackPermille); // v0.27：原声碟按比例，不是固定额

        // BD 修正：只能完结后下单；每个崩坏话 +250 × 成功度。
        work.Episodes.ForEach(e => e.Breakdown = false); // v0.31：缺工作量也会折算崩坏，这里只留指定的两话
        work.Episodes[2].Breakdown = true;
        work.Episodes[5].Breakdown = true;
        long total = work.CompletionRevenueTotal;
        new StartPackageCommand { TeamId = depts.Animation, PackageId = "bd-fix", WorkId = work.Id }.Apply(state);
        RunWeeks(state, 4);
        DepartmentJob bd = state.DepartmentJobs.Last();
        Assert.True(bd.Completed);
        Assert.Equal(total + 2 * (250 * bd.Power / 1000), work.CompletionRevenueTotal);
        RunWeeks(state, 10);
        Assert.Equal(work.CompletionRevenueTotal, work.CompletionRevenuePaid);

        (GameState fresh, AnimeWork freshWork, var freshDepts) = Setup();
        Assert.NotNull(DepartmentSystem.Validate(fresh, freshDepts.Animation, "bd-fix", freshWork.Id, Array.Empty<int>())); // 未完结不能 BD 修正
    }

    /// <summary>v0.27：原声碟收入 = BD / 商品收入 × 比例（跟着核心粉丝走，不是做完送固定额）。</summary>
    [Fact]
    public void Soundtrack_ScalesWithAftermarket()
    {
        (GameState plainState, AnimeWork plain, _) = Setup();
        RunToEnd(plainState, plain);

        (GameState ostState, AnimeWork ost, _) = Setup();
        ost.SoundtrackPermille = 150;
        RunToEnd(ostState, ost);

        Assert.True(plain.AftermarketRevenue > 0);
        Assert.Equal(plain.AftermarketRevenue + plain.AftermarketRevenue * 150 / 1000, ost.AftermarketRevenue);
    }

    [Fact]
    public void DepartmentAsset_MakesTheSamePackageCheaperForTheSameGenre()
    {
        (GameState state, AnimeWork first, var depts) = Setup();
        new StartPackageCommand { TeamId = depts.Visual, PackageId = "art-settings", WorkId = first.Id }.Apply(state);
        RunWeeks(state, 3);
        Assert.Contains(state.DepartmentAssets, a => a.TeamId == depts.Visual && a.ElementId == "core:dinosaur" && a.Level == 1);

        AnimeWork sequel = ScenarioSetup.CreateSeason(state, "第二季", 30);
        long funds = state.Funds;
        new StartPackageCommand { TeamId = depts.Visual, PackageId = "art-settings", WorkId = sequel.Id }.Apply(state);
        Assert.Equal(funds - 180 * 900 / 1000, state.Funds); // 同题材资产 1 级：打九折

        sequel.ElementIds.Clear();
        sequel.ElementIds.Add("core:mecha");
        Assert.Equal(0, DepartmentSystem.AssetDiscount(state, depts.Visual, state.Data.GetPackage("art-settings")!, sequel));
    }

    [Fact]
    public void Commands_AreValidated_AndDepartmentsDoNotJoinThePipeline()
    {
        (GameState state, AnimeWork work, var depts) = Setup();
        void Rejected(Command c) => Assert.Throws<ArgumentException>(() => c.Apply(state));

        Rejected(new CreateDepartmentCommand { DepartmentTypeId = "no-such-dept", TeamName = "x", RoomCapacity = 3 });
        Rejected(new AssignWorkToTeamCommand { WorkId = work.Id, TeamId = depts.Animation });              // 部门不接整部作品
        Rejected(new StartPackageCommand { TeamId = 1, PackageId = "polish", WorkId = work.Id, EpisodeIds = new[] { work.Episodes[0].EpisodeId } }); // 制作班不是部门
        Rejected(new StartPackageCommand { TeamId = depts.Visual, PackageId = "polish", WorkId = work.Id, EpisodeIds = new[] { work.Episodes[0].EpisodeId } }); // 画面部不做精修
        Rejected(new StartPackageCommand { TeamId = depts.Animation, PackageId = "polish", WorkId = work.Id });  // 要指定话
        Rejected(new StartPackageCommand { TeamId = depts.Animation, PackageId = "polish", WorkId = work.Id,
            EpisodeIds = work.Episodes.Take(5).Select(e => e.EpisodeId).ToArray() });                          // 最多 4 话
        Rejected(new MoveEmployeeToTeamCommand { EmployeeId = 1, TeamId = depts.Sound });                     // 编剧进不了音响部

        new StartPackageCommand { TeamId = depts.Animation, PackageId = "sakuga-push", WorkId = work.Id, EpisodeIds = new[] { work.Episodes[9].EpisodeId } }.Apply(state);
        Rejected(new StartPackageCommand { TeamId = depts.Animation, PackageId = "polish", WorkId = work.Id, EpisodeIds = new[] { work.Episodes[0].EpisodeId } }); // 3 人都被占用
        int busy = state.DepartmentJobs[0].StaffIds[0];
        Rejected(new MoveEmployeeToTeamCommand { EmployeeId = busy, TeamId = 1 });                           // 做包时不能调走

        // 部门成员不参与作品排班。
        RunWeeks(state, 8);
        foreach (Episode ep in work.Episodes)
        {
            foreach (ProcessState p in ep.Processes)
            {
                Assert.DoesNotContain(p.Contributions, c => c.EmployeeId >= 200);
            }
        }
    }

    [Fact]
    public void DepartmentState_SurvivesSaveRoundTrip_AndOldTeamsSerializeUnchanged()
    {
        (GameState state, AnimeWork work, var depts) = Setup();
        new StartPackageCommand { TeamId = depts.Visual, PackageId = "art-settings", WorkId = work.Id }.Apply(state);
        RunWeeks(state, 4);
        GameState copy = ForecastSystem.Clone(state);

        Assert.Equal(JsonConvert.SerializeObject(state.Capture()), JsonConvert.SerializeObject(copy.Capture()));
        Assert.Equal("core:visual-dept", copy.GetTeam(depts.Visual)!.DepartmentTypeId);
        Assert.Equal(2, copy.DepartmentAssets.Count); // 默认题材 JK × 恐龙：各一份资产

        var plain = new GameState(2003, Seed, TestEnv.LoadRealData());
        string json = JsonConvert.SerializeObject(plain.Capture());
        Assert.DoesNotContain("DepartmentTypeId", json);
        Assert.DoesNotContain("Reputation", json);
        Assert.DoesNotContain("DepartmentJobs", json);
    }

    // ---- 工具 ----

    private static (GameState, AnimeWork, (int Animation, int Visual, int Sound)) Setup(ulong seed = Seed)
    {
        var state = new GameState(2003, seed, TestEnv.LoadRealData());
        ScenarioSetup.AddStandardTeam(state);
        AnimeWork work = ScenarioSetup.CreateSeason(state, "部门", ScenarioSetup.StandardPreweeks);
        var depts = ScenarioSetup.AddStandardDepartments(state);
        return (state, work, depts);
    }

    private static int PowerWithSkill(int skill, string package, ulong seed = Seed)
    {
        (GameState state, AnimeWork work, var depts) = Setup(seed);
        foreach (Employee e in state.Employees.Where(e => e.TeamId == depts.Animation))
        {
            e.Skills.Set(Dimensions.Animation, skill);
        }

        new StartPackageCommand { TeamId = depts.Animation, PackageId = package, WorkId = work.Id, EpisodeIds = new[] { work.Episodes[9].EpisodeId } }.Apply(state);
        RunWeeks(state, 3);
        return state.DepartmentJobs[0].Power;
    }

    private static ProcessState Visual(Episode e) => e.Processes.Find(p => p.ProcessId == "visual")!;

    private static void RunWeeks(GameState state, int weeks)
    {
        var sim = new Simulation(state);
        for (int i = 0; i < weeks; i++)
        {
            while (state.PendingDecisions.Count > 0)
            {
                sim.ApplyCommand(new ResolveDeadlineCommand { DecisionId = state.PendingDecisions[0].Id, Option = DropOption.Delay });
            }

            sim.AdvanceWeek();
            state.PendingEvents.Clear();
        }
    }

    private static void RunToEnd(GameState state, AnimeWork work)
    {
        for (int i = 0; i < 100 && !work.Evaluated; i++)
        {
            RunWeeks(state, 1);
        }

        Assert.True(work.Evaluated);
    }
}
