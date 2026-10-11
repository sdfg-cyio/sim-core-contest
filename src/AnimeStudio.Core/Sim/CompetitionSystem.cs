using System;
using System.Collections.Generic;
using AnimeStudio.Core.Common;
using AnimeStudio.Core.Data;
using AnimeStudio.Core.Model;

namespace AnimeStudio.Core.Sim;

/// <summary>
/// 竞争轻度接入玩家（v0.27 5.3，全程整数，不抽三路随机流）。原则：不加新的压力源，只把原来的「随机抖动」换成看得到的原因。
///   1 同季竞品（原 QualitySystem.RivalSwing 的种子抖动）：本季开播的对手作品里，和本作主题材撞车的算 1000、副题材撞车的算 subGenreWeight，
///     再按对手工作室比业界平均强多少加权 → pressureCurve → 钳到 ±score.rivalSwing。期待里取负（竞品强 → 期待低），评价基准里取正（竞品强 → 基准高）。
///   2 题材风向（原写死的 rare / saturated 标签）：Market.Trends 偏离基线 500 → 新鲜度，上限 = 原来的「稀有」值、下限 = 原来的「饱和」值；主题材全额、副题材减半。
///     期待在开播那一刻定，风向按开播时算——前置越长越可能遇到风向变化，这就是晚定档的代价（不另加公式）。
/// 没有 rivals.json、competition 没启用、或业界还没开局：全部退回原公式（旧存档、测试 fixture 不变）。
/// </summary>
public static class CompetitionSystem
{
    public static bool Enabled(GameState state) =>
        state.Market is not null && state.Data.Rivals.Enabled && state.Data.Rivals.Competition.Enabled;

    /// <summary>本作的同季竞品强度‰（−rivalSwing～+rivalSwing）。季 = 本作开播周所在的季（没定档按当前周）。</summary>
    public static int Swing(GameState state, AnimeWork work)
    {
        int week = work.AirStartWeekIndex > 0 ? work.AirStartWeekIndex : state.WeekIndex;
        if (!Enabled(state))
        {
            return QualitySystem.RivalSwing(state, week);
        }

        int limit = state.Data.Balance.Score.RivalSwing;
        if (limit <= 0)
        {
            return 0;
        }

        // 只看「比本季平均撞得多还是少」（平均 = 所有题材里随便挑一组会撞上的量），曲线在 1000 处为 0——
        // 这样整体难度不变，只是撞车的季更难、冷门的季更松。
        CompetitionDef def = state.Data.Rivals.Competition;
        int pressure = Pressure(state, work.ElementIds, week, work.SlotId);
        int average = AveragePressure(state, week, work.ElementIds.Count, work.SlotId);
        int swing = def.PressureCurve.Count >= 2 ? Capacity.Interpolate(def.PressureCurve, Math.Max(0, 1000 + pressure - average)) : 0;

        // 同季别的不确定（别家的现象级新番、整体景气）：保留原来种子抖动的 residualPermille‰。
        swing += QualitySystem.RivalSwing(state, week) * def.ResidualPermille / 1000;
        return Math.Max(-limit, Math.Min(limit, swing));
    }

    /// <summary>本季平均撞车量‰：每部对手新番的权重（主题材 1000、副题材 subGenreWeight，× 强弱）平摊到所有题材，再按本作题材数加总（主 1、副 subGenreWeight）。</summary>
    public static int AveragePressure(GameState state, int week, int elementCount, string? slotId = null)
    {
        if (state.Market is null || state.Data.Elements.Count == 0 || elementCount == 0)
        {
            return 0;
        }

        CompetitionDef def = state.Data.Rivals.Competition;
        int season = RivalSystem.Season(week);
        int industry = RivalSystem.IndustrySkill(state);
        long total = 0;
        foreach (RivalWork w in state.Market.Works)
        {
            if (RivalSystem.Season(w.AirStartWeek) != season || w.ElementIds.Count == 0)
            {
                continue;
            }

            RivalStudio? studio = RivalSystem.Find(state.Market, w.StudioId);
            int strength = studio is null ? 1000
                : Math.Max(300, Math.Min(2500, 1000 + (RivalSystem.AverageSkill(studio) - industry) * def.StrengthPerSkill));
            long weight = 1000 + (long)(w.ElementIds.Count - 1) * def.SubGenreWeight; // 这部作品身上的题材总权重
            total += weight * strength / 1000 * SlotWeight(state, w, slotId) / 1000;
        }

        // 本作的主题材撞上一部作品的「期望权重」≈ 总量 ÷ 题材数；副题材按 subGenreWeight 打折。
        long perElement = total / state.Data.Elements.Count;
        long factor = 1000 + (long)(elementCount - 1) * def.SubGenreWeight;
        return (int)Math.Min(int.MaxValue, perElement * factor / 1000);
    }

    /// <summary>加权撞车数‰：本季（week 所在季）开播的对手作品里，主题材撞车 1000、副题材撞车 subGenreWeight，× 对手强弱。</summary>
    public static int Pressure(GameState state, IReadOnlyList<string> elementIds, int week, string? slotId = null)
    {
        if (state.Market is null || elementIds.Count == 0)
        {
            return 0;
        }

        CompetitionDef def = state.Data.Rivals.Competition;
        int season = RivalSystem.Season(week);
        int industry = RivalSystem.IndustrySkill(state);
        long total = 0;
        foreach (RivalWork w in Rivals(state, elementIds, season))
        {
            int overlap = w.ElementIds.Count > 0 && w.ElementIds[0] == elementIds[0] ? 1000 : def.SubGenreWeight;
            RivalStudio? studio = RivalSystem.Find(state.Market, w.StudioId);
            int strength = studio is null ? 1000
                : Math.Max(300, Math.Min(2500, 1000 + (RivalSystem.AverageSkill(studio) - industry) * def.StrengthPerSkill));
            total += (long)overlap * strength / 1000 * SlotWeight(state, w, slotId) / 1000;
        }

        return (int)Math.Min(int.MaxValue, total);
    }

    /// <summary>本季（season）开播、和这组题材有交集的对手作品（主 / 副都算），按观众降序（同值按 ID）。</summary>
    public static List<RivalWork> Rivals(GameState state, IReadOnlyList<string> elementIds, int season)
    {
        var list = new List<RivalWork>();
        if (state.Market is null)
        {
            return list;
        }

        foreach (RivalWork w in state.Market.Works)
        {
            if (RivalSystem.Season(w.AirStartWeek) != season)
            {
                continue;
            }

            foreach (string id in w.ElementIds)
            {
                if (Contains(elementIds, id))
                {
                    list.Add(w);
                    break;
                }
            }
        }

        list.Sort((a, b) => a.Viewers != b.Viewers ? b.Viewers.CompareTo(a.Viewers) : a.Id.CompareTo(b.Id));
        return list;
    }

    /// <summary>
    /// 题材新鲜度（主题材全额、副题材减半）。启用时读风向：热度在基线以上按 (热度 − 基线) ÷ (上限 − 基线) × rare，
    /// 以下按 (基线 − 热度) ÷ (基线 − 下限) × saturated 扣；没启用时按原来的 rare / saturated 标签。
    /// </summary>
    public static int Novelty(GameState state, IReadOnlyList<string> elementIds, int rare, int saturated)
    {
        int novelty = 0;
        bool live = Enabled(state);
        RivalBalanceDef b = state.Data.Rivals.Balance;
        for (int i = 0; i < elementIds.Count; i++)
        {
            ElementDef? element = state.Data.GetElement(elementIds[i]);
            if (element is null)
            {
                continue;
            }

            int v;
            if (live)
            {
                // 热度在「稀有常态」(trendRare) 时 = 原来的 rare 值，在「饱和常态」(trendSaturated) 时 = 原来的 −saturated；
                // 线性外推，最多 1.5 倍（风向特别热 / 特别冷时比写死的标签多一点，但不会离谱）。
                int trend = state.Market!.Trends.TryGetValue(element.Id, out int t) ? t : b.TrendBase;
                v = trend >= b.TrendBase
                    ? (int)Math.Min(rare * 3L / 2, (long)(trend - b.TrendBase) * rare / Math.Max(1, b.TrendRare - b.TrendBase))
                    : -(int)Math.Min(saturated * 3L / 2, (long)(b.TrendBase - trend) * saturated / Math.Max(1, b.TrendBase - b.TrendSaturated));
            }
            else
            {
                v = (element.Tags.Contains("rare") ? rare : 0) - (element.Tags.Contains("saturated") ? saturated : 0);
            }

            novelty += i == 0 ? v : v / 2;
        }

        return novelty;
    }

    /// <summary>界面用：题材风向 热 / 平 / 冷（启用时读 Market.Trends；没启用时按标签：稀有 = 热、饱和 = 冷）。</summary>
    public static string TrendMark(GameState state, string elementId)
    {
        ElementDef? element = state.Data.GetElement(elementId);
        if (!Enabled(state))
        {
            return element is null ? "平" : element.Tags.Contains("rare") ? "热" : element.Tags.Contains("saturated") ? "冷" : "平";
        }

        RivalBalanceDef b = state.Data.Rivals.Balance;
        int t = state.Market!.Trends.TryGetValue(element?.Id ?? elementId, out int v) ? v : b.TrendBase;
        // 热 / 冷的线取「常态」的一半：比基线高出稀有常态一半以上算热，低于饱和常态一半以下算冷。
        return t >= b.TrendBase + (b.TrendRare - b.TrendBase) / 2 ? "热" : t <= b.TrendBase - (b.TrendBase - b.TrendSaturated) / 2 ? "冷" : "平";
    }

    /// <summary>本季排名（开播后，只显示）：本作首话观众在本季所有对手新番里排第几（1 起）、共几部（含本作）。</summary>
    public static (int Rank, int Total) SeasonRank(GameState state, AnimeWork work)
    {
        if (state.Market is null || work.AirStartWeekIndex <= 0 || work.PremiereViewers <= 0)
        {
            return (0, 0);
        }

        int season = RivalSystem.Season(work.AirStartWeekIndex);
        int rank = 1;
        int total = 1;
        foreach (RivalWork w in state.Market.Works)
        {
            if (w.Aired && RivalSystem.Season(w.AirStartWeek) == season)
            {
                total++;
                rank += w.Viewers > work.PremiereViewers ? 1 : 0;
            }
        }

        return (rank, total);
    }

    /// <summary>
    /// 对手抢委托（RivalSystem 每周调用）：公告板上每张委托书按 snipePermille × (1 + 档次)‰ 被对手接走；
    /// 接的是名气够（≥ snipeReputationBase + 档次 × 10）、有空产能的对手里名气最高的那家。动态写「《X》由 YY 承制」。
    /// </summary>
    public static void SnipeCommissions(GameState state, Rng rng)
    {
        if (!Enabled(state) || state.Commissions.Count == 0)
        {
            return;
        }

        CompetitionDef def = state.Data.Rivals.Competition;
        foreach (Commission c in state.Commissions.ToArray())
        {
            if (!rng.ChancePermille(def.SnipePermille * (1 + c.Grade)))
            {
                continue;
            }

            RivalStudio? taker = null;
            foreach (RivalStudio s in state.Market!.Studios)
            {
                if (!s.Closed && s.Reputation >= def.SnipeReputationBase + c.Grade * 10
                    && RivalSystem.InProduction(state, s) < RivalSystem.WorkCapacity(state, s)
                    && (taker is null || s.Reputation > taker.Reputation))
                {
                    taker = s;
                }
            }

            if (taker is null)
            {
                continue;
            }

            state.Commissions.Remove(c);
            RivalSystem.AddNews(state, $"{c.ClientName}的《{c.Title}》由{taker.Name}承制");
        }
    }

    /// <summary>时段权重‰：同时段 1000，不同时段 otherSlotWeight（玩家空时段 = 深夜档）。</summary>
    private static int SlotWeight(GameState state, RivalWork rival, string? slotId)
    {
        string mine = string.IsNullOrEmpty(slotId) ? "late-night" : slotId!;
        return rival.SlotId == mine ? 1000 : state.Data.Rivals.Competition.OtherSlotWeight;
    }

    private static bool Contains(IReadOnlyList<string> list, string value)
    {
        foreach (string s in list)
        {
            if (s == value)
            {
                return true;
            }
        }

        return false;
    }
}
