using System.Collections.Generic;

namespace AnimeStudio.Core.Model;

/// <summary>
/// 一部作品（一季 12 话）。立项信息（题材、出资方等）W3+ 随立项流程逐步补充，
/// 这里先放生产模拟需要的骨架。
/// </summary>
public sealed class AnimeWork
{
    public int Id { get; set; }

    public string Title { get; set; } = string.Empty;

    /// <summary>负责团队 ID（v0.5）。默认开局一号团队；0 = 未指派（所有工序 NoStaff）。
    /// v2 及以前的存档缺此字段，反序列化时取默认值（一号团队）。</summary>
    public int TeamId { get; set; } = Team.StartingTeamId;

    /// <summary>各话状态，Index 1 起、有序。</summary>
    public List<Episode> Episodes { get; } = new();

    /// <summary>开播周序号（全局周），0 = 未定档。仅作记录；权威播出周在每话 BroadcastWeekIndex。</summary>
    public int AirStartWeekIndex { get; set; }

    /// <summary>延期时空出的播出周（改播特番）。持久化，播出后移除。</summary>
    public List<int> SpecialBroadcastWeeks { get; } = new();

    /// <summary>综合评价是否已结算（v0.7；全部话播出后一次）。</summary>
    public bool Evaluated { get; set; }

    /// <summary>综合评价 0～100（见 WorkEvaluationSystem）。</summary>
    public int Evaluation { get; set; }

    /// <summary>作品比值‰（v0.31：1000 = 刚好达到市场基准）= 汇总比值 × 作品因子 × 饱和放大；完结时写入。</summary>
    public int Score { get; set; }

    /// <summary>作品比值的分母（v0.31 起恒为 QualitySystem.RatioScale = 1000；旧档迁移后也是 1000）。</summary>
    public int Benchmark { get; set; }

    /// <summary>汇总比值‰（v0.31）= 各话单话比值按峰终权重平均，作品因子作用之前。</summary>
    public int AggregateScore { get; set; }

    /// <summary>预算档 ID（v0.31 起整部作品一档，立项时定下、不能改）。null = 默认档（标准），不写进快照。</summary>
    [Newtonsoft.Json.JsonProperty(NullValueHandling = Newtonsoft.Json.NullValueHandling.Ignore)]
    public string? BudgetTier { get; set; }

    /// <summary>作品评分因子（v0.19，见 ScoreFactor）。</summary>
    public List<ScoreFactor> ScoreFactors { get; } = new();

    /// <summary>作画稳定度 0～100（作品属性，各话作画质量越平稳越高）。</summary>
    public int AnimationStability { get; set; }

    /// <summary>命中的软规则 ID（系列构成问题），顺序固定。</summary>
    public List<string> SoftRuleIds { get; } = new();

    /// <summary>演员表（v0.8），按加入顺序。角色本体在 GameState.Characters。</summary>
    public List<CastMember> Cast { get; } = new();

    /// <summary>观众印象（v0.8，完结时生成，按 audience_notes.json 顺序）。</summary>
    public List<AudienceNote> Impressions { get; } = new();

    /// <summary>期待清单（v0.8，完结时生成；续作读取）。</summary>
    public List<AudienceNote> Expectations { get; } = new();

    /// <summary>题材元素 ID（v0.10，1～2 个，带命名空间）。评论与名场面的素材来源。</summary>
    public List<string> ElementIds { get; } = new();

    /// <summary>开播热度（声优名气带来的初始关注度、换声优反弹）是否已结算（v0.16）。false 不写进快照。</summary>
    [Newtonsoft.Json.JsonProperty(DefaultValueHandling = Newtonsoft.Json.DefaultValueHandling.Ignore)]
    public bool VoiceBuzzApplied { get; set; }

    /// <summary>v0.39 声优选角：还能免几次「一线档期紧」谈判惩罚、到第几周为止。0 不写进快照。</summary>
    [Newtonsoft.Json.JsonProperty(DefaultValueHandling = Newtonsoft.Json.DefaultValueHandling.Ignore)]
    public int CastingWaivers { get; set; }

    [Newtonsoft.Json.JsonProperty(DefaultValueHandling = Newtonsoft.Json.DefaultValueHandling.Ignore)]
    public int CastingWaiverUntil { get; set; }

    /// <summary>v0.39 作画监修：作画稳定度 +N（0～100 刻度）。0 不写进快照。</summary>
    [Newtonsoft.Json.JsonProperty(DefaultValueHandling = Newtonsoft.Json.DefaultValueHandling.Ignore)]
    public int StabilityBonus { get; set; }

    /// <summary>v0.39 音响监督：声优演技读数 × (1 + N‰)。0 不写进快照。</summary>
    [Newtonsoft.Json.JsonProperty(DefaultValueHandling = Newtonsoft.Json.DefaultValueHandling.Ignore)]
    public int ActingBonusPermille { get; set; }

    /// <summary>v0.39 色彩摄影监修等：维度 → 员工贡献波动减少‰（作画维度另有技法的稳定倍率）。空不写进快照。</summary>
    public Dictionary<string, int> NoiseCut { get; set; } = new();

    public bool ShouldSerializeNoiseCut() => NoiseCut.Count > 0;

    /// <summary>外包订单（v0.13）：每道工序最多一张（部门 × 外包公司 × 比例）。</summary>
    public List<OutsourcingOrder> Outsourcing { get; } = new();

    /// <summary>空列表不写进快照（旧档与不用外包的存档结构不变）。</summary>
    public bool ShouldSerializeOutsourcing() => Outsourcing.Count > 0;

    /// <summary>
    /// v0.32 维度百分比加成（维度加成层）：全作工程包、看点修正等往这里各记一条（来源 × 维度 × ‰），作品维度分 = 工序分 × (1 + 软钳(Σ))。
    /// 按加入顺序；v0.32 还没有来源（v0.36 看点、v0.39 部门全作包接入）。空列表不写进快照。
    /// </summary>
    public List<DimensionBonus> DimensionBonuses { get; } = new();

    public bool ShouldSerializeDimensionBonuses() => DimensionBonuses.Count > 0;

    // ---- v0.36 看点（见 SellingPointSystem；立项时定下，之后不能改）。空列表不写进快照。----

    /// <summary>内核 id（最多 themeSlots 个，第 1 个是主内核：第 2 个的内核 × 题材加成打折）。</summary>
    public List<string> ThemeIds { get; } = new();

    public bool ShouldSerializeThemeIds() => ThemeIds.Count > 0;

    /// <summary>技法 id（最多该预算档的栏位数）。修正 / 定分已经写进 DimensionBonuses，工作量已经乘进各话工序。</summary>
    public List<string> TechniqueIds { get; } = new();

    public bool ShouldSerializeTechniqueIds() => TechniqueIds.Count > 0;

    /// <summary>看点使用价（万日元，立项时已付、已计入成本）。0 不写。</summary>
    [Newtonsoft.Json.JsonProperty(DefaultValueHandling = Newtonsoft.Json.DefaultValueHandling.Ignore)]
    public int SellingPointCost { get; set; }

    // ---- v0.37 机制组技法（见 MechanismSystem）。缺省不写进快照。----

    /// <summary>一人原画的指定者（员工 Id；0 = 没选一人原画 / 还没指定）。</summary>
    [Newtonsoft.Json.JsonProperty(DefaultValueHandling = Newtonsoft.Json.DefaultValueHandling.Ignore)]
    public int SoloAnimatorId { get; set; }

    /// <summary>赞助商植入：立项时拿到的赞助费（万日元，已计入收入）。</summary>
    [Newtonsoft.Json.JsonProperty(DefaultValueHandling = Newtonsoft.Json.DefaultValueHandling.Ignore)]
    public int SponsorFee { get; set; }

    /// <summary>
    /// 作品隐形标签（WorkTags：画风断层、个人风格、抄袭、烂尾、各专属卡的成败……）：不给玩家看，只用来触发评论 / 事件 / 后续判定（规则原子 workTag）。
    /// 临时替代：以后需要正式的作品标签系统再扩（未定事务盘点.md）。
    /// </summary>
    public List<string> Tags { get; } = new();

    public bool ShouldSerializeTags() => Tags.Count > 0;

    // ---- v0.34 研究标记（立项时按当年判定，之后不变；见 ResearchSystem.MarkWork）。----

    /// <summary>先驱：有题材在它现实里的首次年份之前立项。false 不写。</summary>
    [Newtonsoft.Json.JsonProperty(DefaultValueHandling = Newtonsoft.Json.DefaultValueHandling.Ignore)]
    public bool Pioneer { get; set; }

    /// <summary>跟风：主题材立项时正在潮流里（潮流强度 &gt; 0），或在它的流行年之后两年内。false 不写。</summary>
    [Newtonsoft.Json.JsonProperty(DefaultValueHandling = Newtonsoft.Json.DefaultValueHandling.Ignore)]
    public bool TrendFollow { get; set; }

    /// <summary>立项时有工序的工艺代落后业界（玩家开了研究才可能）。false 不写。</summary>
    [Newtonsoft.Json.JsonProperty(DefaultValueHandling = Newtonsoft.Json.DefaultValueHandling.Ignore)]
    public bool BehindCraft { get; set; }

    /// <summary>
    /// 立项那年业界的工艺代（1～4，冻结）：市场基准按它乘 craftPermille，作品的分按自己的工艺代乘。
    /// 0 = 这一局不开研究 / 旧作品：工艺对这部作品不起作用（分和基准都不乘）。
    /// </summary>
    [Newtonsoft.Json.JsonProperty(DefaultValueHandling = Newtonsoft.Json.DefaultValueHandling.Ignore)]
    public int CraftEra { get; set; }

    // ---- v0.21 IP（见 IpSystem）。----

    /// <summary>所属 IP。0 = 还没归入（IpSystem.RunWeek 会给它建一个原创 IP）。</summary>
    public int IpId { get; set; }

    /// <summary>这个 IP 的第几部（1 起）。</summary>
    public int SeasonNo { get; set; } = 1;

    /// <summary>作品形式（预留，目前只有 TV）。TV 不写进快照。</summary>
    [Newtonsoft.Json.JsonProperty(DefaultValueHandling = Newtonsoft.Json.DefaultValueHandling.Ignore)]
    public WorkFormat Format { get; set; }

    /// <summary>这部作品付的版权费（万，已计入成本）。0 不写进快照。</summary>
    [Newtonsoft.Json.JsonProperty(DefaultValueHandling = Newtonsoft.Json.DefaultValueHandling.Ignore)]
    public int RightsFee { get; set; }

    /// <summary>宣传（v0.23，见 PromotionSystem）。null = 没宣传过（不写进快照）。</summary>
    [Newtonsoft.Json.JsonProperty(NullValueHandling = Newtonsoft.Json.NullValueHandling.Ignore)]
    public PromotionPlan? Promotion { get; set; }

    // ---- v0.22 受众（见 DemographicSystem）。全部缺省不写进快照。----

    /// <summary>播出时段 ID（balance.audience.slots）。空 = 默认时段（深夜）。</summary>
    [Newtonsoft.Json.JsonProperty(DefaultValueHandling = Newtonsoft.Json.DefaultValueHandling.Ignore)]
    public string SlotId { get; set; } = string.Empty;

    /// <summary>关系类型（RelationIds）。v0.38 起是立项声明，播出中不变；空 = 旧档 / 测试直接建的作品（按无感情线算）。</summary>
    [Newtonsoft.Json.JsonProperty(DefaultValueHandling = Newtonsoft.Json.DefaultValueHandling.Ignore)]
    public string Relation { get; set; } = string.Empty;

    /// <summary>观众眼中的调性（MoodIds，逐话更新）。空 = 还没播。</summary>
    [Newtonsoft.Json.JsonProperty(DefaultValueHandling = Newtonsoft.Json.DefaultValueHandling.Ignore)]
    public string Mood { get; set; } = string.Empty;

    /// <summary>调性突变次数。</summary>
    [Newtonsoft.Json.JsonProperty(DefaultValueHandling = Newtonsoft.Json.DefaultValueHandling.Ignore)]
    public int MoodShifts { get; set; }

    /// <summary>v0.27.2：播出中显形成潮流片类型、口碑加成已给过（一次）。</summary>
    [Newtonsoft.Json.JsonProperty(DefaultValueHandling = Newtonsoft.Json.DefaultValueHandling.Ignore)]
    public bool FashionBuzzed { get; set; }

    /// <summary>v0.27.2：完结时的饱和放大‰（评价偏离 × (1 + 它)）。0 不写。</summary>
    [Newtonsoft.Json.JsonProperty(DefaultValueHandling = Newtonsoft.Json.DefaultValueHandling.Ignore)]
    public int SpreadPermille { get; set; }

    /// <summary>v0.27.3：开播时定下的潮流盘子加成‰（每个人群的盘子 × (1000 + 它)）。0 不写。</summary>
    [Newtonsoft.Json.JsonProperty(DefaultValueHandling = Newtonsoft.Json.DefaultValueHandling.Ignore)]
    public int FashionPoolPermille { get; set; }

    /// <summary>开播时的观众盘子（人，关系 / 调性还没显形）。口碑 fit 与 IP 粉丝折算的参照。</summary>
    [Newtonsoft.Json.JsonProperty(DefaultValueHandling = Newtonsoft.Json.DefaultValueHandling.Ignore)]
    public long PremierePool { get; set; }

    /// <summary>当前观众盘子（人，最近一话播出后）。</summary>
    [Newtonsoft.Json.JsonProperty(DefaultValueHandling = Newtonsoft.Json.DefaultValueHandling.Ignore)]
    public long Pool { get; set; }

    // ---- v0.25 制作规格（见 BudgetSystem）。false 不写进快照。----

    /// <summary>大制作：开播那一刻判定（作品档精良以上 + 宣传花费），之后不再变。</summary>
    [Newtonsoft.Json.JsonProperty(DefaultValueHandling = Newtonsoft.Json.DefaultValueHandling.Ignore)]
    public bool BigProduction { get; set; }

    /// <summary>大制作播出中缩水（v0.31：播出的话出现大崩坏或强行交片 / 未完成版），一次。</summary>
    [Newtonsoft.Json.JsonProperty(DefaultValueHandling = Newtonsoft.Json.DefaultValueHandling.Ignore)]
    public bool Shrunk { get; set; }

    /// <summary>
    /// 出资方式（v0.26）：null = 自主出资（成本自己扛、收入和 IP 全拿）；非 null = 承包（委员会付制作费，
    /// 授权 / 配信 / BD 周边归委员会，IP 归委托方）。见 CommissionSystem。
    /// </summary>
    [Newtonsoft.Json.JsonProperty(NullValueHandling = Newtonsoft.Json.NullValueHandling.Ignore)]
    public Commission? Commission { get; set; }

    /// <summary>承包收入（制作费 + 条款奖金 − 扣款，万）。</summary>
    [Newtonsoft.Json.JsonProperty(DefaultValueHandling = Newtonsoft.Json.DefaultValueHandling.Ignore)]
    public long CommissionRevenue { get; set; }

    // ---- v0.20 热度（见 HeatSystem）。旧档为 0。----

    /// <summary>开播前期待‰（1000 = 普通新番），第 1 话播出时定下；0 = 还没开播。</summary>
    public int Hype { get; set; }

    /// <summary>v0.28：开播前事件带来的期待 ±‰（work.hype，开播时作为期待因子「事件」计入）。0 不写进快照。</summary>
    [Newtonsoft.Json.JsonProperty(DefaultValueHandling = Newtonsoft.Json.DefaultValueHandling.Ignore)]
    public int IncidentHype { get; set; }

    /// <summary>期待因子（Layer = "hype"，结算界面列出）。</summary>
    public List<ScoreFactor> HypeFactors { get; } = new();

    public bool ShouldSerializeHypeFactors() => HypeFactors.Count > 0;

    /// <summary>当前观众（人）：下一话播出时的观众数。</summary>
    public long Viewers { get; set; }

    /// <summary>首话观众（人）。</summary>
    public long PremiereViewers { get; set; }

    /// <summary>最高观众（人）。</summary>
    public long PeakViewers { get; set; }

    /// <summary>续作首话观众里从前作回来的老观众（人，v0.27；原创 / 第一季 = 0）。其余是新观众。</summary>
    [Newtonsoft.Json.JsonProperty(DefaultValueHandling = Newtonsoft.Json.DefaultValueHandling.Ignore)]
    public long ReturningViewers { get; set; }

    /// <summary>核心粉丝（人）：完结时 = 最终观众 × 核心粉丝曲线(评价)。续作 / IP 以后读这里。</summary>
    public long CoreFans { get; set; }

    /// <summary>分渠道收入（万日元，已确定的金额；完结那两项随完结收益分期到账）。</summary>
    public long LicenseRevenue { get; set; }

    public long StreamingRevenue { get; set; }

    public long AftermarketRevenue { get; set; }

    /// <summary>v0.27.5：完结收益里跟着角色走的那部分（人气第一角色 + 角色周边星级，含在 AftermarketRevenue 里）。0 不写。</summary>
    [Newtonsoft.Json.JsonProperty(DefaultValueHandling = Newtonsoft.Json.DefaultValueHandling.Ignore)]
    public long CharacterRevenue { get; set; }

    /// <summary>
    /// v0.27.8 年代工作量倍率‰：立项那年的 EraSystem.WorkloadFactor，冻结在作品上（工作量、工序分、市场基准都读它，跨年不变口径）。
    /// 0 = 旧存档 / 没记，按 1000。0 不写。
    /// </summary>
    [Newtonsoft.Json.JsonProperty(DefaultValueHandling = Newtonsoft.Json.DefaultValueHandling.Ignore)]
    public int EraWorkload { get; set; }

    /// <summary>年代工作量倍率‰（没记 = 1000）。</summary>
    [Newtonsoft.Json.JsonIgnore]
    public int EraWorkloadPermille => EraWorkload > 0 ? EraWorkload : 1000;

    /// <summary>累计成本（万日元，v0.9）：分摊到本作的工资、房租，加外包费。</summary>
    public long Cost { get; set; }

    /// <summary>累计收入（万日元，v0.9）：授权费 + 已到账的完结收益。</summary>
    public long Revenue { get; set; }

    /// <summary>完结收益总额（评价后确定，v0.9）。</summary>
    public long CompletionRevenueTotal { get; set; }

    /// <summary>完结收益已到账部分。</summary>
    public long CompletionRevenuePaid { get; set; }

    /// <summary>完结收益剩余到账周数（每周到账 剩余 ÷ 剩余周数）。</summary>
    public int CompletionWeeksLeft { get; set; }

    /// <summary>
    /// 工程包带来的额外完结收益（v0.14：原创配乐的原声带、BD 修正）。评价前累积，评价时并入完结收益；
    /// 评价后产生的直接并入并继续分期到账。0 不写进快照。
    /// </summary>
    [Newtonsoft.Json.JsonProperty(DefaultValueHandling = Newtonsoft.Json.DefaultValueHandling.Ignore)]
    public long PackageRevenueBonus { get; set; }

    /// <summary>
    /// 原声碟（v0.27，原创配乐的 soundtrack 效果）：完结时 BD / 商品收入的 N‰ 另算为原声碟收入。
    /// 跟着核心粉丝走——冷门番卖不动，热门番赚回作曲费。0 不写进快照（旧档读入为 0）。
    /// </summary>
    [Newtonsoft.Json.JsonProperty(DefaultValueHandling = Newtonsoft.Json.DefaultValueHandling.Ignore)]
    public int SoundtrackPermille { get; set; }

    /// <summary>利润 = 收入 − 成本（派生，不进快照）。</summary>
    [Newtonsoft.Json.JsonIgnore]
    public long Profit => Revenue - Cost;
}

/// <summary>一张外包订单：把这部作品某道工序的 SharePermille‰ 交给外包公司。</summary>
public sealed class OutsourcingOrder
{
    public string ProcessId { get; set; } = string.Empty;

    public string OutsourcerId { get; set; } = string.Empty;

    /// <summary>外包比例‰（1～1000）：外包公司在每话这道工序上最多做 总量 × 比例 的点数，其余由本社团队做。</summary>
    public int SharePermille { get; set; }
}
