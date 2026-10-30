using System;
using System.Linq;
using AnimeStudio.Core.Data;
using AnimeStudio.Core.Model;
using AnimeStudio.Core.Rules;
using AnimeStudio.Core.Sim;
using Xunit;

namespace AnimeStudio.Core.Tests;

/// <summary>
/// 制作规格（v0.25；v0.31 整部一档）：预算档改工作量和基准（等比、开工前可来回改）、开工后锁定、档位越高质量和收入越高、
/// 泡面 / 节约没有神作画、单话预估、立项带档位、大制作判定 / 期待 / 缩水、24 话占两季声优档期、条件原子。
/// </summary>
public class BudgetTests
{
    private static GameState Std()
    {
        var state = new GameState(2003, 7UL, TestEnv.LoadRealData());
        ScenarioSetup.AddStandardTeam(state);
        return state;
    }

    private static ProcessState P(Episode e, string process) => e.Processes.First(p => p.ProcessId == process);

    private static int Load(Episode e, string process) => P(e, process).WorkloadTotal;

    [Fact]
    public void Tier_ScalesWorkloadAndBenchmark_AndRoundTrips()
    {
        GameState s = Std();
        AnimeWork work = ScenarioSetup.CreateSeason(s, "预算", 10);
        Episode ep = work.Episodes[0];
        int anim = Load(ep, "animation");
        int board = Load(ep, "storyboard");
        int script = Load(ep, "script");
        Assert.Equal(anim, P(ep, "animation").BenchmarkLoad); // 标准档：基准工作量 = 工作量

        BudgetSystem.SetTier(s, work, "premium");
        Assert.Equal("premium", work.BudgetTier);
        Assert.Equal(anim * 1400 / 1000, Load(ep, "animation"));
        Assert.Equal(anim * 1120 / 1000, P(ep, "animation").BenchmarkLoad);
        Assert.Equal(board * 1150 / 1000, Load(ep, "storyboard"));
        Assert.Equal(script, Load(ep, "script"));

        BudgetSystem.SetTier(s, work, "instant");
        Assert.Equal(script * 300 / 1000, Load(ep, "script")); // 泡面番：各工序都只有三成
        BudgetSystem.SetTier(s, work, "theater");
        BudgetSystem.SetTier(s, work, "frugal");
        BudgetSystem.SetTier(s, work, "standard");
        Assert.Null(work.BudgetTier); // 默认档不写进快照
        Assert.InRange(Load(ep, "animation"), anim - 3, anim + 3);
        Assert.InRange(P(ep, "animation").BenchmarkLoad, anim - 3, anim + 3);
        Assert.InRange(Load(ep, "storyboard"), board - 3, board + 3);
    }

    [Fact]
    public void SwapCard_KeepsTier()
    {
        GameState s = Std();
        AnimeWork work = ScenarioSetup.CreateSeason(s, "换卡", 10);
        Episode ep = work.Episodes[1];
        BudgetSystem.SetTier(s, work, "premium");
        CardSystem.Swap(s, work, ep, EpisodeTypeIds.Climax, Array.Empty<int>());
        EpisodeTypeDef climax = s.Data.GetEpisodeType(EpisodeTypeIds.Climax)!;
        int baseLoad = ProductionSetup.Workload(s, s.Data.GetProcess("animation")!, climax);
        Assert.Equal(baseLoad * 1400 / 1000, Load(ep, "animation"));
        Assert.Equal(baseLoad * 1120 / 1000, P(ep, "animation").BenchmarkLoad);
    }

    [Fact]
    public void Tier_LocksOnceProductionStarts()
    {
        GameState s = Std();
        AnimeWork work = ScenarioSetup.CreateSeason(s, "锁定", 10);
        Assert.NotNull(BudgetSystem.Validate(s, work, "nope"));
        Assert.Null(BudgetSystem.Validate(s, work, "premium"));
        var sim = new Simulation(s);
        while (!CardSystem.IsLocked(s, work.Episodes[0]))
        {
            sim.AdvanceWeek();
            s.PendingEvents.Clear();
        }

        Assert.NotNull(BudgetSystem.Validate(s, work, "premium"));
        Assert.Throws<ArgumentException>(() => BudgetSystem.SetTier(s, work, "premium"));
    }

    [Fact]
    public void HigherTier_HigherAnimationQuality_SameTeam_WhenFinished()
    {
        // 同一个种子、同一支团队、前置给足：做满时作画质量 = 评分曲线(工作量‰ ÷ 基准‰)，档位越高越好；泡面番按自己的标准评。
        int Settle(string tier, out AnimeWork work)
        {
            GameState s = Std();
            work = ScenarioSetup.CreateSeason(s, "档位", 40);
            BudgetSystem.SetTier(s, work, tier);
            RunToEnd(s, work);
            return (int)work.Episodes.Where(e => e.EpisodeNo > 0 && !e.ForcedDelivery && !e.Unfinished).Average(e => e.Quality[2]);
        }

        int frugal = Settle("frugal", out _);
        int standard = Settle("standard", out _);
        int premium = Settle("premium", out AnimeWork p);
        int instant = Settle("instant", out _);
        Assert.Contains(p.Episodes, e => e.EpisodeNo > 0 && !e.ForcedDelivery);
        Assert.True(frugal < standard && standard < premium, $"节约 {frugal} < 标准 {standard} < 精良 {premium}");
        Assert.InRange(instant, standard - 6, standard + 6); // 泡面番不等于做崩
        Assert.DoesNotContain(p.Episodes.SelectMany(e => e.ScoreFactors), f => f.Id == ScoreFactorIds.Budget); // 不再有档位 % 加成
    }

    [Fact]
    public void Revenue_ScalesWithTier()
    {
        GameState s = Std();
        AnimeWork work = ScenarioSetup.CreateSeason(s, "价位", 10);
        Assert.Equal(1000, BudgetSystem.RevenuePermille(s, work));
        int last = 0;
        foreach (string tier in new[] { "instant", "frugal", "standard", "premium", "theater" })
        {
            BudgetSystem.ApplyTier(s, work, tier);
            int r = BudgetSystem.RevenuePermille(s, work);
            Assert.True(r > last, $"{tier} 收入倍率 {r} 应高于上一档 {last}");
            last = r;
        }
    }

    [Fact]
    public void LowTiers_NeverGodAnimation()
    {
        foreach (string tier in new[] { "frugal", "instant" })
        {
            var s = new GameState(2003, 3UL, TestEnv.LoadRealData());
            BatchSimulation.Strategies.First(x => x.Id == "allstar").Team(s);
            AnimeWork work = ScenarioSetup.CreateSeason(s, "低档", 16);
            BudgetSystem.SetTier(s, work, tier);
            RunToEnd(s, work);
            Assert.DoesNotContain(work.Episodes, e => e.GodAnimation);
        }
    }

    [Fact]
    public void Estimate_MatchesSettlement_ForFinishedEpisodes()
    {
        GameState s = Std();
        AnimeWork work = ScenarioSetup.CreateSeason(s, "预估", 20);
        BudgetSystem.SetTier(s, work, "premium");
        var sim = new Simulation(s);
        var estimates = new System.Collections.Generic.Dictionary<int, int>();
        for (int i = 0; i < 200 && !work.Evaluated; i++)
        {
            foreach (Episode e in work.Episodes.Where(e => !e.QualitySettled && e.Processes.All(p => p.IsCompleted)))
            {
                int? q = QualitySystem.EstimateEpisode(s, work, e);
                Assert.NotNull(q);
                estimates[e.EpisodeId] = q!.Value;
            }

            Step(sim, s);
        }

        Assert.NotEmpty(estimates);
        foreach (Episode e in work.Episodes.Where(e => estimates.ContainsKey(e.EpisodeId) && !e.ForcedDelivery && !e.Unfinished && !e.Breakdown))
        {
            // 只差交片前那几周的自动精修（v0.31 精修先修崩坏，成片可能比做完时的预估高几分，不会低）
            Assert.InRange(estimates[e.EpisodeId], e.OverallQuality - 6, e.OverallQuality + 1);
        }

        Assert.Equal(work.Episodes[0].OverallQuality, QualitySystem.EstimateEpisode(s, work, work.Episodes[0]));
    }

    [Fact]
    public void CreateWork_TakesOneTier_AndValidates()
    {
        GameState s = Std();
        CreateWorkCommand Cmd(string tier) => new()
        {
            Title = "立项" + tier,
            ElementIds = ScenarioSetup.DefaultElements.ToArray(),
            Cast = ScenarioSetup.DefaultCast.Select(c => new CastSpec { Name = c.Name, ArchetypeId = c.ArchetypeId, Role = c.Role }).ToArray(),
            EpisodeTypeIds = ScenarioSetup.ShortFilm,
            AirStartWeekIndex = 12,
            BudgetTier = tier,
        };

        Assert.NotNull(CreateWorkCommand.Validate(s, Cmd("x")));
        new Simulation(s).ApplyCommand(Cmd("theater"));
        AnimeWork work = s.Works[s.Works.Count - 1];
        Assert.Equal("theater", work.BudgetTier);
        int baseAnim = ProductionSetup.Workload(s, s.Data.GetProcess("animation")!, s.Data.GetEpisodeType(work.Episodes[0].EpisodeTypeId)!);
        Assert.Equal(baseAnim * 2, Load(work.Episodes[0], "animation"));
    }

    [Fact]
    public void BigProduction_JudgedAtPremiere_FromTierAndPromotion()
    {
        GameState s = Std();
        AnimeWork work = ScenarioSetup.CreateSeason(s, "大作", 10);
        BudgetSystem.SetTier(s, work, "premium");
        Assert.False(BudgetSystem.Qualifies(s, work), "没花宣传费，观众不知道是大作");
        work.Promotion = new PromotionPlan();
        work.Promotion.Records.Add(new PromoRecord { Kind = "tv-ad", PackageId = "core:promo-tv-ad" });
        work.Promotion.Records.Add(new PromoRecord { Kind = "pv", PackageId = "core:promo-pv-out" });
        Assert.True(BudgetSystem.Qualifies(s, work));
        Assert.Contains(HeatSystem.HypeFactors(s, work), f => f.Id == ScoreFactorIds.BigProduction && f.Value == s.Data.Balance.Budget.BigProductionHype);

        BudgetSystem.SetTier(s, work, "standard"); // 标准档不算大作
        Assert.False(BudgetSystem.Qualifies(s, work));
    }

    [Fact]
    public void Shrink_TriggersOnMajorBreakdownOrForced_Once()
    {
        GameState s = Std();
        AnimeWork work = ScenarioSetup.CreateSeason(s, "缩水", 10);
        work.BigProduction = true;
        work.Hype = 1100;
        Assert.Equal(0, BudgetSystem.ShrinkWom(s, work, work.Episodes[0]));
        work.Episodes[1].MajorBreakdown = true;
        Assert.Equal(s.Data.Balance.Budget.ShrinkWom, BudgetSystem.ShrinkWom(s, work, work.Episodes[1]));
        Assert.True(work.Shrunk);
        work.Episodes[2].ForcedDelivery = true;
        Assert.Equal(s.Data.Balance.Budget.ShrinkWom, BudgetSystem.ShrinkWom(s, work, work.Episodes[2]));
        Assert.Single(s.PendingEvents.OfType<BigProductionEvent>(), e => e.Shrunk);
        int k = s.Data.Balance.Budget.BigProductionDisappoint;
        Assert.Equal(-100 * (1000 + k) / 1000, BudgetSystem.Disappoint(s, work, -100)); // 做砸了骂得更狠
        Assert.Equal(100, BudgetSystem.Disappoint(s, work, 100));                       // 做好了不额外加
    }

    [Fact]
    public void LongSeries_OccupiesTwoVoiceSeasons_AndTemplateIsClean()
    {
        GameState s = Std();
        AnimeWork longWork = ScenarioSetup.CreateSeason(s, "两季度", 10, ScenarioSetup.LongSeason);
        AnimeWork shortWork = ScenarioSetup.CreateSeason(s, "一季", 10);
        Assert.Equal(2, VoiceSystem.SeasonSpan(longWork));
        Assert.Equal(1, VoiceSystem.SeasonSpan(shortWork));
        int start = VoiceSystem.SeasonOf(s, longWork);
        Assert.True(VoiceSystem.Occupies(s, longWork, start + 1));
        Assert.False(VoiceSystem.Occupies(s, shortWork, start + 1));
        Assert.Empty(WorkEvaluationSystem.SoftRules(ScenarioSetup.LongSeason));
    }

    [Fact]
    public void Atoms_ReadBudgetFields()
    {
        GameState s = Std();
        AnimeWork work = ScenarioSetup.CreateSeason(s, "原子", 10);
        Assert.Equal(2, BudgetSystem.TierOf(s, work)!.Rank); // 标准 = 2（泡面 0、节约 1）
        BudgetSystem.SetTier(s, work, "theater");
        Assert.Contains("episode.budget", BuiltInAtoms.CompareFields);
        Assert.Contains("episode.breakdowns", BuiltInAtoms.CompareFields);
        Assert.Contains("work.bigProduction", BuiltInAtoms.CompareFields);
        Assert.Contains("work.shrunk", BuiltInAtoms.CompareFields);
        Assert.Equal(4, BudgetSystem.TierOf(s, work)!.Rank);
    }

    [Fact]
    public void Disabled_IsInert()
    {
        GameData data = TestEnv.LoadRealData();
        data.Balance.Budget.Tiers.Clear();
        var s = new GameState(2003, 7UL, data);
        ScenarioSetup.AddStandardTeam(s);
        AnimeWork work = ScenarioSetup.CreateSeason(s, "关", 10);
        Assert.NotNull(BudgetSystem.Validate(s, work, "premium"));
        Assert.Null(BudgetSystem.TierOf(s, work));
        Assert.Equal(0, BudgetSystem.HypeFactor(s, work));
        Assert.Equal(1000, BudgetSystem.RevenuePermille(s, work));
        Assert.True(BudgetSystem.AllowsGodAnimation(s, work));
    }

    private static void RunToEnd(GameState s, AnimeWork work)
    {
        var sim = new Simulation(s);
        for (int i = 0; i < 200 && !work.Evaluated; i++)
        {
            Step(sim, s);
        }

        Assert.True(work.Evaluated);
    }

    private static void Step(Simulation sim, GameState s)
    {
        try
        {
            sim.AdvanceWeek();
        }
        catch (InvalidOperationException) when (s.PendingDecisions.Count > 0)
        {
            sim.ApplyCommand(new ResolveDeadlineCommand { DecisionId = s.PendingDecisions[0].Id, Option = DropOption.Delay });
        }

        s.PendingEvents.Clear();
    }
}
