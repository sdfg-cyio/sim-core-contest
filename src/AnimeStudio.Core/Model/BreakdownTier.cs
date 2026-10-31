namespace AnimeStudio.Core.Model;

/// <summary>v0.32 一话崩坏的模糊档（没有质量部时玩家只看到这一档，见 QualitySystem.TierOf）。数值 = 规则引擎 episode.breakdownTier。</summary>
public enum BreakdownTier
{
    /// <summary>几乎没有（0 处）。</summary>
    None = 0,

    /// <summary>有一些（1 处 ～ majorBreakdownMin − 1）。</summary>
    Few = 1,

    /// <summary>不少（到大崩坏门槛以下）。</summary>
    Some = 2,

    /// <summary>很多（达到大崩坏门槛）。</summary>
    Many = 3,
}
