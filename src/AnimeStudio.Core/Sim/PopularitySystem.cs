using System;
using System.Collections.Generic;
using AnimeStudio.Core.Data;
using AnimeStudio.Core.Model;

namespace AnimeStudio.Core.Sim;

/// <summary>
/// 角色人气（v0.8，全程整数，不消耗随机数）。设计 §13.5：人气 = 设定 × 表现机会 × 呈现质量。
///
/// 每周（AdvanceWeek 开头）：所有角色当前关注度衰减 attentionDecay‰（&gt; 0 时至少 −1）。
/// 每播出一话正片（ScheduleSystem 播出时调用 OnEpisodeAired，总集篇跳过）：
///   呈现‰   = popularityQualityCurve(单话总质量)，神作画再 × popularityGodAnimationBonus‰；
///   曝光‰   = 本话主角色 popularityFeaturedExposure，否则按定位的分量（主角 / Main / Support，CastRoles.Weight）；
///   设定‰   = 适配度 × 市场系数 ÷ 1000（v0.38，CharacterFitSystem）；
///   关注度 += popularityBaseGain × 曝光 × 设定 × 呈现 ÷ 10⁹；长期喜爱 += 关注度增量 × affectionRate ÷ 1000；
///   CP 热度：演员表里每一对按 CpSystem.OnEpisodeAired 涨（两人回再加 relationshipHeatGain × 呈现 ÷ 1000）。
/// 播出后发 PopularityChangedEvent（作品内排名：人气降序、Id 升序）。
/// </summary>
public static class PopularitySystem
{
    public static void DecayWeekly(GameState state)
    {
        int decay = state.Data.Balance.AttentionDecay;
        if (decay <= 0)
        {
            return;
        }

        foreach (Character character in state.Characters)
        {
            if (character.Attention <= 0)
            {
                continue;
            }

            int loss = Math.Max(1, (int)((long)character.Attention * decay / 1000));
            character.Attention = Math.Max(0, character.Attention - loss);
        }
    }

    public static void OnEpisodeAired(GameState state, AnimeWork work, Episode episode)
    {
        if (work.Cast.Count == 0 || episode.EpisodeNo <= 0 || episode.Quality.Count == 0)
        {
            return;
        }

        BalanceDef balance = state.Data.Balance;
        List<Character> before = RankCast(state, work);
        int presentation = Presentation(balance, episode);

        var gains = new List<int>();
        List<int> fits = CharacterFitSystem.CastFit(state, work);
        Dictionary<string, int> shares = CharacterFitSystem.AudienceShares(state, work);
        int year = DemographicSystem.AirYear(state, work);
        for (int i = 0; i < work.Cast.Count; i++)
        {
            CastMember member = work.Cast[i];
            Character? character = state.GetCharacter(member.CharacterId);
            if (character is null)
            {
                gains.Add(0);
                continue;
            }

            bool featured = episode.CharacterIds.Contains(character.Id);
            // v0.38：设定 = 适配度 × 市场系数（CharacterFitSystem）。
            long appeal = (long)fits[i] * CharacterFitSystem.Market(state.Data, character.Design, year, shares) / 1000;
            long raw = (long)balance.PopularityBaseGain * Exposure(balance, member.Role, featured) * appeal / 1000 * presentation / 1_000_000;
            // v0.27.5：福利回让出场的角色更出圈（话型 exposureBonus；出场 = 本话主角色，没指定时全员）。
            int bonus = state.Data.GetEpisodeType(episode.EpisodeTypeId)?.ExposureBonus ?? 0;
            if (bonus > 0 && (featured || episode.CharacterIds.Count == 0))
            {
                raw = raw * bonus / 1000;
            }

            // v0.16 声优：演技 × 性格匹配（没有声优时倍率 1000）。
            int voice = VoiceSystem.PopularityModifier(state, member, character);
            if (voice != 1000)
            {
                raw = raw * voice / 1000;
            }

            int gain = (int)raw;
            VoiceSystem.AddFame(state, member, gain);
            character.Attention += gain;
            character.Affection += (int)((long)gain * balance.AffectionRate / 1000);
            if (featured)
            {
                character.FeaturedEpisodes++;
            }

            gains.Add(gain);
        }

        CpSystem.OnEpisodeAired(state, work, episode, presentation); // v0.38：每一对每话涨，两人回额外加

        List<Character> after = RankCast(state, work);
        var entries = new List<PopularityEntry>();
        foreach (Character character in after)
        {
            int castIndex = work.Cast.FindIndex(m => m.CharacterId == character.Id);
            entries.Add(new PopularityEntry
            {
                CharacterId = character.Id,
                Name = character.Name,
                Popularity = character.Popularity,
                Gain = castIndex >= 0 ? gains[castIndex] : 0,
                Rank = after.IndexOf(character) + 1,
                PreviousRank = before.IndexOf(character) + 1,
                Featured = episode.CharacterIds.Contains(character.Id),
            });
        }

        state.PendingEvents.Add(new PopularityChangedEvent(state.WeekIndex, work.Title, episode.EpisodeId, episode.EpisodeNo, entries));
    }

    /// <summary>作品演员按人气降序、Id 升序（全序）。演员表里找不到本体的角色跳过。</summary>
    public static List<Character> RankCast(GameState state, AnimeWork work)
    {
        var ranked = new List<Character>();
        foreach (CastMember member in work.Cast)
        {
            Character? character = state.GetCharacter(member.CharacterId);
            if (character is not null && !ranked.Contains(character))
            {
                ranked.Add(character);
            }
        }

        ranked.Sort((a, b) => a.Popularity != b.Popularity ? b.Popularity.CompareTo(a.Popularity) : a.Id.CompareTo(b.Id));
        return ranked;
    }

    /// <summary>
    /// v0.27.5 角色卖相看的质量：总质量和画面（作画、美术两维平均）按 popularityDesignWeight 混合。
    /// 权重 0 / 没有五维质量 = 总质量（旧口径）。
    /// </summary>
    public static int PresentedQuality(BalanceDef balance, Episode episode)
    {
        int weight = balance.PopularityDesignWeight;
        int animation = ((IList<string>)Dimensions.All).IndexOf(Dimensions.Animation);
        int visual = ((IList<string>)Dimensions.All).IndexOf(Dimensions.Visual);
        if (weight <= 0 || episode.Quality.Count <= Math.Max(animation, visual))
        {
            return episode.OverallQuality;
        }

        int design = (episode.Quality[animation] + episode.Quality[visual]) / 2;
        return (int)(((long)episode.OverallQuality * (1000 - weight) + (long)design * weight) / 1000);
    }

    /// <summary>呈现系数‰：质量曲线（为空时 1000），神作画再乘加成。</summary>
    public static int Presentation(BalanceDef balance, Episode episode)
    {
        int presentation = balance.PopularityQualityCurve.Count >= 2
            ? Capacity.Interpolate(balance.PopularityQualityCurve, PresentedQuality(balance, episode))
            : 1000;
        if (episode.GodAnimation)
        {
            presentation = (int)((long)presentation * balance.PopularityGodAnimationBonus / 1000);
        }

        if (episode.GodSong)
        {
            presentation = (int)((long)presentation * balance.PopularityGodAnimationBonus / 1000); // v0.39 神曲：同神作画
        }

        return presentation;
    }

    private static int Exposure(BalanceDef balance, CastRole role, bool featured)
    {
        if (featured)
        {
            return balance.PopularityFeaturedExposure;
        }

        return CastRoles.Weight(role) switch
        {
            CastWeight.Lead => balance.PopularityLeadExposure,
            CastWeight.Main => balance.PopularityMainExposure,
            _ => balance.PopularitySupportExposure,
        };
    }

    /// <summary>核心演员（分量 Lead / Main：主角、搭档、伙伴、对手、反派），按演员表顺序。</summary>
    public static List<CastMember> CoreCast(AnimeWork work)
    {
        var core = new List<CastMember>();
        foreach (CastMember member in work.Cast)
        {
            if (CastRoles.IsCore(member.Role))
            {
                core.Add(member);
            }
        }

        return core;
    }
}
