using System.Collections.Generic;

namespace AnimeStudio.Core.Data;

/// <summary>
/// 对手工作室（v0.27，rivals.json）。只用于模拟业界：它们立项、出作品、赚赔、兴衰，
/// 这一版不影响玩家的任何数值（同季竞争、题材热度接入玩家见 v0.27.1）。
/// 文件是对象文件：studios（编好的工作室）、personalities（性格）、balance（模拟参数）、names（新开工作室 / 番名用的字）。
/// </summary>
public sealed class RivalsDef
{
    public List<RivalStudioDef> Studios { get; set; } = new();

    /// <summary>性格 ID → 参数。工作室的 personality 必须在这里。</summary>
    public Dictionary<string, RivalPersonalityDef> Personalities { get; set; } = new();

    public RivalBalanceDef Balance { get; set; } = new();

    public RivalNamesDef Names { get; set; } = new();

    /// <summary>竞争轻度接入玩家（v0.27 5.3）。只替换原来的随机抖动，幅度不超过原来。</summary>
    public CompetitionDef Competition { get; set; } = new();

    /// <summary>年度潮流、饱和放大、霸权、季初导视（v0.27.2）。要 competition 启用才生效。</summary>
    public FashionDef Fashion { get; set; } = new();

    /// <summary>没有工作室就不模拟。</summary>
    public bool Enabled => Studios.Count > 0 && Personalities.Count > 0;
}

/// <summary>一家编好的工作室。成立年份晚于开局年的，到那一年才开张。</summary>
public sealed class RivalStudioDef
{
    public string Id { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public int Founded { get; set; }

    /// <summary>五维能力 0～100（与员工技能同一口径）：script / direction / animation / visual / sound。</summary>
    public Dictionary<string, int> Skills { get; set; } = new();

    /// <summary>开局人数（成立年份晚于开局年时就是开张时的人数）。</summary>
    public int Staff { get; set; }

    /// <summary>开局资金（万，按 2003 年物价；开局年更晚时随年代成本放大）。</summary>
    public long Funds { get; set; }

    public string Personality { get; set; } = string.Empty;

    /// <summary>题材偏好：题材 ID → 权重（没列的题材取 balance.defaultGenreWeight）。</summary>
    public Dictionary<string, int> Genres { get; set; } = new();

    /// <summary>常用时段 ID → 权重。</summary>
    public Dictionary<string, int> Slots { get; set; } = new();

    /// <summary>做 24 话的概率‰（其余 12 话）。</summary>
    public int LongSeriesPermille { get; set; }
}

/// <summary>性格：跟风 / 专精 / 稳健 / 激进……决定选题、产量、投入和抗风险。</summary>
public sealed class RivalPersonalityDef
{
    public string Name { get; set; } = string.Empty;

    /// <summary>选题时题材热度的影响‰（0 = 只看偏好，1000 = 偏好 × 热度）。</summary>
    public int TrendFollow { get; set; }

    /// <summary>产能倍率‰：同样人数能同时做几部。</summary>
    public int CapacityPermille { get; set; } = 1000;

    /// <summary>制作预算倍率‰（投入档）：高投入作品更强、更贵。</summary>
    public int BudgetPermille { get; set; } = 1000;

    /// <summary>前置周数范围（立项到开播）。</summary>
    public int LeadMin { get; set; } = 24;

    public int LeadMax { get; set; } = 36;

    /// <summary>资金低于 周薪 × N 周时不开新企划（越小越敢赌）。</summary>
    public int ReserveWeeks { get; set; } = 12;

    /// <summary>续作概率‰：手上有评价 ≥ sequelMinEvaluation 的作品时，立项做它的续作。</summary>
    public int SequelPermille { get; set; }
}

/// <summary>模拟参数。金额单位万，按 2003 年物价（运行时乘年代成本）。</summary>
public sealed class RivalBalanceDef
{
    /// <summary>人均年薪（万，含外包到手的人工；每周发 ÷ 48）。</summary>
    public int YearlySalaryPerStaff { get; set; } = 150;

    /// <summary>每部作品要占用的人数（产能 = 人数 ÷ 它 × 性格倍率）。</summary>
    public int StaffPerWork { get; set; } = 16;

    /// <summary>每话制作预算（万，人工以外的外包 / 摄影 / 宣发），× 性格投入倍率。</summary>
    public int BudgetPerEpisode { get; set; } = 120;

    /// <summary>空闲产能接外包：收入 = 空闲那部分人的工资 × N‰（薄利）。</summary>
    public int SubcontractPermille { get; set; } = 1050;

    /// <summary>班底规模下限‰：人再少，一部作品的预算也至少是标准的这么多。</summary>
    public int CrewMinPermille { get; set; } = 400;

    /// <summary>投入每高 100‰，强度 +N。</summary>
    public int BudgetStrengthPer100 { get; set; } = 2;

    /// <summary>每周有空余产能时立项的概率‰。</summary>
    public int GreenlightPermille { get; set; } = 120;

    /// <summary>强度波动 ±N（每部作品）。</summary>
    public int StrengthNoise { get; set; } = 8;

    /// <summary>评价 = evaluationBase + (强度 − 业界平均能力) × evaluationScale‰（相对评价：平均作品永远在 C 档）。</summary>
    public int EvaluationBase { get; set; } = 45;

    public int EvaluationScale { get; set; } = 1300;

    /// <summary>主维度低于业界平均时，每部完结 +1 的概率‰（追赶）。</summary>
    public int CatchUpPermille { get; set; } = 300;

    /// <summary>作品主维度权重：每个维度基础 1，题材偏好话型的维度再加。</summary>
    public int BaseDimensionWeight { get; set; } = 1;

    /// <summary>评价 → 观众倍率‰（相对 referenceViewers，分段线性；评价 45 ≈ 1000）。</summary>
    public List<CurvePoint> ReachCurve { get; set; } = new();

    /// <summary>
    /// v0.27.13 算收入用的评价曲线‰（空 = 同 reachCurve）：收入观众 = 观众 × 本曲线 ÷ reachCurve。
    /// v0.27.11 抬了低分段的观众（和玩家同口径），但烂片的观众不怎么掏钱，收入还按旧曲线算，弱社照样会倒。
    /// </summary>
    public List<CurvePoint> RevenueReachCurve { get; set; } = new();

    /// <summary>标准作品（评价 45、平均盘子、不拥挤）的首话观众（人）。</summary>
    public int ReferenceViewers { get; set; } = 200_000;

    /// <summary>平均盘子（人）：盘子系数 = √(本作盘子 ÷ 它)。</summary>
    public int ReferencePool { get; set; } = 300_000;

    /// <summary>
    /// v0.27.11 盘子基准年（0 = 关，旧算法）：盘子系数的开平方只用在这一年的盘子上，此后的增长按线性乘上
    /// （本年盘子 ÷ 基准年盘子，不封顶），和玩家「盘子 × 期待」同口径。
    /// 关掉时年代越晚、配信档海外越多，对手越吃不满盘子，玩家 D 档作品也能季季第一。
    /// </summary>
    public int PoolBaseYear { get; set; }

    /// <summary>
    /// v0.27.11 对手选时段跟着盘子走（‰，0 = 不跟，只看本社偏好）：权重 × (1 + (本年盘子 ÷ 基准年盘子 − 1) × 它)。
    /// 配信 / 海外观众涨起来以后对手也往配信档挪，不会把最大的盘子空给玩家。需要 poolBaseYear。
    /// </summary>
    public int SlotFollowPermille { get; set; }

    /// <summary>
    /// v0.27.11 本社偏好里没有的时段（预设工作室大多只写了全日 / 深夜）：盘子比基准年涨了以后也会去试，
    /// 权重 = 它 × (涨幅 − 1) × slotFollowPermille‰。0 = 不去。
    /// </summary>
    public int SlotNewWeight { get; set; }

    /// <summary>每季开播超过 N 部后，每部观众 × √(N ÷ 部数)。</summary>
    public int CrowdReference { get; set; } = 10;

    /// <summary>同季同主题材每多一部（含自己以外的对手），观众 × (1000 − N)‰。</summary>
    public int SaturationPermille { get; set; } = 120;

    /// <summary>每万观众每话带来的收入（万）：授权 + 配信。</summary>
    public int RevenuePerTenThousandPerEpisode { get; set; } = 12;

    /// <summary>评价 → 完结后 BD / 商品收入倍率‰（相对播出收入）。</summary>
    public List<CurvePoint> AftermarketCurve { get; set; } = new();

    /// <summary>续作观众加成‰。</summary>
    public int SequelViewerBonus { get; set; } = 200;

    public int SequelMinEvaluation { get; set; } = 60;

    /// <summary>评价 ≥ N 算爆款（进业界动态、计入工作室爆款数）。</summary>
    public int HitEvaluation { get; set; } = 75;

    /// <summary>名气滑动：新名气 = 旧 × (1000 − N) + 本部评价 × N（‰）。</summary>
    public int ReputationWeight { get; set; } = 300;

    /// <summary>每部完结：评价 ≥ 高 → 主维度 +1 的概率‰；≤ 低 → −1 的概率‰。</summary>
    public int GrowthHighEvaluation { get; set; } = 60;

    public int GrowthLowEvaluation { get; set; } = 35;

    public int GrowthPermille { get; set; } = 600;

    /// <summary>每季：随机一维 ±1（人员流动）的概率‰。</summary>
    public int DriftPermille { get; set; } = 300;

    /// <summary>每季每维按 anchorPermille‰ 向 skillAnchor 靠 1（业界整体水平不漂）。</summary>
    public int SkillAnchor { get; set; } = 60;

    public int AnchorPermille { get; set; } = 100;

    /// <summary>高于 N 的维度每季按 (当前 − N) × eliteLossPermille‰ 掉 1（顶尖人才被挖 / 独立）。</summary>
    public int EliteSkill { get; set; } = 75;

    public int EliteLossPermille { get; set; } = 40;

    /// <summary>资金超过 周薪 × N 周的部分，每季付出 surplusPayoutPermille‰（分红 / 置业）。</summary>
    public int SurplusWeeks { get; set; } = 150;

    public int SurplusPayoutPermille { get; set; } = 300;

    /// <summary>能力上下限。</summary>
    public int SkillMin { get; set; } = 30;

    public int SkillMax { get; set; } = 92;

    /// <summary>新人能力下限。</summary>
    public int HireSkill { get; set; } = 50;

    /// <summary>新人比本社平均低几点；名气每比 hireReputation 高 10 点少低 1。</summary>
    public int HireGap { get; set; } = 6;

    public int HireReputation { get; set; } = 40;

    /// <summary>近一年赚钱、资金 ≥ 周薪 × N 周时扩招（每季 +staffGrowPermille‰ 人）。</summary>
    public int GrowReserveWeeks { get; set; } = 40;

    public int StaffGrowPermille { get; set; } = 60;

    /// <summary>近一年亏钱且资金 &lt; 周薪 × N 周、或资金为负时，每季裁员 staffCutPermille‰（负债时主维度同时 −1：骨干跳槽）。</summary>
    public int CutReserveWeeks { get; set; } = 20;

    public int StaffCutPermille { get; set; } = 100;

    public int StaffMin { get; set; } = 6;

    public int StaffMax { get; set; } = 160;

    /// <summary>新社保护期：成立不满 N 年不会倒闭。</summary>
    public int GraceYears { get; set; } = 2;

    /// <summary>该倒闭时先找买家的概率‰；买家还清债务后要剩 周薪 × N 周。</summary>
    public int AcquirePermille { get; set; } = 600;

    public int AcquireReserveWeeks { get; set; } = 30;

    /// <summary>资金连续 N 季为负且低于 −周薪 × debtWeeks 周 → 倒闭（或被收购）。</summary>
    public int BankruptSeasons { get; set; } = 4;

    public int DebtWeeks { get; set; } = 20;

    /// <summary>在营业数量下限 / 上限：低于下限按年份新开工作室，到上限不再新开。</summary>
    public int ActiveMin { get; set; } = 14;

    public int ActiveMax { get; set; } = 28;

    /// <summary>每季随机新开一家小工作室的概率‰（在营业不到上限时）。</summary>
    public int SpawnPermille { get; set; } = 120;

    /// <summary>新开小工作室：能力 = 业界平均 + spawnSkillMin～Max（偏移，可为负）、人数范围、资金（万）。</summary>
    public int SpawnSkillMin { get; set; } = 42;

    public int SpawnSkillMax { get; set; } = 62;

    public int SpawnStaffMin { get; set; } = 8;

    public int SpawnStaffMax { get; set; } = 18;

    public long SpawnFunds { get; set; } = 1500;

    /// <summary>某一维 ≥ N 的工作室，每季有 spinOffPermille‰ 骨干出走另开新社（带走一部分人和这一维的能力）。</summary>
    public int SpinOffSkill { get; set; } = 80;

    public int SpinOffPermille { get; set; } = 25;

    /// <summary>题材热度：基线、每季回归‰、同季每多一部 −N、爆火概率‰ 与幅度、上下限。</summary>
    public int TrendBase { get; set; } = 500;

    public int TrendRevertPermille { get; set; } = 150;

    public int TrendSaturationPerWork { get; set; } = 25;

    public int TrendHitBonus { get; set; } = 40;

    public int TrendBoomPermille { get; set; } = 40;

    public int TrendBoom { get; set; } = 350;

    /// <summary>题材的「常态」热度：带 rare 标签的回归到它、带 saturated 的回归到 trendSaturated，其余回归到 trendBase。</summary>
    public int TrendRare { get; set; } = 750;

    public int TrendSaturated { get; set; } = 380;

    public int TrendMin { get; set; } = 100;

    public int TrendMax { get; set; } = 1000;

    /// <summary>没列在偏好里的题材权重。</summary>
    public int DefaultGenreWeight { get; set; } = 10;

    /// <summary>
    /// v0.27.12 选题时热度反馈的最低跟风程度‰（0 = 按性格原样）：权重 × (1 + (热度 ÷ 基线 − 1) × max(性格跟风, 它))。
    /// 只影响「做的人多、热度掉了就少做」这一项；公告潮流的扎堆仍按性格。
    /// </summary>
    public int TrendFollowMin { get; set; }

    /// <summary>市值 = 资金 + 人数 × staffValue + max(0, 近一年利润) × 倍数(名气)‰ ÷ 1000。</summary>
    public int StaffValue { get; set; } = 60;

    /// <summary>作品库：每部完结作品计入市值（万，按年代成本）。</summary>
    public int CatalogValue { get; set; } = 300;

    public List<CurvePoint> ProfitMultipleCurve { get; set; } = new();

    /// <summary>分档：市值排名前 N 为大手，再 M 为中坚；其余成立 ≤ newcomerYears 年为新锐，否则小作坊。</summary>
    public int MajorCount { get; set; } = 4;

    public int MidCount { get; set; } = 8;

    public int NewcomerYears { get; set; } = 6;

    /// <summary>已完结作品保留多少年（更早的只留在工作室的统计里）。</summary>
    public int KeepWorkYears { get; set; } = 4;

    /// <summary>业界动态保留条数。</summary>
    public int NewsKeep { get; set; } = 40;
}

/// <summary>
/// 竞争对玩家的轻度影响（CompetitionSystem）：
///   同季竞品 = 本季同题材对手作品的加权数（主题材 1000、副题材 subGenreWeight，× 工作室强弱）→ pressureCurve → ±score.rivalSwing 以内；
///   题材风向 = Market.Trends 偏离基线 → 新鲜度（期待、作品企划因子），上下限 = 原来的 rare / saturated 两档。
/// 没有 rivals.json（或业界还没开局）时退回原来的种子抖动和写死标签。
/// </summary>
public sealed class CompetitionDef
{
    public bool Enabled { get; set; }

    /// <summary>不同时段的撞车权重‰（同时段 = 1000；全日档的恐龙和深夜档的恐龙抢的不完全是同一批人）。</summary>
    public int OtherSlotWeight { get; set; } = 500;

    /// <summary>副题材撞车的权重‰（主题材撞车 = 1000）。</summary>
    public int SubGenreWeight { get; set; } = 400;

    /// <summary>对手工作室平均能力每比业界平均高 1，这部作品的压力 +N‰（封顶 2500、最低 300）。</summary>
    public int StrengthPerSkill { get; set; } = 50;

    /// <summary>加权撞车数‰ → 竞品强度‰（再钳到 ±score.rivalSwing）。</summary>
    public List<CurvePoint> PressureCurve { get; set; } = new();

    /// <summary>同季其他不确定（别家现象级新番、景气）：保留原种子抖动的 N‰，叠在撞车压力上。</summary>
    public int ResidualPermille { get; set; } = 500;

    /// <summary>对手抢委托：每张委托书每周被抢走的概率‰（档次越高越抢手：× (1 + 档次)）。</summary>
    public int SnipePermille { get; set; } = 15;

    /// <summary>对手名气 ≥ 30 + 档次 × 10 才接得了。</summary>
    public int SnipeReputationBase { get; set; } = 30;
}

/// <summary>
/// v0.27.2 潮流与霸权（FashionSystem）。需求端只动开播期待，供给端（饱和）只放大评价偏离，不直接加减评价。
///   潮流：每年 1 月第 1 周抽 显性 / 隐性潮流题材、潮流片类型、冷淡题材，互不相同，过去 historyWeeks 周当过潮流的题材不抽。
///   饱和：题材风向 ≤ spreadTrendStart 起放大，到 spreadTrendFull 满 spreadMax‰：比值 = 1 + (分数 ÷ 基准 − 1) × (1 + 放大)。
///   霸权（v0.27.9）：每季第 1 周评上一季播完的作品，平均观众第一、评价 ≥ hegemonEvaluation、平均观众 ≥ 中位数 × hegemonMedianPermille‰。
///   对手拿到名气 + hegemonReputation，本社拿到星级进度 studioRating.hegemonPoints。
///   v0.27.10：同一家两次霸权至少隔 hegemonGapSeasons 季；同时出季度榜（前十），本社上榜按名次拿星级进度。
///     主题材过去 historyWeeks 周没当过潮流时按 reshapePermille‰ 替换显性潮流。
/// </summary>
public sealed class FashionDef
{
    public bool Enabled { get; set; }

    /// <summary>潮流题材（显性、隐性一样）：主题材期待 +N‰，副题材 × subPermille‰。</summary>
    public int TrendHype { get; set; } = 80;

    public int SubPermille { get; set; } = 500;

    /// <summary>冷淡题材：主题材期待 −N‰（副题材同样打折）。</summary>
    public int ColdHype { get; set; } = 80;

    /// <summary>
    /// v0.27.3 潮流扩大观众盘子：主题材是潮流 → 每个人群的盘子 +trendPool‰（副题材 × subPermille‰）。
    /// 风口上本来不看这类题材的人也会来看——和期待不同，它也抬高口碑涨的软上限。开播时定下（AnimeWork.FashionPoolPermille）。
    /// </summary>
    public int TrendPool { get; set; }

    /// <summary>
    /// v0.27.3 潮流余热：去年的潮流（显性 / 隐性）在新年头 lingerWeeks 周还有效果，强度从 lingerStart‰ 线性退到 0。
    /// 年初换了潮流，年底立项、年初开播的作品不至于一下子扑空。0 = 不启用。
    /// </summary>
    public int LingerWeeks { get; set; }

    public int LingerStart { get; set; } = 700;

    /// <summary>潮流片类型：宣传时标了这个关系、开播期待 +N‰；没标、播出中显形成这个关系时口碑一次 +relationBuzz‰。</summary>
    public int RelationHype { get; set; } = 60;

    public int RelationBuzz { get; set; } = 60;

    /// <summary>当过潮流的题材多少周内不再抽（霸权重塑也看它）。</summary>
    public int HistoryWeeks { get; set; } = 48;

    /// <summary>对手选题：显性潮流题材权重 × (1000 + followBoost × 跟风‰ ÷ 1000)‰。</summary>
    public int FollowBoost { get; set; } = 1500;

    /// <summary>季初（每季第 1～seasonStartWeeks 周）开播：期待 +seasonStartHype‰（新番导视）。</summary>
    public int SeasonStartWeeks { get; set; } = 2;

    public int SeasonStartHype { get; set; } = 50;

    /// <summary>
    /// 饱和放大：题材饱和度（最近 saturationSeasons 季开播量 ÷ 平均，‰）从 spreadRatioStart 升到 spreadRatioFull，放大从 0 到 spreadMax‰。
    /// </summary>
    public int SaturationSeasons { get; set; } = 4;

    public int SpreadRatioStart { get; set; } = 1000;

    public int SpreadRatioFull { get; set; } = 3000;

    public int SpreadMax { get; set; } = 400;

    public int HegemonEvaluation { get; set; } = 70;

    public int HegemonMedianPermille { get; set; } = 3000;

    /// <summary>（v0.27.9 起不用：霸权改在季度交替时评上一季播完的作品。保留字段兼容旧数据。）</summary>
    public int HegemonDelayWeeks { get; set; } = 6;

    public int HegemonReputation { get; set; } = 5;

    /// <summary>v0.27.10：同一家（本社也算）拿过霸权后隔开几季才能再拿（2 = 春季霸权 → 夏、秋不能，冬可以）。被挡住时这一季没有霸权。</summary>
    public int HegemonGapSeasons { get; set; }

    public int ReshapePermille { get; set; } = 500;

    /// <summary>对手开局熟练度：最偏好的 masteryTopGenres 个题材，成立 ≥ veteranYears 年 3 档、≥ veteranYears ÷ 2 年 2 档、否则 1 档。</summary>
    public int MasteryTopGenres { get; set; } = 2;

    public int VeteranYears { get; set; } = 20;

    /// <summary>对手选题：熟练题材权重 × (1000 + 档 × masteryPickPermille)‰。</summary>
    public int MasteryPickPermille { get; set; } = 300;

    /// <summary>对手关系类型的基础权重（RelationIds → 权重）；每家另随机挑一个 × favoriteRelationPermille‰。</summary>
    public Dictionary<string, int> RelationWeights { get; set; } = new();

    public int FavoriteRelationPermille { get; set; } = 3000;
}

/// <summary>起名用的字：工作室名前后缀、番名（题材词 + 通用词 + 句式）。</summary>
public sealed class RivalNamesDef
{
    public List<string> StudioPrefixes { get; set; } = new();

    public List<string> StudioSuffixes { get; set; } = new();

    /// <summary>题材 ID → 番名词。</summary>
    public Dictionary<string, List<string>> GenreWords { get; set; } = new();

    public List<string> CommonWords { get; set; } = new();

    /// <summary>句式：{g} 题材词，{c} 通用词。</summary>
    public List<string> TitlePatterns { get; set; } = new();
}
