using System.Collections.Generic;
using System.Linq;
using AnimeStudio.Core.Data;
using AnimeStudio.Core.Model;
using AnimeStudio.Core.Sim;
using Xunit;

namespace AnimeStudio.Core.Tests;

/// <summary>
/// v0.27 续作观众：首话 = 新观众（盘子 × 期待 × 新观众比例）+ 回流（前作最终观众 × 回流曲线(前作评价) × 期待）。
/// 只影响观看人数，不影响评分。
/// </summary>
public class SequelAudienceTests
{
    private static (GameState, AnimeWork prequel, AnimeWork sequel) Pair(int prequelEvaluation, long prequelFinal)
    {
        var s = new GameState(2003, 5UL, TestEnv.LoadRealData());
        ScenarioSetup.AddStandardTeam(s);
        AnimeWork first = ScenarioSetup.CreateSeason(s, "第一季", 10);
        IpSystem.EnsureIps(s);
        first.Evaluated = true;
        first.Evaluation = prequelEvaluation;
        first.Viewers = prequelFinal;
        AnimeWork second = ScenarioSetup.CreateSequel(s, first, "第二季", 10);
        return (s, first, second);
    }

    [Fact]
    public void Sequel_Premiere_IsNewcomersPlusReturners()
    {
        (GameState s, AnimeWork first, AnimeWork second) = Pair(50, 200_000);
        SequelAudienceDef def = s.Data.Balance.Ip.Sequel;
        List<ScoreFactor> factors = HeatSystem.HypeFactors(s, second);
        int hype = HeatSystem.Hype(s.Data.Balance.Heat, factors.FindAll(f => f.Id != ScoreFactorIds.IpFans));

        long premiere = HeatSystem.Premiere(s, second, factors, out long returning);

        Assert.Same(first, HeatSystem.Prequel(s, second, out int index));
        Assert.Equal(1, index);
        Assert.Equal(200_000L * Capacity.Interpolate(def.ReturnCurve, 50) / 1000 * hype / 1000, returning);
        long newcomers = DemographicSystem.ReferenceViewers(s, second) * hype / 1000 * def.Newcomer(1) / 1000;
        Assert.Equal(newcomers + returning, premiere);

        // 没看过第一季的人很少直接看第二季：新观众远少于一部同题材原创的首话。
        long original = DemographicSystem.ReferenceViewers(s, second) * hype / 1000;
        Assert.True(newcomers < original / 2);
    }

    [Fact]
    public void BetterPrequel_BringsMoreBack_LaterSeasons_DrawFewerNewcomers()
    {
        (GameState s1, _, AnimeWork weak) = Pair(35, 200_000);
        (GameState s2, _, AnimeWork strong) = Pair(75, 200_000);
        HeatSystem.Premiere(s1, weak, HeatSystem.HypeFactors(s1, weak), out long weakBack);
        HeatSystem.Premiere(s2, strong, HeatSystem.HypeFactors(s2, strong), out long strongBack);
        Assert.True(strongBack > weakBack * 3 / 2, $"{strongBack} vs {weakBack}");

        SequelAudienceDef def = s1.Data.Balance.Ip.Sequel;
        Assert.True(def.Newcomer(1) > def.Newcomer(2));
        Assert.Equal(def.NewcomerBySeason.Last(), def.Newcomer(99));
    }

    [Fact]
    public void Original_IsUnchanged_NoPrequel()
    {
        var s = new GameState(2003, 5UL, TestEnv.LoadRealData());
        ScenarioSetup.AddStandardTeam(s);
        AnimeWork work = ScenarioSetup.CreateSeason(s, "原创", 10);
        IpSystem.EnsureIps(s);
        List<ScoreFactor> factors = HeatSystem.HypeFactors(s, work);

        Assert.Null(HeatSystem.Prequel(s, work, out _));
        Assert.Equal(DemographicSystem.ReferenceViewers(s, work) * HeatSystem.Hype(s.Data.Balance.Heat, factors) / 1000,
            HeatSystem.Premiere(s, work, factors, out long returning));
        Assert.Equal(0, returning);
    }

    [Fact]
    public void LongSequelChain_LosesViewers_ButNotScore()
    {
        // 第二轮大测试发现 C：以前一直做续作首话观众一路涨。现在逐季走低，评价不因为「是续作」而变。
        GameData data = TestEnv.LoadRealData();
        CareerStrategy chain = CareerSimulation.Strategies.First(x => x.Id == "new-mid-seqall");
        CareerStrategy fresh = CareerSimulation.Strategies.First(x => x.Id == "new-mid-self");
        CareerRun a = CareerSimulation.Run(data, chain, 2, works: 5);
        CareerRun b = CareerSimulation.Run(data, fresh, 2, works: 5);

        Assert.True(a.Works[4].PremiereViewers < a.Works[0].PremiereViewers);
        Assert.True(a.Works[4].PremiereViewers < b.Works[4].PremiereViewers);
        Assert.Equal(a.Works[0].Evaluation, b.Works[0].Evaluation); // 第一部完全一样
    }
}
