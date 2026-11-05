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
        first.PremiereViewers = prequelFinal; // 首话 = 最终：回流底数（首话与最终的平均）就是 prequelFinal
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
        Assert.Equal(200_000L * Capacity.Interpolate(def.ReturnCurve, 50) / 1000 * def.ReturnHype(hype) / 1000, returning); // v0.29：老观众只吃部分期待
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

    [Trait("Data", "Full")]
    [Fact]
    public void LongSequelChain_KeepsMostViewers_ButNotScore()
    {
        // 第二轮大测试发现 C：以前一直做续作首话观众一路涨（v0.27 改成逐季走低）。
        // v0.27 第 6 批：走低太狠（C 档每季 −20%，第 13 季起亏）→ 回流按前作首话与最终的平均算：C 档续作每季保留八九成，不再崩。
        GameData data = TestEnv.LoadRealData();
        CareerStrategy chain = CareerSimulation.Strategies.First(x => x.Id == "new-mid-seqall");
        CareerStrategy fresh = CareerSimulation.Strategies.First(x => x.Id == "new-mid-self");
        CareerRun a = CareerSimulation.Run(data, chain, 2, works: 6);
        CareerRun b = CareerSimulation.Run(data, fresh, 2, works: 6);

        // v0.27.2：新鲜度不再统一扣分（同题材一直做不再被罚）+ 熟练度让同一班底越做越好 → 续作首话大致持平；
        // 只要求不暴涨（第 6 季不超过第一季 1.3 倍）。用户定：不加重复 / 续作惩罚（现实里续作不吃亏，有的第二季才出名）。
        // v0.29：回流老观众只吃期待超出 1 的三成（returnHypePermille），不再每季复利。上限回到 1.3 倍。
        Assert.True(a.Works[5].PremiereViewers * 10 <= a.Works[0].PremiereViewers * 13, "续作首话不该一路暴涨");
        for (int i = 1; i < a.Works.Count; i++)
        {
            Assert.True(a.Works[i].PremiereViewers * 100 >= a.Works[i - 1].PremiereViewers * 70,
                $"第 {i + 1} 季首话 {a.Works[i].PremiereViewers} 不该比上一季 {a.Works[i - 1].PremiereViewers} 少三成以上");
        }

        Assert.True(a.Works[5].PremiereViewers * 100 >= a.Works[0].PremiereViewers * 60, "第 6 季还留着六成以上");
        Assert.Equal(a.Works[0].Evaluation, b.Works[0].Evaluation); // 第一部完全一样
    }

    [Fact]
    public void ReturningViewers_TakeOnlyPartOfHypeAboveOne_ButAllOfTheDrop()
    {
        SequelAudienceDef def = TestEnv.LoadRealData().Balance.Ip.Sequel;
        Assert.Equal(800, def.ReturnHype(800)); // 期待低于 1：照全额扣
        Assert.Equal(1000, def.ReturnHype(1000));
        Assert.Equal(1000 + 600 * def.ReturnHypePermille / 1000, def.ReturnHype(1600));
        Assert.True(def.ReturnHype(1600) < 1600);
    }

    // ---- v0.27.3 续作落差：只罚比上一季差，不罚是续作 ----

    /// <summary>前作：汇总分 / 基准定下作品因子前的评价，每话质量 = episodeQuality。</summary>
    private static (GameState, AnimeWork prequel, AnimeWork sequel) Rated(int prequelAggregate, int episodeQuality)
    {
        (GameState s, AnimeWork first, AnimeWork second) = Pair(50, 200_000);
        first.Benchmark = 720;
        first.AggregateScore = prequelAggregate;
        foreach (Episode e in first.Episodes.Where(e => e.EpisodeNo > 0))
        {
            e.Quality.Clear();
            e.Quality.Add(episodeQuality);
            e.OverallQuality = episodeQuality;
        }

        return (s, first, second);
    }

    [Fact]
    public void Letdown_OnlyWhenWorseThanPrequel_BeyondTolerance_Capped()
    {
        (GameState s, AnimeWork first, AnimeWork second) = Rated(720, 50);
        SequelAudienceDef def = s.Data.Balance.Ip.Sequel;
        int bar = SequelSystem.RawRating(s.Data.Balance, first);

        Assert.Equal(0, SequelSystem.Letdown(s, second, bar + 10));                     // 比上一季好：不扣
        Assert.Equal(0, SequelSystem.Letdown(s, second, bar - def.LetdownTolerance));   // 容差内：平稳落地
        Assert.Equal(-def.LetdownPerPoint * 5, SequelSystem.Letdown(s, second, bar - def.LetdownTolerance - 5));
        Assert.Equal(-def.LetdownMax, SequelSystem.Letdown(s, second, 0));               // 封顶

        // 原创 / 第一季没有前作：永远 0。
        Assert.Equal(0, SequelSystem.Letdown(s, first, 0));
    }

    [Fact]
    public void PremiereLetdown_ComparesFirstEpisodeWithPrequelAverage()
    {
        (GameState s, _, AnimeWork second) = Rated(720, 60);
        SequelAudienceDef def = s.Data.Balance.Ip.Sequel;
        Assert.Equal(0, SequelSystem.PremiereLetdown(s, second, 60 - def.LetdownTolerance));
        Assert.Equal(-def.PremiereLetdownPerPoint * 4, SequelSystem.PremiereLetdown(s, second, 60 - def.LetdownTolerance - 4));
        Assert.Equal(-def.PremiereLetdownMax, SequelSystem.PremiereLetdown(s, second, 0));
    }

    [Fact]
    public void Sequel_NotJudgedByIpFanHype_AndSteadyLandingKeepsMoreCoreFans()
    {
        (GameState s, AnimeWork first, AnimeWork second) = Rated(720, 50);
        second.HypeFactors.Add(new ScoreFactor { Id = ScoreFactorIds.IpFans, Layer = ScoreLayers.Hype, Value = 400 });
        second.HypeFactors.Add(new ScoreFactor { Id = ScoreFactorIds.Promotion, Layer = ScoreLayers.Hype, Value = 50 });
        second.Hype = HeatSystem.Hype(s.Data.Balance.Heat, second.HypeFactors);

        // 期待落差 / 名气放大按不含 IP 粉丝的期待算：老粉的标准是上一季（由续作落差管），不是「期待高所以该更好」。
        Assert.Equal(1050, SequelSystem.JudgedHype(s, second));
        Assert.Equal(first.Hype, SequelSystem.JudgedHype(s, first));

        // 平稳落地（不低于前作 − 容差）：核心粉丝多 steadyCoreFanPermille；做差了就没有。
        SequelAudienceDef def = s.Data.Balance.Ip.Sequel;
        second.Benchmark = 720;
        second.AggregateScore = 720;
        Assert.Equal(1000 + def.SteadyCoreFanPermille, SequelSystem.SteadyCoreFans(s, second));
        second.AggregateScore = 300;
        Assert.Equal(1000, SequelSystem.SteadyCoreFans(s, second));
        Assert.Equal(1000, SequelSystem.SteadyCoreFans(s, first));
    }
}
