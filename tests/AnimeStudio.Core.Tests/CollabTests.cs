using AnimeStudio.Core.Data;
using AnimeStudio.Core.Model;
using AnimeStudio.Core.Sim;
using Xunit;

namespace AnimeStudio.Core.Tests;

/// <summary>v0.42 版权合作（新部门设计.md 第六节）：邀约频率、报价、签约 / 分成 / 到期、翻车掉粉有上限、独占、签太多、地方旅游、商务拓展。</summary>
public class CollabTests
{
    /// <summary>直接拨到某一周（WeekIndex 是 internal set；这里只测结算，不跑整周）。</summary>
    private static void SetWeek(GameState s, int week) =>
        typeof(GameState).GetProperty(nameof(GameState.WeekIndex))!.SetValue(s, week);

    /// <summary>标准团队 + 一部在播的作品（IP 动画粉丝 fans），主角人气 1000。</summary>
    private static (GameState State, AnimeWork Work, IpRecord Ip) Airing(long fans = 50_000)
    {
        var s = new GameState(2003, 42, TestEnv.LoadRealData());
        ScenarioSetup.AddStandardTeam(s);
        AnimeWork w = ScenarioSetup.CreateSeason(s, "合作测试", 8);
        IpSystem.EnsureIps(s);
        w.AirStartWeekIndex = 1;
        w.PremiereViewers = 100_000;
        w.Viewers = 100_000;
        IpRecord ip = s.GetIp(w.IpId)!;
        ip.Fans = fans;
        s.GetCharacter(w.Cast[0].CharacterId)!.Affection = 1000;
        SetWeek(s, 1);
        return (s, w, ip);
    }

    /// <summary>手工挂一份邀约（不翻车、表现固定由签约时掷）。</summary>
    private static CollabDeal Offer(GameState s, IpRecord ip, string kind = "game", string tier = "mid", bool exclusive = false, int flopChance = 0)
    {
        CollabKindDef k = s.Data.Balance.Collab.Kinds.Find(x => x.Id == kind)!;
        CollabTierDef t = s.Data.Balance.Collab.Tiers.Find(x => x.Id == tier)!;
        var offer = new CollabDeal
        {
            Id = s.NextCollabId++,
            IpId = ip.Id,
            Kind = kind,
            Partner = "测试合作方",
            Tier = tier,
            Fee = CollabSystem.Quote(s, ip, k, t, exclusive),
            SharePermille = k.SharePermille,
            Exclusive = exclusive,
            TermWeeks = s.Data.Balance.Collab.TermWeeks,
            ExpiresWeek = s.WeekIndex + s.Data.Balance.Collab.OfferWeeks,
            FlopChance = flopChance,
            FlopFanPermille = k.FlopFanPermille,
        };
        s.CollabOffers.Add(offer);
        return offer;
    }

    /// <summary>刷 seasons 季邀约，返回一共来了几份（每季清空，不签）。</summary>
    private static int CountOffers(GameState s, int seasons)
    {
        int total = 0;
        for (int i = 1; i <= seasons; i++)
        {
            SetWeek(s, i * 13 + 1);
            CollabSystem.Refresh(s);
            total += s.CollabOffers.Count;
            s.CollabOffers.Clear();
        }

        return total;
    }

    [Fact]
    public void Offers_FewPerSeason_ScaleWithRating_OnlyOwnIp()
    {
        (GameState low, _, _) = Airing(fans: 5_000);
        (GameState high, _, _) = Airing(fans: 2_000_000);
        int lowCount = CountOffers(low, 40);
        int highCount = CountOffers(high, 40);
        Assert.True(highCount > lowCount, $"S 级 {highCount} 份应多于 E 级 {lowCount} 份");
        // 一季几份：单个 IP 最多 rollsPerIp 份（没有市场部、没有商务拓展）。
        Assert.True(highCount <= 40 * high.Data.Balance.Collab.RollsPerIp);

        (GameState client, _, IpRecord ip) = Airing(fans: 2_000_000);
        ip.ClientOwned = true;
        Assert.Equal(0, CountOffers(client, 10));
    }

    [Fact]
    public void Offers_SameSeasonRefreshesOnce_AndExpire()
    {
        (GameState s, _, _) = Airing(fans: 2_000_000);
        SetWeek(s, 14);
        CollabSystem.Refresh(s);
        int first = s.CollabOffers.Count;
        CollabSystem.Refresh(s);
        Assert.Equal(first, s.CollabOffers.Count);
        if (first > 0)
        {
            SetWeek(s, s.CollabOffers[0].ExpiresWeek);
            CollabSystem.RunWeek(s);
            Assert.DoesNotContain(s.CollabOffers, o => o.ExpiresWeek <= s.WeekIndex);
        }
    }

    [Fact]
    public void MarketDepartment_AndBizDev_AddRolls_AndQuote()
    {
        (GameState s, _, IpRecord ip) = Airing();
        int baseRolls = CollabSystem.Rolls(s);
        Assert.Equal(s.Data.Balance.Collab.RollsPerIp, baseRolls);

        ScenarioSetup.AddMarketDepartment(s, 6, 90);
        Assert.True(CoverageSystem.Tier(s, CoverageSystem.Market) > 0);
        int withMarket = CollabSystem.Rolls(s);
        Assert.True(withMarket > baseRolls);

        CollabKindDef game = s.Data.Balance.Collab.Kinds.Find(k => k.Id == "game")!;
        CollabTierDef mid = s.Data.Balance.Collab.Tiers.Find(t => t.Id == "mid")!;
        long before = CollabSystem.Quote(s, ip, game, mid, false);
        s.BizDevUntilWeek = s.WeekIndex + 10;
        Assert.Equal(withMarket + s.Data.Balance.Collab.BizDevRolls, CollabSystem.Rolls(s));
        Assert.True(CollabSystem.Quote(s, ip, game, mid, false) > before);
    }

    [Fact]
    public void BizDevPackage_SetsWindow()
    {
        (GameState s, AnimeWork w, _) = Airing();
        ScenarioSetup.AddMarketDepartment(s, 2, 70);
        s.IgnorePackageUnlocks = true;
        Team market = s.Teams.Find(t => CoverageSystem.IsKind(s, t, CoverageSystem.Market))!;
        new StartPackageCommand { TeamId = market.Id, PackageId = "biz-dev", WorkId = 0 }.Apply(s);
        var sim = new Simulation(s);
        for (int i = 0; i < 6 && !CollabSystem.BizDevActive(s); i++)
        {
            sim.AdvanceWeek();
        }

        Assert.True(CollabSystem.BizDevActive(s));
        Assert.True(s.BizDevUntilWeek >= s.WeekIndex + 40);
    }

    [Fact]
    public void Quote_Boost_OnlyAdds()
    {
        (GameState s, AnimeWork w, IpRecord ip) = Airing();
        CollabKindDef game = s.Data.Balance.Collab.Kinds.Find(k => k.Id == "game")!;
        int popular = CollabSystem.Boost(s, ip, game);
        s.GetCharacter(w.Cast[0].CharacterId)!.Affection = 0;
        foreach (Character c in IpSystem.CharactersOf(s, ip.Id))
        {
            c.Affection = 0;
            c.Attention = 0;
        }

        int plain = CollabSystem.Boost(s, ip, game);
        Assert.True(popular > plain);
        Assert.True(plain >= 0);
        Assert.True(popular <= s.Data.Balance.Collab.MaxBoostPermille);
    }

    [Fact]
    public void Accept_PaysFee_SharesEachPeriod_EndsAtTerm()
    {
        (GameState s, _, IpRecord ip) = Airing();
        CollabDeal offer = Offer(s, ip);
        long funds = s.Funds;
        new AcceptCollabOfferCommand { OfferId = offer.Id }.Apply(s);
        Assert.Equal(funds + offer.Fee, s.Funds);
        Assert.Empty(s.CollabOffers);
        CollabDeal deal = Assert.Single(s.CollabDeals);
        Assert.True(deal.Active);

        int signed = deal.SignedWeek;
        for (int w = signed + 1; w <= signed + deal.TermWeeks; w++)
        {
            SetWeek(s, w);
            CollabSystem.RunWeek(s);
        }

        Assert.True(deal.Ended);
        Assert.True(deal.ShareRevenue > 0);
        Assert.Contains(s.PendingEvents, e => e is CollabEndedEvent);
        int periods = 0;
        foreach (var e in s.PendingEvents)
        {
            periods += e is CollabShareEvent ? 1 : 0;
        }

        Assert.Equal(deal.TermWeeks / s.Data.Balance.Collab.ShareEveryWeeks, periods);
    }

    [Fact]
    public void Flop_LosesFans_Bounded_NeverCostsMoney()
    {
        (GameState s, _, IpRecord ip) = Airing(fans: 100_000);
        CollabDeal offer = Offer(s, ip, flopChance: 1000);
        offer.FlopFanPermille = 1000; // 句子把掉粉加到顶也只掉 maxFanLossPermille
        long funds = s.Funds;
        new AcceptCollabOfferCommand { OfferId = offer.Id }.Apply(s);
        CollabDeal deal = s.CollabDeals[0];
        Assert.True(deal.FlopWeek > deal.SignedWeek);
        for (int w = deal.SignedWeek + 1; w <= deal.EndWeek; w++)
        {
            SetWeek(s, w);
            long before = s.Funds;
            CollabSystem.RunWeek(s);
            Assert.True(s.Funds >= before); // 合作从不扣钱
        }

        Assert.True(deal.Flopped);
        Assert.Equal(100_000 * s.Data.Balance.Collab.MaxFanLossPermille / 1000, deal.FansLost);
        Assert.Equal(100_000 - deal.FansLost, ip.Fans);
        Assert.True(s.Funds >= funds + deal.Fee);
    }

    [Fact]
    public void Flop_CutsLaterShares()
    {
        (GameState s, _, IpRecord ip) = Airing();
        CollabDeal offer = Offer(s, ip);
        new AcceptCollabOfferCommand { OfferId = offer.Id }.Apply(s);
        CollabDeal deal = s.CollabDeals[0];
        long normal = CollabSystem.PeriodShare(s, deal, ip);
        deal.Flopped = true;
        Assert.Equal(normal * s.Data.Balance.Collab.FlopSharePermille / 1000, CollabSystem.PeriodShare(s, deal, ip));
        deal.Flopped = false;
        deal.ShareBasisPermille = 0; // 「分成按净利润计算」：拿不到分成
        Assert.Equal(0, CollabSystem.PeriodShare(s, deal, ip));
    }

    [Fact]
    public void Exclusive_BlocksSameKind()
    {
        (GameState s, _, IpRecord ip) = Airing();
        CollabDeal exclusive = Offer(s, ip, exclusive: true);
        CollabDeal rival = Offer(s, ip);
        CollabDeal other = Offer(s, ip, kind: "cafe");
        new AcceptCollabOfferCommand { OfferId = exclusive.Id }.Apply(s);
        Assert.NotNull(CollabSystem.ValidateAccept(s, rival.Id));
        Assert.Null(CollabSystem.ValidateAccept(s, other.Id));
        Assert.True(CollabSystem.ExclusiveHeld(s, ip.Id, "game"));
    }

    [Fact]
    public void OverSigning_LosesFans()
    {
        (GameState s, _, IpRecord ip) = Airing(fans: 100_000);
        int cap = s.Data.Balance.Collab.MaxActivePerIp;
        for (int i = 0; i < cap; i++)
        {
            new AcceptCollabOfferCommand { OfferId = Offer(s, ip, kind: "novel").Id }.Apply(s);
        }

        Assert.Equal(100_000, ip.Fans);
        new AcceptCollabOfferCommand { OfferId = Offer(s, ip, kind: "novel").Id }.Apply(s);
        Assert.Equal(100_000 - 100_000 * s.Data.Balance.Collab.OverSignFanPermille / 1000, ip.Fans);
    }

    [Fact]
    public void Tourism_GainsFans()
    {
        (GameState s, _, IpRecord ip) = Airing(fans: 100_000);
        CollabDeal offer = Offer(s, ip, kind: "tourism");
        new AcceptCollabOfferCommand { OfferId = offer.Id }.Apply(s);
        SetWeek(s, s.CollabDeals[0].SignedWeek + s.Data.Balance.Collab.ShareEveryWeeks);
        CollabSystem.RunWeek(s);
        Assert.True(ip.Fans > 100_000);
        Assert.True(s.CollabDeals[0].FansGained > 0);
    }

    [Fact]
    public void Heat_AiringHighest_DecaysAfterEnd()
    {
        (GameState s, AnimeWork w, IpRecord ip) = Airing();
        CollabBalanceDef b = s.Data.Balance.Collab;
        Assert.Equal(b.HeatAiring, CollabSystem.Heat(s, ip));
        w.Evaluated = true;
        int end = w.AirStartWeekIndex + w.Episodes.FindAll(e => e.EpisodeNo > 0).Count;
        SetWeek(s, end + 1);
        Assert.Equal(b.HeatFresh, CollabSystem.Heat(s, ip));
        SetWeek(s, end + 1000);
        Assert.Equal(b.HeatFloor, CollabSystem.Heat(s, ip));
    }

    [Fact]
    public void Decline_RemovesOffer()
    {
        (GameState s, _, IpRecord ip) = Airing();
        CollabDeal offer = Offer(s, ip);
        new DeclineCollabOfferCommand { OfferId = offer.Id }.Apply(s);
        Assert.Empty(s.CollabOffers);
        Assert.Empty(s.CollabDeals);
    }

    [Fact]
    public void Snapshot_RoundTrips()
    {
        (GameState s, _, IpRecord ip) = Airing();
        new AcceptCollabOfferCommand { OfferId = Offer(s, ip).Id }.Apply(s);
        Offer(s, ip, kind: "cafe");
        s.BizDevUntilWeek = 40;
        s.CollabSeason = 3;
        GameState back = GameState.Restore(s.Capture(), s.Data);
        Assert.Single(back.CollabDeals);
        Assert.Single(back.CollabOffers);
        Assert.Equal(s.CollabDeals[0].Fee, back.CollabDeals[0].Fee);
        Assert.Equal(s.CollabDeals[0].Performance, back.CollabDeals[0].Performance);
        Assert.Equal(40, back.BizDevUntilWeek);
        Assert.Equal(3, back.CollabSeason);
        Assert.Equal(s.NextCollabId, back.NextCollabId);
    }
}
