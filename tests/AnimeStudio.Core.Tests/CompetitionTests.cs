using System.Linq;
using AnimeStudio.Core.Data;
using AnimeStudio.Core.Model;
using AnimeStudio.Core.Sim;
using Xunit;

namespace AnimeStudio.Core.Tests;

/// <summary>
/// v0.27 5.3 竞争轻度接入：同季竞品读对手（幅度不超过原来的种子抖动）、题材风向进新鲜度（常态 = 原来的标签）、
/// 对手抢委托、同季排名。
/// </summary>
public class CompetitionTests
{
    private static (GameState State, AnimeWork Work) NewWork(params string[] elements)
    {
        GameState s = NewGame.Create(TestEnv.LoadRealData(), 21UL, 2003, StartType.Mid);
        var w = new AnimeWork { Id = 999, AirStartWeekIndex = 2 * RivalSystem.WeeksPerSeason };
        w.ElementIds.AddRange(elements.Select(e => ContentIds.Qualify(e)));
        return (s, w);
    }

    private static RivalWork AddRival(GameState s, string element, int studioId)
    {
        var w = new RivalWork { Id = 9000 + s.Market!.Works.Count, StudioId = studioId, AirStartWeek = 2 * RivalSystem.WeeksPerSeason, Episodes = 12, Viewers = 200_000, Aired = true };
        w.ElementIds.Add(ContentIds.Qualify(element));
        s.Market.Works.Add(w);
        return w;
    }

    [Fact]
    public void Swing_StaysWithinOldRange_AndRisesWithSameGenreRivals()
    {
        (GameState s, AnimeWork work) = NewWork("horror");
        s.Market!.Works.RemoveAll(w => RivalSystem.Season(w.AirStartWeek) == 2);
        int limit = s.Data.Balance.Score.RivalSwing;
        int empty = CompetitionSystem.Swing(s, work);
        int strongest = s.Market.Studios.OrderByDescending(RivalSystem.AverageSkill).First().Id;
        for (int i = 0; i < 4; i++)
        {
            AddRival(s, "horror", strongest);
        }

        int crowded = CompetitionSystem.Swing(s, work);
        // 同一季（同一份种子余量）：撞车的比没人撞车的竞品强度高；都在原来的 ±rivalSwing 以内。
        Assert.True(crowded > empty + 30, $"{empty} → {crowded}");
        Assert.InRange(empty, -limit, limit);
        Assert.InRange(crowded, -limit, limit);

        // 期待里取负：撞车季的同季竞品因子更低。
        int Rival(GameState st) => HeatSystem.HypeFactors(st, work).Where(f => f.Id == ScoreFactorIds.Rival).Sum(f => f.Value);
        Assert.True(Rival(s) < 0);
    }

    [Fact]
    public void Novelty_FollowsTrend_AndMatchesOldTagsAtHome()
    {
        (GameState s, AnimeWork work) = NewWork("dinosaur");
        s.Data.Rivals.Fashion.Enabled = false; // v0.27.2 潮流启用时新鲜度不再起作用（见 FashionTests），这里测原口径
        RivalBalanceDef b = s.Data.Rivals.Balance;
        HeatBalanceDef heat = s.Data.Balance.Heat;
        string dino = ContentIds.Qualify("dinosaur");

        s.Market!.Trends[dino] = b.TrendRare; // 常态 = 原来的「稀有」
        Assert.Equal(heat.NoveltyRare, CompetitionSystem.Novelty(s, work.ElementIds, heat.NoveltyRare, heat.NoveltySaturated));
        s.Market.Trends[dino] = b.TrendBase; // 被人做多了 → 没有加成
        Assert.Equal(0, CompetitionSystem.Novelty(s, work.ElementIds, heat.NoveltyRare, heat.NoveltySaturated));
        s.Market.Trends[dino] = b.TrendMin; // 过气 → 扣，但不超过原来饱和的 1.5 倍
        int cold = CompetitionSystem.Novelty(s, work.ElementIds, heat.NoveltyRare, heat.NoveltySaturated);
        Assert.InRange(cold, -heat.NoveltySaturated * 3 / 2, -1);
        Assert.Equal("冷", CompetitionSystem.TrendMark(s, dino));
    }

    [Fact]
    public void CompetitionOff_FallsBackToSeedSwingAndTags()
    {
        (GameState s, AnimeWork work) = NewWork("dinosaur");
        s.Data.Rivals.Competition.Enabled = false;
        Assert.Equal(QualitySystem.RivalSwing(s, work.AirStartWeekIndex), CompetitionSystem.Swing(s, work));
        Assert.Equal(s.Data.Balance.Heat.NoveltyRare,
            CompetitionSystem.Novelty(s, work.ElementIds, s.Data.Balance.Heat.NoveltyRare, s.Data.Balance.Heat.NoveltySaturated));
    }

    [Fact]
    public void Rivals_SnipeCommissions_OverTime()
    {
        GameState s = NewGame.Create(TestEnv.LoadRealData(), 5UL, 2003, StartType.Mid);
        s.BankEnabled = false; // v0.29：空转 4 年没收入会破产；这里只看对手抢单
        var sim = new Simulation(s);
        for (int i = 0; i < 4 * GameClock.WeeksPerYear; i++)
        {
            sim.AdvanceWeek();
            s.PendingEvents.Clear();
        }

        Assert.Contains(s.Market!.News, n => n.Text.Contains("承制"));
    }

    [Fact]
    public void SeasonRank_CountsRivalsThatSeason()
    {
        (GameState s, AnimeWork work) = NewWork("horror");
        s.Market!.Works.RemoveAll(w => RivalSystem.Season(w.AirStartWeek) == 2);
        work.PremiereViewers = 300_000;
        AddRival(s, "horror", s.Market.Studios[0].Id).Viewers = 500_000;
        AddRival(s, "jk", s.Market.Studios[0].Id).Viewers = 100_000;
        Assert.Equal((2, 3), CompetitionSystem.SeasonRank(s, work));
    }
}
