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

        // v0.39 BD 修正：只能完结后下单、一部只修一次；有崩坏的话修掉几处，重算 BD 用的质量，BD / 商品收入按平均质量提升加。
        Episode broken = work.Episodes.First(e => e.EpisodeNo > 0 && e.Quality.Count > 0);
        ProcessState animation = broken.Processes.Find(p => p.ProcessId == "animation")!;
        animation.Breakdowns = Math.Max(animation.Breakdowns, 6);
        broken.BreakdownCount = broken.Processes.Sum(p => p.Breakdowns);
        broken.ScoreFactors.RemoveAll(f => f.Id == ScoreFactorIds.Breakdown);
        broken.ScoreFactors.Add(new ScoreFactor { Id = ScoreFactorIds.Breakdown, Layer = ScoreLayers.Finish, Value = -QualitySystem.EpisodeBreakdownPenalty(state.Data.Balance, broken) });
        long total = work.CompletionRevenueTotal;
        new StartPackageCommand { TeamId = depts.Animation, PackageId = "bd-fix", WorkId = work.Id }.Apply(state);
        RunWeeks(state, 4);
        DepartmentJob bd = state.DepartmentJobs.Last();
        Assert.True(bd.Completed);
        Assert.True(broken.BdQuality >= broken.OverallQuality);
        Assert.True(work.CompletionRevenueTotal >= total);
        if (work.Episodes.Any(e => e.BdQuality > e.OverallQuality))
        {
            Assert.True(work.CompletionRevenueTotal > total, "修好的话质量更高，BD 收入跟着涨");
        }

        Assert.NotNull(DepartmentSystem.Validate(state, depts.Animation, "bd-fix", work.Id, Array.Empty<int>())); // 一部只修一次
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

    // ---- v0.39 专业部门重修 ----

    [Fact]
    public void WorkPercentPackage_GoesIntoTheDimensionLayer()
    {
        (GameState state, AnimeWork work, var depts) = Setup();
        new StartPackageCommand { TeamId = depts.Visual, PackageId = "art-settings", WorkId = work.Id }.Apply(state);
        RunWeeks(state, 3);
        DepartmentJob job = state.DepartmentJobs.Single();
        DimensionBonus bonus = Assert.Single(work.DimensionBonuses, b => b.Source == "core:art-settings");
        Assert.Equal(Dimensions.Visual, bonus.Dimension);
        Assert.Equal(60 * job.Power / 1000, bonus.Permille);
        Assert.All(work.Episodes.SelectMany(e => e.Processes), p => Assert.Equal(0, p.BonusPoints)); // 不再加固定点
    }

    [Fact]
    public void Unlocks_StarsAndResearch_AreCheckedOutsideTestScenarios()
    {
        (GameState state, AnimeWork work, var depts) = Setup();
        state.IgnorePackageUnlocks = false;
        state.StudioStars = 1;
        Assert.Contains("2★", DepartmentSystem.Validate(state, depts.Visual, "art-settings", work.Id, Array.Empty<int>()));
        Assert.Contains("3★", DepartmentSystem.Validate(state, depts.Animation, "key-animation-support", work.Id, Array.Empty<int>()));
        state.StudioStars = 2;
        Assert.Null(DepartmentSystem.Validate(state, depts.Visual, "art-settings", work.Id, Array.Empty<int>()));

        // 研究包：不开研究的局看不到；开了研究要研究完。
        PackageDef supervision = state.Data.GetPackage("animation-supervision")!;
        Assert.False(DepartmentSystem.Visible(state, supervision));
        Assert.Contains("研究", DepartmentSystem.Validate(state, depts.Animation, "animation-supervision", work.Id, Array.Empty<int>()));
        state.Research = new ResearchState();
        Assert.True(DepartmentSystem.Visible(state, supervision));
        state.Research.Done.Add("core:project-animation-supervision");
        Assert.Null(DepartmentSystem.Validate(state, depts.Animation, "animation-supervision", work.Id, Array.Empty<int>()));
    }

    [Fact]
    public void Supervision_AddsStabilityAndPercent_ActionDesignNeedsActionGenre()
    {
        (GameState state, AnimeWork work, var depts) = Setup();
        new StartPackageCommand { TeamId = depts.Animation, PackageId = "animation-supervision", WorkId = work.Id }.Apply(state);
        RunWeeks(state, 8);
        DepartmentJob job = state.DepartmentJobs.Single();
        Assert.True(job.Completed);
        Assert.Equal(15 * job.Power / 1000, work.StabilityBonus);
        Assert.Contains(work.DimensionBonuses, b => b.Source == "core:animation-supervision" && b.Dimension == Dimensions.Animation);

        // 默认题材 JK × 恐龙不是动作类：动作作画设计不能下。
        Assert.Contains("题材", DepartmentSystem.Validate(state, depts.Animation, "action-design", work.Id, Array.Empty<int>()));
        work.ElementIds.Add("core:mecha");
        Assert.Null(DepartmentSystem.Validate(state, depts.Animation, "action-design", work.Id, Array.Empty<int>()));
    }

    [Fact]
    public void InsertSong_DoublesOnClimax_AndMarksTheEpisode()
    {
        (GameState state, AnimeWork work, var depts) = Setup();
        Episode climax = work.Episodes.First(e => e.EpisodeTypeId == EpisodeTypeIds.Climax);
        new StartPackageCommand { TeamId = depts.Sound, PackageId = "insert-song", WorkId = work.Id, EpisodeIds = new[] { climax.EpisodeId } }.Apply(state);
        RunWeeks(state, 3);
        DepartmentJob job = state.DepartmentJobs.Single();
        Assert.True(climax.InsertSong);
        Assert.Equal(2 * (15 * job.Power / 1000), climax.Processes.Find(p => p.ProcessId == "dubbing")!.BonusPoints);
    }

    [Fact]
    public void SoundSupervision_HoldsItsStaffUntilTheWorkIsEvaluated()
    {
        (GameState state, AnimeWork work, var depts) = Setup();
        new StartPackageCommand { TeamId = depts.Sound, PackageId = "sound-supervision", WorkId = work.Id }.Apply(state);
        RunWeeks(state, 4);
        DepartmentJob job = state.DepartmentJobs.Single();
        Assert.True(job.Holding);
        Assert.False(job.Completed);
        Assert.Equal(100 * job.Power / 1000, work.ActingBonusPermille);
        Assert.True(DepartmentSystem.IsBusy(state, job.StaffIds[0]));
        RunToEnd(state, work);
        RunWeeks(state, 1);
        Assert.True(job.Completed);
        Assert.False(DepartmentSystem.IsBusy(state, job.StaffIds[0]));
    }

    [Fact]
    public void FanClub_IsOngoing_ChargesEveryCycle_AndCanBeStopped()
    {
        (GameState state, AnimeWork work, _) = Setup();
        int promo = ScenarioSetup.AddPromotionDepartment(state);
        IpSystem.EnsureIps(state);
        long funds = state.Funds;
        new StartPackageCommand { TeamId = promo, PackageId = "fan-club", WorkId = work.Id }.Apply(state);
        DepartmentJob job = state.DepartmentJobs.Single();
        Assert.True(job.Ongoing);
        Assert.Equal(work.IpId, job.IpId);
        Assert.Equal(0, job.WorkId);
        Assert.True(job.Power > 0);
        Assert.Equal(funds - 40, state.Funds);
        Assert.Equal(500 * job.Power / 1000, DepartmentSystem.FanDecayCut(state, work.IpId));
        Assert.NotNull(DepartmentSystem.Validate(state, promo, "fan-club", work.Id, Array.Empty<int>())); // 同一个 IP 只开一个

        RunWeeks(state, 4);
        Assert.False(job.Completed);
        Assert.Equal(80, job.Cost); // 第二期扣过了
        new StopPackageCommand { JobId = job.Id }.Apply(state);
        Assert.True(job.Completed);
        Assert.Equal(0, DepartmentSystem.FanDecayCut(state, work.IpId));
        Assert.Throws<ArgumentException>(() => new StopPackageCommand { JobId = job.Id }.Apply(state));
    }

    [Fact]
    public void StudioBrand_LevelsUp_AndCutsThePremium_SfxLibraryExpiresWithCraft()
    {
        (GameState state, AnimeWork work, var depts) = Setup();
        int promo = ScenarioSetup.AddPromotionDepartment(state);
        int premium = TalentSystem.PremiumPermille(state);
        new StartPackageCommand { TeamId = promo, PackageId = "studio-brand", WorkId = 0 }.Apply(state);
        new StartPackageCommand { TeamId = depts.Sound, PackageId = "sfx-library", WorkId = 0 }.Apply(state);
        RunWeeks(state, 6);
        Assert.Equal(1, state.StudioBrand);
        Assert.True(TalentSystem.PremiumPermille(state) < premium);
        Assert.True(DepartmentSystem.SfxLibraryTenths(state) > 0);

        state.SfxLibraryCraft = ResearchSystem.PlayerCraft(state, "dubbing") + 1; // 工艺换代
        Assert.Equal(0, DepartmentSystem.SfxLibraryTenths(state));
    }

    [Fact]
    public void Reminder_FiresOnceWhenNoPackageWasOrdered()
    {
        (GameState state, AnimeWork work, _) = Setup();
        var sim = new Simulation(state);
        int reminders = 0;
        for (int i = 0; i < 20 && !work.Evaluated; i++)
        {
            while (state.PendingDecisions.Count > 0)
            {
                sim.ApplyCommand(new ResolveDeadlineCommand { DecisionId = state.PendingDecisions[0].Id, Option = DropOption.Delay });
            }

            sim.AdvanceWeek();
            reminders += state.PendingEvents.OfType<PackageReminderEvent>().Count(e => e.WorkId == work.Id);
            state.PendingEvents.Clear();
        }

        Assert.Equal(1, reminders);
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
