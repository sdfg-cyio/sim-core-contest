namespace AnimeStudio.Core.Model;

/// <summary>
/// 声优的可变状态（v0.16）。第一次谈判 / 签约 / 播出时才建立（之前完全由 voice_actors.json 的初始值决定），
/// 所以不用声优的存档里没有这一段。
/// </summary>
public sealed class VoiceActorState
{
    public string VoiceActorId { get; set; } = string.Empty;

    public int Fame { get; set; }

    public int Acting { get; set; }

    /// <summary>与本社的合作关系：每合作完一部 +1；压价被拒 −1（可以为负）。</summary>
    public int Relation { get; set; }

    /// <summary>为本社配过的作品数（履历显示用）。</summary>
    public int Roles { get; set; }

    /// <summary>这一周之前不能再谈（谈判失败后的冷却）。</summary>
    public int CooldownUntilWeek { get; set; }

    /// <summary>还价（差一点时事务所给的价）：只在 CounterWeek 当周有效。0 = 没有。</summary>
    public int CounterFee { get; set; }

    public int CounterWeek { get; set; }

    public int CounterWorkId { get; set; }

    public int CounterCharacterId { get; set; }

    /// <summary>v0.29：引退 / 转幕后的年份（0 = 还在接戏）。引退后不进名册、不能谈，已签的合同照演完。</summary>
    public int RetiredYear { get; set; }
}
