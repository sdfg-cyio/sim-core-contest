using System.Collections.Generic;
using System.IO;
using System.Linq;
using AnimeStudio.Core.Data;
using AnimeStudio.Core.Model;
using AnimeStudio.Core.Sim;
using Newtonsoft.Json;
using Xunit;

namespace AnimeStudio.Core.Tests;

/// <summary>
/// v0.27.2 潮流与题材熟练度：熟练度三档（立项 1 档、按制作周数升档、不掉档）、开局擅长题材、
/// 年度潮流（显性 / 隐性一样、冷淡）、季初导视、饱和只放大偏离、霸权与重塑潮流、播出期重叠、发行表、存档迁移。
/// </summary>
public class FashionTests
{
    private static GameState Mid(ulong seed = 21, string? specialty = null) =>
        NewGame.Create(TestEnv.LoadRealData(), seed, 2003, StartType.Mid, specialty);

    private static string Id(string element) => ContentIds.Qualify(element);

    /// <summary>把局面挪到第 week 周（快照改周号再读回；业界、潮流原样带过去，霸权还没结算过）。</summary>
    private static GameState AtWeek(GameState s, int week)
    {
        GameSnapshot snapshot = s.Capture();
        snapshot.WeekIndex = week;
        snapshot.Market!.LastHegemonSeason = -1;
        return GameState.Restore(snapshot, s.Data);
    }

    // ---- 熟练度 ----

    [Fact]
    public void Mastery_FirstWorkIsTier1_ThenRisesByProductionWeeks_NeverDrops()
    {
        GameState s = Mid();
        GenreMasteryDef def = s.Data.Balance.GenreMastery;
        Assert.Equal(0, GenreMasterySystem.Tier(s, Id("jk")));

        AnimeWork work = ScenarioSetup.CreateSeason(s, "测试", 10); // JK × 恐龙
        Assert.Equal(1, GenreMasterySystem.Tier(s, Id("jk")));      // 立项即 1 档
        Assert.Equal(1, GenreMasterySystem.Tier(s, Id("dinosaur")));

        GenreMasterySystem.RunWeek(s);
        Assert.Equal(def.MainPointsPerWeek, GenreMasterySystem.Find(s.GenreMastery, Id("jk"))!.Points);
        Assert.Equal(def.SubPointsPerWeek, GenreMasterySystem.Find(s.GenreMastery, Id("dinosaur"))!.Points);

        GenreMasterySystem.Find(s.GenreMastery, Id("jk"))!.Points = def.Thresholds[0];
        Assert.Equal(2, GenreMasterySystem.Tier(s, Id("jk")));
        GenreMasterySystem.Find(s.GenreMastery, Id("jk"))!.Points = def.Thresholds[1];
        Assert.Equal(3, GenreMasterySystem.Tier(s, Id("jk")));

        // 不掉档：作品做完（没有在制的话）以后点数不变。
        foreach (Episode e in work.Episodes)
        {
            e.DeliveryStatus = DeliveryStatus.Aired;
        }

        GenreMasterySystem.RunWeek(s);
        Assert.Equal(3, GenreMasterySystem.Tier(s, Id("jk")));
        Assert.Equal(def.Thresholds[1], GenreMasterySystem.Find(s.GenreMastery, Id("jk"))!.Points);
    }

    [Fact]
    public void Specialty_GivesTier1_OnlyOnceBeforeAnyWork()
    {
        GameState s = Mid(specialty: "mecha");
        Assert.Equal(Id("mecha"), s.SpecialtyGenre);
        Assert.Equal(1, GenreMasterySystem.Tier(s, Id("mecha")));
        Assert.NotNull(GenreMasterySystem.SetSpecialty(s, "jk")); // 选过了

        GameState t = Mid();
        ScenarioSetup.CreateSeason(t, "测试", 10);
        Assert.NotNull(GenreMasterySystem.SetSpecialty(t, "mecha")); // 已经有作品
        Assert.NotNull(GenreMasterySystem.SetSpecialty(Mid(), "no-such-genre"));
    }

    [Fact]
    public void Mastery_RaisesSkill_AndNarrowsNoise_MainFull_SubHalf()
    {
        GameState s = Mid();
        GenreMasteryDef def = s.Data.Balance.GenreMastery;
        AnimeWork work = ScenarioSetup.CreateSeason(s, "测试", 10);
        Assert.Equal(def.SkillBonus[0] + def.SkillBonus[0] * def.SubEffectPermille / 1000, GenreMasterySystem.SkillBonus(s, work));
        Assert.True(GenreMasterySystem.NoisePermille(s, work) < def.NoisePermille[0]); // 副题材再收一点

        GenreMasterySystem.Ensure(s.GenreMastery, Id("jk")).Points = def.Thresholds[1];
        Assert.True(GenreMasterySystem.SkillBonus(s, work) >= def.SkillBonus[2]);
        Assert.True(GenreMasterySystem.NoisePermille(s, work) <= def.NoisePermille[2]);
    }

    [Fact]
    public void Rivals_HaveMastery_AndRelations()
    {
        GameState s = Mid();
        List<RivalStudio> open = s.Market!.Studios.Where(st => !st.Closed).ToList();
        Assert.All(open, st => Assert.NotEmpty(st.Mastery));
        Assert.All(open, st => Assert.NotEmpty(st.Relations));
        // 老牌（成立 ≥ veteranYears 年）最擅长的题材 3 档。
        RivalStudio veteran = open.First(st => 2003 - st.FoundedYear >= s.Data.Rivals.Fashion.VeteranYears);
        Assert.Contains(veteran.Mastery, m => GenreMasterySystem.Tier(s, veteran, m.ElementId) == 3);
        Assert.All(s.Market.Works.Where(w => w.SequelOf == 0), w => Assert.Contains(w.Relation, RelationIds.All));
    }

    // ---- 潮流 ----

    [Fact]
    public void Fashion_RolledAtStart_FourDistinct_AndRerolledEachYear_WithoutRepeats()
    {
        GameState s = Mid();
        Fashion f = s.Market!.Fashion!;
        Assert.Equal(2003, f.Year);
        Assert.Equal(4, new[] { f.Explicit, f.Hidden, f.Cold, f.Relation }.Distinct().Count());
        Assert.NotEqual(RelationIds.Ensemble, f.Relation);

        var sim = new Simulation(s);
        for (int i = 0; i < GameClock.WeeksPerYear; i++)
        {
            sim.AdvanceWeek();
            s.PendingEvents.Clear();
        }

        Fashion next = s.Market.Fashion!;
        Assert.Equal(2004, next.Year);
        Assert.NotEqual(f.Explicit, next.Explicit); // 去年当过潮流的不抽
        Assert.NotEqual(f.Hidden, next.Hidden);
        Assert.NotEqual(f.Explicit, next.Hidden);
        Assert.Contains(s.Market.News, n => n.Text.Contains("真正的风口"));
        Assert.Equal(f.Explicit, next.PrevExplicit); // v0.27.3：记下去年的潮流（年初余热）
        Assert.Equal(f.Hidden, next.PrevHidden);
    }

    [Fact]
    public void Fashion_Lingers_IntoNewYear_FadingLinearly()
    {
        GameState s = Mid();
        FashionDef def = s.Data.Rivals.Fashion;
        Fashion f = s.Market!.Fashion!;
        string old = s.Data.Elements.First(e => e.Id != f.Explicit && e.Id != f.Hidden && e.Id != f.Cold).Id;
        f.PrevExplicit = old;

        Assert.Equal(def.LingerStart, FashionSystem.TrendStrength(s, old, out bool lingering)); // 第 0 周：起始强度
        Assert.True(lingering);
        Assert.Equal(1000, FashionSystem.TrendStrength(s, f.Explicit, out bool current));
        Assert.False(current);
        Assert.Equal(def.TrendHype * def.LingerStart / 1000, FashionSystem.ElementHype(s, new[] { old }, current: false));
        Assert.Equal(0, FashionSystem.ElementHype(s, new[] { old }, current: true));

        GameState half = AtWeek(s, def.LingerWeeks / 2);
        Assert.Equal(def.LingerStart / 2, FashionSystem.TrendStrength(half, old, out _));
        GameState gone = AtWeek(s, def.LingerWeeks);
        Assert.Equal(0, FashionSystem.TrendStrength(gone, old, out _));

        // 余热进期待因子（单列「去年潮流余热」）。
        var work = new AnimeWork { Id = 500, AirStartWeekIndex = 5 };
        work.ElementIds.Add(old);
        Assert.Contains(HeatSystem.HypeFactors(s, work), x => x.Id == ScoreFactorIds.FashionLinger && x.Value > 0);
    }

    [Fact]
    public void Fashion_WidensAudiencePool_FrozenAtPremiere()
    {
        GameState s = Mid();
        FashionDef def = s.Data.Rivals.Fashion;
        Fashion f = s.Market!.Fashion!;
        AnimeWork work = ScenarioSetup.CreateSeason(s, "测试", 10);
        work.ElementIds.Clear();
        work.ElementIds.Add(f.Explicit);
        long trend = DemographicSystem.PoolOf(s, work, revealed: false);
        Assert.Equal(def.TrendPool, FashionSystem.PoolBonus(s, work));

        f.Explicit = s.Data.Elements.First(e => e.Id != work.ElementIds[0] && e.Id != f.Hidden && e.Id != f.Cold).Id;
        long plain = DemographicSystem.PoolOf(s, work, revealed: false);
        Assert.True(trend * 1000 >= plain * (1000 + def.TrendPool) - plain * 5, $"{trend} vs {plain}"); // 每个人群 +trendPool‰（取整误差）

        // 开播后读开播那一刻的值，潮流变了也不变。
        work.Hype = 1000;
        work.FashionPoolPermille = def.TrendPool;
        Assert.Equal(def.TrendPool, FashionSystem.PoolBonus(s, work));
    }

    [Fact]
    public void Fashion_ExplicitAndHiddenSame_ColdNegative_SubHalf()
    {
        GameState s = Mid();
        Fashion f = s.Market!.Fashion!;
        FashionDef def = s.Data.Rivals.Fashion;
        Assert.Equal(def.TrendHype, FashionSystem.ElementHype(s, new[] { f.Explicit }));
        Assert.Equal(def.TrendHype, FashionSystem.ElementHype(s, new[] { f.Hidden }));
        Assert.Equal(-def.ColdHype, FashionSystem.ElementHype(s, new[] { f.Cold }));
        string other = s.Data.Elements.First(e => e.Id != f.Explicit && e.Id != f.Hidden && e.Id != f.Cold).Id;
        Assert.Equal(def.TrendHype * def.SubPermille / 1000, FashionSystem.ElementHype(s, new[] { other, f.Hidden }));
        Assert.Equal("潮", CompetitionSystem.TrendMark(s, f.Explicit));
        Assert.Equal("冷", CompetitionSystem.TrendMark(s, f.Cold));
        Assert.NotEqual("潮", CompetitionSystem.TrendMark(s, f.Hidden)); // 隐性不显示
    }

    [Fact]
    public void Hype_HasFashion_AndSeasonStartOnlyAtCourStart()
    {
        GameState s = Mid();
        Fashion f = s.Market!.Fashion!;
        var work = new AnimeWork { Id = 500, AirStartWeekIndex = 2 * RivalSystem.WeeksPerSeason };
        work.ElementIds.Add(f.Explicit);
        List<ScoreFactor> atStart = HeatSystem.HypeFactors(s, work);
        Assert.Contains(atStart, x => x.Id == ScoreFactorIds.Fashion && x.Value == s.Data.Rivals.Fashion.TrendHype);
        Assert.Contains(atStart, x => x.Id == ScoreFactorIds.SeasonStart);
        Assert.DoesNotContain(atStart, x => x.Id == ScoreFactorIds.Novelty); // 新鲜度不再起作用

        work.AirStartWeekIndex += 5; // 季中开播
        Assert.DoesNotContain(HeatSystem.HypeFactors(s, work), x => x.Id == ScoreFactorIds.SeasonStart);

        work.Promotion = new PromotionPlan { ClaimRelation = f.Relation };
        Assert.Contains(HeatSystem.HypeFactors(s, work), x => x.Id == ScoreFactorIds.FashionRelation);
    }

    // ---- 饱和放大 ----

    [Fact]
    public void Spread_AmplifiesDeviation_BothWays_ZeroWhenNotCrowded()
    {
        Assert.Equal(1300, FashionSystem.ApplySpread(1200, 1000, 500)); // +20% → +30%
        Assert.Equal(700, FashionSystem.ApplySpread(800, 1000, 500));   // −20% → −30%
        Assert.Equal(1000, FashionSystem.ApplySpread(1000, 1000, 500)); // 正好基准不变
        Assert.Equal(1200, FashionSystem.ApplySpread(1200, 1000, 0));

        GameState s = Mid();
        string quiet = s.Data.Elements.Select(e => e.Id).OrderBy(id => FashionSystem.Saturation(s, id)).First();
        Assert.Equal(0, FashionSystem.Spread(s, new[] { quiet }));

        // 同一季塞满一个题材 → 饱和度高、放大满。
        string crowded = Id("horror");
        for (int i = 0; i < 30; i++)
        {
            var w = new RivalWork { Id = 8000 + i, StudioId = s.Market!.Studios[0].Id, AirStartWeek = 0, Episodes = 12, Aired = true };
            w.ElementIds.Add(crowded);
            s.Market.Works.Add(w);
        }

        Assert.True(FashionSystem.Saturation(s, crowded) >= s.Data.Rivals.Fashion.SpreadRatioFull);
        Assert.Equal(s.Data.Rivals.Fashion.SpreadMax, FashionSystem.Spread(s, new[] { crowded }));
        Assert.Equal("饱和", FashionSystem.SaturationMark(s, crowded));
    }

    // ---- 播出期 / 季 ----

    [Fact]
    public void BelongSeason_NearestCourStart()
    {
        Assert.Equal(0, FashionSystem.BelongSeason(0));
        Assert.Equal(0, FashionSystem.BelongSeason(5));  // 2 月第 2 周 → 冬番
        Assert.Equal(1, FashionSystem.BelongSeason(10)); // 3 月第 3 周 → 春番
        Assert.Equal(1, FashionSystem.BelongSeason(12));
    }

    [Fact]
    public void OffSeasonStart_FacesLessPressure_ThanCourStart()
    {
        GameState s = Mid();
        s.Market!.Works.Clear();
        int strongest = s.Market.Studios.OrderByDescending(RivalSystem.AverageSkill).First().Id;
        foreach (int season in new[] { 2, 3 })
        {
            for (int i = 0; i < 4; i++)
            {
                var w = new RivalWork { Id = 7000 + season * 10 + i, StudioId = strongest, AirStartWeek = season * RivalSystem.WeeksPerSeason, Episodes = 12, Aired = true };
                w.ElementIds.Add(Id("horror"));
                s.Market.Works.Add(w);
            }
        }

        string[] horror = { Id("horror") };
        int atStart = CompetitionSystem.Pressure(s, horror, 2 * RivalSystem.WeeksPerSeason);
        int off = CompetitionSystem.Pressure(s, horror, 2 * RivalSystem.WeeksPerSeason + 6);
        Assert.True(off < atStart, $"{off} vs {atStart}");
        Assert.True(CompetitionSystem.Overlap(s, 24, 12, s.Market.Works[0]) == 1000);
    }

    // ---- 霸权 ----

    [Trait("Data", "Full")]
    [Fact]
    public void Hegemon_TopViewerWithHighEvaluation_ReshapesFashion()
    {
        GameState s = AtWeek(Mid(), RivalSystem.WeeksPerSeason + TestEnv.LoadRealData().Rivals.Fashion.HegemonDelayWeeks);
        s.Data.Rivals.Fashion.ReshapePermille = 1000;
        RivalMarket m = s.Market!;
        m.Works.Clear();
        m.FashionHistory.Clear();
        string genre = s.Data.Elements.First(e => e.Id != m.Fashion!.Explicit && e.Id != m.Fashion.Hidden).Id;
        for (int i = 0; i < 6; i++)
        {
            var w = new RivalWork
            {
                Id = 6000 + i, StudioId = m.Studios[i].Id, AirStartWeek = 0, Episodes = 12, Aired = true,
                Viewers = i == 0 ? 2_000_000 : 200_000, Evaluation = i == 0 ? 80 : 50, Title = $"测试{i}",
            };
            w.ElementIds.Add(i == 0 ? genre : Id("jk"));
            m.Works.Add(w);
        }

        int rep = m.Studios[0].Reputation;
        FashionSystem.SettleHegemon(s, new AnimeStudio.Core.Common.Rng(1, 1));
        Hegemon? h = FashionSystem.HegemonOf(s, 0);
        Assert.NotNull(h);
        Assert.Equal("测试0", h!.Title);
        Assert.True(h.Reshaped);
        Assert.Equal(genre, m.Fashion!.Explicit);
        Assert.True(m.Studios[0].Reputation > rep || rep >= 100);

        // 同一季不重复结算。
        FashionSystem.SettleHegemon(s, new AnimeStudio.Core.Common.Rng(1, 1));
        Assert.Single(m.Hegemons);
    }

    [Trait("Data", "Full")]
    [Fact]
    public void NoHegemon_WhenTopIsNotFarAhead()
    {
        GameState s = AtWeek(Mid(), RivalSystem.WeeksPerSeason + TestEnv.LoadRealData().Rivals.Fashion.HegemonDelayWeeks);
        RivalMarket m = s.Market!;
        m.Works.Clear();
        for (int i = 0; i < 6; i++)
        {
            var w = new RivalWork { Id = 6100 + i, StudioId = m.Studios[i].Id, AirStartWeek = 0, Episodes = 12, Aired = true, Viewers = 300_000 + i, Evaluation = 85 };
            w.ElementIds.Add(Id("jk"));
            m.Works.Add(w);
        }

        FashionSystem.SettleHegemon(s, new AnimeStudio.Core.Common.Rng(1, 1));
        Assert.Null(FashionSystem.HegemonOf(s, 0)); // 第一名没甩开中位数 3 倍
    }

    [Fact]
    public void Industry_HasHegemonsOverYears()
    {
        GameState s = Mid(3);
        s.BankEnabled = false; // v0.29：空转 6 年没收入会破产；这里只看业界
        var sim = new Simulation(s);
        for (int i = 0; i < 6 * GameClock.WeeksPerYear; i++)
        {
            sim.AdvanceWeek();
            s.PendingEvents.Clear();
        }

        Assert.NotEmpty(s.Market!.Hegemons);
        Assert.InRange(s.Market.Hegemons.Count, 2, 20);
    }

    // ---- 发行表 ----

    [Fact]
    public void ReleaseTable_IncludesPlayerWork_RankedByPremiere()
    {
        GameState s = Mid();
        int season = 2;
        var mine = new AnimeWork { Id = 700, Title = "本社作品", AirStartWeekIndex = season * RivalSystem.WeeksPerSeason + 1, PremiereViewers = 9_000_000, Viewers = 9_000_000 };
        mine.ElementIds.Add(Id("jk"));
        s.Works.Add(mine);
        List<CompetitionSystem.ReleaseRow> rows = CompetitionSystem.ReleaseTable(s, season);
        CompetitionSystem.ReleaseRow me = Assert.Single(rows, r => r.IsPlayer);
        Assert.Equal(1, me.Rank);
        Assert.True(rows.Zip(rows.Skip(1)).All(p => p.First.AirWeek <= p.Second.AirWeek));
        Assert.All(rows.Where(r => !r.Aired), r => Assert.Equal(0, r.Rank));
    }

    // ---- 存档 ----

    [Fact]
    public void MigrateV27_BackfillsPlayerMastery_FromWorks()
    {
        string path = TestEnv.FixturePath(Path.Combine("saves", "v27.json"));
        GameSnapshot snapshot = JsonConvert.DeserializeObject<GameSnapshot>(File.ReadAllText(path))!;
        Assert.Equal(27, snapshot.SchemaVersion);
        SnapshotMigrations.Migrate(snapshot);
        Assert.Equal(SnapshotMigrations.CurrentVersion, snapshot.SchemaVersion);
        if (snapshot.Works.Exists(w => w.ElementIds.Count > 0 && w.Episodes.Exists(e => e.DeliveryStatus != DeliveryStatus.InProduction)))
        {
            Assert.NotEmpty(snapshot.GenreMastery);
        }

        // 读档后推进：对手补熟练度 / 关系偏好、补抽潮流。
        GameState state = GameState.Restore(snapshot, TestEnv.LoadRealData());
        RivalSystem.RunWeek(state); // fixture 停在有待决落下的那一周，直接跑业界这一步
        Assert.NotNull(state.Market!.Fashion);
        Assert.All(state.Market.Studios.Where(st => !st.Closed), st => Assert.NotEmpty(st.Mastery));
    }
}
