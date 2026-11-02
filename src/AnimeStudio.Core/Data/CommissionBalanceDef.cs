using System.Collections.Generic;

namespace AnimeStudio.Core.Data;

/// <summary>
/// 出资方式 / 委托公告板（v0.26，balance.json 的 commission 段；clients 为空 = 不启用，所有作品都是自主出资）。
/// 现实依据：中小工作室多半是「接下请」——委员会出钱、付固定制作费，工作室赚的是效率（做得省、不落下才有赚头），
/// 作品火了收入归委员会；自主出资才拿全部收入和 IP，大赚大亏。见 CommissionSystem。
/// </summary>
public sealed class CommissionBalanceDef
{
    /// <summary>委托方类型（出版社 / 电视台 / 配信平台 / 游戏公司……），按 weight 抽。</summary>
    public List<CommissionClientDef> Clients { get; set; } = new();

    /// <summary>单子档次（按名气解锁；越高的单子钱越多、对赌门槛越高）。</summary>
    public List<CommissionGradeDef> Grades { get; set; } = new();

    /// <summary>条款模板（加分 / 对赌）。新条款加一条数据即可：判定统一走规则引擎的 compare 字段或 castVoice。</summary>
    public List<CommissionClauseDef> Clauses { get; set; } = new();

    /// <summary>每季公告板上新挂几张委托书。</summary>
    public int OffersPerSeason { get; set; } = 3;

    /// <summary>委托书挂多少周没人接就撤掉（委员会找别家了）。</summary>
    public int OfferWeeks { get; set; } = 12;

    /// <summary>要求的最晚开播：挂出时的周 + 这个范围内随机（周）。</summary>
    public int AirByWeeksMin { get; set; } = 20;

    public int AirByWeeksMax { get; set; } = 32;

    /// <summary>每话制作费行价（万，基准年价）：v0.27 第 6 批起只用于还没有完结作品的工作室（× costDefaultPermille）和批量合成委托；正常报价按本社成本。</summary>
    public int FeePerEpisode { get; set; }

    /// <summary>v0.27 第 6 批：还没有完结作品的工作室，报价的每话成本 = feePerEpisode × N‰（按行价）。</summary>
    public int CostDefaultPermille { get; set; } = 1000;

    /// <summary>v0.27 第 6 批：管理费‰——作品账上的成本不含房租、等单期间的工资、宣传部，报价时整体乘上它再加档次利润率。</summary>
    public int OverheadPermille { get; set; } = 1000;

    /// <summary>制作费随机浮动 ±‰。</summary>
    public int FeeJitter { get; set; }

    /// <summary>精良档要求的单子，制作费再乘这个‰（工作量多了，委员会也多给）。</summary>
    public int PremiumFeePermille { get; set; } = 1000;

    /// <summary>签约预付制作费的‰；其余按正片话数平均、每播一话付一笔。</summary>
    public int AdvancePermille { get; set; }

    /// <summary>落下（未完成交片）的话只付这一笔的‰。</summary>
    public int UnfinishedPayPermille { get; set; }

    /// <summary>赶工硬交（没做完就交片，但不算落下）的话只付这一笔的‰。不扣的话，承包时赶工反而最赚（委员会照付全款）。</summary>
    public int ForcedPayPermille { get; set; } = 1000;

    /// <summary>完结时对赌全部达成、没有落下：外单信誉 +；否则 −（名气的来源之一，和制作班外单共用）。</summary>
    public int RepGain { get; set; }

    public int RepLoss { get; set; }

    /// <summary>
    /// v0.27：每达成一条对赌，外单信誉再加这么多（repGain 是没对赌也能拿的底数）。
    /// 信誉按冒的风险给——只接稳妥单子攒信誉要慢得多。
    /// </summary>
    public int RepPerKpi { get; set; }

    /// <summary>
    /// v0.27 交付底线：每张委托书隐含一条「完结评价 ≥ floorEvaluation」（0 = 不启用）。
    /// 没达到扣制作费 floorPenaltyPermille‰，外单信誉按没守约处理。
    /// </summary>
    public int FloorEvaluation { get; set; }

    public int FloorPenaltyPermille { get; set; }

    /// <summary>
    /// v0.27 按实绩报价：最近 trackWorks 部完结作品（自制、承包都算）的平均评价落在哪一档，制作费就乘那一档的‰。
    /// 按 minEvaluation 升序；一部都没完结 = trackDefaultPermille。空列表 = 不启用（全部 1000‰）。
    /// </summary>
    public List<CommissionTrackDef> TrackRecord { get; set; } = new();

    public int TrackWorks { get; set; } = 2;

    public int TrackDefaultPermille { get; set; } = 1000;

    /// <summary>v0.27：最晚开播离挂出不到这么多周（扣掉立项那一周），委托书标「档期紧」。</summary>
    public int TightPreweeks { get; set; }

    /// <summary>一张单子最多带几条加分条款 / 对赌条款。</summary>
    public int MaxBonusClauses { get; set; } = 2;

    public int MaxKpiClauses { get; set; } = 1;

    public bool Enabled => Clients.Count > 0 && Grades.Count > 0;
}

/// <summary>委托方类型。</summary>
public sealed class CommissionClientDef
{
    public string Id { get; set; } = string.Empty;

    /// <summary>显示用的类别名（「出版社」）。</summary>
    public string Kind { get; set; } = string.Empty;

    /// <summary>公司名池（随机取一个，装饰用）。</summary>
    public List<string> Names { get; set; } = new();

    public int Weight { get; set; } = 1;

    /// <summary>这一年起才有这类委托方（例如配信平台出钱做动画是 2010 年代以后的事）。</summary>
    public int MinYear { get; set; }

    /// <summary>带原作：manga / lightNovel / game（生成一部原作，授权委托方已办好，不收版权费）；空 = 原创企划，只指定主题材。</summary>
    public string Source { get; set; } = string.Empty;

    /// <summary>指定播出时段（空 = 不指定，按默认时段）。</summary>
    public string Slot { get; set; } = string.Empty;

    /// <summary>24 话的概率‰（其余 12 话）。</summary>
    public int LongChance { get; set; }

    /// <summary>要求全部正片精良以上的概率‰。</summary>
    public int PremiumChance { get; set; }

    /// <summary>委托书开头（{client} = 公司名）。</summary>
    public string Opening { get; set; } = string.Empty;
}

/// <summary>实绩报价的一档：最近几部平均评价 ≥ MinEvaluation → 制作费 × FeePermille‰。</summary>
public sealed class CommissionTrackDef
{
    public int MinEvaluation { get; set; }

    public int FeePermille { get; set; } = 1000;
}

/// <summary>单子档次：名气 ≥ MinReputation 才会挂到你的公告板上；越高制作费越多、对赌门槛越高。</summary>
public sealed class CommissionGradeDef
{
    public int MinReputation { get; set; }

    /// <summary>制作费 ‰。</summary>
    public int FeePermille { get; set; } = 1000;

    /// <summary>抽中的权重。</summary>
    public int Weight { get; set; } = 1;

    /// <summary>
    /// v0.27：这一档的名字（「大型委员会」；委托书开头显示，空 = 不显示），
    /// 以及 24 话 / 要求精良的概率‰下限（大单子：取委托方自己的概率和这个中较大的）。
    /// </summary>
    public string Name { get; set; } = string.Empty;

    public int MinLongChance { get; set; }

    public int MinPremiumChance { get; set; }

    /// <summary>
    /// v0.27：委员会让工作室参股的‰（授权、配信、BD 周边、长尾都按这个比例分给工作室；0 = 纯承包）。
    /// 现实：大委员会常让制作公司出资挂名、分一点收益——高档单子多赚的是「做火了的分成」，而不是制作费利润率更高。
    /// </summary>
    public int SharePermille { get; set; }
}

/// <summary>
/// 条款模板。kind：bonus = 做到就多拿钱（完结时判）；kpi = 对赌（达成拿奖金，没达成扣钱）。
/// 判定：field / op / values[档次]（规则引擎 compare 字段）；或 param = voice（指定主角声优，castVoice）、
/// param = element（指定再加一个题材，element）。金额 = 制作费 × reward / penalty ‰。
/// </summary>
public sealed class CommissionClauseDef
{
    public string Id { get; set; } = string.Empty;

    public string Kind { get; set; } = string.Empty;

    /// <summary>
    /// v0.43：直接写的成立条件（规则引擎，加载时补命名空间、校验）。非空时用它，param / field 不读；
    /// 文字里的 {value} 取 values 按档次的值（没写 = 0）。
    /// </summary>
    public List<Rules.ConditionDef> Conditions { get; set; } = new();

    /// <summary>空 / voice / element。</summary>
    public string Param { get; set; } = string.Empty;

    public string Field { get; set; } = string.Empty;

    public string Op { get; set; } = ">=";

    /// <summary>按档次取阈值（JSON 名 values；档次超出就取最后一个）。</summary>
    [Newtonsoft.Json.JsonProperty("values")]
    public List<int> Thresholds { get; set; } = new();

    /// <summary>param = voice：声优名气至少多少（按档次）。</summary>
    public List<int> VoiceFame { get; set; } = new();

    public int RewardPermille { get; set; }

    public int PenaltyPermille { get; set; }

    /// <summary>委托书里的一句话：{value} {voice} {element}。</summary>
    public string Text { get; set; } = string.Empty;

    public int Weight { get; set; } = 1;

    /// <summary>只出现在原创企划（改编的题材已锁定，不能加题材）。</summary>
    public bool OriginalOnly { get; set; }
}
