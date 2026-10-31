using System.Collections.Generic;
using Newtonsoft.Json.Linq;

namespace AnimeStudio.Core.Data;

/// <summary>
/// v0.36 看点（selling_points.json）与搭配表（pairings.json）。
/// 校验：id 合法不重复；技法的维度、形态、强度、效果条目、人群、见效、使用价档合法；适配题材存在；互斥对象存在且互相登记；
/// 搭配表两端存在、档在表的范围内；balance.sellingPoints 的档位表长度对得上。
/// </summary>
public static partial class DataLoader
{
    private sealed class SellingPointsFile
    {
        public List<SellingPointDef>? SellingPoints { get; set; }
    }

    private sealed class PairingsFile
    {
        public List<PairingDef>? Pairings { get; set; }
    }

    private static void QualifySellingPoint(JObject item, string ns)
    {
        QualifyField(item, "id", ns);
        QualifyList(item["genres"], ns);
        QualifyList(item["conflicts"], ns);
    }

    private static void QualifyPairing(JObject item, string ns)
    {
        QualifyField(item, "a", ns);
        QualifyField(item, "b", ns);
    }

    private static void QualifyList(JToken? token, string ns)
    {
        if (token is not JArray array)
        {
            return;
        }

        for (int i = 0; i < array.Count; i++)
        {
            if (array[i].Type == JTokenType.String)
            {
                array[i] = ContentIds.Qualify((string?)array[i] ?? string.Empty, ns);
            }
        }
    }

    private static void ValidateSellingPoints(GameData data, List<string> errors)
    {
        var seen = new HashSet<string>();
        var groups = new List<string>();
        foreach (AudienceGroupDef g in data.Balance.Audience.Groups)
        {
            groups.Add(g.Id);
        }

        for (int i = 0; i < data.SellingPoints.Count; i++)
        {
            SellingPointDef sp = data.SellingPoints[i];
            string where = $"[selling_points[{i}]]({sp.Id})";
            CheckContentId(sp.Id, where, "看点", seen, errors);
            if (string.IsNullOrWhiteSpace(sp.Name) || (sp.Kind != SellingPointKinds.Theme && sp.Kind != SellingPointKinds.Technique))
            {
                errors.Add($"{where} 缺少 name，或 kind 不是 theme / technique。");
                continue;
            }

            if (sp.Kind == SellingPointKinds.Theme)
            {
                continue;
            }

            if (!Dimensions.IsValid(sp.Dimension) || !((IList<string>)TechniqueForms.All).Contains(sp.Form))
            {
                errors.Add($"{where} dimension / form 不合法：{sp.Dimension} / {sp.Form}");
            }

            if (sp.Strength is < 1 or > 3 || sp.UseTier is < 1 or > 3)
            {
                errors.Add($"{where} strength / useTier ∉ [1,3]。");
            }

            foreach (TechniqueEffect e in Effects(sp))
            {
                if (!Dimensions.IsValid(e.Dimension) || e.Share is < -1000 or > 1000 || e.Share == 0)
                {
                    errors.Add($"{where} 效果条目维度不合法或 share ∉ [−1000,1000]\\{{0}}：{e.Dimension} / {e.Share}");
                }
            }

            foreach (KeyValuePair<string, int> a in sp.Audience)
            {
                if (!groups.Contains(a.Key) || (a.Value != 1 && a.Value != -1))
                {
                    errors.Add($"{where} audience.{a.Key} 人群不存在或值不是 ±1。");
                }
            }

            if (sp.Payoff.Length > 0 && sp.Payoff is not (TechniquePayoffs.Hype or TechniquePayoffs.Wom or TechniquePayoffs.Tail))
            {
                errors.Add($"{where} payoff 不合法：{sp.Payoff}");
            }

            foreach (string g in sp.Genres)
            {
                if (data.GetElement(g) is null)
                {
                    errors.Add($"{where} 适配题材不存在：{g}");
                }
            }
        }

        // 成对互斥要两边都登记，且对象是技法。
        foreach (SellingPointDef sp in data.SellingPoints)
        {
            foreach (string other in sp.Conflicts)
            {
                SellingPointDef? o = data.GetSellingPoint(other);
                if (o is null || o.Kind != SellingPointKinds.Technique || !o.Conflicts.Contains(sp.Id))
                {
                    errors.Add($"[selling_points]({sp.Id}) 互斥 {other} 不存在、不是技法或没有反向登记。");
                }
            }
        }

        // v0.37 专属卡：所属技法存在且是机制组，摆放合法；balance.mechanism.cards 的键都是专属卡。
        for (int i = 0; i < data.EpisodeTypes.Count; i++)
        {
            EpisodeTypeDef t = data.EpisodeTypes[i];
            if (!t.IsExclusive)
            {
                if (t.Placement.Length > 0)
                {
                    errors.Add($"[episode_types[{i}]]({t.Id}) 普通卡不能写 placement。");
                }

                continue;
            }

            SellingPointDef? owner = data.GetSellingPoint(t.Technique);
            if (owner is null || owner.Form != TechniqueForms.Mechanism)
            {
                errors.Add($"[episode_types[{i}]]({t.Id}) 所属技法 {t.Technique} 不存在或不是机制组。");
            }

            if (!((IList<string>)CardPlacements.All).Contains(t.Placement))
            {
                errors.Add($"[episode_types[{i}]]({t.Id}) placement 不合法：{t.Placement}（可用：{string.Join("/", CardPlacements.All)}）");
            }
        }

        foreach (string key in data.Balance.Mechanism.Cards.Keys)
        {
            if (data.GetEpisodeType(key)?.IsExclusive != true)
            {
                errors.Add($"[balance] mechanism.cards.{key} 不是专属卡。");
            }
        }

        SellingPointBalanceDef b = data.Balance.SellingPoints;
        for (int i = 0; i < data.Pairings.Count; i++)
        {
            PairingDef p = data.Pairings[i];
            string where = $"[pairings[{i}]]({p.Kind} {p.A} × {p.B})";
            bool ok = p.Kind switch
            {
                PairingKinds.Genre => data.GetElement(p.A) is not null && data.GetElement(p.B) is not null && p.Tier >= 1 && p.Tier < b.GenrePairPermille.Count,
                PairingKinds.ThemeGenre => IsTheme(data, p.A) && data.GetElement(p.B) is not null && p.Tier >= 1 && p.Tier < b.ThemeGenrePermille.Count,
                PairingKinds.Theme => IsTheme(data, p.A) && IsTheme(data, p.B) && (p.Tier == 2 || p.Tier == -2),
                _ => false,
            };
            if (!ok)
            {
                errors.Add($"{where} 类不对、两端不存在或档超出 balance.sellingPoints 的表。");
            }
        }

        if (data.SellingPoints.Count > 0)
        {
            if (b.StrengthPermille.Count != 4 || b.UseCost.Count != 3)
            {
                errors.Add("[balance] sellingPoints.strengthPermille 要 4 档（小 / 中 / 大 / 适配超大）、useCost 要 3 档。");
            }

            foreach (string d in Dimensions.All)
            {
                if (!b.FlatTenths.ContainsKey(d) || !b.PercentPermille.ContainsKey(d) || !b.WorkloadPermille.ContainsKey(d))
                {
                    errors.Add($"[balance] sellingPoints.flatTenths / percentPermille / workloadPermille 缺维度 {d}。");
                }
            }
        }
    }

    private static bool IsTheme(GameData data, string id) => data.GetSellingPoint(id)?.Kind == SellingPointKinds.Theme;

    private static IEnumerable<TechniqueEffect> Effects(SellingPointDef sp)
    {
        foreach (TechniqueEffect e in sp.Flat) yield return e;
        foreach (TechniqueEffect e in sp.Percent) yield return e;
        foreach (TechniqueEffect e in sp.Workload) yield return e;
    }
}
