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
    };

    private static readonly Dictionary<string, string> Layers = new()
    {
        [ScoreLayers.EpisodePlan] = "企划",
        [ScoreLayers.Performance] = "表演",
        [ScoreLayers.Finish] = "完成度",
        [ScoreLayers.WorkPlan] = "企划",
        [ScoreLayers.WorkAdjust] = "整体",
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

    /// <summary>‰ → 「+12%」（保留一位小数时不足 1% 显示「+0.5%」）。</summary>
    public static string Pct(int permille) =>
        permille % 10 == 0 ? $"{permille / 10:+0;-0}%" : $"{(permille >= 0 ? "+" : "-")}{System.Math.Abs(permille) / 10}.{System.Math.Abs(permille) % 10}%";
}
