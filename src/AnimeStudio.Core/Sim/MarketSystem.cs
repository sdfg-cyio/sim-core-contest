using System;
using System.Collections.Generic;
using AnimeStudio.Core.Data;
using AnimeStudio.Core.Model;

namespace AnimeStudio.Core.Sim;

/// <summary>
/// 市场部（v0.41，docs/设计稿/新部门设计.md 第四节）：只提前看见市场，不改变潮流，也不影响对手跟风。覆盖率见 CoverageSystem（kind = market）。
///   20% 开始积累适配记录（作品完结时记，永久保留，掉档不丢只是不再新增）
///   40% 企划时显示各人群盘子大小
///   60% 企划时标出题材匹配（+1 / +2 同一个标记）
///   80% 匹配区分 +1 和 +2；看到对手下下季及以后已立项的题材（下一季的发行表本来就公开）
///   100% 年初就知道当年的隐性潮流
/// 预估区间（首话观众、周边销量）：半宽‰ 按覆盖率从 estimateHalfWidth[0] 线性收到 [1]，没有市场部 = [0]；
///   中心在真实值附近偏一点（按 key 定，不抽随机数），真实值总在区间里。全程不消耗随机数。
/// </summary>
public static class MarketSystem
{
    // ---- 五档 ----

    public static bool RecordsAdaptation(GameState state) => CoverageSystem.Has(state, CoverageSystem.Market, 1);

    public static bool PoolVisible(GameState state) => CoverageSystem.Has(state, CoverageSystem.Market, 2);

    public static bool PairingVisible(GameState state) => CoverageSystem.Has(state, CoverageSystem.Market, 3);

    public static bool PairingExact(GameState state) => CoverageSystem.Has(state, CoverageSystem.Market, 4);

    public static bool RivalPlansVisible(GameState state) => CoverageSystem.Has(state, CoverageSystem.Market, 4);

    public static bool HiddenTrendVisible(GameState state) => CoverageSystem.Has(state, CoverageSystem.Market, 5);

    /// <summary>
    /// 题材匹配标记（企划页）：60% 起主题材 × 各副题材里最好的一档 ≥ 1 档 → 「匹配」；80% 起 2 档以上标「+2」、其余「+1」。
    /// 不够 60% / 没有副题材 / 不搭 = 空。
    /// </summary>
    public static string PairingMark(GameState state, IReadOnlyList<string> elementIds)
    {
        if (!PairingVisible(state) || elementIds.Count < 2)
        {
            return string.Empty;
        }

        int best = 0;
        for (int i = 1; i < elementIds.Count; i++)
        {
            best = Math.Max(best, state.Data.PairingTier(PairingKinds.Genre, elementIds[0], elementIds[i]));
        }

        if (best < 2)
        {
            return string.Empty;
        }

        return !PairingExact(state) ? "匹配" : best >= 4 ? "匹配 +2" : "匹配 +1";
    }

    /// <summary>80%：对手已立项、开播在 fromSeason 及以后的作品（还没进发行表的那些）。不够 80% = 空。</summary>
    public static List<RivalWork> RivalPlans(GameState state, int fromSeason)
    {
        var list = new List<RivalWork>();
        if (!RivalPlansVisible(state) || state.Market is null)
        {
            return list;
        }

        foreach (RivalWork w in state.Market.Works)
        {
            if (!w.Aired && FashionSystem.BelongSeason(w.AirStartWeek) >= fromSeason)
            {
                list.Add(w);
            }
        }

        list.Sort((a, b) => a.AirStartWeek != b.AirStartWeek ? a.AirStartWeek.CompareTo(b.AirStartWeek) : a.Id.CompareTo(b.Id));
        return list;
    }

    /// <summary>100%：今年的隐性潮流题材 id（不够 / 没有 = 空）。</summary>
    public static string HiddenTrend(GameState state) =>
        HiddenTrendVisible(state) && FashionSystem.Enabled(state) ? state.Market?.Fashion?.Hidden ?? string.Empty : string.Empty;

    // ---- 预估区间 ----

    /// <summary>预估区间半宽‰：覆盖率 0 → estimateHalfWidth[0]，满 → [1]（不写 = 0，精确）。</summary>
    public static int HalfWidth(GameState state)
    {
        List<int> h = state.Data.Balance.Coverage.EstimateHalfWidth;
        if (h.Count < 2)
        {
            return 0;
        }

        int p = CoverageSystem.Permille(state, CoverageSystem.Market);
        return h[0] + (h[1] - h[0]) * p / 1000;
    }

    /// <summary>真实值 → 显示区间：中心偏离真实值最多半宽的一半（按 key 定），真实值一定在区间里。</summary>
    public static (long Min, long Max) Range(GameState state, long truth, long key)
    {
        int half = HalfWidth(state);
        if (half <= 0 || truth <= 0)
        {
            return (Math.Max(0, truth), Math.Max(0, truth));
        }

        long width = truth * half / 1000;
        ulong h = ((ulong)key * 0x9E3779B97F4A7C15UL) ^ state.WorldSeed;
        h ^= h >> 31;
        long offset = width == 0 ? 0 : (long)(h % (ulong)(width + 1)) - width / 2;
        long center = truth + offset;
        return (Math.Max(0, center - width), center + width);
    }

    /// <summary>首话观众预估区间（人）：立项后、开播前。work.Id 当 key。</summary>
    public static (long Min, long Max) PremiereRange(GameState state, AnimeWork work) =>
        Range(state, HeatSystem.PreviewPremiere(state, work), work.Id * 7919L + 1);

    // ---- 适配记录 ----

    /// <summary>作品完结时（WorkEvaluationSystem 调）：覆盖率 20% 起记下这部的四类组合。</summary>
    public static void OnWorkEvaluated(GameState state, AnimeWork work)
    {
        if (!RecordsAdaptation(state) || work.ElementIds.Count == 0)
        {
            return;
        }

        string main = work.ElementIds[0];
        for (int i = 1; i < work.ElementIds.Count; i++)
        {
            Record(state, work, AdaptationKinds.GenreGenre, main, work.ElementIds[i], state.Data.PairingTier(PairingKinds.Genre, main, work.ElementIds[i]), work.Viewers);
        }

        ElementDef? element = state.Data.GetElement(main);
        foreach ((AudienceGroupDef group, long people) in DemographicSystem.Composition(state, work))
        {
            int appeal = element is not null && element.Audience.TryGetValue(group.Id, out int a) ? a : 0;
            if (people > 0)
            {
                Record(state, work, AdaptationKinds.GenreGroup, main, group.Id, appeal, people);
            }
        }

        if (DemographicSystem.SlotOf(state, work) is BroadcastSlotDef slot)
        {
            Record(state, work, AdaptationKinds.GenreSlot, main, slot.Id, 0, work.Viewers); // 没选时段 = 默认时段
        }

        if (work.Relation.Length > 0)
        {
            Record(state, work, AdaptationKinds.RelationMood, work.Relation, DemographicSystem.MoodOf(state, work), 0, work.Viewers);
        }
    }

    private static void Record(GameState state, AnimeWork work, string kind, string a, string b, int tier, long viewers)
    {
        AdaptationRecord? old = state.AdaptationRecords.Find(r => r.Kind == kind && r.A == a && r.B == b);
        if (old is null)
        {
            state.AdaptationRecords.Add(new AdaptationRecord
            {
                Kind = kind, A = a, B = b, Tier = tier, WorkId = work.Id, WorkTitle = work.Title,
                Evaluation = work.Evaluation, Viewers = viewers, Week = state.WeekIndex,
            });
            return;
        }

        old.Times++;
        if (work.Evaluation > old.Evaluation)
        {
            old.Tier = tier;
            old.WorkId = work.Id;
            old.WorkTitle = work.Title;
            old.Evaluation = work.Evaluation;
            old.Viewers = viewers;
            old.Week = state.WeekIndex;
        }
    }

    /// <summary>企划时查这组题材 / 时段 / 关系的适配记录（主题材相关的四类；记录是资产，覆盖率掉了照样能查）。</summary>
    public static List<AdaptationRecord> Lookup(GameState state, IReadOnlyList<string> elementIds, string? slotId, string? relation)
    {
        var list = new List<AdaptationRecord>();
        if (elementIds.Count == 0)
        {
            return list;
        }

        string main = elementIds[0];
        foreach (AdaptationRecord r in state.AdaptationRecords)
        {
            bool hit = r.Kind switch
            {
                AdaptationKinds.GenreGenre => r.A == main && Contains(elementIds, r.B, 1),
                AdaptationKinds.GenreGroup => r.A == main,
                AdaptationKinds.GenreSlot => r.A == main && r.B == DemographicSystem.GetSlot(state.Data, slotId)?.Id,
                AdaptationKinds.RelationMood => relation is not null && r.A == relation,
                _ => false,
            };
            if (hit)
            {
                list.Add(r);
            }
        }

        return list;
    }

    private static bool Contains(IReadOnlyList<string> ids, string id, int from)
    {
        for (int i = from; i < ids.Count; i++)
        {
            if (ids[i] == id)
            {
                return true;
            }
        }

        return false;
    }
}
