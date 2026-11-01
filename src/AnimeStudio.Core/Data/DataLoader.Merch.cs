using System.Collections.Generic;

namespace AnimeStudio.Core.Data;

/// <summary>
/// v0.41 周边：balance.merch 段（六类、印法、范围）与题材周边表（merch_genres.json）。
/// 校验：类 id 不重复、参考价 / 开线费 / 弹性 / 覆盖人群合法、印法都在 MerchTargets 里、底本维度合法；
/// 题材周边的题材存在、类存在、印法偏好是 character / element / characterElement。
/// </summary>
public static partial class DataLoader
{
    private sealed class MerchGenresFile
    {
        public List<MerchGenreDef>? MerchGenres { get; set; }
    }

    private static void ValidateMerch(GameData data, List<string> errors)
    {
        MerchBalanceDef m = data.Balance.Merch;
        void CheckRange(string name, int value, int min, int max)
        {
            if (value < min || value > max)
            {
                errors.Add($"[balance] merch.{name} 超出范围 [{min},{max}]：{value}");
            }
        }

        CheckRange("linesPerMarketer", m.LinesPerMarketer, 0, 50);
        CheckRange("lockWeeks", m.LockWeeks, 0, 104);
        CheckRange("unitCostPermille", m.UnitCostPermille, 0, 1000);
        CheckRange("priceMinPermille", m.PriceMinPermille, 1, 1000);
        CheckRange("priceMaxPermille", m.PriceMaxPermille, 1000, 10000);
        CheckRange("maxQuantity", m.MaxQuantity, 1, 100_000_000);
        CheckRange("weeklyPacePermille", m.WeeklyPacePermille, 1, 1000);
        CheckRange("airingPoolPermille", m.AiringPoolPermille, 0, 1000);
        CheckRange("referencePopularity", m.ReferencePopularity, 1, 1_000_000);
        CheckRange("maxAttraction", m.MaxAttraction, 1, 100_000);
        CheckRange("pairCpBonus", m.PairCpBonus, 0, 10_000);
        CheckRange("referenceQuality", m.ReferenceQuality, 1, 100);
        CheckRange("suitableBonus", m.SuitableBonus, 0, 10_000);
        CheckRange("printBonus", m.PrintBonus, 0, 10_000);
        CheckRange("overlapSameTarget", m.OverlapSameTarget, 0, 10_000);
        CheckRange("overlapSameKind", m.OverlapSameKind, 0, 10_000);
        CheckRange("overlapOtherKind", m.OverlapOtherKind, 0, 10_000);
        CheckRange("eraToYear", m.EraToYear, m.EraFromYear, 3000);
        if (m.ElementByRating.Count is not (0 or 6))
        {
            errors.Add("[balance] merch.elementByRating 要么不写，要么六档（IP 评级 E～S）。");
        }

        var seen = new HashSet<string>();
        foreach (MerchKindDef k in m.Kinds)
        {
            string where = $"[balance] merch.kinds.{k.Id}";
            if (k.Id.Length == 0 || !seen.Add(k.Id) || string.IsNullOrWhiteSpace(k.Name))
            {
                errors.Add($"{where} 要有不重复的 id 和 name。");
            }

            if (k.Price <= 0 || k.OpenFee < 0 || k.Elasticity is < 0 or > 5000 || k.Reach is < 0 or > 1000 || k.EraStart is < 0 or > 5000)
            {
                errors.Add($"{where} price > 0、openFee ≥ 0、elasticity ∈ [0,5000]、reach ∈ [0,1000]、eraStart ∈ [0,5000]。");
            }

            if (k.Targets.Count == 0 || k.Targets.Exists(t => !((IList<string>)MerchTargets.All).Contains(t)))
            {
                errors.Add($"{where} targets 不能为空，可用：{string.Join("/", MerchTargets.All)}");
            }

            if (k.BaseDimension.Length > 0 && !Dimensions.IsValid(k.BaseDimension))
            {
                errors.Add($"{where} baseDimension 不是质量维度：{k.BaseDimension}");
            }

            if (k.Targets.Contains(MerchTargets.Work) && k.BaseDimension.Length == 0)
            {
                errors.Add($"{where} 印作品本身要写 baseDimension（读底本作品的哪一维）。");
            }
        }

        var genres = new HashSet<string>();
        for (int i = 0; i < data.MerchGenres.Count; i++)
        {
            MerchGenreDef g = data.MerchGenres[i];
            string where = $"[merch_genres[{i}]]({g.Element})";
            if (data.GetElement(g.Element) is null || !genres.Add(g.Element))
            {
                errors.Add($"{where} 题材不存在或重复。");
            }

            foreach (string kind in g.Kinds)
            {
                if (data.GetMerchKind(kind) is null)
                {
                    errors.Add($"{where} 没有这类周边：{kind}");
                }
            }

            if (g.Print is not (MerchTargets.Character or MerchTargets.Element or MerchTargets.CharacterElement))
            {
                errors.Add($"{where} print 要是 character / element / characterElement：{g.Print}");
            }
        }
    }
}
