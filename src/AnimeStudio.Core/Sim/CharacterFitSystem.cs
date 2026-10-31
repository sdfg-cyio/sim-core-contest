using System;
using System.Collections.Generic;
using AnimeStudio.Core.Data;
using AnimeStudio.Core.Model;

namespace AnimeStudio.Core.Sim;

/// <summary>一条命中的适配（捏人卡面列出，例如「傲娇 × 双马尾 经典」）。</summary>
public sealed class FitHit
{
    /// <summary>CharacterFitKinds.Fit / Genre。</summary>
    public string Kind { get; set; } = string.Empty;

    /// <summary>fit：性格；genre：设定萌点 / 种族。</summary>
    public string A { get; set; } = string.Empty;

    /// <summary>fit：另一方（标签 id 或定位 id）；genre：题材。</summary>
    public string B { get; set; } = string.Empty;

    /// <summary>classic / contrast；genre 为空。</summary>
    public string Tier { get; set; } = string.Empty;

    public int Permille { get; set; }

    /// <summary>算进适配度（反差：一人只算最强一条、一部同组合只算一次，没算的为 false）。</summary>
    public bool Counted { get; set; } = true;
}

/// <summary>
/// 适配度与市场系数（v0.38，人物设计.md §五）。全程整数，不消耗随机数。
///   适配度 = 1000‰ + 软钳(Σ 命中的适配点)：性格 × 设定萌点 / 外貌萌点 / 种族 / 定位（经典 / 反差）、设定萌点 / 种族 × 本作题材。
///   反差：同一角色多条只算第一条（档位都一样，按标签顺序取）；同一部作品同一组合只算一次，归分量最高的人（同分量按演员表顺序）。
///   市场系数 = 1000‰ + Σ 标签（常青 / 流行区间内）+ Σ 标签 × 偏好人群在本作观众里的占比。只加不减，不算角色魅力。
/// 读到：人气增长（适配度 × 市场系数）、单话「主角色魅力」（适配度 − 1000）、CP 热度（两人平均适配度）。
/// </summary>
public static class CharacterFitSystem
{
    public const string HumanRaceId = "core:human";

    /// <summary>角色带的全部标签：性格、种族、设定萌点、外貌萌点（市场系数用）。</summary>
    public static List<string> TagsOf(CharacterDesign d)
    {
        var tags = new List<string> { d.PersonalityId, d.RaceId };
        tags.AddRange(d.TraitIds);
        tags.AddRange(d.LookIds);
        return tags;
    }

    /// <summary>不看演员表的命中（反差还没去重）：性格 × 种族 / 设定萌点 / 外貌萌点 / 定位，设定萌点 / 种族 × 题材。</summary>
    public static List<FitHit> RawHits(GameData data, CharacterDesign d, CastRole role, IReadOnlyList<string> elementIds)
    {
        CharacterBalanceDef b = data.Balance.Characters;
        var hits = new List<FitHit>();
        var others = new List<string> { d.RaceId };
        others.AddRange(d.TraitIds);
        others.AddRange(d.LookIds);
        others.Add(CastRoles.Id(role));
        foreach (string other in others)
        {
            string tier = data.FitTier(d.PersonalityId, other);
            if (tier.Length > 0)
            {
                hits.Add(new FitHit
                {
                    Kind = CharacterFitKinds.Fit, A = d.PersonalityId, B = other, Tier = tier,
                    Permille = tier == FitTiers.Contrast ? b.ContrastPermille : b.ClassicPermille,
                });
            }
        }

        var genreTags = new List<string> { d.RaceId };
        genreTags.AddRange(d.TraitIds);
        foreach (string tag in genreTags)
        {
            foreach (string element in elementIds)
            {
                if (data.GenreFits(tag, element))
                {
                    hits.Add(new FitHit { Kind = CharacterFitKinds.Genre, A = tag, B = element, Permille = b.GenrePermille });
                }
            }
        }

        return hits;
    }

    /// <summary>命中列表 → 适配度‰（只加算 Counted，软钳）。</summary>
    public static int FitOf(GameData data, List<FitHit> hits)
    {
        int sum = 0;
        foreach (FitHit h in hits)
        {
            sum += h.Counted ? h.Permille : 0;
        }

        return 1000 + QualitySystem.SoftClamp(sum, data.Balance.Characters.FitSoftCap, 0);
    }

    /// <summary>单个角色、不看同作的人（捏人卡面预览）：反差只算第一条。</summary>
    public static List<FitHit> PreviewHits(GameData data, CharacterDesign d, CastRole role, IReadOnlyList<string> elementIds)
    {
        List<FitHit> hits = RawHits(data, d, role, elementIds);
        bool contrast = false;
        foreach (FitHit h in hits)
        {
            if (h.Tier == FitTiers.Contrast)
            {
                h.Counted = !contrast;
                contrast = true;
            }
        }

        return hits;
    }

    /// <summary>
    /// 一部作品全体演员的命中（下标 = 演员表下标）。反差按分量（主角 → Main → Support）、同分量按演员表顺序分配：
    /// 每人只取第一条还没被别人占的反差组合，其余反差不算。
    /// </summary>
    public static List<List<FitHit>> CastHits(GameState state, AnimeWork work)
    {
        var all = new List<List<FitHit>>();
        var order = new List<int>();
        for (int i = 0; i < work.Cast.Count; i++)
        {
            Character? c = state.GetCharacter(work.Cast[i].CharacterId);
            all.Add(c is null ? new List<FitHit>() : RawHits(state.Data, c.Design, work.Cast[i].Role, work.ElementIds));
            order.Add(i);
        }

        order.Sort((x, y) =>
        {
            int wx = (int)CastRoles.Weight(work.Cast[x].Role), wy = (int)CastRoles.Weight(work.Cast[y].Role);
            return wx != wy ? wx.CompareTo(wy) : x.CompareTo(y);
        });

        var taken = new HashSet<string>();
        foreach (int i in order)
        {
            bool used = false;
            foreach (FitHit h in all[i])
            {
                if (h.Tier != FitTiers.Contrast)
                {
                    continue;
                }

                string key = h.A + "|" + h.B;
                h.Counted = !used && !taken.Contains(key);
                if (h.Counted)
                {
                    used = true;
                    taken.Add(key);
                }
            }
        }

        return all;
    }

    /// <summary>一部作品每名演员的适配度‰（下标 = 演员表下标）。</summary>
    public static List<int> CastFit(GameState state, AnimeWork work)
    {
        var fits = new List<int>();
        foreach (List<FitHit> hits in CastHits(state, work))
        {
            fits.Add(FitOf(state.Data, hits));
        }

        return fits;
    }

    /// <summary>某角色在这部作品里的适配度‰（不在演员表 = 1000）。</summary>
    public static int FitIn(GameState state, AnimeWork work, int characterId)
    {
        int index = work.Cast.FindIndex(m => m.CharacterId == characterId);
        return index < 0 ? 1000 : CastFit(state, work)[index];
    }

    // ---- 市场系数 ----

    /// <summary>
    /// 本作观众里各人群的占比‰（盘子按人群拆开，开播后按显形、开播前按未显形）。受众没启用 = 空（偏好人群不加）。
    /// </summary>
    public static Dictionary<string, int> AudienceShares(GameState state, AnimeWork work)
    {
        var shares = new Dictionary<string, int>();
        if (!DemographicSystem.Enabled(state))
        {
            return shares;
        }

        int year = DemographicSystem.AirYear(state, work);
        bool revealed = work.Pool > 0;
        var pools = new Dictionary<string, long>();
        long total = 0;
        foreach (AudienceGroupDef g in state.Data.Balance.Audience.Groups)
        {
            long pool = DemographicSystem.GroupPool(state, work, g, year, revealed, withBreakout: false);
            pools[g.Id] = pool;
            total += pool;
        }

        foreach (KeyValuePair<string, long> p in pools)
        {
            shares[p.Key] = total <= 0 ? 0 : (int)(p.Value * 1000 / total);
        }

        return shares;
    }

    /// <summary>市场系数‰ = 1000 + Σ 标签（常青 evergreenPermille / 流行区间内 trendPermille）+ Σ 标签 × 偏好人群占比 × audiencePermille ÷ 1000。</summary>
    public static int Market(GameData data, CharacterDesign d, int year, IReadOnlyDictionary<string, int> shares)
    {
        CharacterBalanceDef b = data.Balance.Characters;
        long sum = 0;
        foreach (string id in TagsOf(d))
        {
            CharacterTagDef? tag = data.GetCharacterTag(id);
            if (tag is null)
            {
                continue;
            }

            if (tag.Evergreen)
            {
                sum += b.EvergreenPermille;
            }
            else if (tag.Years.Count == 2 && year >= tag.Years[0] && year <= tag.Years[1])
            {
                sum += b.TrendPermille;
            }

            foreach (string group in tag.Audience)
            {
                sum += shares.TryGetValue(group, out int share) ? (long)share * b.AudiencePermille / 1000 : 0;
            }
        }

        return (int)(1000 + sum);
    }

    /// <summary>标签当前流行吗（界面：常青也算）。</summary>
    public static bool InTrend(CharacterTagDef tag, int year) =>
        tag.Evergreen || (tag.Years.Count == 2 && year >= tag.Years[0] && year <= tag.Years[1]);
}