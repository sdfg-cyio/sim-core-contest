using System.Collections.Generic;
using AnimeStudio.Core.Model;
using AnimeStudio.Core.Sim;
using Newtonsoft.Json.Linq;

namespace AnimeStudio.Core.Data;

/// <summary>
/// v0.38 人物（character_tags.json、character_fit.json、balance.characters）。
/// 校验：标签 id 合法不重复、类 / 部件槽合法、流行区间、偏好人群存在；适配表两端存在且类对得上、档合法；
/// CP 档在 balance.characters.cpBase 里；原作生成用到的关系类型、定位存在。
/// </summary>
public static partial class DataLoader
{
    private sealed class CharacterTagsFile
    {
        public List<CharacterTagDef>? CharacterTags { get; set; }
    }

    private sealed class CharacterFitFile
    {
        public List<CharacterFitDef>? CharacterFit { get; set; }
    }

    private static void QualifyCharacterFit(JObject item, string ns)
    {
        QualifyField(item, "personality", ns);
        QualifyField(item, "tag", ns);
        QualifyField(item, "element", ns);
        // other 可能是定位（机制 id，不带命名空间）；是定位就不补。
        string other = (string?)item["other"] ?? string.Empty;
        if (other.Length > 0 && CastRoles.Parse(other) is null)
        {
            QualifyField(item, "other", ns);
        }
    }

    private static void ValidateCharacters(GameData data, List<string> errors)
    {
        var groups = new List<string>();
        foreach (AudienceGroupDef g in data.Balance.Audience.Groups)
        {
            groups.Add(g.Id);
        }

        var seen = new HashSet<string>();
        for (int i = 0; i < data.CharacterTags.Count; i++)
        {
            CharacterTagDef t = data.CharacterTags[i];
            string where = $"[character_tags[{i}]]({t.Id})";
            CheckContentId(t.Id, where, "人物标签", seen, errors);
            if (string.IsNullOrWhiteSpace(t.Name) || !((IList<string>)CharacterTagKinds.All).Contains(t.Kind))
            {
                errors.Add($"{where} 缺少 name，或 kind 不是 {string.Join(" / ", CharacterTagKinds.All)}。");
            }

            if ((t.Kind == CharacterTagKinds.Look) != ((IList<string>)LookSlots.All).Contains(t.Slot))
            {
                errors.Add($"{where} 外貌萌点要写合法的 slot（{string.Join(" / ", LookSlots.All)}），别的类不写。");
            }

            if (t.Years.Count != 0 && (t.Years.Count != 2 || t.Years[0] > t.Years[1]))
            {
                errors.Add($"{where} years 要写 [起, 止]。");
            }

            foreach (string a in t.Audience)
            {
                if (!groups.Contains(a))
                {
                    errors.Add($"{where} 偏好人群不存在：{a}");
                }
            }

            if (t.SuggestRace.Length > 0 && data.GetCharacterTag(t.SuggestRace)?.Kind != CharacterTagKinds.Race)
            {
                errors.Add($"{where} suggestRace 不是种族：{t.SuggestRace}");
            }
        }

        if (data.CharacterTags.Count > 0 && data.GetCharacterTag(CharacterFitSystem.HumanRaceId)?.Kind != CharacterTagKinds.Race)
        {
            errors.Add($"[character_tags] 缺少默认种族 {CharacterFitSystem.HumanRaceId}。");
        }

        CharacterBalanceDef b = data.Balance.Characters;
        for (int i = 0; i < data.CharacterFits.Count; i++)
        {
            CharacterFitDef f = data.CharacterFits[i];
            string where = $"[character_fit[{i}]]";
            bool ok = f.Kind switch
            {
                CharacterFitKinds.Fit => data.GetCharacterTag(f.Personality)?.Kind == CharacterTagKinds.Personality
                    && (CastRoles.Parse(f.Other) is not null || data.GetCharacterTag(f.Other) is { Kind: not CharacterTagKinds.Personality })
                    && f.Tier is FitTiers.Classic or FitTiers.Contrast,
                CharacterFitKinds.Genre => data.GetCharacterTag(f.Tag)?.Kind is CharacterTagKinds.Trait or CharacterTagKinds.Race
                    && data.GetElement(f.Element) is not null,
                CharacterFitKinds.Cp => CastRoles.Parse(f.RoleA) is not null && CastRoles.Parse(f.RoleB) is not null && b.CpBase.ContainsKey(f.Tier),
                _ => false,
            };
            if (!ok)
            {
                errors.Add($"{where} 类不对、两端不存在或档不合法：{f.Kind} {f.Personality}{f.Tag}{f.RoleA} × {f.Other}{f.Element}{f.RoleB}（{f.Tier}）");
            }
        }

        if (b.CastMax is < 1 or > 12 || b.DisputeShare is < 1 or > 500 || b.FitSoftCap < 1 || b.SourceFitChance is < 0 or > 1000)
        {
            errors.Add("[balance] characters：castMax ∈ [1, 12]、disputeShare ∈ [1, 500]、fitSoftCap ≥ 1、sourceFitChance ∈ [0, 1000]。");
        }

        foreach (string key in b.SourceRelations.Keys)
        {
            if (!((IList<string>)RelationIds.All).Contains(key))
            {
                errors.Add($"[balance] characters.sourceRelations 未知关系类型：{key}");
            }
        }

        foreach (Dictionary<string, int> table in new[] { b.SourceBattleRoles, b.SourceDailyRoles })
        {
            foreach (string key in table.Keys)
            {
                CastRole? role = CastRoles.Parse(key);
                if (role is null or CastRole.Lead or CastRole.Partner)
                {
                    errors.Add($"[balance] characters 原作定位权重只能写主角、搭档以外的定位：{key}");
                }
            }
        }
    }
}
