using System.Collections.Generic;

namespace AnimeStudio.Core.Data;

/// <summary>v0.44 大事记：balance.chronicle 段。校验潮流线范围、省工白名单里的技法存在且是技法。</summary>
public static partial class DataLoader
{
    private static void ValidateChronicle(GameData data, List<string> errors)
    {
        ChronicleBalanceDef c = data.Balance.Chronicle;
        if (c.TrendCold < 0 || c.TrendHot > 10_000 || c.TrendCold >= c.TrendHot)
        {
            errors.Add($"[balance] chronicle.trendCold / trendHot 要满足 0 ≤ cold < hot ≤ 10000：{c.TrendCold} / {c.TrendHot}");
        }

        foreach (string id in c.SaveTechniques)
        {
            if (data.GetSellingPoint(ContentIds.Qualify(id)) is not SellingPointDef sp || sp.Kind != SellingPointKinds.Technique)
            {
                errors.Add($"[balance] chronicle.saveTechniques 里的技法不存在：{id}");
            }
        }
    }
}
