using System.Linq;
using AnimeStudio.Core.Data;
using AnimeStudio.Core.Model;
using AnimeStudio.Core.Sim;
using Xunit;

namespace AnimeStudio.Core.Tests;

/// <summary>
/// v0.23 宣传：知名度渐近、前置与时机、重复递减、跳票、外包固定成功度、电视广告看时段、联名看星级、
/// 宣传计划校验、破圈只放开大众 / 儿童 / 海外。不宣传 = v0.22.1 口径。
/// </summary>
public class PromotionTests
{
    private const ulong Seed = 20261023UL;

    private static (GameState State, AnimeWork Work, int Dept) Setup(string slot = "")
    {
        var state = new GameState(2003, Seed, TestEnv.LoadRealData());
        ScenarioSetup.AddStandardTeam(state);
        int dept = ScenarioSetup.AddPromotionDepartment(state);
        AnimeWork work = ScenarioSetup.CreateSeason(state, "宣传", ScenarioSetup.StandardPreweeks);
        work.SlotId = slot;
        return (state, work, dept);
    }

    private static PackageDef Pkg(GameState s, string id) => s.Data.GetPackage(id)!;

    private static void Done(GameState s, AnimeWork w, string id, int power = 1000) =>
        PromotionSystem.OnPackageCompleted(s, w, Pkg(s, id), power);

    [Fact]
    public void Awareness_RisesWithDiminishingReturns_NeverReachesFull()
    {
        (GameState s, AnimeWork w, _) = Setup();
        int base0 = s.Data.Balance.Promotion.BaseAwareness;
        Assert.Equal(1000, PromotionSystem.AwarenessMultiplier(s, w, "otakuM")); // 没有宣传计划 = 不变

        Done(s, w, "promo-magazine");
        int a1 = PromotionSystem.Awareness(s, w, "otakuM");
        Done(s, w, "promo-pv-out");
        int a2 = PromotionSystem.Awareness(s, w, "otakuM");
        Done(s, w, "promo-convention");
        int a3 = PromotionSystem.Awareness(s, w, "otakuM");
        Done(s, w, "promo-kv-out");
        int a4 = PromotionSystem.Awareness(s, w, "otakuM");
        Assert.True(base0 < a1 && a1 < a2 && a2 < a3 && a3 < a4 && a4 < 1000, $"{base0} {a1} {a2} {a3} {a4}");
        Assert.True(a4 - a3 < a3 - a2 || a4 - a3 < 60, "越往后越难涨（剩下的都是最难触达的人）");
        Assert.True(PromotionSystem.AwarenessMultiplier(s, w, "otakuM") <= 1000 * 1000 / base0);
    }

    [Fact]
    public void RepeatingThePackage_IsHalfAsEffective()
    {
        (GameState s, AnimeWork w, _) = Setup();
        Done(s, w, "promo-pv-out");
        Done(s, w, "promo-pv-out");
        PromoRecord[] pvs = w.Promotion!.Records.Where(r => r.Kind == "pv").ToArray();
        Assert.InRange(pvs[1].Reach["otakuM"], pvs[0].Reach["otakuM"] / 2 - 1, pvs[0].Reach["otakuM"] / 2 + 1);
        Assert.InRange(pvs[1].Hype, pvs[0].Hype / 2 - 1, pvs[0].Hype / 2 + 1);
    }

    [Fact]
    public void Prerequisites_AndWindows_AreEnforced()
    {
        (GameState s, AnimeWork w, int dept) = Setup();
        string? Check(string id) => DepartmentSystem.Validate(s, dept, id, w.Id, new int[0]);

        Assert.Null(Check("promo-pv-out")); // v0.23.1：立项即公告，不用先发公告
        Assert.Contains("声优", Check("promo-voice"));             // 没签声优
        Assert.Contains("电视广告", Check("promo-tv-ad"));          // 开播前 11 周，不在 4 周窗口里
        Assert.Contains("先行上映会", Check("promo-preview"));      // 第 1 话还没交片
        int month = GameClock.GetDate(s.WeekIndex, s.StartYear).Month;
        if (!s.Data.Balance.Promotion.ConventionMonths.Contains(month))
        {
            Assert.Contains("展会月", Check("promo-convention"));
        }

        w.Episodes[0].QualitySettled = true;
        Assert.Null(Check("promo-preview"));
    }

    [Fact]
    public void OutsourcedPv_HasFixedPower_InHouseFollowsDepartmentSkill()
    {
        (GameState s, AnimeWork w, int dept) = Setup();
        var sim = new Simulation(s);
        sim.ApplyCommand(new StartPackageCommand { TeamId = dept, PackageId = Pkg(s, "promo-pv-out").Id, WorkId = w.Id });
        for (int i = 0; i < 6; i++)
        {
            sim.AdvanceWeek();
        }

        PromoRecord pv = w.Promotion!.Records.Single(r => r.Kind == "pv");
        Assert.Equal(Pkg(s, "promo-pv-out").FixedPower, pv.Power);
    }

    /// <summary>v0.23.1：立项即公告；没人认识的原创 IP 公告没效果（不建记录），大 IP 公告自带知名度与期待。</summary>
    [Fact]
    public void Announcement_IsAutomatic_AndScalesWithIpFame()
    {
        (GameState s, AnimeWork w, _) = Setup();
        IpSystem.EnsureIps(s);
        PromotionSystem.Announce(s, w);
        Assert.Null(w.Promotion); // E 级原创 IP

        IpRecord ip = s.GetIp(w.IpId)!;
        ip.Fans = 500_000; // A 级
        PromotionSystem.Announce(s, w);
        PromoRecord announce = Assert.Single(w.Promotion!.Records);
        Assert.Equal("announce", announce.Kind);
        Assert.True(PromotionSystem.Awareness(s, w, "otakuM") > s.Data.Balance.Promotion.BaseAwareness);
        Assert.True(PromotionSystem.HypeFactor(s, w) > 0);

        // 命令立项：大 IP 的续作立项时就有公告。
        var sim = new Simulation(s);
        Assert.Null(sim.TryApplyCommand(new CreateWorkCommand
        {
            Title = "续作", SourceIpId = ip.Id, EpisodeTypeIds = ScenarioSetup.DefaultSeason, AirStartWeekIndex = s.WeekIndex + 11,
            Cast = w.Cast.Select(m => new CastSpec { CharacterId = m.CharacterId, Role = m.Role }).ToArray(),
        }));
        Assert.Contains(s.Works.Last().Promotion!.Records, r => r.Kind == "announce");
    }

    [Fact]
    public void Delay_AfterAnnouncement_CostsHype()
    {
        (GameState s, AnimeWork w, _) = Setup();
        Done(s, w, "promo-pv-out");
        int before = PromotionSystem.HypeFactor(s, w);
        PromotionSystem.OnDelayed(s, w);
        Assert.Equal(1, w.Promotion!.Delays);
        Assert.Equal(before - s.Data.Balance.Promotion.DelayPenalty, PromotionSystem.HypeFactor(s, w));
    }

    [Fact]
    public void TvAd_IsNearlyWasted_OnLateNight()
    {
        (GameState day, AnimeWork dw, _) = Setup("daytime");
        (GameState night, AnimeWork nw, _) = Setup("late-night");
        Done(day, dw, "promo-tv-ad");
        Done(night, nw, "promo-tv-ad");
        int dayReach = dw.Promotion!.Records[0].Reach["general"];
        int nightReach = nw.Promotion!.Records[0].Reach["general"];
        Assert.True(nightReach * 4 < dayReach, $"深夜档电视广告触达 {nightReach}，全日档 {dayReach}");
    }

    [Fact]
    public void TargetGroups_Focus_TheReach()
    {
        (GameState s, AnimeWork w, _) = Setup();
        new SetPromotionPlanCommand { WorkId = w.Id, TargetGroups = new[] { "overseas" } }.Apply(s);
        Done(s, w, "promo-pv-out");
        PromoRecord pv = w.Promotion!.Records.Last();
        Assert.True(pv.Reach["overseas"] > pv.Reach["otakuM"], "PV 对海外和宅男的基础触达相同，选了海外为目标就偏向海外");
    }

    [Fact]
    public void PromotionPlan_Validation_AndLockedAfterPremiere()
    {
        (GameState s, AnimeWork w, _) = Setup();
        var sim = new Simulation(s);
        Assert.Contains("最多 2 个", sim.TryApplyCommand(new SetPromotionPlanCommand { WorkId = w.Id, TargetGroups = new[] { "kids", "boys", "girls" } }));
        Assert.Contains("未知关系", sim.TryApplyCommand(new SetPromotionPlanCommand { WorkId = w.Id, ClaimRelation = "nope" }));
        Assert.Null(sim.TryApplyCommand(new SetPromotionPlanCommand { WorkId = w.Id, ClaimRelation = RelationIds.Yuri, ClaimMood = MoodIds.Comedy, FeaturedCharacterId = w.Cast[0].CharacterId }));
        w.Hype = 1000;
        Assert.Contains("开播", sim.TryApplyCommand(new SetPromotionPlanCommand { WorkId = w.Id }));
    }

    [Fact]
    public void Claim_ChangesPremierePool_BeforeJudgement()
    {
        (GameState s, AnimeWork w, _) = Setup();
        long plain = DemographicSystem.PoolOf(s, w, revealed: false);
        new SetPromotionPlanCommand { WorkId = w.Id, ClaimRelation = RelationIds.Harem }.Apply(s);
        long harem = DemographicSystem.PoolOf(s, w, revealed: false);
        Assert.True(harem > plain, "宅男为主的盘子，宣传成后宫番开播时人更多（宅男吃这套）");
        w.Promotion!.Judgement = PromoJudgements.DeceivedBad;
        Assert.Equal(plain, DemographicSystem.PoolOf(s, w, revealed: false)); // 判定后不再按宣传算
    }

    [Fact]
    public void Breakout_OpensGeneralKidsOverseas_Only()
    {
        (GameState s, AnimeWork w, _) = Setup();
        PromotionSystem.PlanOf(w).Breakout = 1000;
        (int coverage, int appeal) = PromotionSystem.Breakout(s, w, "general", 20, 20);
        Assert.True(coverage > 20 && appeal > 20);
        Assert.Equal((600, 700), PromotionSystem.Breakout(s, w, "otakuM", 600, 700));
    }

    [Fact]
    public void Collab_RevenueFollowsTopCharacterStars()
    {
        // v0.39：本体删了联名包（移到市场部「版权合作」），联名种类给 mod 留着：这里临时挂一个。
        (GameState s, AnimeWork w, _) = Setup();
        s.Data.Balance.Promotion.Kinds["collab"] = new PromoKindDef { Collab = true, Window = "any", Buzz = 300 };
        s.Data.Packages.Add(new PackageDef { Id = "core:promo-collab", Name = "联名（测试）", Department = "core:promo-dept", Promo = "collab", Cost = 400, Weeks = 3, Staff = 2 });
        Done(s, w, "promo-collab");
        Character top = s.GetCharacter(w.Cast[0].CharacterId)!;
        top.Affection = 0;
        top.Attention = 0;
        PromotionSystem.OnWorkEvaluated(s, w);
        Assert.Equal(0, w.PackageRevenueBonus); // 1 星：联名没人买
        top.Affection = 900;                       // 5 星
        PromotionSystem.OnWorkEvaluated(s, w);
        Assert.Equal(4L * s.Data.Balance.Promotion.CollabPerStar, w.PackageRevenueBonus);
    }
}
