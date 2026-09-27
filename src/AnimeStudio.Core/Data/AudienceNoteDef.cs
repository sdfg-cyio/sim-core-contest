using System.Collections.Generic;

namespace AnimeStudio.Core.Data;

/// <summary>
/// 观众印象 / 期待清单条目（audience_notes.json，v0.8）。作品全部播出、结算评价后按文件顺序逐条判定，
/// 条件成立即生成一条 AudienceNote（带可追溯的事实：角色、话、数值）。不抽随机数。
/// 文本占位符：{character}（角色名）、{other}（第二个角色名）、{episode}（第几话）、{value}（触发数值）。
/// </summary>
public sealed class AudienceNoteDef
{
    public string Id { get; set; } = string.Empty;

    /// <summary>impression（观众印象）/ expectation（期待清单）。</summary>
    public string Kind { get; set; } = string.Empty;

    /// <summary>positive / negative / neutral（界面用 ✨ / ⚠ / 📌）。</summary>
    public string Tone { get; set; } = string.Empty;

    public string Text { get; set; } = string.Empty;

    public AudienceConditionDef Condition { get; set; } = new();

    /// <summary>评论标签（W7 评论生成器使用）。</summary>
    public List<string> CommentTags { get; set; } = new();

    /// <summary>附加条件（v0.11 规则引擎，全部成立才生成）。上下文：作品 + 规则找到的话 / 角色。</summary>
    public List<Rules.ConditionDef> Conditions { get; set; } = new();
}

/// <summary>判定条件。参数含义随 type 变化（见 AudienceConditions）。</summary>
public sealed class AudienceConditionDef
{
    public string Type { get; set; } = string.Empty;

    public int Threshold { get; set; }

    /// <summary>true = 数值低于阈值时成立（默认为 ≥ 阈值成立）。</summary>
    public bool Below { get; set; }

    /// <summary>episodeTypeQuality 用：话型卡 ID。</summary>
    public string EpisodeTypeId { get; set; } = string.Empty;

    /// <summary>softRule 用：软规则 ID（机制 ID，不带命名空间）。</summary>
    public string SoftRuleId { get; set; } = string.Empty;
}

public static class AudienceNoteKinds
{
    public const string Impression = "impression";
    public const string Expectation = "expectation";

    public static readonly IReadOnlyList<string> All = new[] { Impression, Expectation };

    public static readonly IReadOnlyList<string> Tones = new[] { "positive", "negative", "neutral" };
}

/// <summary>条件类型。数值均为整数（质量 0～100，人气为点数）。</summary>
public static class AudienceConditions
{
    /// <summary>该话型正片的平均总质量 vs threshold。value = 均值；episode = 该话型中质量最高（below 时最低）的一话。</summary>
    public const string EpisodeTypeQuality = "episodeTypeQuality";

    /// <summary>全季均值 − 最终话质量 ≥ threshold（结尾仓促）。value = 差值。</summary>
    public const string FinaleGap = "finaleGap";

    /// <summary>作画稳定度 vs threshold。</summary>
    public const string AnimationStability = "animationStability";

    /// <summary>至少一话神作画。episode = 作画最高的神作画话；value = 神作画话数。</summary>
    public const string GodAnimation = "godAnimation";

    /// <summary>至少一话作画崩坏。episode = 第一个崩坏话；value = 崩坏话数。</summary>
    public const string Breakdown = "breakdown";

    /// <summary>强行交片 + 未完成版话数 ≥ threshold。</summary>
    public const string ForcedCount = "forcedCount";

    /// <summary>作品命中软规则 softRuleId。</summary>
    public const string SoftRule = "softRule";

    /// <summary>每个没有角色回的核心角色（主角 / 主要角色）各一条。</summary>
    public const string CoreCharacterWithoutEpisode = "coreCharacterWithoutEpisode";

    /// <summary>本作人气第一的角色，人气 ≥ threshold。</summary>
    public const string TopCharacter = "topCharacter";

    /// <summary>本作演员中热度最高的一对关系，热度 ≥ threshold。</summary>
    public const string TopRelationship = "topRelationship";

    /// <summary>总是成立（v0.11）：配合 conditions 写任意组合（「恐龙题材 + 评价 ≥ 50」）。</summary>
    public const string Always = "always";

    public static readonly IReadOnlyList<string> All = new[]
    {
        EpisodeTypeQuality, FinaleGap, AnimationStability, GodAnimation, Breakdown,
        ForcedCount, SoftRule, CoreCharacterWithoutEpisode, TopCharacter, TopRelationship, Always,
    };
}
