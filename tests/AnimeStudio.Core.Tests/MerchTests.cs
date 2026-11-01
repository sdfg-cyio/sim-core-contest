using System.Linq;
using AnimeStudio.Core.Data;
using AnimeStudio.Core.Model;
using AnimeStudio.Core.Sim;
using Xunit;

namespace AnimeStudio.Core.Tests;

/// <summary>v0.41 市场部 + 周边（新部门设计.md 第四、五节）：覆盖率、五档、适配记录、预估区间、开线 / 锁定 / 钱包分摊、删掉完结收入的角色项。</summary>
public class MerchTests
{
    /// <summary>标准团队 + 一部已开播的作品（IP 已建，动画粉丝 5 万，首话 / 当前 10 万人），纪子人气 1000。market = 市场部人数（0 = 没有市场部）。</summary>
    private static (GameState State, AnimeWork Work, Character Lead) Aired(int market = 2, int skill = 60)
    {
        var s = new GameState(2003, 42, TestEnv.LoadRealData());
        ScenarioSetup.AddStandardTeam(s);
        AnimeWork w = ScenarioSetup.CreateSeason(s, "周边测试", 8);
        IpSystem.EnsureIps(s);
        w.AirStartWeekIndex = 1;
        w.PremiereViewers = 100_000;
        w.Viewers = 100_000;
        s.GetIp(w.IpId)!.Fans = 50_000;
        Character lead = s.GetCharacter(w.Cast[0].CharacterId)!;
        lead.Affection = 1000;
        if (market > 0)
        {
            ScenarioSetup.AddMarketDepartment(s, market, skill);
        }
        else
        {
            s.IgnorePackageUnlocks = true;
        }

        return (s, w, lead);
    }

    private static OpenMerchLineCommand Goods(GameState s, AnimeWork w, int characterId, int quantity = 5000, int price = 0) => new()
    {
        IpId = w.IpId,
        Kind = "goods",
        Target = MerchTargets.Character,
        CharacterIds = new[] { characterId },
        Quantity = quantity,
        Price = price > 0 ? price : MerchSystem.ReferencePrice(s, s.Data.GetMerchKind("goods")!),
    };

    [Fact]
    public void Market_Coverage_UsesHeadcountAndShare()
    {
        (GameState s, AnimeWork _, Character _) = Aired(market: 1, skill: 60);
        // 员工总数 × 10 是分母；一名读数 60 的市场贡献 40。
        int expected = 40 * 1000 / (s.Employees.Count * s.Data.Balance.Coverage.MarketShare);
        Assert.Equal(expected, CoverageSystem.Permille(s, CoverageSystem.Market));
        Assert.True(CoverageSystem.Permille(s, CoverageSystem.Hr) == 0);
    }

    [Fact]
    public void Merch_RequiresMarketDepartment_AndOwnIp()
    {
        (GameState none, AnimeWork w0, Character c0) = Aired(market: 0);
        Assert.Contains("市场部", MerchSystem.ValidateOpen(none, Goods(none, w0, c0.Id).Draft(), 5000));

        (GameState s, AnimeWork w, Character c) = Aired();
        Assert.Null(MerchSystem.ValidateOpen(s, Goods(s, w, c.Id).Draft(), 5000));

        // 承包作品的 IP 归委托方。
        s.GetIp(w.IpId)!.ClientOwned = true;
        Assert.Contains("委托方", MerchSystem.ValidateOpen(s, Goods(s, w, c.Id).Draft(), 5000));
        s.GetIp(w.IpId)!.ClientOwned = false;
        w.Commission = new Commission();
        Assert.NotNull(MerchSystem.ValidateOpen(s, Goods(s, w, c.Id).Draft(), 5000));
    }

    [Fact]
    public void Merch_LineCap_AndPriceRange_AndTargets()
    {
        (GameState s, AnimeWork w, Character c) = Aired(market: 1);
        MerchKindDef goods = s.Data.GetMerchKind("goods")!;
        (int min, int max) = MerchSystem.PriceRange(s, goods);
        Assert.NotNull(MerchSystem.ValidateOpen(s, Goods(s, w, c.Id, price: min - 1).Draft(), 100));
        Assert.NotNull(MerchSystem.ValidateOpen(s, Goods(s, w, c.Id, price: max + 1).Draft(), 100));

        // 手办不能印题材；唱片要底本。
        var figure = new OpenMerchLineCommand { IpId = w.IpId, Kind = "figure", Target = MerchTargets.Element, ElementId = w.ElementIds[0], Price = 15000 };
        Assert.Contains("不能印", MerchSystem.ValidateOpen(s, figure.Draft(), 10));
        var record = new OpenMerchLineCommand { IpId = w.IpId, Kind = "record", Target = MerchTargets.Work, Price = 3000 };
        Assert.Contains("底本", MerchSystem.ValidateOpen(s, record.Draft(), 10));

        // 1 名市场 → 2 条线。
        Goods(s, w, c.Id, 100).Apply(s);
        Goods(s, w, w.Cast[1].CharacterId, 100).Apply(s);
        Assert.Contains("满了", MerchSystem.ValidateOpen(s, Goods(s, w, w.Cast[2].CharacterId, 100).Draft(), 100));
    }

    [Fact]
    public void Merch_Open_PaysUpFront_LocksThenAllowsChange()
    {
        (GameState s, AnimeWork w, Character c) = Aired();
        MerchKindDef goods = s.Data.GetMerchKind("goods")!;
        long before = s.Funds;
        Goods(s, w, c.Id, 5000).Apply(s);
        MerchLine line = s.MerchLines.Single();
        Assert.Equal(MerchSystem.OpenCost(s, goods, 5000), before - s.Funds);
        Assert.Equal(line.Cost, before - s.Funds);

        Assert.Contains("锁定", MerchSystem.ValidateChange(s, line.Id, 100, 0));
        var sim = new Simulation(s);
        for (int i = 0; i < s.Data.Balance.Merch.LockWeeks; i++)
        {
            sim.AdvanceWeek();
            s.PendingEvents.Clear();
            while (s.PendingDecisions.Count > 0)
            {
                sim.ApplyCommand(new ResolveDeadlineCommand { DecisionId = s.PendingDecisions[0].Id, Option = DropOption.Delay });
            }
        }

        Assert.Null(MerchSystem.ValidateChange(s, line.Id, 100, 0));
        int produced = line.Produced;
        new ChangeMerchLineCommand { LineId = line.Id, AddQuantity = 100 }.Apply(s);
        Assert.Equal(produced + 100, line.Produced);
        Assert.Contains("锁定", MerchSystem.ValidateChange(s, line.Id, 100, 0)); // 改完再锁一期

        new CloseMerchLineCommand { LineId = line.Id }.Apply(s);
        Assert.True(line.Closed);
        Assert.Empty(MerchSystem.OpenLines(s));
    }

    [Fact]
    public void Merch_WeeklySales_DecayAndCapByStock_RevenueInWan()
    {
        (GameState s, AnimeWork w, Character c) = Aired();
        Goods(s, w, c.Id, 30_000).Apply(s);
        MerchLine line = s.MerchLines.Single();
        long demand = MerchSystem.Demand(s, line);
        Assert.True(demand > 1000, $"需求 {demand}");

        long funds = s.Funds;
        MerchSystem.RunWeek(s);
        int first = line.Sold;
        Assert.Equal((int)(demand * s.Data.Balance.Merch.WeeklyPacePermille / 1000), first);
        Assert.Equal(((long)first * line.Price + 0) / 10_000, line.Revenue);
        Assert.Equal(funds + line.Revenue, s.Funds);
        Assert.Contains(s.PendingEvents, e => e is MerchSalesEvent m && m.Units == first);

        MerchSystem.RunWeek(s);
        Assert.True(line.Sold - first < first, "第二周卖得比第一周少（买过的人不再买）");

        // 库存只有 10 件：卖光就停，发断货事件。
        (GameState t, AnimeWork w2, Character c2) = Aired();
        Goods(t, w2, c2.Id, 10).Apply(t);
        MerchSystem.RunWeek(t);
        Assert.Equal(10, t.MerchLines.Single().Sold);
        Assert.Contains(t.PendingEvents, e => e is MerchSoldOutEvent);
        MerchSystem.RunWeek(t);
        Assert.Equal(10, t.MerchLines.Single().Sold);
    }

    [Fact]
    public void Merch_ClosingAndReopening_DoesNotRegrowBuyers()
    {
        (GameState s, AnimeWork w, Character c) = Aired();
        Goods(s, w, c.Id, 30_000).Apply(s);
        for (int i = 0; i < 5; i++)
        {
            MerchSystem.RunWeek(s);
        }

        MerchLine first = s.MerchLines.Single();
        long left = MerchSystem.Demand(s, first) - first.Sold;
        new CloseMerchLineCommand { LineId = first.Id }.Apply(s);
        Goods(s, w, c.Id, 30_000).Apply(s);
        MerchLine second = s.MerchLines.Last();
        MerchSystem.RunWeek(s);
        Assert.Equal(left * s.Data.Balance.Merch.WeeklyPacePermille / 1000, second.Sold);
    }

    [Fact]
    public void Merch_Wallet_ThreeLayers_StackingIsWorseThanSpreading()
    {
        (GameState s, AnimeWork w, Character c) = Aired(market: 3);
        MerchBalanceDef b = s.Data.Balance.Merch;
        Goods(s, w, c.Id, 100).Apply(s);
        MerchLine existing = s.MerchLines.Single();

        MerchLine sameTarget = Goods(s, w, c.Id).Draft();
        MerchLine sameKind = Goods(s, w, w.Cast[1].CharacterId).Draft();
        var otherKind = new OpenMerchLineCommand { IpId = w.IpId, Kind = "figure", Target = MerchTargets.Character, CharacterIds = new[] { c.Id }, Price = 15000 }.Draft();
        Assert.Equal(1000 + b.OverlapSameTarget, MerchSystem.Wallet(s, sameTarget));
        Assert.Equal(1000 + b.OverlapSameKind, MerchSystem.Wallet(s, sameKind));
        Assert.Equal(1000 + b.OverlapOtherKind, MerchSystem.Wallet(s, otherKind));
        Assert.True(b.OverlapSameTarget > b.OverlapSameKind && b.OverlapSameKind > b.OverlapOtherKind);

        // 堆线：同一角色再开一条谷子，两条线加起来的需求比只开一条还少（买家不变，钱包被摊薄）。
        long single = MerchSystem.Demand(s, existing);
        Goods(s, w, c.Id, 100).Apply(s);
        long stacked = MerchSystem.Demand(s, existing);
        Assert.True(stacked < single, $"{stacked} < {single}");
    }

    [Fact]
    public void Merch_PriceElasticity_GoodsMostSensitive_FigureLeast()
    {
        GameData data = TestEnv.LoadRealData();
        MerchKindDef goods = data.GetMerchKind("goods")!;
        MerchKindDef figure = data.GetMerchKind("figure")!;
        MerchKindDef toy = data.GetMerchKind("toy")!;
        Assert.Equal(1000, MerchSystem.PriceFactor(goods, 1000, 1000));
        Assert.Equal(250, MerchSystem.PriceFactor(goods, 1000, 2000)); // 弹性 2：价格翻倍，卖出 1/4
        Assert.Equal(500, MerchSystem.PriceFactor(toy, 1000, 2000));
        Assert.InRange(MerchSystem.PriceFactor(figure, 1000, 2000), 700, 710); // 1/√2
        Assert.Equal(4000, MerchSystem.PriceFactor(goods, 1000, 500));
    }

    [Fact]
    public void Merch_Era_GoodsLowRecordHigh_ConvergeBy2013()
    {
        var s = new GameState(2003, 1, TestEnv.LoadRealData());
        MerchKindDef goods = s.Data.GetMerchKind("goods")!;
        MerchKindDef record = s.Data.GetMerchKind("record")!;
        MerchKindDef figure = s.Data.GetMerchKind("figure")!;
        Assert.Equal(goods.EraStart, MerchSystem.EraPermille(s, goods));
        Assert.Equal(record.EraStart, MerchSystem.EraPermille(s, record));
        Assert.Equal(1000, MerchSystem.EraPermille(s, figure));
        var late = new GameState(2013, 1, TestEnv.LoadRealData());
        Assert.Equal(1000, MerchSystem.EraPermille(late, goods));
        Assert.Equal(1000, MerchSystem.EraPermille(late, record));
    }

    [Fact]
    public void Merch_GenreBonus_SuitableKindAndPrint()
    {
        (GameState s, AnimeWork w, Character c) = Aired();
        IpRecord ip = s.GetIp(w.IpId)!;
        MerchBalanceDef b = s.Data.Balance.Merch;
        // 校园日常：适合谷子、印人物。
        Assert.Equal("core:jk", ip.ElementIds[0]);
        Assert.Equal(b.SuitableBonus + b.PrintBonus, MerchSystem.GenreBonus(s, ip, s.Data.GetMerchKind("goods")!, Goods(s, w, c.Id).Draft()));
        var figure = new OpenMerchLineCommand { IpId = w.IpId, Kind = "figure", Target = MerchTargets.Character, CharacterIds = new[] { c.Id } }.Draft();
        Assert.Equal(b.PrintBonus, MerchSystem.GenreBonus(s, ip, s.Data.GetMerchKind("figure")!, figure));
        var toy = new OpenMerchLineCommand { IpId = w.IpId, Kind = "toy", Target = MerchTargets.Element, ElementId = "core:jk" }.Draft();
        Assert.Equal(0, MerchSystem.GenreBonus(s, ip, s.Data.GetMerchKind("toy")!, toy)); // 对不上不打折
    }

    [Fact]
    public void Merch_PairCp_AndCharacterSongRecordBonus()
    {
        (GameState s, AnimeWork w, Character c) = Aired();
        IpRecord ip = s.GetIp(w.IpId)!;
        int partner = w.Cast[1].CharacterId;
        MerchKindDef publish = s.Data.GetMerchKind("publish")!;
        var pair = new OpenMerchLineCommand { IpId = w.IpId, Kind = "figure", Target = MerchTargets.Pair, CharacterIds = new[] { c.Id, partner } }.Draft();
        int plain = MerchSystem.Attraction(s, ip, s.Data.GetMerchKind("figure")!, pair);
        ip.OfficialCpA = System.Math.Min(c.Id, partner);
        ip.OfficialCpB = System.Math.Max(c.Id, partner);
        Assert.Equal(plain + s.Data.Balance.Merch.PairCpBonus, MerchSystem.Attraction(s, ip, s.Data.GetMerchKind("figure")!, pair));

        // 唱片：读底本作品的声音质量；角色歌（merchRecord）让演员表里有他的唱片线吸引力更高。
        foreach (Episode e in w.Episodes.Where(e => e.EpisodeNo > 0).Take(2))
        {
            e.DeliveryStatus = DeliveryStatus.Aired;
            e.Quality.Clear();
            e.Quality.AddRange(new[] { 70, 70, 70, 70, 70 });
        }

        MerchKindDef record = s.Data.GetMerchKind("record")!;
        var disc = new OpenMerchLineCommand { IpId = w.IpId, Kind = "record", Target = MerchTargets.Work, BaseWorkId = w.Id }.Draft();
        Assert.Equal(1000, MerchSystem.Attraction(s, ip, record, disc));
        c.RecordBonus = 150;
        Assert.Equal(1150, MerchSystem.Attraction(s, ip, record, disc));
        Assert.Equal(Dimensions.Script, publish.BaseDimension); // 出版读剧本质量
    }

    [Fact]
    public void MerchRecordEffect_AddsToCharacter()
    {
        GameData data = TestEnv.LoadRealData();
        PackageDef song = data.GetPackage("character-song")!;
        Assert.Contains("merchRecord:150", song.Effects);
    }

    [Fact]
    public void CompletionRevenue_NoLongerHasCharacterTerm()
    {
        // 同一部作品，主角人气 0 和 10 万，完结 BD / 商品收入一样（角色那一项由周边接手）。
        long Revenue(int popularity)
        {
            (GameState s, AnimeWork w, Character c) = Aired(market: 0);
            c.Affection = popularity;
            w.Evaluation = 70;
            w.CoreFans = 20_000;
            EconomySystem.OnWorkEvaluated(s, w);
            return w.AftermarketRevenue;
        }

        Assert.Equal(Revenue(0), Revenue(100_000));
    }

    [Fact]
    public void Market_EstimateRange_NarrowsWithCoverage_TruthInside()
    {
        (GameState none, AnimeWork _, Character _) = Aired(market: 0);
        (GameState full, AnimeWork _, Character _) = Aired(market: 6, skill: 90);
        Assert.Equal(1000, CoverageSystem.Permille(full, CoverageSystem.Market));
        Assert.Equal(none.Data.Balance.Coverage.EstimateHalfWidth[0], MarketSystem.HalfWidth(none));
        Assert.Equal(full.Data.Balance.Coverage.EstimateHalfWidth[1], MarketSystem.HalfWidth(full));
        for (long key = 1; key < 50; key++)
        {
            (long a, long b) = MarketSystem.Range(none, 100_000, key);
            (long c, long d) = MarketSystem.Range(full, 100_000, key);
            Assert.InRange(100_000, a, b);
            Assert.InRange(100_000, c, d);
            Assert.True(d - c < b - a);
        }
    }

    [Fact]
    public void Market_Tiers_PairingMarkAndHiddenTrend()
    {
        (GameState s, AnimeWork _, Character _) = Aired(market: 0);
        PairingDef good = s.Data.Pairings.First(p => p.Kind == PairingKinds.Genre && p.Tier >= 4);
        string[] combo = { good.A, good.B };
        Assert.Equal(string.Empty, MarketSystem.PairingMark(s, combo));

        (GameState mid, AnimeWork _, Character _) = Aired(market: 6, skill: 90);
        Assert.Equal("匹配 +2", MarketSystem.PairingMark(mid, combo));
        Assert.True(MarketSystem.HiddenTrendVisible(mid));
    }

    [Fact]
    public void Adaptation_RecordsAtTier1_KeptWhenCoverageDrops()
    {
        (GameState s, AnimeWork w, Character _) = Aired(market: 6, skill: 90);
        w.Evaluation = 66;
        MarketSystem.OnWorkEvaluated(s, w);
        Assert.Contains(s.AdaptationRecords, r => r.Kind == AdaptationKinds.GenreGenre && r.A == "core:jk" && r.B == "core:dinosaur");
        Assert.Contains(s.AdaptationRecords, r => r.Kind == AdaptationKinds.GenreSlot);
        Assert.NotEmpty(MarketSystem.Lookup(s, w.ElementIds, w.SlotId, w.Relation));
        int count = s.AdaptationRecords.Count;

        // 市场部的人都走了：记录不丢，但不再新增。
        s.Employees.RemoveAll(e => CoverageSystem.IsKind(s, s.GetTeam(e.TeamId), CoverageSystem.Market));
        Assert.False(MarketSystem.RecordsAdaptation(s));
        AnimeWork other = ScenarioSetup.CreateSeason(s, "第二部", 8);
        other.ElementIds.Clear();
        other.ElementIds.AddRange(new[] { "core:mecha", "core:space" });
        other.Evaluation = 80;
        MarketSystem.OnWorkEvaluated(s, other);
        Assert.Equal(count, s.AdaptationRecords.Count);
        Assert.NotEmpty(MarketSystem.Lookup(s, w.ElementIds, w.SlotId, w.Relation));
    }

    [Fact]
    public void Merch_Snapshot_RoundTrip()
    {
        (GameState s, AnimeWork w, Character c) = Aired();
        Goods(s, w, c.Id, 500).Apply(s);
        MerchSystem.RunWeek(s);
        s.AdaptationRecords.Add(new AdaptationRecord { Kind = AdaptationKinds.GenreSlot, A = "core:jk", B = "late-night", WorkId = w.Id, Evaluation = 60 });
        GameState copy = ForecastSystem.Clone(s);
        MerchLine a = s.MerchLines.Single();
        MerchLine b = copy.MerchLines.Single();
        Assert.Equal(a.Sold, b.Sold);
        Assert.Equal(a.Revenue, b.Revenue);
        Assert.Equal(a.YenCarry, b.YenCarry);
        Assert.Equal(a.CharacterIds, b.CharacterIds);
        Assert.Equal(s.NextMerchLineId, copy.NextMerchLineId);
        Assert.Single(copy.AdaptationRecords);
    }
}
