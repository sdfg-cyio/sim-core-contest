using System.Collections.Generic;
using Newtonsoft.Json;

namespace AnimeStudio.Core.Model;

/// <summary>
/// 一部作品的宣传（v0.23，见 PromotionSystem）。没有宣传过的作品为 null（不写进快照）。
/// </summary>
public sealed class PromotionPlan
{
    /// <summary>目标人群（0～2 个，balance.audience.groups 的 id）。</summary>
    public List<string> TargetGroups { get; set; } = new();

    /// <summary>宣传定位：关系标签（RelationIds）与调性标签（MoodIds）。空 = 不宣传这一项。</summary>
    public string ClaimRelation { get; set; } = string.Empty;

    public string ClaimMood { get; set; } = string.Empty;

    /// <summary>主推角色（主视觉的主角）。0 = 没定。</summary>
    public int FeaturedCharacterId { get; set; }

    /// <summary>做完的宣传（按完成顺序）。</summary>
    public List<PromoRecord> Records { get; set; } = new();

    /// <summary>开播时定下的各人群知名度‰（开播前为空，按记录现算）。</summary>
    public Dictionary<string, int> Awareness { get; set; } = new();

    /// <summary>破圈度‰（播出中逐话更新）。</summary>
    public int Breakout { get; set; }

    /// <summary>公告后、开播前的延期次数（跳票）。</summary>
    public int Delays { get; set; }

    /// <summary>宣传定位判定：空 = 还没判定；match / deceivedGood / deceivedBad / none（没有定位）。</summary>
    public string Judgement { get; set; } = string.Empty;

    /// <summary>判定前的「宣传时」盘子（人）：定位对比用。</summary>
    [JsonProperty(DefaultValueHandling = DefaultValueHandling.Ignore)]
    public long ClaimPool { get; set; }

    /// <summary>先行上映会给首话之后的口碑修正‰（一次）。</summary>
    [JsonProperty(DefaultValueHandling = DefaultValueHandling.Ignore)]
    public int PreviewWom { get; set; }
}

/// <summary>一条做完的宣传。</summary>
public sealed class PromoRecord
{
    public string Kind { get; set; } = string.Empty;

    public string PackageId { get; set; } = string.Empty;

    /// <summary>完成周。</summary>
    public int Week { get; set; }

    /// <summary>人群 → 触达‰（已乘成功度、缩放、目标人群、重复递减）。</summary>
    public Dictionary<string, int> Reach { get; set; } = new();

    /// <summary>期待 +‰（未衰减）。</summary>
    public int Hype { get; set; }

    /// <summary>话题强度（破圈用）。</summary>
    public int Buzz { get; set; }

    /// <summary>持续到第几周（社交运营 / 广播）。0 = 一次性。</summary>
    [JsonProperty(DefaultValueHandling = DefaultValueHandling.Ignore)]
    public int ActiveUntil { get; set; }

    /// <summary>持续期间的口碑放大‰、流失减少。</summary>
    [JsonProperty(DefaultValueHandling = DefaultValueHandling.Ignore)]
    public int Amplify { get; set; }

    [JsonProperty(DefaultValueHandling = DefaultValueHandling.Ignore)]
    public int ChurnCut { get; set; }

    /// <summary>成功度‰（显示用）。</summary>
    public int Power { get; set; }
}

public static class PromoJudgements
{
    public const string None = "none";
    public const string Match = "match";
    public const string DeceivedGood = "deceivedGood";
    public const string DeceivedBad = "deceivedBad";

    public static readonly IReadOnlyList<string> All = new[] { None, Match, DeceivedGood, DeceivedBad };
}
