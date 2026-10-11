using System;
using AnimeStudio.Core.Content;
using AnimeStudio.Core.Data;
using AnimeStudio.Core.Model;
using AnimeStudio.Core.Sim;
using Newtonsoft.Json;
using Xunit;

namespace AnimeStudio.Core.Tests;

/// <summary>
/// v0.23.2 热度传导链：口碑因子之和 = 观众变化；首话观众 = 盘子 × 期待；宣传包预估不改状态、和实际做完的效果对得上；
/// 玩家看到的中间量（知名度、破圈度数字）不出现在文字里。
/// </summary>
public class HeatChainTests
{
    private const ulong Seed = 20261101UL;

    [Theory]
    [InlineData("std")]
    [InlineData("std-promo-mid")]
    [InlineData("allstar-day-top")]
    [InlineData("std-claim-lie")]
    public void WomFactors_SumToViewerChange_EveryAiredEpisode(string strategyId)
    {
        BatchStrategy strategy = System.Linq.Enumerable.First(BatchSimulation.Strategies, x => x.Id == strategyId);
        AnimeWork work = BatchSimulation.Run(TestEnv.LoadRealData(), strategy, Seed).Work!;
        var aired = work.Episodes.FindAll(e => e.Viewers > 0);
        Assert.NotEmpty(aired);
        foreach (Episode e in aired)
        {
            Assert.Equal(e.ViewerChange, HeatSystem.SumOf(e.WomFactors));
            Assert.All(e.WomFactors, f => Assert.Equal(ScoreLayers.Wom, f.Layer));
        }

        // 首话观众 = 开播盘子 × 期待（同一条链，没有别的乘数）。
        Assert.Equal(Math.Max(1, work.PremierePool * work.Hype / 1000), work.PremiereViewers);
    }

    private static (GameState State, AnimeWork Work, int Dept) Setup()
    {
        var state = new GameState(2003, Seed, TestEnv.LoadRealData());
        ScenarioSetup.AddStandardTeam(state);
        int dept = ScenarioSetup.AddPromotionDepartment(state);
        AnimeWork work = ScenarioSetup.CreateSeason(state, "传导链", ScenarioSetup.StandardPreweeks);
        RivalSystem.EnsureInitialized(state); // v0.27：业界从第 0 周就在（同 NewGame），预览和实际用同一套同季竞品
        return (state, work, dept);
    }

    [Fact]
    public void PackagePreview_HasNoSideEffects()
    {
        (GameState s, AnimeWork w, int dept) = Setup();
        string before = JsonConvert.SerializeObject(s.Capture());
        foreach (PackageDef p in s.Data.Packages.FindAll(p => p.Promo.Length > 0))
        {
            Team team = s.Teams.Find(t => t.IsDepartment && t.DepartmentTypeId == p.Department) ?? s.GetTeam(dept)!;
            PromotionSystem.Preview(s, w, p, DepartmentSystem.ExpectedPower(s, team, p));
        }

        PromotionSystem.PromotionViewers(s, w);
        Assert.Equal(before, JsonConvert.SerializeObject(s.Capture()));
    }

    [Fact]
    public void PackagePreview_MatchesWhatTheFinishedPackageDoes()
    {
        (GameState s, AnimeWork w, int dept) = Setup();
        PackageDef pv = s.Data.GetPackage("promo-pv-out")!;
        PromotionSystem.PackagePreview preview = PromotionSystem.Preview(s, w, pv, DepartmentSystem.ExpectedPower(s, s.GetTeam(dept)!, pv));
        Assert.True(preview.Viewers > 0 && preview.Hype > 0, $"{preview.Viewers} {preview.Hype}");

        long viewersBefore = HeatSystem.PreviewPremiere(s, w);
        var sim = new Simulation(s);
        sim.ApplyCommand(new StartPackageCommand { TeamId = dept, PackageId = pv.Id, WorkId = w.Id });
        for (int i = 0; i < pv.Weeks + 1 && !(w.Promotion?.Records.Exists(r => r.Kind == "pv") ?? false); i++)
        {
            sim.AdvanceWeek();
        }

        Assert.Contains(w.Promotion!.Records, r => r.Kind == "pv");
        long actual = HeatSystem.PreviewPremiere(s, w) - viewersBefore;
        Assert.InRange(actual, preview.Viewers * 85 / 100, preview.Viewers * 115 / 100);
    }

    [Fact]
    public void PromotionViewers_IsZeroWithoutPromotion_AndGrowsWithIt()
    {
        (GameState s, AnimeWork w, _) = Setup();
        w.Promotion = null;
        Assert.Equal(0, PromotionSystem.PromotionViewers(s, w));
        Assert.Equal(string.Empty, ScoreText.PromotionGain(s, w));

        PromotionSystem.OnPackageCompleted(s, w, s.Data.GetPackage("promo-pv-out")!, 900);
        long one = PromotionSystem.PromotionViewers(s, w);
        PromotionSystem.OnPackageCompleted(s, w, s.Data.GetPackage("promo-magazine")!, 1000);
        long two = PromotionSystem.PromotionViewers(s, w);
        Assert.True(one > 0 && two > one, $"{one} {two}");
        Assert.Contains("宣传让预计首话多了", ScoreText.PromotionGain(s, w));
    }

    [Fact]
    public void PlayerText_HidesInternalNumbers()
    {
        Assert.Equal(string.Empty, ScoreText.Breakout(0));
        Assert.DoesNotContain("%", ScoreText.Breakout(650));
        Assert.DoesNotContain("%", ScoreText.Breakout(950));
        Assert.NotEqual(ScoreText.Breakout(200), ScoreText.Breakout(900));

        var ep = new Episode();
        ep.WomFactors.Add(new ScoreFactor { Id = ScoreFactorIds.WomQuality, Layer = ScoreLayers.Wom, Value = 80 });
        ep.WomFactors.Add(new ScoreFactor { Id = ScoreFactorIds.WomCensor, Layer = ScoreLayers.Wom, Value = -50 });
        ep.WomFactors.Add(new ScoreFactor { Id = ScoreFactorIds.WomChurn, Layer = ScoreLayers.Wom, Value = -40 });
        Assert.Equal("本话质量 +8% · 打码 -5% · 自然流失 -4%", ScoreText.WomReasons(ep));
    }
}
