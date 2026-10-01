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
            _ => p.Target,
        };
        string sign = p.Value > 0 ? "+" : string.Empty;
        return p.Verb switch
        {
            "leave" => $"{who}休假 {p.Value} 周",
            "overtime" => p.Value != 0 ? $"{who}开始加班" : $"{who}停止加班",
            "morale" => $"{who}士气 {sign}{p.Value / 10}",
            "loyalty" => $"{who}忠诚 {sign}{p.Value / 10}",
            "fatigue" => $"{who}疲劳 {sign}{p.Value / 10}",
            "salary" => $"{who}周薪 {sign}{p.Value / 10}%",
            "retake" => $"返工 {p.Value / 10}% 工作量",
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
}
