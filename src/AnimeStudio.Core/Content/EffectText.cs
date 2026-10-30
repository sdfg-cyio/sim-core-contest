using System.Collections.Generic;
using AnimeStudio.Core.Data;

namespace AnimeStudio.Core.Content;

/// <summary>事件选项效果 → 玩家看得懂的中文（v0.17，事件弹窗「选项代价」）。解析失败时原样返回。</summary>
public static class EffectText
{
    public static string Describe(string effect)
    {
        if (!IncidentEffects.TryParse(effect, out IncidentEffects.Parsed p, out _))
        {
            return effect;
        }

        string who = p.Target switch
        {
            "employee" => "本人",
            "pair" => "两人",
            "team" => "全队",
            "process" => "本工序",
            "episode" => "本话",
            "character" => "角色",
            "work" => "本作",
            "other" => "另一人",
            "all" => "全员",
            "president" => "社长",
            "studio" => "工作室",
            _ => p.Target,
        };
        string sign = p.Value > 0 ? "+" : string.Empty;
        return p.Verb switch
        {
            // v0.28 新效果
            "pay" => $"{who}发 {p.Value} 周周薪的奖金",
            "hold" => $"本工序停 {p.Value} 周",
            "assist" => $"剩下的 {p.Value / 10}% 交给外包（按外包价付钱）",
            "hype" => $"期待 / 观众 {sign}{p.Value / 10}%",
            "delay" => $"之后各话晚 {p.Value} 周播出",
            "star" => $"星级进度 +{p.Value}",
            "standing" => $"外单信誉 {sign}{p.Value}",
            "payAll" => $"每人 {p.Value} 万",
            "leave" => $"{who}休假 {p.Value} 周",
            "overtime" => p.Value != 0 ? $"{who}开始加班" : $"{who}停止加班",
            "morale" => $"{who}士气 {sign}{p.Value}",
            "loyalty" => $"{who}忠诚 {sign}{p.Value / 10}",
            "fatigue" => $"{who}疲劳 {sign}{p.Value / 10}",
            "salary" => $"{who}周薪 {sign}{p.Value / 10}%",
            "retake" => $"重做 {p.Value / 10}% 工作量", // v0.31：玩家返工已删除，事件效果改叫「重做」
            "bonus" => $"质量 +{p.Value}",
            "swap" => "改成角色回",
            "attention" => $"关注度 {sign}{p.Value}",
            "affection" => $"喜爱 {sign}{p.Value}",
            "funds" => $"资金 {sign}{p.Value}万",
            "castAttention" => $"全体角色关注度 {sign}{p.Value / 10}%",
            _ => effect,
        };
    }

    public static string DescribeAll(IReadOnlyList<string> effects)
    {
        if (effects.Count == 0)
        {
            return "没有直接影响";
        }

        var parts = new List<string>();
        foreach (string e in effects)
        {
            parts.Add(Describe(e));
        }

        return string.Join("、", parts);
    }

    /// <summary>
    /// v0.29：事件里的钱是 2003 年物价，结算时 × 年代成本；文案里「N 万」「N万」照同一倍率改成当年的数（界面显示用）。
    /// costFactor = EraSystem.CostFactor（‰），1000 时原样返回。
    /// </summary>
    public static string ScaleMoney(string text, int costFactor)
    {
        if (costFactor == 1000 || string.IsNullOrEmpty(text))
        {
            return text;
        }

        return System.Text.RegularExpressions.Regex.Replace(text, @"(\d+)(\s*万)", m =>
            (long.Parse(m.Groups[1].Value) * costFactor / 1000).ToString() + m.Groups[2].Value);
    }
}
