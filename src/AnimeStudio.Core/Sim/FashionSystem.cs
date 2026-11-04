using System;
using System.Collections.Generic;
using System.Linq;
using AnimeStudio.Core.Common;
using AnimeStudio.Core.Content;
using AnimeStudio.Core.Data;
using AnimeStudio.Core.Model;

namespace AnimeStudio.Core.Sim;

/// <summary>
/// 潮流、饱和放大、霸权（v0.27.2，全程整数；随机数用 RivalSystem 每周的本地 Rng，不消耗三路随机流）。规则见 FashionDef。
///   需求端：潮流 / 冷淡题材、潮流片类型、季初导视 → 开播期待（HeatSystem）；对手观众同口径。
///   供给端：题材风向（Market.Trends，玩家 + 对手开播越多越低）只放大评价偏离（WorkEvaluationSystem / 对手评价）。
///   霸权：每季结算一次，可能重塑显性潮流。
/// 关掉（competition 或 fashion 没启用、业界还没开局）时全部为 0 / 不做事。
/// </summary>
public static class FashionSystem
{
    public static bool Enabled(GameState state) =>
        CompetitionSystem.Enabled(state) && state.Data.Rivals.Fashion.Enabled;

    // ---- 季 ----

    /// <summary>作品归属的季：离开播周最近的季初（3 月第 3 周 → 春番；2 月第 2 周 → 冬番）。</summary>
    public static int BelongSeason(int airWeek) => (Math.Max(0, airWeek) + RivalSystem.WeeksPerSeason / 2 - 1) / RivalSystem.WeeksPerSeason;

    /// <summary>开播周不在季初（第 1～seasonStartWeeks 周）= 变则开播。</summary>
    public static bool OffSeason(GameState state, int airWeek) =>
        airWeek % RivalSystem.WeeksPerSeason >= Math.Max(1, state.Data.Rivals.Fashion.SeasonStartWeeks);

    /// <summary>季名：「2003年冬」。</summary>
    public static string SeasonName(GameState state, int season)
    {
        string[] names = { "冬", "春", "夏", "秋" };
        int year = state.StartYear + season / 4;
        return $"{year}年{names[((season % 4) + 4) % 4]}";
    }

    // ---- 年度潮流 ----

    /// <summary>每年第 1 周（或旧存档第一次推进）抽本年潮流；年底揭晓上一年的隐性潮流。RivalSystem.RunWeek 调用。</summary>
    public static void EnsureRolled(GameState state, Rng rng)
    {
        RivalMarket? market = state.Market;
        if (market is null || !Enabled(state) || state.Data.Elements.Count < 4)
        {
            return;
        }

        int year = EraSystem.Year(state);
        if (market.Fashion is not null && market.Fashion.Year == year)
        {
            return;
        }

        FashionDef def = state.Data.Rivals.Fashion;
        if (market.Fashion is not null && market.Fashion.Hidden.Length > 0)
        {
            RivalSystem.AddNews(state, $"年度回顾：{market.Fashion.Year}年真正的风口是「{ElementName(state, market.Fashion.Hidden)}」");
        }

        market.FashionHistory.RemoveAll(r => r.WeekIndex < state.WeekIndex - def.HistoryWeeks);
        // v0.35：潮流只从这一年现实里已经出现的题材里抽（没人做过的题材不会成风口）。
        var pool = new List<string>();
        foreach (ElementDef e in state.Data.Elements)
        {
            if (!WasFashion(market, e.Id) && ResearchSystem.RealWorldAvailable(state, e.Id))
            {
                pool.Add(e.Id);
            }
        }

        if (pool.Count < 3)
        {
            pool.Clear();
            foreach (ElementDef e in state.Data.Elements)
            {
                if (ResearchSystem.RealWorldAvailable(state, e.Id))
                {
                    pool.Add(e.Id);
                }
            }
        }

        // v0.27.3：记下去年的潮流（年初余热）；隔了不止一年（旧存档 / 测试跳周）不算。
        Fashion? last = market.Fashion is not null && market.Fashion.Year == year - 1 ? market.Fashion : null;
        var fashion = new Fashion { Year = year, PrevExplicit = last?.Explicit ?? string.Empty, PrevHidden = last?.Hidden ?? string.Empty };
        fashion.Explicit = Take(pool, rng);
        fashion.Hidden = Take(pool, rng);

        // 冷淡题材：从全部题材里挑（可以是去年的潮流——过气了），不和今年的潮流重复。
        var coldPool = new List<string>();
        foreach (ElementDef e in state.Data.Elements)
        {
            if (e.Id != fashion.Explicit && e.Id != fashion.Hidden && ResearchSystem.RealWorldAvailable(state, e.Id))
            {
                coldPool.Add(e.Id);
            }
        }

        fashion.Cold = Take(coldPool, rng);
        var relations = new List<string>();
        foreach (string r in RelationIds.All)
        {
            if (r != RelationIds.Ensemble)
            {
                relations.Add(r);
            }
        }

        fashion.Relation = relations[rng.Next(0, relations.Count)];
        market.Fashion = fashion;
        market.FashionHistory.Add(new FashionRecord { WeekIndex = state.WeekIndex, ElementId = fashion.Explicit });
        market.FashionHistory.Add(new FashionRecord { WeekIndex = state.WeekIndex, ElementId = fashion.Hidden });
        RivalSystem.AddNews(state, $"{year}年潮流：「{ElementName(state, fashion.Explicit)}」、{DemographicSystem.RelationName(fashion.Relation)}番；" +
            $"「{ElementName(state, fashion.Cold)}」遇冷");
    }

    /// <summary>这个题材在过去 historyWeeks 周当过潮流（显性 / 隐性 / 重塑）。</summary>
    public static bool WasFashion(RivalMarket market, string elementId)
    {
        foreach (FashionRecord r in market.FashionHistory)
        {
            if (r.ElementId == elementId)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>题材的潮流标记（界面）：潮 = 显性潮流（隐性不显示）、冷 = 冷淡题材、余热 = 去年的潮流（年初）、空 = 都不是。</summary>
    public static string Mark(GameState state, string elementId)
    {
        Fashion? f = Enabled(state) ? state.Market?.Fashion : null;
        if (f is null)
        {
            return string.Empty;
        }

        // v0.27.3：去年的潮流（隐性的年底已揭晓）年初还有余热。
        return f.Explicit == elementId ? "潮" : f.Cold == elementId ? "冷"
            : TrendStrength(state, elementId, out bool lingering) > 0 && lingering ? "余热" : string.Empty;
    }

    /// <summary>
    /// 题材的潮流强度‰：本年潮流（显性 / 隐性）1000；去年的潮流在新年头 lingerWeeks 周从 lingerStart 线性退到 0（余热）；其余 0。
    /// lingering = 这份强度来自余热。
    /// </summary>
    public static int TrendStrength(GameState state, string elementId, out bool lingering)
    {
        lingering = false;
        Fashion? f = Enabled(state) ? state.Market?.Fashion : null;
        if (f is null || elementId.Length == 0)
        {
            return 0;
        }

        if (elementId == f.Explicit || elementId == f.Hidden)
        {
            return 1000;
        }

        FashionDef def = state.Data.Rivals.Fashion;
        int week = Math.Max(0, state.WeekIndex) % GameClock.WeeksPerYear;
        if (def.LingerWeeks <= 0 || week >= def.LingerWeeks || elementId == f.Cold || (elementId != f.PrevExplicit && elementId != f.PrevHidden))
        {
            return 0;
        }

        lingering = true;
        return def.LingerStart * (def.LingerWeeks - week) / def.LingerWeeks;
    }

    /// <summary>题材部分的期待‰（潮流 + / 余热 + / 冷淡 −；主题材全额、副题材 × subPermille）。玩家和对手同口径。</summary>
    public static int ElementHype(GameState state, IReadOnlyList<string> elementIds) =>
        ElementHype(state, elementIds, current: true) + ElementHype(state, elementIds, current: false);

    /// <summary>current = 本年潮流 + 冷淡那一份；否则 = 去年潮流余热那一份。</summary>
    public static int ElementHype(GameState state, IReadOnlyList<string> elementIds, bool current)
    {
        Fashion? f = Enabled(state) ? state.Market?.Fashion : null;
        if (f is null)
        {
            return 0;
        }

        FashionDef def = state.Data.Rivals.Fashion;
        long sum = 0;
        for (int i = 0; i < elementIds.Count; i++)
        {
            string id = elementIds[i];
            int strength = TrendStrength(state, id, out bool lingering);
            long v = lingering != current ? (long)def.TrendHype * strength / 1000 : 0;
            if (current && id == f.Cold)
            {
                v = -def.ColdHype;
            }

            sum += i == 0 ? v * 1000 : v * def.SubPermille;
        }

        return (int)(sum / 1000);
    }

    /// <summary>潮流盘子加成‰（v0.27.3）：主题材 trendPool × 强度，副题材 × subPermille。冷淡题材不缩盘子（只降期待）。</summary>
    public static int PoolBonus(GameState state, IReadOnlyList<string> elementIds)
    {
        FashionDef def = state.Data.Rivals.Fashion;
        if (!Enabled(state) || def.TrendPool <= 0)
        {
            return 0;
        }

        long sum = 0;
        for (int i = 0; i < elementIds.Count; i++)
        {
            long v = (long)def.TrendPool * TrendStrength(state, elementIds[i], out _) / 1000;
            sum += i == 0 ? v * 1000 : v * def.SubPermille;
        }

        return (int)(sum / 1000);
    }

    /// <summary>玩家作品的潮流盘子加成‰：开播后读开播时定下的值，开播前按现在的潮流估。</summary>
    public static int PoolBonus(GameState state, AnimeWork work) =>
        work.Hype > 0 ? work.FashionPoolPermille : PoolBonus(state, work.ElementIds);

    /// <summary>玩家作品的期待因子：本年潮流、潮流片类型（宣传标了它）、季初导视。HeatSystem.HypeFactors 调用。</summary>
    public static void HypeFactors(GameState state, AnimeWork work, List<ScoreFactor> into)
    {
        if (!Enabled(state))
        {
            return;
        }

        FashionDef def = state.Data.Rivals.Fashion;
        Add(into, ScoreFactorIds.Fashion, ElementHype(state, work.ElementIds, current: true));
        Add(into, ScoreFactorIds.FashionLinger, ElementHype(state, work.ElementIds, current: false));
        Fashion? f = state.Market?.Fashion;
        string claimed = work.Promotion?.ClaimRelation ?? string.Empty;
        if (f is not null && claimed.Length > 0 && claimed == f.Relation)
        {
            Add(into, ScoreFactorIds.FashionRelation, def.RelationHype, DemographicSystem.RelationName(claimed));
        }

        int week = work.AirStartWeekIndex > 0 ? work.AirStartWeekIndex : state.WeekIndex;
        if (!OffSeason(state, week))
        {
            Add(into, ScoreFactorIds.SeasonStart, def.SeasonStartHype);
        }
    }

    /// <summary>
    /// 声明的关系类型正中潮流片类型（宣传没标它）：口碑一次 +relationBuzz‰。DemographicSystem 逐话更新之后调用。
    /// 第 3 话以后才算（观众看了几话才认出来）。v0.38 起关系类型是立项声明，不再逐话推断。
    /// </summary>
    public static void OnRelationRevealed(GameState state, AnimeWork work, List<ScoreFactor> factors)
    {
        Fashion? f = Enabled(state) ? state.Market?.Fashion : null;
        if (f is null || work.FashionBuzzed || work.Relation != f.Relation)
        {
            return;
        }

        if (work.Promotion?.ClaimRelation == f.Relation)
        {
            return; // 宣传已经标了，期待里算过了
        }

        int aired = 0;
        foreach (Episode e in work.Episodes)
        {
            aired += e.EpisodeNo > 0 && e.DeliveryStatus == DeliveryStatus.Aired ? 1 : 0;
        }

        if (aired < 3)
        {
            return;
        }

        work.FashionBuzzed = true;
        HeatSystem.AddWom(factors, ScoreFactorIds.WomFashion, state.Data.Rivals.Fashion.RelationBuzz);
    }

    /// <summary>对手作品的观众倍率‰：同玩家的题材潮流 + 潮流片类型（对手开新作时就定了类型，按「宣传标了」算）。</summary>
    public static int RivalHype(GameState state, RivalWork work)
    {
        if (!Enabled(state))
        {
            return 1000;
        }

        int hype = 1000 + ElementHype(state, work.ElementIds);
        Fashion? f = state.Market?.Fashion;
        if (f is not null && work.Relation.Length > 0 && work.Relation == f.Relation)
        {
            hype += state.Data.Rivals.Fashion.RelationHype;
        }

        return Math.Max(100, hype);
    }

    // ---- 饱和放大 ----

    /// <summary>
    /// 饱和放大‰（0～spreadMax）：主题材的饱和度从 spreadRatioStart 升到 spreadRatioFull，放大从 0 到 spreadMax；副题材 × subPermille。
    /// </summary>
    public static int Spread(GameState state, IReadOnlyList<string> elementIds, int excludeRivalWork = 0, int excludePlayerWork = 0)
    {
        if (state.Market is null || !Enabled(state))
        {
            return 0;
        }

        FashionDef def = state.Data.Rivals.Fashion;
        int range = Math.Max(1, def.SpreadRatioFull - def.SpreadRatioStart);
        long sum = 0;
        for (int i = 0; i < elementIds.Count; i++)
        {
            int depth = Math.Max(0, Math.Min(range, Saturation(state, elementIds[i], excludeRivalWork, excludePlayerWork) - def.SpreadRatioStart));
            long v = (long)def.SpreadMax * depth / range;
            sum += i == 0 ? v * 1000 : v * def.SubPermille;
        }

        return (int)Math.Min(def.SpreadMax, sum / 1000);
    }

    /// <summary>
    /// 题材饱和度‰（1000 = 平均）：最近 saturationSeasons 季开播的作品（对手 + 玩家，主题材 1、副题材 subPermille‰），
    /// 越近的季权重越高（本季 N、上季 N − 1……），这个题材的加权数 × 题材数 ÷ 全部加权数。
    /// 一段时间没人做就按季线性退回去。不算正在评价的这部（exclude*）；每个题材先垫一部最老一季的量（开局样本少时不乱跳）。
    /// </summary>
    public static int Saturation(GameState state, string elementId, int excludeRivalWork = 0, int excludePlayerWork = 0)
    {
        RivalMarket? market = state.Market;
        int n = ResearchSystem.RealWorldCount(state); // v0.35：只摊到这一年已经出现的题材
        if (market is null || state.Data.Elements.Count == 0)
        {
            return 1000;
        }

        FashionDef def = state.Data.Rivals.Fashion;
        int seasons = Math.Max(1, def.SaturationSeasons);
        int now = BelongSeason(state.WeekIndex);
        long mine = 1000; // 垫底：每个题材一部、权重 1
        long total = 1000L * n;
        void Count(int airWeek, List<string> ids)
        {
            int age = now - BelongSeason(airWeek);
            if (age < 0 || age >= seasons)
            {
                return;
            }

            long weight = seasons - age;
            for (int i = 0; i < ids.Count; i++)
            {
                long w = i == 0 ? weight * 1000 : weight * def.SubPermille;
                total += w;
                mine += ids[i] == elementId ? w : 0;
            }
        }

        foreach (RivalWork w in market.Works)
        {
            if (w.Aired && w.Id != excludeRivalWork)
            {
                Count(w.AirStartWeek, w.ElementIds);
            }
        }

        foreach (AnimeWork w in state.Works)
        {
            if (w.AirStartWeekIndex > 0 && w.AirStartWeekIndex <= state.WeekIndex && w.Id != excludePlayerWork)
            {
                Count(w.AirStartWeekIndex, w.ElementIds);
            }
        }

        return (int)Math.Min(100_000, mine * n * 1000 / total);
    }

    /// <summary>把作品分相对基准的偏离放大 spread‰：分数' = 基准 + (分数 − 基准) × (1000 + spread) ÷ 1000（下限 1）。</summary>
    public static int ApplySpread(int score, int benchmark, int spread)
    {
        if (spread <= 0)
        {
            return score;
        }

        long result = benchmark + ((long)score - benchmark) * (1000 + spread) / 1000;
        return (int)Math.Max(1, Math.Min(int.MaxValue, result));
    }

    /// <summary>饱和标记（界面）：饱和 / 偏多 / 空（风向在 spreadTrendStart 以上不显示）。</summary>
    public static string SaturationMark(GameState state, string elementId)
    {
        FashionDef def = state.Data.Rivals.Fashion;
        int ratio = Saturation(state, elementId);
        return ratio >= (def.SpreadRatioStart + def.SpreadRatioFull) / 2 ? "饱和" : ratio > def.SpreadRatioStart ? "偏多" : string.Empty;
    }

    // ---- 霸权 ----

    /// <summary>
    /// 季度交替时（每季第 1 周）评上一季的霸权（v0.27.9）：参评 = 上一季里播完（最后一话在这一季播出）的作品，对手和本社统一比平均观众。
    /// 霸权 = 平均观众第一、评价 ≥ hegemonEvaluation、平均观众 ≥ 参评作品中位数 × hegemonMedianPermille‰。RivalSystem.RunWeek 调用。
    /// </summary>
    public static void SettleHegemon(GameState state, Rng rng)
    {
        RivalMarket? market = state.Market;
        if (market is null || !Enabled(state))
        {
            return;
        }

        FashionDef def = state.Data.Rivals.Fashion;
        int season = state.WeekIndex / RivalSystem.WeeksPerSeason - 1;
        if (season < 0 || season <= market.LastHegemonSeason)
        {
            return;
        }

        market.LastHegemonSeason = season;
        List<Entry> entries = Finished(state, season);
        SeasonChart chart = SettleChart(state, season, entries);
        if (entries.Count < 3)
        {
            chart.Verdict = "few";
            return;
        }

        var viewers = new List<long>();
        foreach (Entry e in entries)
        {
            viewers.Add(e.Viewers);
        }

        viewers.Sort();
        long median = viewers[viewers.Count / 2];
        foreach (Entry e in entries)
        {
            chart.Contenders += e.Evaluation >= def.HegemonEvaluation && e.Viewers * 1000 >= median * def.HegemonMedianPermille ? 1 : 0;
        }

        Entry top = entries[0];
        if (top.Evaluation < def.HegemonEvaluation || top.Viewers * 1000 < median * def.HegemonMedianPermille)
        {
            chart.Verdict = "weak";
            RewardChart(state, chart, false);
            return;
        }

        // v0.27.10：同一家两次霸权至少隔 hegemonGapSeasons 季（被挡住 = 这一季只有季度第一，没有霸权）。
        if (RecentHegemon(market, top.StudioId, season, def.HegemonGapSeasons))
        {
            chart.Verdict = "gap";
            RewardChart(state, chart, false);
            RivalSystem.AddNews(state, $"{SeasonName(state, season)}季第一：{top.StudioName}《{top.Title}》（{ScoreText.Viewers(top.Viewers)}），该社上一部霸权刚过不久，本季不另评霸权");
            return;
        }

        chart.Verdict = "hegemon";
        RewardChart(state, chart, true);

        var hegemon = new Hegemon
        {
            Season = season,
            Title = top.Title,
            StudioName = top.StudioName,
            StudioId = top.StudioId,
            WorkId = top.WorkId,
            ElementId = top.ElementId,
            Viewers = top.Viewers,
            Evaluation = top.Evaluation,
        };

        RivalStudio? studio = top.StudioId > 0 ? RivalSystem.Find(market, top.StudioId) : null;
        if (studio is not null)
        {
            studio.Reputation = Math.Min(100, studio.Reputation + def.HegemonReputation);
            studio.Hegemonies++;
        }
        else if (top.StudioId == 0 && state.Works.Find(w => w.Id == top.WorkId) is AnimeWork mine)
        {
            chart.Entries[0].Points = StudioRatingSystem.OnHegemon(state, mine, SeasonName(state, season)); // v0.27.9：补上本社的名气（星级进度）
        }

        RivalSystem.AddNews(state, $"{SeasonName(state, season)}季霸权：{top.StudioName}《{top.Title}》（{EventText.Grade(top.Evaluation)}，{ScoreText.Viewers(top.Viewers)}）");

        // 重塑潮流：主题材过去一年没当过潮流，再看运气。
        if (top.ElementId.Length > 0 && market.Fashion is not null && !WasFashion(market, top.ElementId)
            && top.ElementId != market.Fashion.Explicit && rng.ChancePermille(def.ReshapePermille))
        {
            market.Fashion.Explicit = top.ElementId;
            market.Fashion.ReshapedBy = top.Title;
            if (market.Fashion.Cold == top.ElementId)
            {
                market.Fashion.Cold = string.Empty;
            }

            market.FashionHistory.Add(new FashionRecord { WeekIndex = state.WeekIndex, ElementId = top.ElementId });
            hegemon.Reshaped = true;
            RivalSystem.AddNews(state, $"《{top.Title}》带起「{ElementName(state, top.ElementId)}」热潮，成为新的潮流");
        }

        market.Hegemons.Add(hegemon);
        // v0.44 大事记：本社作品挂 WorkId；对手作品挂 RivalWorkId（霸权条目不随旧作品清掉）。
        if (top.StudioId == 0 && state.Works.Find(w => w.Id == top.WorkId) is AnimeWork own)
        {
            ChronicleSystem.Record(state, ChronicleTypes.Hegemon, own, season);
        }
        else if (studio is not null && market.Works.Find(w => w.Id == top.WorkId) is RivalWork rival)
        {
            ChronicleSystem.RecordRival(state, ChronicleTypes.Hegemon, studio, rival, season);
        }

        if (market.Hegemons.Count > 40)
        {
            market.Hegemons.RemoveAt(0);
        }
    }

    /// <summary>季度榜收录前几名（十名开外的本社作品另外附在后面）。</summary>
    public const int ChartSize = 10;

    /// <summary>这一家（0 = 本社）在 season 之前 gap 季内拿过霸权。</summary>
    public static bool RecentHegemon(RivalMarket market, int studioId, int season, int gap)
    {
        foreach (Hegemon h in market.Hegemons)
        {
            if (h.StudioId == studioId && h.Season < season && season - h.Season <= gap)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>v0.27.10 季度榜：参评作品（已按平均观众排好）取前十 + 十名开外的本社作品，记进 SeasonCharts（最多 8 季）。</summary>
    private static SeasonChart SettleChart(GameState state, int season, List<Entry> entries)
    {
        RivalMarket market = state.Market!;
        var chart = new SeasonChart { Season = season, Count = entries.Count };
        for (int i = 0; i < entries.Count; i++)
        {
            Entry e = entries[i];
            if (i < ChartSize || e.StudioId == 0)
            {
                chart.Entries.Add(new ChartEntry
                {
                    Rank = i + 1,
                    Title = e.Title,
                    StudioName = e.StudioName,
                    StudioId = e.StudioId,
                    WorkId = e.WorkId,
                    Viewers = e.Viewers,
                    Evaluation = e.Evaluation,
                });

                // v0.44 大事记：只记本社上榜作品（对手的季榜搜索直接读 SeasonCharts）。
                if (e.StudioId == 0 && state.Works.Find(w => w.Id == e.WorkId) is AnimeWork own)
                {
                    ChronicleSystem.Record(state, ChronicleTypes.SeasonChart, own, i + 1, season.ToString(System.Globalization.CultureInfo.InvariantCulture));
                }
            }
        }

        market.SeasonCharts ??= new List<SeasonChart>();
        market.SeasonCharts.Add(chart);
        if (market.SeasonCharts.Count > 8)
        {
            market.SeasonCharts.RemoveAt(0);
        }

        return chart;
    }

    /// <summary>季度榜奖励：本社上榜作品按名次拿星级进度（成了霸权的第一名由 OnHegemon 给，这里跳过）。</summary>
    private static void RewardChart(GameState state, SeasonChart chart, bool topIsHegemon)
    {
        foreach (ChartEntry e in chart.Entries)
        {
            if (!e.IsPlayer || (topIsHegemon && e.Rank == 1) || state.Works.Find(w => w.Id == e.WorkId) is not AnimeWork work)
            {
                continue;
            }

            e.Points = StudioRatingSystem.OnChart(state, work, e.Rank, SeasonName(state, chart.Season));
        }
    }

    /// <summary>某一季的季度榜（没有 = null）。</summary>
    public static SeasonChart? ChartOf(GameState state, int season) =>
        state.Market?.SeasonCharts?.Find(c => c.Season == season);

    /// <summary>这一季的霸权（没有 = null）。</summary>
    public static Hegemon? HegemonOf(GameState state, int season)
    {
        if (state.Market is null)
        {
            return null;
        }

        foreach (Hegemon h in state.Market.Hegemons)
        {
            if (h.Season == season)
            {
                return h;
            }
        }

        return null;
    }

    /// <summary>归属某季的作品（对手 + 玩家，已开播），按首话观众降序（同值玩家在前、再按 ID）。</summary>
    public static List<Entry> Entries(GameState state, int season)
    {
        var list = new List<Entry>();
        RivalMarket? market = state.Market;
        if (market is null)
        {
            return list;
        }

        foreach (RivalWork w in market.Works)
        {
            if (w.Aired && BelongSeason(w.AirStartWeek) == season)
            {
                list.Add(new Entry(w.Title, RivalSystem.Find(market, w.StudioId)?.Name ?? string.Empty, w.StudioId, w.Id,
                    w.ElementIds.Count > 0 ? w.ElementIds[0] : string.Empty, w.Viewers, w.Evaluation));
            }
        }

        foreach (AnimeWork w in state.Works)
        {
            if (w.AirStartWeekIndex > 0 && w.PremiereViewers > 0 && BelongSeason(w.AirStartWeekIndex) == season)
            {
                list.Add(new Entry(w.Title, "本社", 0, w.Id, w.ElementIds.Count > 0 ? w.ElementIds[0] : string.Empty,
                    w.PremiereViewers, PlayerEvaluation(w)));
            }
        }

        list.Sort((a, b) => a.Viewers != b.Viewers ? b.Viewers.CompareTo(a.Viewers)
            : a.StudioId != b.StudioId ? a.StudioId.CompareTo(b.StudioId) : a.WorkId.CompareTo(b.WorkId));
        return list;
    }

    /// <summary>
    /// 霸权参评（v0.27.9）：这一季（第 season×12 ～ season×12+11 周）里播完的作品，按平均观众降序（同值对手 ID、作品 ID 定序）。
    /// 对手 = 最后一话在这一季播出、观众数（对手每话一样）；本社 = 已评价、最后一话正片在这一季播出、各话观众的平均。
    /// </summary>
    public static List<Entry> Finished(GameState state, int season)
    {
        var list = new List<Entry>();
        RivalMarket? market = state.Market;
        if (market is null)
        {
            return list;
        }

        int from = season * RivalSystem.WeeksPerSeason;
        int to = from + RivalSystem.WeeksPerSeason;
        foreach (RivalWork w in market.Works)
        {
            int last = w.AirEndWeek - 1;
            if (w.Aired && last >= from && last < to)
            {
                list.Add(new Entry(w.Title, RivalSystem.Find(market, w.StudioId)?.Name ?? string.Empty, w.StudioId, w.Id,
                    w.ElementIds.Count > 0 ? w.ElementIds[0] : string.Empty, w.Viewers, w.Evaluation));
            }
        }

        foreach (AnimeWork w in state.Works)
        {
            List<Episode> aired = w.Episodes.FindAll(e => e.EpisodeNo > 0 && e.DeliveryStatus == DeliveryStatus.Aired);
            if (!w.Evaluated || aired.Count == 0)
            {
                continue;
            }

            int last = aired.Max(e => e.BroadcastWeekIndex);
            if (last >= from && last < to)
            {
                list.Add(new Entry(w.Title, "本社", 0, w.Id, w.ElementIds.Count > 0 ? w.ElementIds[0] : string.Empty,
                    aired.Sum(e => e.Viewers) / aired.Count, w.Evaluation));
            }
        }

        list.Sort((a, b) => a.Viewers != b.Viewers ? b.Viewers.CompareTo(a.Viewers)
            : a.StudioId != b.StudioId ? a.StudioId.CompareTo(b.StudioId) : a.WorkId.CompareTo(b.WorkId));
        return list;
    }

    /// <summary>玩家作品的评价：完结了用评价，没完结按已播正片的平均质量估。</summary>
    public static int PlayerEvaluation(AnimeWork w)
    {
        if (w.Evaluated)
        {
            return w.Evaluation;
        }

        int sum = 0;
        int n = 0;
        foreach (Episode e in w.Episodes)
        {
            if (e.EpisodeNo > 0 && e.DeliveryStatus == DeliveryStatus.Aired && e.Quality.Count > 0)
            {
                sum += e.OverallQuality;
                n++;
            }
        }

        return n == 0 ? 0 : sum / n;
    }

    public readonly struct Entry
    {
        public Entry(string title, string studioName, int studioId, int workId, string elementId, long viewers, int evaluation)
        {
            Title = title;
            StudioName = studioName;
            StudioId = studioId;
            WorkId = workId;
            ElementId = elementId;
            Viewers = viewers;
            Evaluation = evaluation;
        }

        public string Title { get; }

        public string StudioName { get; }

        public int StudioId { get; }

        public int WorkId { get; }

        public string ElementId { get; }

        public long Viewers { get; }

        public int Evaluation { get; }
    }

    // ---- 小工具 ----

    private static string Take(List<string> pool, Rng rng)
    {
        int i = rng.Next(0, pool.Count);
        string id = pool[i];
        pool.RemoveAt(i);
        return id;
    }

    private static string ElementName(GameState state, string id) => state.Data.GetElement(id)?.Name ?? id;

    private static void Add(List<ScoreFactor> into, string id, int value, string? arg = null)
    {
        if (value != 0)
        {
            into.Add(new ScoreFactor { Id = id, Layer = ScoreLayers.Hype, Value = value, Arg = arg });
        }
    }
}
