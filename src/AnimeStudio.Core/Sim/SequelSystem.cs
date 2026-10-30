using System;
using AnimeStudio.Core.Data;
using AnimeStudio.Core.Model;

namespace AnimeStudio.Core.Sim;

/// <summary>
/// 续作落差（v0.27.3，全程整数，不抽随机数）：只罚「比上一季差」，不罚「是续作」。参数见 SequelAudienceDef。
///   整季：作品因子作用前的评价比前作（同口径）低超过容差 → 作品整体修正 sequel-letdown（现代观众不容忍续作做差）。
///   首话：第一话质量比前作正片平均低超过容差 → 下一话观众一次 wom-sequel-letdown（老观众看完第一话就弃）。
///   平稳落地（不低于前作 − 容差）→ 核心粉丝 +steadyCoreFanPermille‰。
/// 续作期待里的「IP 粉丝」那一项不再抬高「该有」质量（期待落差、名气大不惊喜按不含它的期待算）——
/// 老粉的标准是上一季，由上面的落差管，不因为是续作就多一道坎。
/// </summary>
public static class SequelSystem
{
    public static bool Enabled(GameState state)
    {
        SequelAudienceDef def = state.Data.Balance.Ip.Sequel;
        return def.Enabled && (def.LetdownPerPoint > 0 || def.PremiereLetdownPerPoint > 0 || def.SteadyCoreFanPermille > 0);
    }

    /// <summary>
    /// 期待落差 / 名气放大用的期待‰：有前作的续作去掉 ip-fans 那一项（启用续作落差时）；否则 = work.Hype。
    /// </summary>
    public static int JudgedHype(GameState state, AnimeWork work)
    {
        if (!Enabled(state) || work.Hype <= 0 || HeatSystem.Prequel(state, work, out _) is null)
        {
            return work.Hype;
        }

        return HeatSystem.Hype(state.Data.Balance.Heat, work.HypeFactors.FindAll(f => f.Id != ScoreFactorIds.IpFans));
    }

    /// <summary>作品因子作用前的评价（续作对比用的口径；旧口径 = 评价）。</summary>
    public static int RawRating(BalanceDef balance, AnimeWork work) =>
        work.Benchmark > 0 && work.AggregateScore > 0 ? QualitySystem.Rating(balance, work.AggregateScore, work.Benchmark) : work.Evaluation;

    /// <summary>整季落差（作品整体修正‰，≤ 0）：rating = 这部作品因子作用前的评价。没有前作 / 没启用 = 0。</summary>
    public static int Letdown(GameState state, AnimeWork work, int rating)
    {
        SequelAudienceDef def = state.Data.Balance.Ip.Sequel;
        AnimeWork? prequel = Enabled(state) && def.LetdownPerPoint > 0 ? HeatSystem.Prequel(state, work, out _) : null;
        if (prequel is null)
        {
            return 0;
        }

        int shortfall = RawRating(state.Data.Balance, prequel) - def.LetdownTolerance - rating;
        return shortfall <= 0 ? 0 : -Math.Min(def.LetdownMax, shortfall * def.LetdownPerPoint);
    }

    /// <summary>首话落差（下一话观众‰，≤ 0）：quality = 第一话质量，对比前作正片的平均质量。</summary>
    public static int PremiereLetdown(GameState state, AnimeWork work, int quality)
    {
        SequelAudienceDef def = state.Data.Balance.Ip.Sequel;
        AnimeWork? prequel = Enabled(state) && def.PremiereLetdownPerPoint > 0 ? HeatSystem.Prequel(state, work, out _) : null;
        if (prequel is null)
        {
            return 0;
        }

        int sum = 0;
        int n = 0;
        foreach (Episode e in prequel.Episodes)
        {
            if (e.EpisodeNo > 0 && e.Quality.Count > 0)
            {
                sum += e.OverallQuality;
                n++;
            }
        }

        if (n == 0)
        {
            return 0;
        }

        int shortfall = sum / n - def.LetdownTolerance - quality;
        return shortfall <= 0 ? 0 : -Math.Min(def.PremiereLetdownMax, shortfall * def.PremiereLetdownPerPoint);
    }

    /// <summary>平稳落地的核心粉丝倍率‰（不是续作 / 做差了 = 1000）。完结时评价已定，HeatSystem.SettleCoreFans 调用。</summary>
    public static int SteadyCoreFans(GameState state, AnimeWork work)
    {
        SequelAudienceDef def = state.Data.Balance.Ip.Sequel;
        AnimeWork? prequel = Enabled(state) && def.SteadyCoreFanPermille > 0 ? HeatSystem.Prequel(state, work, out _) : null;
        if (prequel is null)
        {
            return 1000;
        }

        BalanceDef balance = state.Data.Balance;
        return RawRating(balance, work) >= RawRating(balance, prequel) - def.LetdownTolerance ? 1000 + def.SteadyCoreFanPermille : 1000;
    }
}
