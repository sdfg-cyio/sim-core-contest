using System.Collections.Generic;
using AnimeStudio.Core.Data;
using AnimeStudio.Core.Model;
using AnimeStudio.Core.Sim;

namespace AnimeStudio.Core.Content;

/// <summary>看点的文字说明（v0.36，企划页、研究页用）：按这部作品的主题材算实际强度，写成「作画 +9%，作画工作量 −15%」。</summary>
public static class SellingPointText
{
    private static readonly string[] StrengthNames = { "小", "中", "大", "超大" };

    public static string StrengthName(int strength) => StrengthNames[System.Math.Max(0, System.Math.Min(3, strength - 1))];

    private static string AudienceName(GameData data, string id) =>
        data.Balance.Audience.Groups.Find(g => g.Id == id)?.Name ?? id;

    /// <summary>技法一行说明：形态 · 强度（适配题材标注）· 各条效果 · 人群 · 见效 · 使用价。elementIds = 作品题材（主题材在前）。</summary>
    public static string Describe(GameState state, SellingPointDef sp, IReadOnlyList<string> elementIds, AnimeWork? work = null)
    {
        if (sp.Kind == SellingPointKinds.Theme)
        {
            return $"内核 · {sp.Direction}";
        }

        if (!SellingPointSystem.Selectable(sp))
        {
            return $"效果 {sp.EffectVersion} 接入";
        }

        SellingPointBalanceDef b = SellingPointSystem.Balance(state);
        int strength = SellingPointSystem.Strength(sp, elementIds);
        bool fit = strength > sp.Strength;
        if (sp.Form == TechniqueForms.Mechanism)
        {
            // v0.37：机制组的效果写在 MechanismSystem，强度只放大成功加成。
            string price = sp.UseTier >= 1 && sp.UseTier <= b.UseCost.Count ? $" · 每部 {EraSystem.Cost(state, b.UseCost[sp.UseTier - 1])} 万" : "";
            return $"机制{(fit ? "（适配题材，成功加成高一档）" : "")} · {MechanismText.Describe(state, sp, work)}{price}";
        }

        var parts = new List<string> { $"{TechniqueForms.NameOf(sp.Form)} · {StrengthName(strength)}{(fit ? "（适配题材 +1 档）" : "")}" };
        foreach (TechniqueEffect e in sp.Flat)
        {
            int tenths = SellingPointSystem.EffectValue(state, b.FlatTenths, e, strength);
            parts.Add($"{TalentSystem.DimensionName(e.Dimension)} +{tenths / 10}.{System.Math.Abs(tenths % 10)} 点");
        }

        foreach (TechniqueEffect e in sp.Percent)
        {
            parts.Add($"{TalentSystem.DimensionName(e.Dimension)} {ScoreText.Pct(SellingPointSystem.EffectValue(state, b.PercentPermille, e, strength))}");
        }

        foreach (TechniqueEffect e in sp.Workload)
        {
            parts.Add($"{TalentSystem.DimensionName(e.Dimension)}工作量 {ScoreText.Pct(SellingPointSystem.EffectValue(state, b.WorkloadPermille, e, strength))}");
        }

        if (sp.Form == TechniqueForms.Stable)
        {
            parts.Add($"作画波动 −{(long)b.StableNoisePermille * SellingPointSystem.StrengthPermille(state, strength) / 10000}%");
        }
        else if (sp.Form == TechniqueForms.Timing)
        {
            parts.Add("福利话打码、首话口碑扣，完结 BD 加");
        }

        var audience = new List<string>();
        foreach (AudienceGroupDef g in state.Data.Balance.Audience.Groups)
        {
            if (sp.Audience.TryGetValue(g.Id, out int sign))
            {
                audience.Add(AudienceName(state.Data, g.Id) + (sign > 0 ? "+" : "−"));
            }
        }

        if (audience.Count > 0)
        {
            parts.Add("口碑 " + string.Join(" ", audience));
        }

        string payoff = sp.Form == TechniqueForms.Timing ? "" : sp.Payoff switch
        {
            TechniquePayoffs.Hype => "开播期待 +",
            TechniquePayoffs.Wom => "每话口碑 +",
            TechniquePayoffs.Tail => "完结 BD / 配信 +",
            _ => "",
        };
        if (payoff.Length > 0)
        {
            parts.Add(payoff);
        }

        List<int> cost = b.UseCost;
        if (sp.UseTier >= 1 && sp.UseTier <= cost.Count)
        {
            parts.Add($"每部 {EraSystem.Cost(state, cost[sp.UseTier - 1])} 万");
        }

        return string.Join(" · ", parts);
    }
}
