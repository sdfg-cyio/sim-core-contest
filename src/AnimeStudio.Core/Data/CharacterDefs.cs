using System.Collections.Generic;

namespace AnimeStudio.Core.Data;

/// <summary>人物标签的类（v0.38，character_tags.json 的 kind）。</summary>
public static class CharacterTagKinds
{
    /// <summary>性格（每个角色正好 1 个，取代 v0.8 原型）。</summary>
    public const string Personality = "personality";

    /// <summary>种族（每个角色 1 个，要专门身体部件的才算种族）。</summary>
    public const string Race = "race";

    /// <summary>设定萌点（每个角色 0～2 个）。</summary>
    public const string Trait = "trait";

    /// <summary>外貌萌点（捏人部件读出，不单独选）。</summary>
    public const string Look = "look";

    public static readonly IReadOnlyList<string> All = new[] { Personality, Race, Trait, Look };
}

/// <summary>捏人部件槽（v0.38）：每槽最多产出 1 个外貌萌点。</summary>
public static class LookSlots
{
    public const string Hairstyle = "hairstyle";
    public const string HairColor = "hair-color";
    public const string Eyes = "eyes";
    public const string Accessory = "accessory";

    public static readonly IReadOnlyList<string> All = new[] { Hairstyle, HairColor, Eyes, Accessory };
}

/// <summary>
/// 人物标签（v0.38，character_tags.json）：性格 / 种族 / 设定萌点 / 外貌萌点合在一张表，id 全局不重复。
/// 标签本身不加不扣，只通过适配（character_fit.json）和市场因素（流行区间、偏好人群）起作用。
/// </summary>
public sealed class CharacterTagDef
{
    public string Id { get; set; } = string.Empty;

    /// <summary>CharacterTagKinds。</summary>
    public string Kind { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    /// <summary>设定萌点的组（family / school / occupation / ability / past / misc / nonhuman，界面分组用）。</summary>
    public string Group { get; set; } = string.Empty;

    /// <summary>外貌萌点所在的部件槽（LookSlots）。</summary>
    public string Slot { get; set; } = string.Empty;

    /// <summary>常青：一直有小加成（balance.characters.evergreenPermille）。</summary>
    public bool Evergreen { get; set; }

    /// <summary>流行区间 [起, 止]（含两端），区间内有加成，区间外为 0。空 = 没有年代流行。</summary>
    public List<int> Years { get; set; } = new();

    /// <summary>偏好人群（balance.audience.groups 的 id，1～2 个，只写正向）。</summary>
    public List<string> Audience { get; set; } = new();

    /// <summary>设定萌点推荐的种族部件（界面提示，不强制）。</summary>
    public string SuggestRace { get; set; } = string.Empty;
}

/// <summary>人物适配表的行类型（character_fit.json 的 kind）。</summary>
public static class CharacterFitKinds
{
    /// <summary>性格 × 另一方（设定萌点 / 外貌萌点 / 种族 / 叙事定位）。</summary>
    public const string Fit = "fit";

    /// <summary>设定萌点或种族 × 本作题材。</summary>
    public const string Genre = "genre";

    /// <summary>叙事定位 × 叙事定位的 CP 档。</summary>
    public const string Cp = "cp";
}

/// <summary>适配档（fit 行）。</summary>
public static class FitTiers
{
    public const string Classic = "classic";
    public const string Contrast = "contrast";
}

/// <summary>CP 定位档（cp 行）。</summary>
public static class CpTiers
{
    public const string High = "high";
    public const string Mid = "mid";
    public const string Low = "low";
}

/// <summary>
/// 一条人物适配（v0.38，character_fit.json，稀疏表：没列的组合不加不扣）。
/// fit：Personality × Other（Other 是标签 id，或叙事定位 id，见 CastRoles.Id）；genre：Tag × Element；cp：RoleA × RoleB（不分先后）。
/// </summary>
public sealed class CharacterFitDef
{
    public string Kind { get; set; } = string.Empty;

    public string Personality { get; set; } = string.Empty;

    public string Other { get; set; } = string.Empty;

    /// <summary>fit：classic / contrast；cp：high / mid / low。</summary>
    public string Tier { get; set; } = string.Empty;

    public string Tag { get; set; } = string.Empty;

    public string Element { get; set; } = string.Empty;

    public string RoleA { get; set; } = string.Empty;

    public string RoleB { get; set; } = string.Empty;
}

/// <summary>
/// 人物（v0.38，balance.json 的 characters 段）。具体数值是起点，v0.46 统一平衡再调。见 CharacterFitSystem。
/// </summary>
public sealed class CharacterBalanceDef
{
    /// <summary>经典适配每条 +‰。</summary>
    public int ClassicPermille { get; set; } = 50;

    /// <summary>反差适配 +‰（一人只算最强一条，一部同组合只算一次）。</summary>
    public int ContrastPermille { get; set; } = 120;

    /// <summary>设定萌点 / 种族 × 本作题材每条 +‰。</summary>
    public int GenrePermille { get; set; } = 40;

    /// <summary>适配度加成（1000 以上的部分）软钳界限‰：超出部分先折半、再 1/4（QualitySystem.SoftClamp）。</summary>
    public int FitSoftCap { get; set; } = 300;

    /// <summary>市场系数：常青标签每个 +‰。</summary>
    public int EvergreenPermille { get; set; } = 10;

    /// <summary>市场系数：在流行区间内的标签每个 +‰。</summary>
    public int TrendPermille { get; set; } = 40;

    /// <summary>市场系数：偏好人群加成 = 该人群在本作观众里的占比‰ × audiencePermille ÷ 1000（每个标签每个人群算一次）。</summary>
    public int AudiencePermille { get; set; } = 60;

    /// <summary>CP 定位档的每话基础热度（cp 档 → 点）。</summary>
    public Dictionary<string, int> CpBase { get; set; } = new();

    /// <summary>CP 受众偏好：Σ 人群占比 × 该人群对这种关系的正偏好 × cpAudienceScale‰（只取正值）。</summary>
    public int CpAudienceScale { get; set; } = 1000;

    /// <summary>一对 CP 的热度 ≥ chartHeat 才算「上榜」（名实检查只看上榜的主角）。</summary>
    public int ChartHeat { get; set; } = 100;

    /// <summary>CP 之争：同一角色有两对占比都 ≥ disputeShare‰。</summary>
    public int DisputeShare { get; set; } = 300;

    /// <summary>
    /// 定官方 CP 时，落败那几对的另一方长期喜爱 −loserAffectionLoss‰。v0.41 起经人气传到周边（印人物的吸引力读人气），
    /// 官方 CP 那一对的双人周边另有 pairCpBonus。量级留给 v0.46。
    /// </summary>
    public int LoserAffectionLoss { get; set; } = 100;

    /// <summary>完结名实检查基准（‰，作品整体修正层）：扣 基准 × 主角 CP 里性别组合和声明对不上的占比。</summary>
    public int NameCheckBase { get; set; } = 40;

    /// <summary>一部作品最多几个角色（立项硬限制，最少 0）。</summary>
    public int CastMax { get; set; } = 5;

    /// <summary>原作角色每项属性按适配加权抽的概率‰（否则均匀抽）。</summary>
    public int SourceFitChance { get; set; } = 500;

    /// <summary>原作角色：机器人 / 幽灵的性别是「无 / 不明」的概率‰。</summary>
    public int SourceGenderlessChance { get; set; } = 200;

    /// <summary>原作角色：种族是人类的权重；有题材适配的种族权重 sourceRaceFitWeight，其余 1。</summary>
    public int SourceHumanWeight { get; set; } = 20;

    public int SourceRaceFitWeight { get; set; } = 6;

    /// <summary>原作角色：眼睛、配饰槽有萌点的概率‰（发型、发色总有）。</summary>
    public int SourceLookChance { get; set; } = 300;

    /// <summary>原作关系类型的权重（RelationIds → 权重；当年潮流片类型再 × sourceFashionRelation‰）。</summary>
    public Dictionary<string, int> SourceRelations { get; set; } = new();

    public int SourceFashionRelation { get; set; } = 2000;

    /// <summary>原作第 3 名起的定位权重：战斗调性（热血 / 沉重为主）和日常调性分两张表（CastRoles.Id → 权重）。</summary>
    public Dictionary<string, int> SourceBattleRoles { get; set; } = new();

    public Dictionary<string, int> SourceDailyRoles { get; set; } = new();

    /// <summary>名字池：男 / 女 / 中性（「无 / 不明」用中性池）；姓用 ip.surnames。</summary>
    public List<string> MaleNames { get; set; } = new();

    public List<string> FemaleNames { get; set; } = new();

    public List<string> NeutralNames { get; set; } = new();
}
