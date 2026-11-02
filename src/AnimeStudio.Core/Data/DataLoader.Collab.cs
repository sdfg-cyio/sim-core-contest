using System.Collections.Generic;

namespace AnimeStudio.Core.Data;

/// <summary>
/// v0.42 版权合作：balance.collab 段。
/// 校验：范围合法、评级表六档、档次 / 类 id 不重复、次要因素种类合法（题材 / 人群 / 维度存在）。不写这一段 = 不开版权合作。
/// </summary>
public static partial class DataLoader
{
    private static void ValidateCollab(GameData data, List<string> errors)
    {
        CollabBalanceDef c = data.Balance.Collab;
        if (c.Kinds.Count == 0 && c.Tiers.Count == 0)
        {
            return;
        }

        void CheckRange(string name, int value, int min, int max)
        {
            if (value < min || value > max)
            {
                errors.Add($"[balance] collab.{name} 超出范围 [{min},{max}]：{value}");
            }
        }

        CheckRange("offerWeeks", c.OfferWeeks, 1, 52);
        CheckRange("termWeeks", c.TermWeeks, 1, 520);
        CheckRange("shareEveryWeeks", c.ShareEveryWeeks, 1, 52);
        CheckRange("rollsPerIp", c.RollsPerIp, 0, 20);
        CheckRange("rollsPerMarketTier", c.RollsPerMarketTier, 0, 20);
        CheckRange("bizDevRolls", c.BizDevRolls, 0, 20);
        CheckRange("bizDevQuotePermille", c.BizDevQuotePermille, 0, 10_000);
        CheckRange("maxOffersPerSeason", c.MaxOffersPerSeason, 0, 100);
        CheckRange("airingFansPermille", c.AiringFansPermille, 0, 1000);
        CheckRange("valuePerTenThousandFans", c.ValuePerTenThousandFans, 0, 10_000);
        CheckRange("valueBase", c.ValueBase, 0, 100_000);
        CheckRange("heatFloor", c.HeatFloor, 0, 1000);
        CheckRange("heatFresh", c.HeatFresh, c.HeatFloor, 5000);
        CheckRange("heatAiring", c.HeatAiring, c.HeatFloor, 5000);
        CheckRange("freshWeeks", c.FreshWeeks, 0, 520);
        CheckRange("heatDecayPerSeason", c.HeatDecayPerSeason, 0, 1000);
        CheckRange("maxBoostPermille", c.MaxBoostPermille, 0, 10_000);
        CheckRange("referencePopularity", c.ReferencePopularity, 1, 1_000_000);
        CheckRange("referenceQuality", c.ReferenceQuality, 1, 100);
        CheckRange("maxActivePerIp", c.MaxActivePerIp, 1, 100);
        CheckRange("overSignFanPermille", c.OverSignFanPermille, 0, 1000);
        CheckRange("maxFanLossPermille", c.MaxFanLossPermille, 0, 1000);
        CheckRange("flopSharePermille", c.FlopSharePermille, 0, 1000);
        CheckRange("performanceMin", c.PerformanceMin, 0, 10_000);
        CheckRange("performanceMax", c.PerformanceMax, c.PerformanceMin, 10_000);
        CheckRange("exclusiveChance", c.ExclusiveChance, 0, 1000);
        CheckRange("exclusiveQuotePermille", c.ExclusiveQuotePermille, 0, 10_000);
        if (c.OfferChanceByRating.Count != 6 || c.OfferChanceByRating.Exists(x => x is < 0 or > 1000))
        {
            errors.Add("[balance] collab.offerChanceByRating 要六档（IP 评级 E～S），每档 0～1000。");
        }

        if (c.Tiers.Count == 0 || c.Kinds.Count == 0)
        {
            errors.Add("[balance] collab 要同时有 tiers 和 kinds。");
        }

        var tiers = new HashSet<string>();
        foreach (CollabTierDef t in c.Tiers)
        {
            if (t.Id.Length == 0 || !tiers.Add(t.Id) || string.IsNullOrWhiteSpace(t.Name) || t.Weight < 0 || t.MinRating is < 0 or > 5
                || t.QuotePermille is < 0 or > 10_000 || t.FlopPermille is < 0 or > 10_000)
            {
                errors.Add($"[balance] collab.tiers.{t.Id} 要有不重复的 id 和 name；weight ≥ 0、minRating 0～5、quotePermille / flopPermille 0～10000。");
            }
        }

        var kinds = new HashSet<string>();
        foreach (CollabKindDef k in c.Kinds)
        {
            string where = $"[balance] collab.kinds.{k.Id}";
            if (k.Id.Length == 0 || !kinds.Add(k.Id) || string.IsNullOrWhiteSpace(k.Name))
            {
                errors.Add($"{where} 要有不重复的 id 和 name。");
            }

            if (k.Weight < 0 || k.FeePermille is < 0 or > 100_000 || k.SharePermille is < 0 or > 1000 || k.SalesPermille is < 0 or > 100_000
                || k.FlopChance is < 0 or > 1000 || k.FlopFanPermille is < 0 or > 1000 || k.FanGainPermille is < 0 or > 1000)
            {
                errors.Add($"{where} weight ≥ 0、sharePermille / flopChance / flopFanPermille / fanGainPermille 0～1000、feePermille / salesPermille 0～100000。");
            }

            foreach (CollabBoostDef boost in k.Boosts)
            {
                string? bad = boost.Type switch
                {
                    CollabBoostTypes.Popularity or CollabBoostTypes.VoiceFame => null,
                    CollabBoostTypes.Element => ElementBoostValid(data, boost.Value) ? null : $"题材 / 大类 / 标签不存在：{boost.Value}",
                    CollabBoostTypes.Group => data.Balance.Audience.Groups.Exists(g => g.Id == boost.Value) ? null : $"人群不存在：{boost.Value}",
                    CollabBoostTypes.Dimension => Dimensions.IsValid(boost.Value) ? null : $"不是质量维度：{boost.Value}",
                    _ => $"type 要是 {string.Join("/", CollabBoostTypes.All)}：{boost.Type}",
                };
                if (bad is null && boost.Weight is < 0 or > 10_000)
                {
                    bad = $"weight 要 0～10000：{boost.Weight}";
                }

                if (bad is not null)
                {
                    errors.Add($"{where}.boosts {bad}");
                }
            }
        }
    }

    /// <summary>element 加成的 value：题材 id（带 / 不带命名空间）、大类、标签都认。</summary>
    private static bool ElementBoostValid(GameData data, string value) =>
        data.GetElement(value) is not null || data.Elements.Exists(e => e.Category == value || e.Tags.Contains(value));
}
