using System.Collections.Generic;

namespace AnimeStudio.Core.Data;

/// <summary>
/// 版权合作（v0.42，balance.json 的 collab 段；见 docs/设计稿/新部门设计.md 第六节、Sim/CollabSystem）。
/// 合作方上门报价，玩家决定接不接；签约拿授权金，之后每季按合作方卖得好坏分成。几乎不会亏钱，风险是伤 IP（掉粉）。
/// v0.42 只看数字：翻车率、分成口径存在合约上（CollabDeal），v0.43 协议文案的句子只改这些字段。
/// 数值都是机制版起点，v0.46 统一平衡版再调。
/// </summary>
public sealed class CollabBalanceDef
{
    /// <summary>邀约挂几周没接就作废。</summary>
    public int OfferWeeks { get; set; } = 4;

    /// <summary>合约期（周，统一，不分类）。</summary>
    public int TermWeeks { get; set; } = 52;

    /// <summary>每几周结一次分成。</summary>
    public int ShareEveryWeeks { get; set; } = 13;

    /// <summary>每季每个 IP 掷几次「来不来单」，每次的概率‰按 IP 评级（E～S，六档）。</summary>
    public List<int> OfferChanceByRating { get; set; } = new();

    public int RollsPerIp { get; set; } = 2;

    /// <summary>市场部覆盖率每一档多掷一次；商务拓展有效期内再多掷 bizDevRolls 次。</summary>
    public int RollsPerMarketTier { get; set; } = 1;

    public int BizDevRolls { get; set; } = 1;

    /// <summary>商务拓展有效期内报价 +N‰。</summary>
    public int BizDevQuotePermille { get; set; } = 200;

    /// <summary>每季全工作室最多几份邀约。</summary>
    public int MaxOffersPerSeason { get; set; } = 6;

    /// <summary>IP 声量（人）= 动画粉丝 + 没完结作品的当前观众 × airingFansPermille‰（同周边买家盘子：第一部在播时也有人找上门）。评级、价值都按它算。</summary>
    public int AiringFansPermille { get; set; } = 300;

    /// <summary>IP 价值（万）= IP 声量 ÷ 1 万 × valuePerTenThousandFans + valueBase。</summary>
    public int ValuePerTenThousandFans { get; set; } = 15;

    public int ValueBase { get; set; } = 30;

    /// <summary>热度‰：有作品在播 = airing；完结后 freshWeeks 周内 = fresh；之后每季 −decayPerSeason，不低于 floor。</summary>
    public int HeatAiring { get; set; } = 1200;

    public int HeatFresh { get; set; } = 1000;

    public int FreshWeeks { get; set; } = 13;

    public int HeatDecayPerSeason { get; set; } = 150;

    public int HeatFloor { get; set; } = 200;

    /// <summary>次要因素加成合计封顶（‰）。</summary>
    public int MaxBoostPermille { get; set; } = 1000;

    /// <summary>人物人气加成：最红角色人气 ÷ referencePopularity × weight（封顶 1 倍 weight）。</summary>
    public int ReferencePopularity { get; set; } = 1000;

    /// <summary>得分加成：底本作品那一维平均质量 ÷ referenceQuality × weight（封顶 1.5 倍 weight）。</summary>
    public int ReferenceQuality { get; set; } = 70;

    /// <summary>同一 IP 同时在约超过 N 份，每多签一份掉 overSignFanPermille‰ 粉丝。</summary>
    public int MaxActivePerIp { get; set; } = 3;

    public int OverSignFanPermille { get; set; } = 30;

    /// <summary>一次掉粉最多掉 IP 动画粉丝的 N‰（翻车 / 签太多都按这个封顶）。</summary>
    public int MaxFanLossPermille { get; set; } = 200;

    /// <summary>翻车后剩下几期分成只拿 N‰。</summary>
    public int FlopSharePermille { get; set; } = 300;

    /// <summary>签约时掷合作方表现：[min, max]‰（销量 × 表现）。</summary>
    public int PerformanceMin { get; set; } = 600;

    public int PerformanceMax { get; set; } = 1400;

    /// <summary>独占条款：出现概率‰、报价 +N‰。签下后同 IP 同类的别家邀约不来。</summary>
    public int ExclusiveChance { get; set; } = 300;

    public int ExclusiveQuotePermille { get; set; } = 300;

    /// <summary>合作方档次（大厂 / 中厂 / 小厂）。</summary>
    public List<CollabTierDef> Tiers { get; set; } = new();

    /// <summary>八类合作。</summary>
    public List<CollabKindDef> Kinds { get; set; } = new();
}

/// <summary>合作方档次（v0.42）：大厂出价高、翻车少，只找评级够的 IP；小厂出价低、翻车多，冷门 IP 也肯来。</summary>
public sealed class CollabTierDef
{
    public string Id { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public int Weight { get; set; }

    /// <summary>只给 IP 评级 ≥ N 的发邀约（0 = E 也来）。</summary>
    public int MinRating { get; set; }

    /// <summary>报价 × N‰。</summary>
    public int QuotePermille { get; set; } = 1000;

    /// <summary>翻车率 × N‰。</summary>
    public int FlopPermille { get; set; } = 1000;
}

/// <summary>一类合作（v0.42）。</summary>
public sealed class CollabKindDef
{
    public string Id { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    /// <summary>抽到这一类的权重。</summary>
    public int Weight { get; set; } = 1;

    /// <summary>授权金 = IP 价值 × 热度 × feePermille‰ × 加成 × 档次。</summary>
    public int FeePermille { get; set; }

    /// <summary>合作方分成比例‰（显示的数）。</summary>
    public int SharePermille { get; set; }

    /// <summary>合作方每期销量 = 授权金 × salesPermille‰ × 表现 × 热度变化（分成 = 销量 × 分成比例）。</summary>
    public int SalesPermille { get; set; }

    /// <summary>基础翻车率‰（× 档次）。</summary>
    public int FlopChance { get; set; }

    /// <summary>翻车时掉 IP 动画粉丝的 N‰（封顶 maxFanLossPermille）。</summary>
    public int FlopFanPermille { get; set; }

    /// <summary>每期分成时 IP 动画粉丝 +N‰（地方旅游，唯一反哺 IP 的一类）。</summary>
    public int FanGainPermille { get; set; }

    /// <summary>次要因素（只加不减），合计封顶 maxBoostPermille。</summary>
    public List<CollabBoostDef> Boosts { get; set; } = new();

    /// <summary>合作方名字池。</summary>
    public List<string> Partners { get; set; } = new();
}

/// <summary>
/// 次要因素（v0.42）：type =
///   popularity   最红角色人气（÷ referencePopularity）；
///   element      IP 的题材里有 value（题材 id / 大类 / 标签都认）；
///   group        IP 题材对人群 value 的吸引度‰；
///   dimension    最新一部已播出的那一维平均质量（÷ referenceQuality）；
///   voiceFame    最新一部演员表里最红声优的名气‰。
/// weight = 满额时加多少‰。
/// </summary>
public sealed class CollabBoostDef
{
    public string Type { get; set; } = string.Empty;

    public string Value { get; set; } = string.Empty;

    public int Weight { get; set; }
}

/// <summary>次要因素种类（v0.42）。</summary>
public static class CollabBoostTypes
{
    public const string Popularity = "popularity";
    public const string Element = "element";
    public const string Group = "group";
    public const string Dimension = "dimension";
    public const string VoiceFame = "voiceFame";

    public static readonly IReadOnlyList<string> All = new[] { Popularity, Element, Group, Dimension, VoiceFame };
}
