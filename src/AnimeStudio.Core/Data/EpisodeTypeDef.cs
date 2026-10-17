using System.Collections.Generic;

namespace AnimeStudio.Core.Data;

/// <summary>
/// 话型卡定义（episode_types.json）。加载后只读。
/// 维度权重 0～2：0 不参与、1 次要、2 主要。
/// </summary>
public sealed class EpisodeTypeDef
{
    public string Id { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    /// <summary>作画负担等级 0～4：0 极低（总集篇）～4 高（高潮、演奏回）。</summary>
    public int Load { get; set; }

    /// <summary>五维权重，键必须覆盖 Dimensions.All（缺省视为 0）。</summary>
    public Dictionary<string, int> DimensionWeights { get; set; } = new();

    /// <summary>需要指定的主角色数：角色回 1、关系回 2、其余 0。</summary>
    public int RequiredCharacters { get; set; }

    /// <summary>效果标签（如 character-focus、god-episode-candidate），软规则与效果系统 W4～W5 接入。</summary>
    public List<string> Tags { get; set; } = new();

    /// <summary>该话型不参与质量计算（总集篇）。允许维度权重全 0，W4 归一化时跳过。</summary>
    public bool NoQuality { get; set; }

    /// <summary>表演权重‰（v0.19）：声优表演因子乘这个值。角色回 / 关系回 / 高潮回高，日常 / 战斗低，总集篇 0。</summary>
    public int PerformanceWeight { get; set; } = 1000;

    /// <summary>调性推力（v0.22）：播出后往哪个方向推作品调性（键同 ElementDef.Mood）。</summary>
    public Dictionary<string, int> MoodPush { get; set; } = new();

    /// <summary>尺度 0～3（v0.22）：超过播出时段的上限就打码。</summary>
    public int Intensity { get; set; }

    /// <summary>福利度 0～1000（v0.27.5）：作品福利度 = 已播正片平均（打码的话只算 censoredServicePermille‰）；见 DemographicSystem.ServiceLevel。</summary>
    public int Service { get; set; }

    /// <summary>这一话出场角色的人气曝光再 × exposureBonus‰（v0.27.5：福利回让角色更出圈；0 / 1000 = 不变）。</summary>
    public int ExposureBonus { get; set; }
}
