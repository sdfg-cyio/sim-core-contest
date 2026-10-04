using System.Collections.Generic;

namespace AnimeStudio.Core.Model;

/// <summary>
/// 评分因子（v0.19）：结果 = 基础分 × Π(1 + 层内因子之和‰，钳制到层上下限)。
/// 因子随结果存进快照，结算界面逐条列出。新系统 = 往某层加一种因子（新 Id），不改公式；
/// 旧存档里没有的因子就是没有（等于 0），迁移不用特殊处理。
/// Arg：显示参数（如角色名），不参与计算。
/// </summary>
public sealed class ScoreFactor
{
    public string Id { get; set; } = string.Empty;

    public string Layer { get; set; } = string.Empty;

    public int Value { get; set; }

    [Newtonsoft.Json.JsonProperty(NullValueHandling = Newtonsoft.Json.NullValueHandling.Ignore)]
    public string? Arg { get; set; }
}

/// <summary>评分层 ID（计算顺序 = 这里的声明顺序）。</summary>
public static class ScoreLayers
{
    /// <summary>单话企划：话型卡放得对不对、主角色魅力、题材擅长的话型。</summary>
    public const string EpisodePlan = "episode-plan";

    /// <summary>表演：声优演技 × 原型匹配 × 话型表演权重。</summary>
    public const string Performance = "performance";

    /// <summary>完成度：强行交片、未完成版（−），打磨 / 修正（+）。</summary>
    public const string Finish = "finish";

    /// <summary>作品企划：系列构成、题材新鲜度与调性、角色阵容。</summary>
    public const string WorkPlan = "work-plan";

    /// <summary>作品整体修正：作画稳定度、烂尾。</summary>
    public const string WorkAdjust = "work-adjust";

    /// <summary>开播前期待（v0.20，不参与分数，作用于首话观众与授权费）：题材新鲜度、声优名气、同季竞品。</summary>
    public const string Hype = "hype";

    public static readonly IReadOnlyList<string> Episode = new[] { EpisodePlan, Performance, Finish };

    public static readonly IReadOnlyList<string> Work = new[] { WorkPlan, WorkAdjust };
}

/// <summary>评分因子 ID（显示名在 Content/ScoreText）。</summary>
public static class ScoreFactorIds
{
    public const string SlotFit = "slot-fit";
    public const string FeaturedAppeal = "featured-appeal";
    public const string ElementType = "element-type";
    public const string Voice = "voice";
    public const string Forced = "forced";
    public const string Unfinished = "unfinished";
    public const string Polish = "polish";
    public const string SoftRule = "soft-rule";
    public const string CleanStructure = "clean-structure";
    public const string Novelty = "novelty";
    public const string ToneClash = "tone-clash";
    public const string CastSize = "cast-size";
    public const string DuplicateArchetype = "duplicate-archetype";
    public const string Stability = "stability";
    public const string BadEnding = "bad-ending";
    public const string VoiceFame = "voice-fame";
    public const string Rival = "rival";
    public const string ExpectationGap = "expectation-gap";
    public const string IpFans = "ip-fans";
    public const string Promotion = "promotion";
}
