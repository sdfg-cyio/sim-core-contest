using System.Collections.Generic;
using System.Linq;
using AnimeStudio.Core.Model;
using AnimeStudio.Core.Sim;

namespace AnimeStudio.Core.Content;

/// <summary>评分因子的显示文字（v0.19，界面用）。新因子在这里加一行显示名；没登记的因子显示 Id。</summary>
public static class ScoreText
{
    private static readonly Dictionary<string, string> Names = new()
    {
        [ScoreFactorIds.SlotFit] = "话型卡位置",
        [ScoreFactorIds.FeaturedAppeal] = "主角色魅力",
        [ScoreFactorIds.ElementType] = "题材擅长的话型",
        [ScoreFactorIds.Voice] = "声优",
        [ScoreFactorIds.Forced] = "强行交片",
        [ScoreFactorIds.Unfinished] = "未完成版",
        [ScoreFactorIds.Polish] = "余裕打磨",
        [ScoreFactorIds.SoftRule] = "系列构成",
        [ScoreFactorIds.CleanStructure] = "系列构成完整",
        [ScoreFactorIds.Novelty] = "题材新鲜度",
        [ScoreFactorIds.ToneClash] = "题材调性冲突",
        [ScoreFactorIds.CastSize] = "角色人数",
        [ScoreFactorIds.DuplicateArchetype] = "人设重复",
        [ScoreFactorIds.Stability] = "作画稳定度",
        [ScoreFactorIds.BadEnding] = "烂尾",
        [ScoreFactorIds.VoiceFame] = "声优名气",
        [ScoreFactorIds.Rival] = "同季竞品",
        [ScoreFactorIds.ExpectationGap] = "期待落差",
        [ScoreFactorIds.IpFans] = "IP 粉丝",
        [ScoreFactorIds.Promotion] = "宣传",
    };

    private static readonly Dictionary<string, string> Layers = new()
    {
        [ScoreLayers.EpisodePlan] = "企划",
        [ScoreLayers.Performance] = "表演",
        [ScoreLayers.Finish] = "完成度",
        [ScoreLayers.WorkPlan] = "企划",
        [ScoreLayers.WorkAdjust] = "整体",
        [ScoreLayers.Hype] = "期待",
    };

    private static readonly Dictionary<string, string> SoftRules = new()
    {
        [WorkEvaluationSystem.NoTurningBeforeClimax] = "高潮前没有转折",
        [WorkEvaluationSystem.Ep3Daily] = "第 3 话就是日常",
        [WorkEvaluationSystem.ThreeDailiesInARow] = "连续 3 话日常",
        [WorkEvaluationSystem.NoCharacterEpisode] = "有核心角色没有角色回",
    };

    public static string LayerName(string layer) => Layers.TryGetValue(layer, out string? n) ? n : layer;

    /// <summary>「声优 天城 真琴 +12%」这种一行。</summary>
    public static string Describe(ScoreFactor f)
    {
        string name = Names.TryGetValue(f.Id, out string? n) ? n : f.Id;
        string arg = f.Arg is null ? "" : " " + (SoftRules.TryGetValue(f.Arg, out string? rule) ? rule : f.Arg);
        return $"{name}{arg} {Pct(f.Value)}";
    }

    /// <summary>按层合并后影响最大的几条（同 Id 同层的因子先相加，如多名声优合成一条「声优」）。</summary>
    public static List<string> Top(IEnumerable<ScoreFactor> factors, int count)
    {
        return factors
            .GroupBy(f => (f.Layer, f.Id, Arg: f.Id == ScoreFactorIds.Voice ? null : f.Arg))
            .Select(g => new ScoreFactor { Layer = g.Key.Layer, Id = g.Key.Id, Arg = g.Key.Arg, Value = g.Sum(x => x.Value) })
            .Where(f => f.Value != 0)
            .OrderByDescending(f => System.Math.Abs(f.Value))
            .ThenBy(f => f.Id, System.StringComparer.Ordinal)
            .Take(count)
            .Select(Describe)
            .ToList();
    }

    /// <summary>观众（人）→「30.4万人」（v0.20）。</summary>
    public static string Viewers(long people) => $"{people / 10000}.{people % 10000 / 1000}万人";

    /// <summary>作品热度一行（v0.20）：「期待 +14% · 首话 30.4万人 → 现在 26.1万人（最高 31.0万人）」；没开播时给预计首话。</summary>
    public static string Heat(GameState state, AnimeWork work)
    {
        if (!state.Data.Balance.Heat.Enabled)
        {
            return string.Empty;
        }

        if (work.Hype <= 0)
        {
            int hype = HeatSystem.Hype(state.Data.Balance.Heat, HeatSystem.HypeFactors(state, work));
            return $"开播前期待 {Pct(hype - 1000)} · 预计首话 {Viewers(HeatSystem.PreviewPremiere(state, work))}";
        }

        // v0.22.1：work.Viewers 是「下一话预计」，完结后没有下一话了，显示最后一话的实际观众（以前会出现「现在」比「最高」还高）。
        long last = 0;
        int lastSlot = -1;
        foreach (Episode e in work.Episodes)
        {
            if (e.Viewers > 0 && e.AirSlot > lastSlot)
            {
                lastSlot = e.AirSlot;
                last = e.Viewers;
            }
        }

        string now = work.Evaluated ? $"最终 {Viewers(last)}" : $"下一话预计 {Viewers(work.Viewers)}";
        return $"期待 {Pct(work.Hype - 1000)} · 首话 {Viewers(work.PremiereViewers)} → {now}（最高 {Viewers(work.PeakViewers)}）";
    }

    /// <summary>分渠道收入一行（v0.20）。</summary>
    /// <summary>
    /// 观众眼中（v0.22）：完结后揭晓的关系 / 调性 + 观众构成（占比前 3）。没完结只显示时段（判定不明示）。
    /// </summary>
    public static string Audience(GameState state, AnimeWork work)
    {
        if (!DemographicSystem.Enabled(state))
        {
            return string.Empty;
        }

        string slot = DemographicSystem.SlotOf(state, work)?.Name ?? string.Empty;
        if (!work.Evaluated || string.IsNullOrEmpty(work.Mood))
        {
            return slot;
        }

        var composition = DemographicSystem.Composition(state, work);
        long total = 0;
        foreach (var c in composition)
        {
            total += c.People;
        }

        composition.Sort((a, b) => b.People.CompareTo(a.People));
        var top = new List<string>();
        for (int i = 0; i < composition.Count && i < 3 && total > 0; i++)
        {
            top.Add($"{composition[i].Group.Name} {composition[i].People * 100 / total}%");
        }

        string shifts = work.MoodShifts > 0 ? $"（风格突变 {work.MoodShifts} 次）" : string.Empty;
        return $"{slot} · 观众眼中：{DemographicSystem.MoodName(work.Mood)}·{DemographicSystem.RelationName(work.Relation)}番{shifts} · 主要观众 {string.Join(" / ", top)}";
    }

    public static string Channels(AnimeWork work) =>
        $"授权 {work.LicenseRevenue}万 · 配信 {work.StreamingRevenue}万 · BD/商品 {work.AftermarketRevenue}万";

    /// <summary>‰ → 「+12%」（保留一位小数时不足 1% 显示「+0.5%」）。</summary>
    public static string Pct(int permille) =>
        permille % 10 == 0 ? $"{permille / 10:+0;-0}%" : $"{(permille >= 0 ? "+" : "-")}{System.Math.Abs(permille) / 10}.{System.Math.Abs(permille) % 10}%";
}
