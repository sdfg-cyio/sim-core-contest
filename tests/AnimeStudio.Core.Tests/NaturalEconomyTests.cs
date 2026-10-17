using System.Linq;
using AnimeStudio.Core.Data;
using AnimeStudio.Core.Model;
using AnimeStudio.Core.Sim;
using Xunit;

namespace AnimeStudio.Core.Tests;

/// <summary>
/// v0.27.5 自然经济 A：福利偏好、质量敏感度（冲着福利来的不太挑）、角色卖相和质量脱钩、周边付费意愿、网络配信按期待买断。
/// 都是自然机制：没有「恰烂钱」标签，结果由话型、观众构成、时段算出来。
/// </summary>
public class NaturalEconomyTests
{
    private static GameState NewState() => new(2003, 20261010UL, TestEnv.LoadRealData());

    /// <summary>JK × 恐龙、默认季构成（一张泳装回），前 n 话正片标记为已播。</summary>
    private static AnimeWork Aired(GameState state, int n = 12)
    {
        AnimeWork work = ScenarioSetup.CreateSeason(state, "测试", ScenarioSetup.StandardPreweeks, ScenarioSetup.ThoughtfulSeason);
        foreach (Episode e in work.Episodes.Where(e => e.EpisodeNo > 0).Take(n))
        {
            e.DeliveryStatus = DeliveryStatus.Aired;
        }

        return work;
    }

    private static void SetSwimsuits(AnimeWork work, int count)
    {
        foreach (Episode e in work.Episodes.Where(e => e.EpisodeNo > 0 && e.EpisodeTypeId != EpisodeTypeIds.Swimsuit).Take(count - 1))
        {
            e.EpisodeTypeId = EpisodeTypeIds.Swimsuit;
        }
    }

    [Fact]
    public void ServiceLevel_IsAverageOfAiredEpisodes_CensoredCountsLess()
    {
        GameState s = NewState();
        AudienceBalanceDef audience = s.Data.Balance.Audience;
        int swimsuit = s.Data.GetEpisodeType(EpisodeTypeIds.Swimsuit)!.Service;
        AnimeWork work = Aired(s);
        Assert.Equal(swimsuit / 12, DemographicSystem.ServiceLevel(s, work)); // 一季一张泳装回

        work.Episodes.First(e => e.EpisodeTypeId == EpisodeTypeIds.Swimsuit).Censored = true;
        Assert.Equal(swimsuit * audience.CensoredServicePermille / 1000 / 12, DemographicSystem.ServiceLevel(s, work));

        Assert.Equal(0, DemographicSystem.ServiceLevel(s, Aired(NewState(), 0))); // 没播 = 0
    }

    [Fact]
    public void MoreService_OtakuLikeIt_KidsAndGirlsDont()
    {
        GameState s = NewState();
        AnimeWork plain = Aired(s);
        AnimeWork heavy = Aired(s);
        SetSwimsuits(heavy, 4);
        AudienceGroupDef Group(string id) => s.Data.Balance.Audience.Groups.First(g => g.Id == id);

        Assert.True(DemographicSystem.Modifier(s, heavy, Group("otakuM")) > DemographicSystem.Modifier(s, plain, Group("otakuM")));
        Assert.True(DemographicSystem.Modifier(s, heavy, Group("kids")) < DemographicSystem.Modifier(s, plain, Group("kids")));
        Assert.True(DemographicSystem.Modifier(s, heavy, Group("girls")) < DemographicSystem.Modifier(s, plain, Group("girls")));

        // 关掉常态 = 旧口径：只剩泳装回的调性推力（搞笑），宅男的差距小得多。
        int gap = DemographicSystem.Modifier(s, heavy, Group("otakuM")) - DemographicSystem.Modifier(s, plain, Group("otakuM"));
        s.Data.Balance.Audience.ServiceNorm = 0;
        int oldGap = DemographicSystem.Modifier(s, heavy, Group("otakuM")) - DemographicSystem.Modifier(s, plain, Group("otakuM"));
        Assert.True(oldGap < gap, $"福利偏好 {gap} vs 只有调性 {oldGap}");
    }

    [Fact]
    public void QualitySensitivity_FollowsAudience_AndServiceFansAreLessPicky()
    {
        GameState s = NewState();
        AnimeWork night = Aired(s);
        AnimeWork day = Aired(s);
        day.SlotId = "daytime";
        night.Pool = DemographicSystem.PoolOf(s, night, revealed: true);
        day.Pool = DemographicSystem.PoolOf(s, day, revealed: true);
        // 深夜档是宅群（挑剔），全日档有大量儿童 / 大众（不太挑）。
        Assert.True(DemographicSystem.QualitySensitivity(s, day) < DemographicSystem.QualitySensitivity(s, night));

        AnimeWork heavy = Aired(s);
        SetSwimsuits(heavy, 4);
        heavy.Pool = DemographicSystem.PoolOf(s, heavy, revealed: true);
        Assert.True(DemographicSystem.QualitySensitivity(s, heavy) < DemographicSystem.QualitySensitivity(s, night), "冲着福利来的不太挑剧情");

        s.Data.Balance.Audience.QualitySensitivityEnabled = false;
        Assert.Equal(1000, DemographicSystem.QualitySensitivity(s, night));
    }

    [Fact]
    public void CharacterAppeal_DesignCarries_WhenScriptIsWeak()
    {
        BalanceDef balance = TestEnv.LoadRealData().Balance;
        var weakStory = new Episode { OverallQuality = 30 };
        weakStory.Quality.AddRange(new[] { 20, 20, 70, 70, 30 }); // 剧本 / 演出烂，作画 / 美术好
        Assert.Equal(30 * (1000 - balance.PopularityDesignWeight) / 1000 + 70 * balance.PopularityDesignWeight / 1000,
            PopularitySystem.PresentedQuality(balance, weakStory));
        Assert.True(PopularitySystem.Presentation(balance, weakStory) > PopularitySystem.Presentation(balance, new Episode { OverallQuality = 30 }));

        balance.PopularityDesignWeight = 0;
        Assert.Equal(30, PopularitySystem.PresentedQuality(balance, weakStory)); // 旧口径
    }

    [Fact]
    public void MerchSpend_KidsBuyToys_GeneralDoesNot()
    {
        GameState s = NewState();
        AnimeWork day = Aired(s);
        day.SlotId = "daytime";
        day.Pool = DemographicSystem.PoolOf(s, day, revealed: true);
        // 全日档儿童多：BD 付费意愿低，但周边（玩具）付费意愿高得多。
        Assert.True(DemographicSystem.SpendPermille(s, day, merch: true) > DemographicSystem.SpendPermille(s, day) * 3 / 2);
    }

    [Fact]
    public void WebLicense_CaresLessAboutEpisodeQuality()
    {
        GameState s = NewState();
        BroadcastSlotDef web = s.Data.Balance.Audience.Slots.First(x => x.Id == "web");
        BroadcastSlotDef night = s.Data.Balance.Audience.Slots.First(x => x.Id == "late-night");
        Assert.True(web.LicenseQualityWeight < night.LicenseQualityWeight);

        long License(string slot, int quality)
        {
            GameState g = NewState();
            AnimeWork w = Aired(g, 0);
            w.SlotId = slot;
            Episode e = w.Episodes.First(x => x.EpisodeNo > 0);
            e.Quality.Add(quality);
            e.OverallQuality = quality;
            e.Viewers = 1;
            e.DeliveryStatus = DeliveryStatus.Aired;
            EconomySystem.OnEpisodeAired(g, w, e);
            return w.LicenseRevenue;
        }

        // 质量 20 → 80 的授权费差距：网络配信比深夜档小。
        long webSpread = License("web", 80) * 1000 / License("web", 20);
        long nightSpread = License("late-night", 80) * 1000 / License("late-night", 20);
        Assert.True(webSpread < nightSpread, $"web {webSpread}‰ vs night {nightSpread}‰");
    }
}
