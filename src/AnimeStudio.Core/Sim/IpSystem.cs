using System;
using System.Collections.Generic;
using AnimeStudio.Core.Common;
using AnimeStudio.Core.Data;
using AnimeStudio.Core.Model;

namespace AnimeStudio.Core.Sim;

/// <summary>
/// IP 与版权池（v0.21，全程整数）。参数见 IpBalanceDef，设计见《设计稿/v0.21-IP与企划来源》。
///
/// 每周（AdvanceWeek 开头）：
///   没有 IP 的作品建一个原创 IP（作品名 = IP 名；共用角色的作品归同一个 IP），没有 IP 的角色跟作品走；
///   季变了刷新版权池（世界种子 × 季序号派生的本地 Rng，<b>不消耗三路随机流</b>，读档后一样）；
///   到期的原作下架（被别家买走）；没有作品在制作 / 播出的 IP，粉丝按 fanDecay / readerDecay 衰减。
/// 作品评价后（OnWorkEvaluated）：动画粉丝 = 老粉 × fanCarry + 本作核心粉丝；外部 IP 的原作读者 += 最终观众 × adaptationBoost。
/// 开播前期待（HeatSystem 调 HypeFactor）：ip-fans = (动画粉丝 × fanTurnout + 原作读者 × readerTurnout) ÷ 1000 ÷ baseViewers（‰）。
/// </summary>
public static class IpSystem
{
    public static readonly string[] RatingNames = { "E", "D", "C", "B", "A", "S" };

    public static void RunWeek(GameState state)
    {
        EnsureIps(state);
        IpBalanceDef ip = state.Data.Balance.Ip;
        if (!ip.Enabled)
        {
            return;
        }

        RefreshRights(state);
        state.RightsOffers.RemoveAll(o => o.ExpiresWeek <= state.WeekIndex);
        foreach (IpRecord record in state.Ips)
        {
            if (IsActive(state, record.Id))
            {
                continue;
            }

            // v0.39 粉丝社群运营：没有新作时粉丝衰减 × (1 − 减少‰)（原作读者不管）。
            int cut = DepartmentSystem.FanDecayCut(state, record.Id);
            record.Fans -= Decay(record.Fans, cut == 0 ? ip.FanDecay : ip.FanDecay * (1000 - cut) / 1000);
            record.Readers -= Decay(record.Readers, ip.ReaderDecay);
        }
    }

    /// <summary>给没有 IP 的作品建原创 IP（共用角色的作品归到同一个），给没有 IP 的演员角色补上。</summary>
    public static void EnsureIps(GameState state)
    {
        foreach (AnimeWork work in state.Works)
        {
            if (work.IpId > 0)
            {
                continue;
            }

            // 演员里已经有角色归属某个 IP（例如旧的续作）→ 归入那个 IP。
            int found = 0;
            foreach (CastMember m in work.Cast)
            {
                Character? c = state.GetCharacter(m.CharacterId);
                if (c is not null && c.IpId > 0)
                {
                    found = c.IpId;
                    break;
                }
            }

            IpRecord record = found > 0 ? state.GetIp(found)! : CreateIp(state, work.Title, IpSource.Original, work.ElementIds);
            work.IpId = record.Id;
            work.SeasonNo = WorksOf(state, record.Id).Count;
            foreach (CastMember m in work.Cast)
            {
                Character? c = state.GetCharacter(m.CharacterId);
                if (c is not null && c.IpId == 0)
                {
                    c.IpId = record.Id;
                }
            }
        }
    }

    public static IpRecord CreateIp(GameState state, string name, IpSource source, IEnumerable<string> elementIds)
    {
        int id = 1;
        foreach (IpRecord existing in state.Ips)
        {
            id = Math.Max(id, existing.Id + 1);
        }

        var record = new IpRecord { Id = id, Name = name, Source = source };
        record.ElementIds.AddRange(elementIds);
        state.Ips.Add(record);
        return record;
    }

    /// <summary>这个 IP 的作品（按 Id 升序）。</summary>
    public static List<AnimeWork> WorksOf(GameState state, int ipId)
    {
        var works = new List<AnimeWork>();
        foreach (AnimeWork w in state.Works)
        {
            if (w.IpId == ipId)
            {
                works.Add(w);
            }
        }

        return works;
    }

    /// <summary>这个 IP 的角色（按 Id 升序）。</summary>
    /// <summary>
    /// 角色在这个 IP 里的出场履历（v0.22.2，作品库用）：按作品顺序，每部作品的戏份与声优。
    /// </summary>
    public static List<(AnimeWork Work, CastRole Role, string? VoiceActorId)> AppearancesOf(GameState state, Character character)
    {
        var list = new List<(AnimeWork, CastRole, string?)>();
        foreach (AnimeWork w in WorksOf(state, character.IpId))
        {
            CastMember? m = w.Cast.Find(x => x.CharacterId == character.Id);
            if (m is not null)
            {
                list.Add((w, m.Role, m.VoiceActorId));
            }
        }

        return list;
    }

    /// <summary>IP 的角色按人气从高到低（同分按 Id）。</summary>
    public static List<Character> CharactersByPopularity(GameState state, int ipId)
    {
        List<Character> list = CharactersOf(state, ipId);
        list.Sort((a, b) => a.Popularity != b.Popularity ? b.Popularity.CompareTo(a.Popularity) : a.Id.CompareTo(b.Id));
        return list;
    }

    public static List<Character> CharactersOf(GameState state, int ipId)
    {
        var list = new List<Character>();
        foreach (Character c in state.Characters)
        {
            if (c.IpId == ipId)
            {
                list.Add(c);
            }
        }

        return list;
    }

    /// <summary>有作品还在制作 / 播出（有话没播出）。</summary>
    public static bool IsActive(GameState state, int ipId)
    {
        foreach (AnimeWork w in state.Works)
        {
            if (w.IpId == ipId && !w.Evaluated)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>评级 0～5（E～S）。</summary>
    public static int Rating(BalanceDef balance, long fans)
    {
        int rating = 0;
        foreach (long threshold in balance.Ip.RatingThresholds)
        {
            if (fans >= threshold)
            {
                rating++;
            }
        }

        return Math.Min(rating, RatingNames.Length - 1);
    }

    public static string RatingName(BalanceDef balance, long fans) => RatingNames[Rating(balance, fans)];

    /// <summary>版权费（万，按一部作品）= rightsBase[来源] + 粉丝总数 ÷ 1 万 × rightsPerTenThousand。</summary>
    public static int RightsPrice(BalanceDef balance, IpSource source, long fans)
    {
        IpBalanceDef ip = balance.Ip;
        int baseFee = ip.RightsBase.TryGetValue(SourceKey(source), out int b) ? b : 0;
        return (int)Math.Min(int.MaxValue, baseFee + fans / 10_000 * ip.RightsPerTenThousand);
    }

    public static string SourceKey(IpSource source) => source switch
    {
        IpSource.Manga => "manga",
        IpSource.LightNovel => "lightNovel",
        IpSource.Game => "game",
        _ => "original",
    };

    /// <summary>期待因子 ip-fans（‰）。</summary>
    public static int HypeFactor(GameState state, AnimeWork work)
    {
        IpBalanceDef ip = state.Data.Balance.Ip;
        IpRecord? record = state.GetIp(work.IpId);
        // v0.22：参照人数 = 这部作品的开播盘子（受众未启用时 = heat.baseViewers），粉丝人数折成期待后再乘回同一个数。
        long baseViewers = state.Data.Balance.Heat.Enabled ? DemographicSystem.ReferenceViewers(state, work) : 0;
        if (!ip.Enabled || record is null || baseViewers <= 0)
        {
            return 0;
        }

        long turnout = (record.Fans * ip.FanTurnout + record.Readers * ip.ReaderTurnout) / 1000;
        return (int)Math.Min(100_000, turnout * 1000 / baseViewers);
    }

    /// <summary>作品评价后：核心粉丝并入 IP；外部 IP 的原作被动画带动。</summary>
    public static void OnWorkEvaluated(GameState state, AnimeWork work)
    {
        IpBalanceDef ip = state.Data.Balance.Ip;
        IpRecord? record = state.GetIp(work.IpId);
        if (!ip.Enabled || record is null)
        {
            return;
        }

        record.Fans = record.Fans * ip.FanCarry / 1000 + work.CoreFans;
        if (record.IsExternal)
        {
            record.Readers += work.Viewers * ip.AdaptationBoost / 1000;
        }
    }

    // ---- 版权池 ----

    /// <summary>季变了就补货：按世界种子 × 季序号派生（同一季同一批，读档后一样）。</summary>
    public static void RefreshRights(GameState state)
    {
        int season = VoiceSystem.Season(Math.Max(1, state.WeekIndex));
        if (season <= state.RightsSeason)
        {
            return;
        }

        state.RightsSeason = season;
        var rng = new Rng(state.WorldSeed ^ ((ulong)(uint)season * 0x9E3779B97F4A7C15UL), 9101);
        IpBalanceDef ip = state.Data.Balance.Ip;
        for (int i = 0; i < ip.RightsPerSeason; i++)
        {
            RightsOffer? offer = Generate(state, rng);
            if (offer is not null)
            {
                state.RightsOffers.Add(offer);
            }
        }
    }

    private static RightsOffer? Generate(GameState state, Rng rng) => Generate(state, rng, pooled: true);

    /// <summary>
    /// 生成一部原作。pooled = false（v0.26 委托方自带的原作）：不占版权池的 Id、不进版权池，来源 / 版权费由调用方改写。
    /// </summary>
    internal static RightsOffer? Generate(GameState state, Rng rng, bool pooled)
    {
        IpBalanceDef ip = state.Data.Balance.Ip;
        List<ElementDef> elements = state.Data.Elements;
        if (elements.Count == 0 || ip.ReaderBands.Count == 0 || state.Data.CharacterTags.Count == 0)
        {
            return null;
        }

        int roll = rng.Next(10);
        IpSource source = roll < 5 ? IpSource.Manga : roll < 8 ? IpSource.LightNovel : IpSource.Game;
        ElementDef main = elements[rng.Next(elements.Count)];
        ElementDef? sub = elements.Count > 1 && rng.Next(3) > 0 ? elements[rng.Next(elements.Count)] : null;
        if (sub is not null && sub.Id == main.Id)
        {
            sub = null;
        }

        int totalWeight = 0;
        foreach (ReaderBandDef band in ip.ReaderBands)
        {
            totalWeight += Math.Max(0, band.Weight);
        }

        int pick = rng.Next(Math.Max(1, totalWeight));
        ReaderBandDef chosen = ip.ReaderBands[ip.ReaderBands.Count - 1];
        foreach (ReaderBandDef band in ip.ReaderBands)
        {
            if (pick < band.Weight)
            {
                chosen = band;
                break;
            }

            pick -= band.Weight;
        }

        long readers = chosen.Min + (chosen.Max - chosen.Min) * rng.Next(1001) / 1000;
        var offer = new RightsOffer
        {
            Id = pooled ? state.NextRightsOfferId++ : 0,
            Name = Title(state, rng, main, sub),
            Source = source,
            Readers = readers,
            ExpiresWeek = state.WeekIndex + Math.Max(1, chosen.Weeks),
        };
        offer.ElementIds.Add(main.Id);
        if (sub is not null)
        {
            offer.ElementIds.Add(sub.Id);
        }

        offer.Price = RightsPrice(state.Data.Balance, source, readers);
        // v0.38：原作自带关系类型，角色按人物设计.md §八生成（人数收进 0～castMax）。
        int max = Math.Min(ip.CharactersMax, state.Data.Balance.Characters.CastMax);
        int min = Math.Max(0, Math.Min(ip.CharactersMin, max));
        int count = min + rng.Next(Math.Max(1, max - min + 1));
        offer.Relation = CharacterGenerator.SourceRelation(state, rng);
        offer.Characters.AddRange(CharacterGenerator.SourceCast(state, rng, offer.Relation, offer.ElementIds, count));
        return offer;
    }

    private static string Title(GameState state, Rng rng, ElementDef main, ElementDef? sub)
    {
        IpBalanceDef ip = state.Data.Balance.Ip;
        string a = Word(ip, rng, main);
        string b = sub is null ? Word(ip, rng, main) : Word(ip, rng, sub);
        string template = ip.TitleTemplates.Count == 0 ? "{a}{b}" : ip.TitleTemplates[rng.Next(ip.TitleTemplates.Count)];
        string title = template.Replace("{a}", a).Replace("{b}", b);
        // 同名就加卷标，保证作品名在整局唯一。
        string unique = title;
        for (int n = 2; Exists(state, unique); n++)
        {
            unique = $"{title} {n}";
        }

        return unique;
    }

    private static bool Exists(GameState state, string name)
    {
        foreach (RightsOffer o in state.RightsOffers)
        {
            if (o.Name == name)
            {
                return true;
            }
        }

        foreach (IpRecord r in state.Ips)
        {
            if (r.Name == name)
            {
                return true;
            }
        }

        foreach (Commission c in state.Commissions)
        {
            if (c.Source?.Name == name)
            {
                return true;
            }
        }

        return false;
    }

    private static string Word(IpBalanceDef ip, Rng rng, ElementDef element)
    {
        int colon = element.Id.IndexOf(':');
        string bare = colon >= 0 ? element.Id.Substring(colon + 1) : element.Id;
        if ((ip.TitleWords.TryGetValue(element.Id, out List<string>? words) || ip.TitleWords.TryGetValue(bare, out words))
            && words.Count > 0)
        {
            return words[rng.Next(words.Count)];
        }

        return element.Name;
    }

    /// <summary>买下原作：变成外部 IP（持有一部的改编权）并生成原作角色。不扣钱（立项时随作品扣）。</summary>
    public static IpRecord Acquire(GameState state, RightsOffer offer)
    {
        state.RightsOffers.Remove(offer); // 委托方自带的原作不在版权池里，Remove 什么都不做
        IpRecord record = CreateIp(state, offer.Name, offer.Source, offer.ElementIds);
        record.Readers = offer.Readers;
        record.RightsHeld = true;
        foreach (RightsCharacter template in offer.Characters)
        {
            Character c = state.AddCharacter(template.Name, template.Design.Clone());
            c.IpId = record.Id;
            c.FromSource = true;
        }

        return record;
    }

    /// <summary>原作角色在续作里的默认定位：上一部里的定位（没出场过 = 配角）。定位每部可以重选（人物设计.md §二 B 层）。</summary>
    public static CastRole SourceRole(GameState state, Character character)
    {
        List<(AnimeWork Work, CastRole Role, string? VoiceActorId)> appearances = AppearancesOf(state, character);
        return appearances.Count == 0 ? CastRole.Support : appearances[appearances.Count - 1].Role;
    }

    private static long Decay(long value, int permille)
    {
        if (value <= 0 || permille <= 0)
        {
            return 0;
        }

        return Math.Max(1, value * permille / 1000);
    }
}
