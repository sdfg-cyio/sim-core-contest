using System;
using System.Linq;
using AnimeStudio.Core.Data;
using AnimeStudio.Core.Model;
using AnimeStudio.Core.Rules;
using AnimeStudio.Core.Sim;
using Xunit;

namespace AnimeStudio.Core.Tests;

/// <summary>
/// v0.25 制作规格：预算档改工作量（等比、可来回改）、分镜开工锁定、作画 / 画面维度分加减、节约档没有神作画、
/// 单话预估含因子层、立项带每话档位、大制作判定 / 期待 / 缩水、24 话占两季声优档期、完结收入折算、条件原子。
/// </summary>
public class BudgetTests
{
    private static GameState Std()
    {
        var state = new GameState(2003, 7UL, TestEnv.LoadRealData());
        ScenarioSetup.AddStandardTeam(state);
        return state;
    }

    private static int Load(Episode e, string process) => e.Processes.First(p => p.ProcessId == process).WorkloadTotal;

    [Fact]
    public void Tier_ScalesWorkload_AndRoundTrips()
    {
        GameState s = Std();
        AnimeWork work = ScenarioSetup.CreateSeason(s, "预算", 10);
        Episode ep = work.Episodes[0];
        int anim = Load(ep, "animation");
        int board = Load(ep, "storyboard");
        int script = Load(ep, "script");

        BudgetSystem.SetTier(s, ep, "premium");
        Assert.Equal("premium", ep.BudgetTier);
        Assert.Equal(anim * 1400 / 1000, Load(ep, "animation"));
        Assert.Equal(board * 1150 / 1000, Load(ep, "storyboard"));
        Assert.Equal(script, Load(ep, "script"));

        BudgetSystem.SetTier(s, ep, "theater");
        BudgetSystem.SetTier(s, ep, "frugal");
        BudgetSystem.SetTier(s, ep, "standard");
        Assert.Null(ep.BudgetTier); // 默认档不写进快照
        Assert.InRange(Load(ep, "animation"), anim - 2, anim + 2);
        Assert.InRange(Load(ep, "storyboard"), board - 2, board + 2);
    }

    [Fact]
    public void SwapCard_KeepsTier()
    {
        GameState s = Std();
        AnimeWork work = ScenarioSetup.CreateSeason(s, "换卡", 10);
        Episode ep = work.Episodes[1];
        BudgetSystem.SetTier(s, ep, "premium");
        CardSystem.Swap(s, work, ep, EpisodeTypeIds.Climax, Array.Empty<int>());
        EpisodeTypeDef climax = s.Data.GetEpisodeType(EpisodeTypeIds.Climax)!;
        int expected = ProductionSetup.Workload(s, s.Data.GetProcess("animation")!, climax) * 1400 / 1000;
        Assert.Equal("premium", ep.BudgetTier);
        Assert.Equal(expected, Load(ep, "animation"));
    }

    [Fact]
    public void Tier_LocksWhenStoryboardStarts()
    {
        GameState s = Std();
        AnimeWork work = ScenarioSetup.CreateSeason(s, "锁定", 10);
        var sim = new Simulation(s);
        Episode ep = work.Episodes[0];
        while (!CardSystem.IsLocked(s, ep))
        {
            sim.AdvanceWeek();
            s.PendingEvents.Clear();
        }

        Assert.NotNull(BudgetSystem.Validate(s, ep, "premium"));
        Assert.Throws<ArgumentException>(() => sim.ApplyCommand(new SetEpisodeBudgetCommand { EpisodeId = ep.EpisodeId, TierId = "premium" }));
        Assert.NotNull(BudgetSystem.Validate(s, work.Episodes[11], "nope"));
        Assert.Null(BudgetSystem.Validate(s, work.Episodes[11], "premium"));
    }

    [Fact]
    public void DimensionBonus_AppliesToSettledScores_AndIsExplained()
    {
        // 同一个种子、同一支团队：只把第 9 话（泳装，吃作画）改成剧场级，前置给足避免赶工。
        int Settle(string? tier, out Episode episode)
        {
            GameState s = Std();
            AnimeWork work = ScenarioSetup.CreateSeason(s, "加成", 20);
            if (tier is not null)
            {
                BudgetSystem.SetTier(s, work.Episodes[8], tier);
            }

            RunToEnd(s, work);
            episode = work.Episodes.First(e => e.EpisodeNo == 9);
            return episode.Quality[2];
        }

        int plain = Settle(null, out Episode a);
        int theater = Settle("theater", out Episode b);
        Assert.False(a.ForcedDelivery || b.ForcedDelivery);
        Assert.True(theater > plain + 8, $"剧场级作画质量应明显更高：{plain} → {theater}");
        ScoreFactor budget = Assert.Single(b.ScoreFactors, f => f.Id == ScoreFactorIds.Budget);
        Assert.Equal(ScoreLayers.Craft, budget.Layer);
        Assert.True(budget.Value > 0);
        Assert.DoesNotContain(a.ScoreFactors, f => f.Id == ScoreFactorIds.Budget);
    }

    [Fact]
    public void Frugal_NeverGodAnimation()
    {
        var s = new GameState(2003, 3UL, TestEnv.LoadRealData());
        BatchSimulation.Strategies.First(x => x.Id == "allstar").Team(s);
        AnimeWork work = ScenarioSetup.CreateSeason(s, "节约", 16);
        foreach (Episode e in work.Episodes)
        {
            BudgetSystem.SetTier(s, e, "frugal");
        }

        RunToEnd(s, work);
        Assert.DoesNotContain(work.Episodes, e => e.GodAnimation);
    }

    [Fact]
    public void Estimate_MatchesSettlement_ForFinishedEpisodes()
    {
        GameState s = Std();
        AnimeWork work = ScenarioSetup.CreateSeason(s, "预估", 20);
        BudgetSystem.SetTier(s, work.Episodes[0], "premium");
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
            Assert.InRange(estimates[e.EpisodeId], e.OverallQuality - 3, e.OverallQuality + 3);
        }

        Assert.Equal(work.Episodes[0].OverallQuality, QualitySystem.EstimateEpisode(s, work, work.Episodes[0]));
    }

    [Fact]
    public void CreateWork_TakesPerEpisodeTiers_AndValidates()
    {
        GameState s = Std();
        CreateWorkCommand Cmd(params string[] tiers) => new()
        {
            Title = "立项" + tiers.Length,
            ElementIds = ScenarioSetup.DefaultElements.ToArray(),
            Cast = ScenarioSetup.DefaultCast.Select(c => new CastSpec { Name = c.Name, ArchetypeId = c.ArchetypeId, Role = c.Role }).ToArray(),
            EpisodeTypeIds = ScenarioSetup.ShortFilm,
            AirStartWeekIndex = 12,
            BudgetTiers = tiers,
        };

        Assert.NotNull(CreateWorkCommand.Validate(s, Cmd("premium")));
        Assert.NotNull(CreateWorkCommand.Validate(s, Cmd("premium", "x", "")));
        new Simulation(s).ApplyCommand(Cmd("theater", "", "frugal"));
        AnimeWork work = s.Works[s.Works.Count - 1];
        Assert.Equal("theater", work.Episodes[0].BudgetTier);
        Assert.Null(work.Episodes[1].BudgetTier);
        Assert.Equal("frugal", work.Episodes[2].BudgetTier);
        int baseAnim = ProductionSetup.Workload(s, s.Data.GetProcess("animation")!, s.Data.GetEpisodeType(work.Episodes[0].EpisodeTypeId)!);
        Assert.Equal(baseAnim * 2, Load(work.Episodes[0], "animation"));
    }

    [Fact]
    public void BigProduction_JudgedAtPremiere_FromPlanAndPromotion()
    {
        GameState s = Std();
        AnimeWork work = ScenarioSetup.CreateSeason(s, "大作", 10);
        foreach (Episode e in work.Episodes)
        {
            BudgetSystem.SetTier(s, e, "premium");
        }

        Assert.False(BudgetSystem.Qualifies(s, work), "没花宣传费，观众不知道是大作");
        work.Promotion = new PromotionPlan();
        work.Promotion.Records.Add(new PromoRecord { Kind = "tv-ad", PackageId = "core:promo-tv-ad" });
        work.Promotion.Records.Add(new PromoRecord { Kind = "pv", PackageId = "core:promo-pv-out" });
        Assert.True(BudgetSystem.Qualifies(s, work));
        Assert.Contains(HeatSystem.HypeFactors(s, work), f => f.Id == ScoreFactorIds.BigProduction && f.Value == s.Data.Balance.Budget.BigProductionHype);

        // 一半改回标准：开播前跌破 2/3 就不算。
        for (int i = 0; i < 6; i++)
        {
            BudgetSystem.SetTier(s, work.Episodes[i], "standard");
        }

        Assert.False(BudgetSystem.Qualifies(s, work));
    }

    [Fact]
    public void Shrink_TriggersOnce_AndHurtsWom()
    {
        GameState s = Std();
        AnimeWork work = ScenarioSetup.CreateSeason(s, "缩水", 10);
        work.BigProduction = true;
        work.Hype = 1100;
        foreach (Episode e in work.Episodes)
        {
            BudgetSystem.ApplyTier(s, e, "premium");
        }

        Assert.Equal(0, BudgetSystem.ShrinkWom(s, work));
        for (int i = 4; i < 12; i++)
        {
            BudgetSystem.ApplyTier(s, work.Episodes[i], "frugal");
        }

        Assert.Equal(s.Data.Balance.Budget.ShrinkWom, BudgetSystem.ShrinkWom(s, work));
        Assert.True(work.Shrunk);
        Assert.Single(s.PendingEvents.OfType<BigProductionEvent>(), e => e.Shrunk);
        Assert.Equal(s.Data.Balance.Budget.ShrinkWom, BudgetSystem.ShrinkWom(s, work));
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
        BudgetSystem.SetTier(s, work.Episodes[0], "theater");
        Assert.Contains("episode.budget", BuiltInAtoms.CompareFields);
        Assert.Contains("work.bigProduction", BuiltInAtoms.CompareFields);
        Assert.Contains("work.shrunk", BuiltInAtoms.CompareFields);
        Assert.Equal(3, BudgetSystem.TierOf(s, work.Episodes[0])!.Rank);
        Assert.Equal(1, BudgetSystem.TierOf(s, work.Episodes[1])!.Rank);
    }

    [Fact]
    public void Disabled_IsInert()
    {
        GameData data = TestEnv.LoadRealData();
        data.Balance.Budget.Tiers.Clear();
        var s = new GameState(2003, 7UL, data);
        ScenarioSetup.AddStandardTeam(s);
        AnimeWork work = ScenarioSetup.CreateSeason(s, "关", 10);
        Assert.NotNull(BudgetSystem.Validate(s, work.Episodes[0], "premium"));
        Assert.Null(BudgetSystem.TierOf(s, work.Episodes[0]));
        Assert.Equal(0, BudgetSystem.HypeFactor(s, work));
        Assert.True(BudgetSystem.AllowsGodAnimation(s, work.Episodes[0]));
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
