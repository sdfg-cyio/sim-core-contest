using System.Collections.Generic;

namespace AnimeStudio.Core.Data;

/// <summary>
/// 受众人群与播出时段（v0.22，balance.json 的 audience 段；见 Sim/DemographicSystem）。
///
/// 观众盘子（人）= Σ 人群人数(年份) × 时段覆盖‰ × 作品对该人群的吸引度‰ ÷ 10⁶。
///   吸引度 = max(主题材 audience‰, 各副题材 × subElementWeight‰)（副题材拓宽人群，不在同一人群里叠加）；
///   播出后再 × (1000 + 关系偏好 + 调性偏移 × 人群敏感度) ÷ 1000（关系 / 调性逐话显形）。
/// 首话观众 = 开播时的盘子（未显形）× 期待‰；软上限 = 当前盘子 × heat.softCap；
/// 盘子比开播时大（内容对上了喜欢它的人）→ 口碑 +，小 → 口碑 −（fit）。
/// 收入：配信 / 授权 / 完结 × 当前盘子的平均付费意愿‰（宅群一个人顶几个大众）。
/// groups 或 slots 为空 = 不启用（等于 v0.21 的 heat.baseViewers 口径）。
/// </summary>
public sealed class AudienceBalanceDef
{
    public List<AudienceGroupDef> Groups { get; set; } = new();

    public List<BroadcastSlotDef> Slots { get; set; } = new();

    public bool Enabled => Groups.Count > 0 && Slots.Count > 0;

    /// <summary>作品没指定时段时用这个（旧存档、批量模拟）。</summary>
    public string DefaultSlot { get; set; } = "late-night";

    /// <summary>副题材的吸引度打几折‰（每个人群取主题材与各副题材折后的最大值）。</summary>
    public int SubElementWeight { get; set; } = 500;

    /// <summary>调性向量里题材底色的权重（每张卡的推力按原值累加）。</summary>
    public int MoodBaseWeight { get; set; } = 600;

    /// <summary>IP 粉丝（前作粉丝、原作读者）的付费意愿‰。</summary>
    public int FanSpend { get; set; } = 1300;

    /// <summary>每个人群的调性 / 关系修正上下限‰。</summary>
    public int ModifierMax { get; set; } = 300;

    /// <summary>口碑 fit：盘子每比开播时大 1‰，口碑 + fitWomPerMille ÷ 1000‰，钳制到 ±fitWomMax。</summary>
    public int FitWomPerMille { get; set; } = 100;

    public int FitWomMax { get; set; } = 40;

    /// <summary>
    /// 突变：这一话推力最强的一维推力 ≥ moodShiftPush，且这一维在题材底色里 &lt; moodShiftMinorShare‰（本来很少），
    /// 且这部作品还没往这个方向突变过 → 记一次突变。
    /// </summary>
    public int MoodShiftPush { get; set; } = 500;

    public int MoodShiftMinorShare { get; set; } = 150;

    /// <summary>突变那一话：质量 ≥ moodShiftGoodQuality 口碑 +moodShiftBuzz，&lt; moodShiftBadQuality −moodShiftBuzz，中间不变。</summary>
    public int MoodShiftGoodQuality { get; set; } = 55;

    public int MoodShiftBadQuality { get; set; } = 35;

    public int MoodShiftBuzz { get; set; } = 40;

    /// <summary>尺度超过时段上限：这一话打码，口碑 −censorWomPenalty‰。</summary>
    public int CensorWomPenalty { get; set; } = 50;

    /// <summary>后宫 / 逆后宫：异性主要角色至少几名、主角至少和其中几人有关系回。</summary>
    public int HaremMinPartners { get; set; } = 3;

    public int HaremMinPaired { get; set; } = 2;

    /// <summary>百合 / BL：关系回里同性组合的占比‰ 至少这么多。</summary>
    public int SameSexShare { get; set; } = 600;

    /// <summary>恋爱：最多的一对男女关系回次数 ≥ 第二对 × N‰。</summary>
    public int RomanceDominance { get; set; } = 2000;

    // ---- v0.27.5 自然经济（全 0 / false = 旧口径）----

    /// <summary>福利常态‰：作品福利度高于它才算「福利多」（大约一季一张泳装回的平均）；低于它 = 福利少（福利党失望、反感的人加分）。</summary>
    public int ServiceNorm { get; set; }

    /// <summary>打码的话福利度只算这么多‰（打了码就不香了）。</summary>
    public int CensoredServicePermille { get; set; } = 500;

    /// <summary>质量敏感度启用：本话口碑为负时，下一话流失 × 当前观众构成的加权质量敏感度（口碑因子 wom-tolerance）。</summary>
    public bool QualitySensitivityEnabled { get; set; }

    /// <summary>冲着福利来的人不太挑：作品福利度 1000‰ 时质量敏感度 × (1 − serviceTolerance‰)，按福利度线性。</summary>
    public int ServiceTolerance { get; set; }

    /// <summary>完结收益里跟着角色走的部分（人气、周边）× 观众付费意愿（宅群买手办，大众不买）。</summary>
    public bool CharacterSpend { get; set; }
}

/// <summary>一个受众人群：人数随年份变化（纯数据，不抽随机数）。</summary>
public sealed class AudienceGroupDef
{
    public string Id { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    /// <summary>付费意愿‰（1000 = v0.20 标定时的平均观众）。</summary>
    public int Spend { get; set; } = 1000;

    /// <summary>年份 → 人数（x = 公历年，y = 人）。</summary>
    public List<CurvePoint> Population { get; set; } = new();

    /// <summary>调性敏感度：每维偏离题材底色 1‰，吸引度 × (1 + 敏感度 ÷ 1000 ‰)。</summary>
    public Dictionary<string, int> Mood { get; set; } = new();

    /// <summary>关系偏好‰（显形后加到吸引度倍率上）。</summary>
    public Dictionary<string, int> Relation { get; set; } = new();

    /// <summary>福利敏感度（v0.27.5）：作品福利度每比常态 serviceNorm 高 1‰，吸引度 + 敏感度 ÷ 1000 ‰（负 = 反感）。</summary>
    public int Service { get; set; }

    /// <summary>周边付费意愿‰（v0.27.5，角色人气 / 周边那部分用）：孩子不买 BD 但买玩具。0 = 同 spend。</summary>
    public int MerchSpend { get; set; }

    /// <summary>质量敏感度‰（v0.27.5）：做差了（本话口碑为负）时这群人流失的倍率。大众 / 海外低（下班看爽片），宅群高。</summary>
    public int QualitySensitivity { get; set; } = 1000;
}

/// <summary>播出时段（代替年龄分级）。</summary>
public sealed class BroadcastSlotDef
{
    public string Id { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    /// <summary>人群 → 覆盖率‰（缺省 0）。</summary>
    public Dictionary<string, int> Coverage { get; set; } = new();

    /// <summary>尺度上限（话型卡 intensity 超过就打码）。</summary>
    public int IntensityLimit { get; set; } = 3;

    /// <summary>需要工作室有过评价 ≥ N 的作品（0 = 无门槛）。</summary>
    public int MinEvaluation { get; set; }

    /// <summary>授权费 / 配信倍率‰：电视台和平台的付费方式不同。</summary>
    public int LicenseMultiplier { get; set; } = 1000;

    public int StreamingMultiplier { get; set; } = 1000;

    /// <summary>电视广告在这个时段的效果‰（v0.23：深夜档打电视广告，大众 / 儿童看不到你的番）。</summary>
    public int TvAdEffect { get; set; } = 1000;

    /// <summary>
    /// 授权费看单话质量的权重‰（v0.27.5）：质量曲线倍率' = 1000 + (曲线 − 1000) × 权重 ÷ 1000。
    /// 网络配信平台买断看开播期待、不太看单话质量（权重低）；电视台按话付（1000 = 旧口径）。
    /// </summary>
    public int LicenseQualityWeight { get; set; } = 1000;
}

/// <summary>调性四维与关系类型（固定词表；名字在 DemographicSystem）。</summary>
public static class MoodIds
{
    public const string Healing = "healing";
    public const string Comedy = "comedy";
    public const string Passion = "passion";
    public const string Heavy = "heavy";

    public static readonly IReadOnlyList<string> All = new[] { Healing, Comedy, Passion, Heavy };
}

public static class RelationIds
{
    public const string Ensemble = "ensemble";
    public const string Harem = "harem";
    public const string ReverseHarem = "reverseHarem";
    public const string Yuri = "yuri";
    public const string Bl = "bl";
    public const string Romance = "romance";

    public static readonly IReadOnlyList<string> All = new[] { Ensemble, Harem, ReverseHarem, Yuri, Bl, Romance };
}
