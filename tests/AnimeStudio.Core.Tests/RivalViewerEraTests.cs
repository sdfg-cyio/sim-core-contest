using System.Collections.Generic;
using System.Linq;
using AnimeStudio.Core.Common;
using AnimeStudio.Core.Data;
using AnimeStudio.Core.Model;
using AnimeStudio.Core.Sim;
using Xunit;

namespace AnimeStudio.Core.Tests;

/// <summary>
/// v0.27.11 对手观众和玩家同口径：基准年之后的盘子增长按线性算（旧版开平方 + 封顶 3 倍，晚开局时玩家 D 档作品也能季季第一）；
/// 对手选时段跟着盘子涨幅走（配信档涨起来以后对手也去）；季度榜评价太低不加星级进度。
/// </summary>
public class RivalViewerEraTests
{
    /// <summary>某年开局、清掉对手作品（避免同季拥挤影响观众）。</summary>
    private static GameState At(int year)
    {
        GameState s = NewGame.Create(TestEnv.LoadRealData(), 21, year, StartType.Mid);
        s.Market!.Works.Clear();
        return s;
    }

    private static RivalWork Twin(GameState s, string slot, int evaluation) => new()
    {
        Id = 9001, Episodes = 12, AirStartWeek = s.WeekIndex, Evaluation = evaluation, SlotId = slot,
        ElementIds = new List<string> { ContentIds.Qualify("isekai") },
    };

    [Fact]
    public void RivalViewers_GrowLinearlyWithPool_AfterBaseYear()
    {
        GameData data = TestEnv.LoadRealData();
        int baseYear = data.Rivals.Balance.PoolBaseYear;
        Assert.True(baseYear > 0);

        GameState early = At(baseYear);
        GameState late = At(2020);
        var ids = new List<string> { ContentIds.Qualify("isekai") };
        long poolEarly = DemographicSystem.EstimatePool(data, ids, "web", baseYear);
        long poolLate = DemographicSystem.EstimatePool(data, ids, "web", EraSystem.Year(late));
        Assert.True(poolLate > poolEarly * 2); // 配信档海外观众涨了好几倍

        long vEarly = RivalSystem.Viewers(early, Twin(early, "web", 50));
        long vLate = RivalSystem.Viewers(late, Twin(late, "web", 50));
        // 同条件的对手作品，观众涨幅 ≈ 盘子涨幅（潮流加成两边不同，留 15% 余量）。
        double expected = (double)poolLate / poolEarly;
        Assert.InRange((double)vLate / vEarly, expected * 0.85, expected * 1.15);
    }

    [Fact]
    public void RivalViewers_BaseYear_SameAsSqrtFactor()
    {
        // 基准年本身不受影响（2003 开局的平衡不变）：盘子系数仍是 √(盘子 ÷ referencePool)。
        GameState s = At(2003);
        RivalBalanceDef b = s.Data.Rivals.Balance;
        RivalWork w = Twin(s, "late-night", 45);
        long pool = DemographicSystem.EstimatePool(s.Data, w.ElementIds, w.SlotId, 2003);
        long factor = System.Math.Max(300, System.Math.Min(3000, RivalSystem.ISqrt(pool * 1_000_000 / b.ReferencePool)));
        long expected = (long)b.ReferenceViewers * Capacity.Interpolate(b.ReachCurve, 45) / 1000 * factor / 1000;
        long viewers = RivalSystem.Viewers(s, w);
        Assert.InRange(viewers, expected * 85 / 100, expected * 115 / 100); // 只差潮流加成
    }

    [Fact]
    public void RivalSlots_FollowPoolGrowth_TryWebWhenItBooms()
    {
        GameState early = At(2003);
        GameState late = At(2020);
        var ids = new List<string> { ContentIds.Qualify("isekai") };
        var studio = new RivalStudio { Slots = new Dictionary<string, int> { ["daytime"] = 50, ["late-night"] = 50 } };

        Dictionary<string, int> w2003 = RivalSystem.SlotWeights(early, studio, ids);
        Dictionary<string, int> w2020 = RivalSystem.SlotWeights(late, studio, ids);
        Assert.False(w2003.ContainsKey("web"));
        Assert.True(w2020.TryGetValue("web", out int web) && web > 0);
        // 涨得多的时段权重涨得多：深夜（宅 + 海外）比全日（儿童 / 大众，人口几乎不涨）涨得多。
        Assert.True(w2020["late-night"] > w2020["daytime"]);
        Assert.True(w2020["late-night"] > 50);
    }

    [Fact]
    public void SeasonChart_FirstPlacePoints_ScaleWithEvaluation()
    {
        // v0.27.13：榜单只排人气，名气看质量 —— 同样第一名，评价越高拿得越多，70 分以上拿满。
        StudioRatingDef def = TestEnv.LoadRealData().Balance.StudioRating;
        int full = def.ChartPoints[0];
        int min = def.ChartMinEvaluation;
        int low = FirstPlacePoints(min);
        int mid = FirstPlacePoints(55);
        // 70 分以上的第一名会成霸权（拿霸权点），这里直接看折扣：拿满。
        Assert.Equal(1000, StudioRatingSystem.ChartEvaluationPermille(def, 70));
        Assert.Equal(1000, StudioRatingSystem.ChartEvaluationPermille(def, 85));
        Assert.True(low > 0 && low < mid && mid < full);
        Assert.InRange(low, full / 5, full / 2); // 评价 40 大约三成
    }

    [Fact]
    public void RivalRevenue_LowEvaluation_PaysLessPerViewer()
    {
        // v0.27.13：对手烂片观众按 reachCurve 算（和玩家同口径），收入按 revenueReachCurve 折（不怎么掏钱），弱社会倒。
        GameState s = At(2003);
        RivalWork bad = Twin(s, "late-night", 30);
        bad.Viewers = RivalSystem.Viewers(s, bad);
        RivalWork good = Twin(s, "late-night", 75);
        good.Viewers = RivalSystem.Viewers(s, good);
        double badRate = (double)RivalSystem.RevenueViewers(s, bad) / bad.Viewers;
        double goodRate = (double)RivalSystem.RevenueViewers(s, good) / good.Viewers;
        Assert.True(badRate < 0.8);
        Assert.InRange(goodRate, 0.99, 1.01);
    }

    /// <summary>2003 开局、只有本社一部 + 4 部对手，本社观众最多（第一名），给定评价时拿多少点。</summary>
    private static int FirstPlacePoints(int evaluation)
    {
        GameState s = ChartState();
        AnimeWork mine = ScenarioSetup.CreateSeason(s, "本社", 1);
        int k = 0;
        foreach (Episode e in mine.Episodes.Where(e => e.EpisodeNo > 0))
        {
            e.DeliveryStatus = DeliveryStatus.Aired;
            e.BroadcastWeekIndex = k++;
            e.Viewers = 2_000_000;
        }

        mine.Evaluated = true;
        mine.Evaluation = evaluation;
        FashionSystem.SettleHegemon(s, new Rng(1, 1));
        ChartEntry entry = FashionSystem.ChartOf(s, 0)!.Entries.Single(e => e.IsPlayer);
        Assert.Equal(1, entry.Rank);
        Assert.NotEqual("hegemon", FashionSystem.ChartOf(s, 0)!.Verdict); // 评价 < 70 不会成霸权
        return entry.Points;
    }

    private static GameState ChartState()
    {
        GameState s0 = NewGame.Create(TestEnv.LoadRealData(), 21, 2003, StartType.Mid);
        GameSnapshot snapshot = s0.Capture();
        snapshot.WeekIndex = RivalSystem.WeeksPerSeason;
        snapshot.Market!.LastHegemonSeason = -1;
        GameState s = GameState.Restore(snapshot, s0.Data);
        s.Market!.Works.Clear();
        for (int i = 0; i < 4; i++)
        {
            var w = new RivalWork
            {
                Id = 7000 + i, StudioId = s.Market.Studios[i].Id, AirStartWeek = 0, Episodes = 12, Aired = true,
                Viewers = 100_000, Evaluation = 50, Title = $"对手{i}",
            };
            w.ElementIds.Add(ContentIds.Qualify("jk"));
            s.Market.Works.Add(w);
        }

        return s;
    }

    [Fact]
    public void SeasonChart_LowEvaluation_StaysOnChart_ButNoPoints()
    {
        GameState s0 = NewGame.Create(TestEnv.LoadRealData(), 21, 2003, StartType.Mid);
        GameSnapshot snapshot = s0.Capture();
        snapshot.WeekIndex = RivalSystem.WeeksPerSeason;
        snapshot.Market!.LastHegemonSeason = -1;
        GameState s = GameState.Restore(snapshot, s0.Data);
        s.Market!.Works.Clear();
        for (int i = 0; i < 4; i++)
        {
            var w = new RivalWork
            {
                Id = 7000 + i, StudioId = s.Market.Studios[i].Id, AirStartWeek = 0, Episodes = 12, Aired = true,
                Viewers = 100_000, Evaluation = 50, Title = $"对手{i}",
            };
            w.ElementIds.Add(ContentIds.Qualify("jk"));
            s.Market.Works.Add(w);
        }

        int min = s.Data.Balance.StudioRating.ChartMinEvaluation;
        Assert.True(min > 0);
        AnimeWork mine = ScenarioSetup.CreateSeason(s, "烂片", 1);
        int k = 0;
        foreach (Episode e in mine.Episodes.Where(e => e.EpisodeNo > 0))
        {
            e.DeliveryStatus = DeliveryStatus.Aired;
            e.BroadcastWeekIndex = k++;
            e.Viewers = 2_000_000;
        }

        mine.Evaluated = true;
        mine.Evaluation = min - 1;
        int before = s.StarProgress;
        FashionSystem.SettleHegemon(s, new Rng(1, 1));

        ChartEntry entry = FashionSystem.ChartOf(s, 0)!.Entries.Single(e => e.IsPlayer);
        Assert.Equal(1, entry.Rank); // 观众最多，照样第一
        Assert.Equal(0, entry.Points);
        Assert.Equal(before, s.StarProgress);
    }
}
