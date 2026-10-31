using System;
using System.Collections.Generic;
using AnimeStudio.Core.Common;
using AnimeStudio.Core.Data;
using AnimeStudio.Core.Model;

namespace AnimeStudio.Core.Sim;

/// <summary>
/// 随机人物设定（v0.38，人物设计.md §八）：原作角色生成、捏人界面的「一键随机」。
/// 每一项属性（种族、性格、设定萌点、外貌）先掷一次：sourceFitChance‰ 按适配加权抽，否则均匀抽——所以原作角色可能适配，也可能不适配。
///   种族：人类权重 sourceHumanWeight，有题材适配的种族 sourceRaceFitWeight（均匀模式也是 1），其余 1；
///   性格：适配模式下流行区间内 / 常青的权重 3，其余 1；
///   设定萌点 0～2 个：适配模式下和性格有适配或和题材适配的权重 4，其余 1；
///   外貌：发型、发色总有，眼睛、配饰各 sourceLookChance‰；适配模式下和性格有适配的权重 4。
///   性别由调用方给（原作按关系类型配）；机器人、幽灵有 sourceGenderlessChance‰ 是「无 / 不明」。
/// </summary>
public static class CharacterGenerator
{
    public static CharacterDesign RandomDesign(GameData data, Rng rng, IReadOnlyList<string> elementIds, int year, Gender gender)
    {
        CharacterBalanceDef b = data.Balance.Characters;
        var d = new CharacterDesign { Gender = gender };

        List<CharacterTagDef> races = data.CharacterTagsOf(CharacterTagKinds.Race);
        bool fitRace = rng.ChancePermille(b.SourceFitChance);
        d.RaceId = races.Count == 0 ? CharacterFitSystem.HumanRaceId : Weighted(rng, races, t =>
            t.Id == CharacterFitSystem.HumanRaceId ? b.SourceHumanWeight
            : fitRace && GenreFit(data, t.Id, elementIds) ? b.SourceRaceFitWeight : 1).Id;

        List<CharacterTagDef> personalities = data.CharacterTagsOf(CharacterTagKinds.Personality);
        bool fitPersonality = rng.ChancePermille(b.SourceFitChance);
        d.PersonalityId = personalities.Count == 0 ? string.Empty
            : Weighted(rng, personalities, t => fitPersonality && CharacterFitSystem.InTrend(t, year) ? 3 : 1).Id;

        List<CharacterTagDef> traits = data.CharacterTagsOf(CharacterTagKinds.Trait);
        bool fitTraits = rng.ChancePermille(b.SourceFitChance);
        int traitCount = rng.Next(3);
        for (int i = 0; i < traitCount && traits.Count > 0; i++)
        {
            CharacterTagDef t = Weighted(rng, traits, x => d.TraitIds.Contains(x.Id) ? 0
                : fitTraits && (data.FitTier(d.PersonalityId, x.Id).Length > 0 || GenreFit(data, x.Id, elementIds)) ? 4 : 1);
            if (!d.TraitIds.Contains(t.Id))
            {
                d.TraitIds.Add(t.Id);
            }
        }

        bool fitLooks = rng.ChancePermille(b.SourceFitChance);
        foreach (string slot in LookSlots.All)
        {
            bool always = slot is LookSlots.Hairstyle or LookSlots.HairColor;
            List<CharacterTagDef> options = data.CharacterTags.FindAll(t => t.Kind == CharacterTagKinds.Look && t.Slot == slot);
            if (options.Count > 0 && (always || rng.ChancePermille(b.SourceLookChance)))
            {
                d.LookIds.Add(Weighted(rng, options, t => fitLooks && data.FitTier(d.PersonalityId, t.Id).Length > 0 ? 4 : 1).Id);
            }
        }

        if (d.RaceId is "core:robot" or "core:ghost" && rng.ChancePermille(b.SourceGenderlessChance))
        {
            d.Gender = rng.Next(2) == 0 ? Gender.None : Gender.Unknown;
        }

        int month = 1 + rng.Next(12);
        d.Birthday = month * 100 + 1 + rng.Next(month == 2 ? 28 : month is 4 or 6 or 9 or 11 ? 30 : 31);
        return d;
    }

    /// <summary>按性别从名字池取名（「无 / 不明」用中性池），姓用 ip.surnames；和 taken 重名时最多重试 8 次。</summary>
    public static string RandomName(GameData data, Rng rng, Gender gender, List<string> taken)
    {
        CharacterBalanceDef b = data.Balance.Characters;
        List<string> pool = gender switch { Gender.Male => b.MaleNames, Gender.Female => b.FemaleNames, _ => b.NeutralNames };
        List<string> surnames = data.Balance.Ip.Surnames;
        for (int attempt = 0; attempt < 8; attempt++)
        {
            string surname = surnames.Count == 0 ? "" : surnames[rng.Next(surnames.Count)];
            string given = pool.Count == 0 ? $"角色{taken.Count + 1}" : pool[rng.Next(pool.Count)];
            string name = surname.Length == 0 ? given : $"{surname} {given}";
            if (!taken.Contains(name))
            {
                return name;
            }
        }

        return $"角色{taken.Count + 1}";
    }

    /// <summary>原作自带的关系类型：按 sourceRelations 权重抽，当年潮流片类型 × sourceFashionRelation‰。</summary>
    public static string SourceRelation(GameState state, Rng rng)
    {
        CharacterBalanceDef b = state.Data.Balance.Characters;
        string fashion = state.Market?.Fashion?.Relation ?? string.Empty;
        var options = new List<string>();
        var weights = new List<int>();
        foreach (string id in RelationIds.All)
        {
            int w = b.SourceRelations.TryGetValue(id, out int v) ? v : 0;
            options.Add(id);
            weights.Add(id == fashion ? (int)((long)w * b.SourceFashionRelation / 1000) : w);
        }

        int index = WeightedIndex(rng, weights);
        return index < 0 ? RelationIds.Ensemble : options[index];
    }

    /// <summary>
    /// 原作角色（count 人，0 = 无角色）：性别按关系类型配（恋爱 = 主角 + 异性搭档；百合两女；BL 两男；后宫男主 + 女性；
    /// 逆后宫女主 + 男性；无感情线随机）。定位：第 1 人主角、第 2 人搭档，其余按主题材调性加权（热血 / 沉重为主用战斗表，否则日常表）。
    /// </summary>
    public static List<RightsCharacter> SourceCast(GameState state, Rng rng, string relation, IReadOnlyList<string> elementIds, int count)
    {
        CharacterBalanceDef b = state.Data.Balance.Characters;
        int year = GameClock.GetDate(state.WeekIndex, state.StartYear).Year;
        Gender lead = relation switch
        {
            RelationIds.Harem or RelationIds.Bl => Gender.Male,
            RelationIds.ReverseHarem or RelationIds.Yuri => Gender.Female,
            _ => rng.Next(2) == 0 ? Gender.Male : Gender.Female,
        };
        Gender opposite = lead == Gender.Male ? Gender.Female : Gender.Male;
        Dictionary<string, int> roleTable = BattleMood(state.Data, elementIds) ? b.SourceBattleRoles : b.SourceDailyRoles;
        var roles = new List<CastRole>();
        var roleWeights = new List<int>();
        foreach (CastRole r in CastRoles.All) // 按固定顺序，不遍历字典
        {
            roles.Add(r);
            roleWeights.Add(roleTable.TryGetValue(CastRoles.Id(r), out int w) ? w : 0);
        }

        var cast = new List<RightsCharacter>();
        var names = new List<string>();
        for (int i = 0; i < count; i++)
        {
            Gender gender = i == 0 ? lead : relation switch
            {
                RelationIds.Romance => i == 1 ? opposite : RandomGender(rng),
                RelationIds.Yuri or RelationIds.Bl => i == 1 ? lead : RandomGender(rng),
                RelationIds.Harem or RelationIds.ReverseHarem => opposite,
                _ => RandomGender(rng),
            };
            int pick = i < 2 ? -1 : WeightedIndex(rng, roleWeights);
            CastRole role = i == 0 ? CastRole.Lead : i == 1 ? CastRole.Partner : pick < 0 ? CastRole.Support : roles[pick];
            CharacterDesign design = RandomDesign(state.Data, rng, elementIds, year, gender);
            string name = RandomName(state.Data, rng, design.Gender, names);
            names.Add(name);
            cast.Add(new RightsCharacter { Name = name, Design = design, Role = role });
        }

        return cast;
    }

    private static Gender RandomGender(Rng rng) => rng.Next(2) == 0 ? Gender.Male : Gender.Female;

    /// <summary>主题材的调性以热血 / 沉重为主。</summary>
    private static bool BattleMood(GameData data, IReadOnlyList<string> elementIds)
    {
        ElementDef? main = elementIds.Count == 0 ? null : data.GetElement(elementIds[0]);
        if (main is null)
        {
            return false;
        }

        int Get(string id) => main.Mood.TryGetValue(id, out int v) ? v : 0;
        return Get(MoodIds.Passion) + Get(MoodIds.Heavy) > Get(MoodIds.Healing) + Get(MoodIds.Comedy);
    }

    private static bool GenreFit(GameData data, string tagId, IReadOnlyList<string> elementIds)
    {
        foreach (string e in elementIds)
        {
            if (data.GenreFits(tagId, e))
            {
                return true;
            }
        }

        return false;
    }

    private static CharacterTagDef Weighted(Rng rng, List<CharacterTagDef> items, Func<CharacterTagDef, int> weight)
    {
        var weights = new List<int>();
        foreach (CharacterTagDef t in items)
        {
            weights.Add(Math.Max(0, weight(t)));
        }

        int index = WeightedIndex(rng, weights);
        return items[index < 0 ? rng.Next(items.Count) : index];
    }

    /// <summary>按权重抽下标；总权重 0 返回 −1（不消耗随机数）。</summary>
    private static int WeightedIndex(Rng rng, List<int> weights)
    {
        int total = 0;
        foreach (int w in weights)
        {
            total += Math.Max(0, w);
        }

        if (total <= 0)
        {
            return -1;
        }

        int pick = rng.Next(total);
        for (int i = 0; i < weights.Count; i++)
        {
            int w = Math.Max(0, weights[i]);
            if (pick < w)
            {
                return i;
            }

            pick -= w;
        }

        return weights.Count - 1;
    }
}