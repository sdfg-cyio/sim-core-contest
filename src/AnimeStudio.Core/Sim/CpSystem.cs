using System;
using System.Collections.Generic;
using AnimeStudio.Core.Data;
using AnimeStudio.Core.Model;

namespace AnimeStudio.Core.Sim;

/// <summary>
/// CP（v0.38，人物设计.md §六）。全程整数，不消耗随机数。
///   每播一话，演员表里每一对：涨幅 = (定位基础 × 两人平均适配度‰ ÷ 1000 + 两人回 relationshipHeatGain × 呈现‰ ÷ 1000) × 受众偏好‰ ÷ 1000。
///   受众偏好 = 1000 + Σ 人群占比 × max(0, 该人群对这对性别组合的关系偏好) × cpAudienceScale ÷ 10⁶；
///   性别组合：男女 = 恋爱、女女 = 百合、男男 = BL；一方「无 / 不明」= 通配，按作品声明（声明无感情线按恋爱）。
///   占比 = 一对的热度 ÷ 某角色所有对的热度之和（热度跨作品累积，Relationship.Heat）。
///   CP 之争：同一角色有两对占比 ≥ disputeShare，且他还没有官方 CP。
///   完结名实检查：只看主角；扣 nameCheckBase‰ × 主角各对占比里性别组合和声明对不上的部分（WorkAdjust 层）。
/// </summary>
public static class CpSystem
{
    /// <summary>每播一话（PopularitySystem 调用，总集篇跳过）。</summary>
    public static void OnEpisodeAired(GameState state, AnimeWork work, Episode episode, int presentation)
    {
        CharacterBalanceDef b = state.Data.Balance.Characters;
        List<int> fits = CharacterFitSystem.CastFit(state, work);
        Dictionary<string, int> shares = CharacterFitSystem.AudienceShares(state, work);
        bool paired = episode.CharacterIds.Count == 2;
        for (int i = 0; i < work.Cast.Count; i++)
        {
            for (int j = i + 1; j < work.Cast.Count; j++)
            {
                CastMember x = work.Cast[i], y = work.Cast[j];
                string tier = state.Data.CpTier(x.Role, y.Role);
                long gain = tier.Length > 0 && b.CpBase.TryGetValue(tier, out int baseHeat) ? (long)baseHeat * (fits[i] + fits[j]) / 2 / 1000 : 0;
                if (paired && episode.CharacterIds.Contains(x.CharacterId) && episode.CharacterIds.Contains(y.CharacterId))
                {
                    gain += (long)state.Data.Balance.RelationshipHeatGain * presentation / 1000;
                }

                if (gain <= 0)
                {
                    continue;
                }

                string relation = PairRelation(state, work, x.CharacterId, y.CharacterId);
                gain = gain * Preference(state, relation, shares) / 1000;
                Relationship r = state.GetRelationship(x.CharacterId, y.CharacterId, create: true)!;
                r.Heat += (int)gain;
            }
        }
    }

    /// <summary>这对的性别组合对应的关系类型（通配按作品声明，声明无感情线按恋爱）。</summary>
    public static string PairRelation(GameState state, AnimeWork work, int a, int b)
    {
        Gender ga = state.GetCharacter(a)?.Design.Gender ?? Gender.Unknown;
        Gender gb = state.GetCharacter(b)?.Design.Gender ?? Gender.Unknown;
        if (IsWildcard(ga) || IsWildcard(gb))
        {
            return work.Relation.Length == 0 || work.Relation == RelationIds.Ensemble ? RelationIds.Romance : work.Relation;
        }

        return ga != gb ? RelationIds.Romance : ga == Gender.Female ? RelationIds.Yuri : RelationIds.Bl;
    }

    public static bool IsWildcard(Gender g) => g is Gender.None or Gender.Unknown;

    /// <summary>受众偏好‰（只取正值）。受众没启用 = 1000。</summary>
    public static int Preference(GameState state, string relation, IReadOnlyDictionary<string, int> shares)
    {
        long sum = 0;
        foreach (AudienceGroupDef g in state.Data.Balance.Audience.Groups)
        {
            if (shares.TryGetValue(g.Id, out int share) && g.Relation.TryGetValue(relation, out int pref) && pref > 0)
            {
                sum += (long)share * pref;
            }
        }

        return (int)(1000 + sum * state.Data.Balance.Characters.CpAudienceScale / 1_000_000);
    }

    // ---- 占比、CP 之争 ----

    /// <summary>以某角色为准的各对占比‰（热度 &gt; 0 的对，占比降序、同占比按对方 Id）。</summary>
    public static List<(int Other, int Heat, int Share)> SharesOf(GameState state, int characterId)
    {
        var list = new List<(int Other, int Heat, int Share)>();
        long total = 0;
        foreach (Relationship r in state.Relationships)
        {
            if (r.Heat > 0 && (r.CharacterA == characterId || r.CharacterB == characterId))
            {
                list.Add((r.CharacterA == characterId ? r.CharacterB : r.CharacterA, r.Heat, 0));
                total += r.Heat;
            }
        }

        for (int i = 0; i < list.Count; i++)
        {
            list[i] = (list[i].Other, list[i].Heat, (int)(list[i].Heat * 1000L / Math.Max(1, total)));
        }

        list.Sort((x, y) => x.Share != y.Share ? y.Share.CompareTo(x.Share) : x.Other.CompareTo(y.Other));
        return list;
    }

    /// <summary>这个角色的官方 CP 对象（没定 = 0）。</summary>
    public static int OfficialPartner(GameState state, Character c)
    {
        IpRecord? ip = state.GetIp(c.IpId);
        if (ip is null || ip.OfficialCpA == 0)
        {
            return 0;
        }

        return ip.OfficialCpA == c.Id ? ip.OfficialCpB : ip.OfficialCpB == c.Id ? ip.OfficialCpA : 0;
    }

    /// <summary>CP 之争中的几对（占比 ≥ disputeShare；不到两对或他已有官方 CP = 空）。</summary>
    public static List<int> DisputeRivals(GameState state, Character c)
    {
        var rivals = new List<int>();
        if (OfficialPartner(state, c) != 0)
        {
            return rivals;
        }

        foreach ((int other, _, int share) in SharesOf(state, c.Id))
        {
            if (share >= state.Data.Balance.Characters.DisputeShare)
            {
                rivals.Add(other);
            }
        }

        return rivals.Count >= 2 ? rivals : new List<int>();
    }

    public static bool InDispute(GameState state, Character c) => DisputeRivals(state, c).Count >= 2;

    // ---- 官方 CP ----

    /// <summary>能不能把 a × b 定为官方 CP；能返回 null。要求：同一 IP、IP 还没定过、IP 至少完结了一部、不是承包作品的 IP。</summary>
    public static string? OfficialCpError(GameState state, int a, int b)
    {
        Character? x = state.GetCharacter(a), y = state.GetCharacter(b);
        if (x is null || y is null || a == b)
        {
            return "要选两个不同的角色。";
        }

        IpRecord? ip = state.GetIp(x.IpId);
        if (ip is null || x.IpId != y.IpId)
        {
            return "两个角色要属于同一个 IP。";
        }

        if (ip.OfficialCpA != 0)
        {
            return $"《{ip.Name}》已经定了官方 CP，不能撤销。";
        }

        if (ip.ClientOwned)
        {
            return "承包作品的 IP 归委托方，官方 CP 不由我们定。";
        }

        return IpSystem.WorksOf(state, ip.Id).Exists(w => w.Evaluated) ? null : "作品完结后才能定官方 CP。";
    }

    /// <summary>定官方 CP：两人里谁正处在 CP 之争，他落败那几对的另一方长期喜爱 −loserAffectionLoss‰。</summary>
    public static void SetOfficialCp(GameState state, int a, int b)
    {
        string? error = OfficialCpError(state, a, b);
        if (error is not null)
        {
            throw new ArgumentException(error);
        }

        Character x = state.GetCharacter(a)!, y = state.GetCharacter(b)!;
        var losers = new List<int>();
        int loserHeat = 0; // v0.44 大事记：落败的那几对里最热的一对
        foreach ((Character c, int partner) in new[] { (x, b), (y, a) })
        {
            List<(int Other, int Heat, int Share)> shares = SharesOf(state, c.Id);
            foreach (int other in DisputeRivals(state, c))
            {
                if (other != partner && !losers.Contains(other))
                {
                    losers.Add(other);
                }

                if (other != partner)
                {
                    foreach ((int o, int heat, _) in shares)
                    {
                        loserHeat = o == other ? Math.Max(loserHeat, heat) : loserHeat;
                    }
                }
            }
        }

        foreach (int id in losers)
        {
            Character? loser = state.GetCharacter(id);
            if (loser is not null)
            {
                loser.Affection -= (int)((long)loser.Affection * state.Data.Balance.Characters.LoserAffectionLoss / 1000);
            }
        }

        IpRecord ip = state.GetIp(x.IpId)!;
        ip.OfficialCpA = Math.Min(a, b);
        ip.OfficialCpB = Math.Max(a, b);

        // v0.44 大事记：有落败方 = 拆 CP，挂在该 IP 最新的一部作品上（Arg = 落败角色数）。
        AnimeWork? latest = null;
        foreach (AnimeWork w in state.Works)
        {
            latest = w.IpId == ip.Id && (latest is null || w.Id > latest.Id) ? w : latest;
        }

        if (losers.Count > 0 && latest is not null)
        {
            ChronicleSystem.Record(state, ChronicleTypes.CpSplit, latest, loserHeat, losers.Count.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }
    }

    // ---- 完结名实检查 ----

    /// <summary>
    /// 名实检查（‰，≤ 0）：声明无感情线、0 个角色、主角没有一对热度过上榜线时为 0。
    /// 恋爱 / 后宫 / 逆后宫要主角和异性；百合要女女；BL 要男男；通配的对算对得上。
    /// </summary>
    public static int NameCheck(GameState state, AnimeWork work)
    {
        CastMember? lead = work.Cast.Find(m => m.Role == CastRole.Lead);
        Character? c = lead is null ? null : state.GetCharacter(lead.CharacterId);
        if (c is null || work.Relation.Length == 0 || work.Relation == RelationIds.Ensemble)
        {
            return 0;
        }

        List<(int Other, int Heat, int Share)> shares = SharesOf(state, c.Id);
        if (!shares.Exists(s => s.Heat >= state.Data.Balance.Characters.ChartHeat))
        {
            return 0;
        }

        long mismatch = 0;
        foreach ((int other, _, int share) in shares)
        {
            Gender g = state.GetCharacter(other)?.Design.Gender ?? Gender.Unknown;
            if (!Matches(work.Relation, c.Design.Gender, g))
            {
                mismatch += share;
            }
        }

        return -(int)(state.Data.Balance.Characters.NameCheckBase * mismatch / 1000);
    }

    private static bool Matches(string relation, Gender lead, Gender other)
    {
        if (IsWildcard(lead) || IsWildcard(other))
        {
            return true;
        }

        return relation switch
        {
            RelationIds.Yuri => lead == Gender.Female && other == Gender.Female,
            RelationIds.Bl => lead == Gender.Male && other == Gender.Male,
            _ => lead != other,
        };
    }
}