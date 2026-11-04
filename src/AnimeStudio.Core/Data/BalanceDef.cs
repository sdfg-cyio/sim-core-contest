using System.Collections.Generic;

namespace AnimeStudio.Core.Data;

/// <summary>
/// 分段线性曲线的一个控制点（x 升序）。x、y 均为千分比整数（650 = 0.65）。
/// </summary>
public sealed class CurvePoint
{
    public int X { get; set; }

    public int Y { get; set; }
}

/// <summary>
/// 平衡数值（balance.json）。代码里不写魔法数字，调平衡只改这个文件。
/// 所有倍率 / 系数 / 阈值统一使用千分比整数（1.0 → 1000），配合 Sim/ 禁浮点守护测试，
/// 保证 .NET / Mono / IL2CPP 跨运行时逐位一致（IL2CPP→clang 可能融合 FMA，浮点不可用）。
/// </summary>
public sealed class BalanceDef
{
    /// <summary>速度系数曲线：员工 Speed（千分比）→ 产能倍率（千分比），分段线性。</summary>
    public List<CurvePoint> SpeedCurve { get; set; } = new();

    /// <summary>疲劳系数曲线：疲劳 0～maxFatigue → 产能倍率（千分比），分段线性。</summary>
    public List<CurvePoint> FatigueCurve { get; set; } = new();

    /// <summary>话型卡作画负担 0～4 → 工作量倍率（千分比）。恰好 5 项。</summary>
    public List<int> LoadMultipliers { get; set; } = new();

    /// <summary>职种 → 基础周产能（点数）。jobs.json 里每个职种都必须出现（可为 0）。</summary>
    public Dictionary<string, int> BaseWeeklyCapacity { get; set; } = new();

    /// <summary>外包工序 ID → 外包周产能。allowedJobs 为空（纯外包）的工序必须出现且为正。</summary>
    public Dictionary<string, int> OutsourcedWeeklyCapacity { get; set; } = new();

    /// <summary>空闲一周恢复的疲劳（整数）。</summary>
    public int FatigueRecoveryPerIdleWeek { get; set; }

    /// <summary>正常工时每周净增疲劳（整数）。累倒应是加班的代价，正常上班可长期维持。</summary>
    public int NormalNetFatiguePerWeek { get; set; }

    /// <summary>正常工时的疲劳累积上限（整数）。加班累积可超过此值。</summary>
    public int NormalFatigueCap { get; set; }

    /// <summary>正常工时下疲劳高于上限时每周回落的量（整数）。高于平衡点逐步回落，不瞬间清空。</summary>
    public int NormalFatigueDeclinePerWeek { get; set; }

    /// <summary>加班每周净增疲劳（整数）。</summary>
    public int OvertimeNetFatiguePerWeek { get; set; }

    /// <summary>疲劳上限。</summary>
    public int MaxFatigue { get; set; } = 1000;

    /// <summary>加班产能倍率（千分比，≥1000）。</summary>
    public int OvertimeMultiplier { get; set; } = 1000;

    /// <summary>交片提前量：第 i 话交片周 = 播出周 − deliveryLeadWeeks。</summary>
    public int DeliveryLeadWeeks { get; set; } = 2;

    /// <summary>截止预警提前周数（DeadlineApproaching 事件，一次）。</summary>
    public int DeadlineWarningWeeks { get; set; } = 3;

    /// <summary>交片周完成度达到此千分比（默认 700 = 70%）可强行交片；低于则进入待决（三选一）。</summary>
    public int ForcedDeliveryThreshold { get; set; } = 700;

    /// <summary>开局团队 1 的房间容量（= 人数上限，含班长）。v0.5 起一个团队对应一间房。</summary>
    public int StartingRoomCapacity { get; set; } = 20;

    // ---- v0.6 质量系统（质量为 0～100 整数；比例参数为千分比）。均带默认值，旧测试数据无需改动。----

    /// <summary>稳定性波动幅度（技能点）：个人波动 ∈ [−a, +a]，a = (1000 − 稳定性) × qualityVariance ÷ 1000。</summary>
    public int QualityVariance { get; set; } = 20;

    /// <summary>
    /// 班长拉高（千分比，v0.33 只往上拉）：有效技能 += max(0, 班长水平 − 有效技能) × leaderPull ÷ 1000，外包减半。
    /// 班长水平 = 八项属性最高值。
    /// </summary>
    public int LeaderPull { get; set; } = 300;

    /// <summary>研究（v0.34，research.json 配合）。</summary>
    public ResearchBalanceDef Research { get; set; } = new();

    /// <summary>看点（v0.36，selling_points.json / pairings.json 配合）。</summary>
    public SellingPointBalanceDef SellingPoints { get; set; } = new();

    /// <summary>机制组技法（v0.37，MechanismSystem）。</summary>
    public MechanismBalanceDef Mechanism { get; set; } = new();

    /// <summary>班长加分门槛（v0.33）：八项里每项超过这个数的部分相加。</summary>
    public int LeaderBonusThreshold { get; set; } = 60;

    /// <summary>班长加分（‰/点，v0.33）：全组贡献分 × (1000 + min(上限, 超出点数 × 本值))‰，外包减半。0 = 关。</summary>
    public int LeaderBonusPerPoint { get; set; }

    /// <summary>班长加分上限（‰，v0.33）。</summary>
    public int LeaderBonusCap { get; set; }

    /// <summary>有副属性的部门（宣传部、新部门）主属性占比‰（v0.33：主 70% + 副 30%）。</summary>
    public int DepartmentMainPermille { get; set; } = 1000;

    /// <summary>纯外包工序（无员工贡献）的固定水平 0～100。</summary>
    public int OutsourcedQuality { get; set; } = 50;

    /// <summary>作画维度质量 ≥ 此值且这一话 0 处崩坏 → 神作画标记（v0.31 崩坏规则见 score 段）。</summary>
    public int GodAnimationThreshold { get; set; } = 85;

    // ---- v0.7 作品评价（评价为 0～100 整数；比例参数为千分比）。----

    /// <summary>关键话（第 1、3、最终话）在基础分中的权重（千分比），其余为全季均值。</summary>
    public int EvaluationKeyWeight { get; set; } = 400;

    /// <summary>最差几话惩罚统计的话数。</summary>
    public int EvaluationWorstCount { get; set; } = 2;

    /// <summary>最差几话惩罚系数（千分比）：扣 (全季均值 − 最差几话均值) × 此值 ÷ 1000。</summary>
    public int EvaluationWorstPenalty { get; set; } = 300;

    /// <summary>作画稳定度缩放（千分比）：稳定度 = 100 − 作画平均绝对偏差 × 此值 ÷ 1000。</summary>
    public int AnimationStabilityScale { get; set; } = 3000;

    /// <summary>作画波动惩罚系数（千分比）：扣 (100 − 稳定度) × 此值 ÷ 1000。</summary>
    public int AnimationVolatilityPenalty { get; set; } = 200;

    /// <summary>每命中一条软规则扣分（点）。</summary>
    public int SoftRulePenalty { get; set; } = 5;

    // ---- v0.8 角色人气（人气为整数点数；比例参数为千分比）。----

    /// <summary>每播出一话、曝光与设定与呈现均为 1000‰ 时角色获得的关注度（点）。</summary>
    public int PopularityBaseGain { get; set; } = 40;

    /// <summary>本话主角色（角色回 / 关系回的主角色）的曝光（千分比）。</summary>
    public int PopularityFeaturedExposure { get; set; } = 1500;

    /// <summary>非本话主角色时，按演员定位的曝光（千分比）：主角 / 主要角色 / 配角。</summary>
    public int PopularityLeadExposure { get; set; } = 600;

    public int PopularityMainExposure { get; set; } = 400;

    public int PopularitySupportExposure { get; set; } = 200;

    /// <summary>呈现曲线：单话总质量 0～100 → 呈现系数（千分比）。为空时恒为 1000。</summary>
    public List<CurvePoint> PopularityQualityCurve { get; set; } = new();

    /// <summary>神作画话的呈现系数额外倍率（千分比）。</summary>
    public int PopularityGodAnimationBonus { get; set; } = 1300;

    /// <summary>
    /// v0.27.5 角色卖相：呈现用的质量 = 总质量 × (1000 − 权重) + 画面（作画、美术平均）× 权重，‰。
    /// 人设好看、作画在线，剧本烂也能出老婆（0 = 旧口径，只看总质量）。
    /// </summary>
    public int PopularityDesignWeight { get; set; }

    /// <summary>获得的关注度中转入长期喜爱的比例（千分比，不衰减）。</summary>
    public int AffectionRate { get; set; } = 250;

    /// <summary>当前关注度每周衰减（千分比；关注度 &gt; 0 时至少 −1）。</summary>
    public int AttentionDecay { get; set; } = 100;

    /// <summary>关系回播出时两人关系热度增加（点，× 呈现系数 ÷ 1000）。</summary>
    public int RelationshipHeatGain { get; set; } = 30;

    /// <summary>开播后换卡：被撤下的原主角色失去当前关注度的比例（千分比，粉丝失望）。</summary>
    public int SwapAttentionPenalty { get; set; } = 150;

    /// <summary>
    /// 锁卡工序（v0.8.1）：这道工序或其后（按 order）的任何工序有进度时，话型卡锁定。
    /// 之前的工序（如脚本）即使已完成也可以换卡，换卡时这些进度作废重做。为空 = 任何工序有进度即锁定。
    /// </summary>
    public string CardLockProcessId { get; set; } = string.Empty;

    // ---- v0.9 经济（金额单位：万日元，整数；比例参数为千分比）。----

    /// <summary>开局资金。</summary>
    public int StartingFunds { get; set; } = 3000;

    /// <summary>职种 → 基础周薪。缺省的职种周薪为 0（旧测试数据可以不配）。</summary>
    public Dictionary<string, int> BaseWeeklySalary { get; set; } = new();

    /// <summary>技能溢价曲线：员工五维最高技能 → 周薪倍率‰。为空时恒 1000。</summary>
    public List<CurvePoint> SalarySkillCurve { get; set; } = new();

    /// <summary>加班那周的工资倍率‰（加班费）。</summary>
    public int OvertimePayMultiplier { get; set; } = 1250;

    /// <summary>房租：每个团队每周 = 房间容量 × 此值。</summary>
    public int RentPerSeat { get; set; }

    /// <summary>纯外包工序（配音）每话费用：工序 ID → 金额，该话播出时结算。</summary>
    public Dictionary<string, int> OutsourceCostPerEpisode { get; set; } = new();

    /// <summary>每播出一话正片的授权费基础额。</summary>
    public int LicenseFeeBase { get; set; }

    /// <summary>授权费质量曲线：单话总质量 → 倍率‰。为空时恒 1000。</summary>
    public List<CurvePoint> LicenseQualityCurve { get; set; } = new();

    /// <summary>完结收益曲线：作品评价 0～100 → 金额（BD、周边）。为空时为 0。</summary>
    public List<CurvePoint> CompletionRevenueCurve { get; set; } = new();

    /// <summary>完结收益分几周到账（≥ 1）。</summary>
    public int CompletionRevenueWeeks { get; set; } = 8;

    /// <summary>士气曲线：士气 0～100 → 产能倍率‰。为空时恒 1000。</summary>
    public List<CurvePoint> MoraleCurve { get; set; } = new();

    /// <summary>士气基线、回归速度、作品口碑带来的全组士气（v0.27）。</summary>
    public MoraleDef Morale { get; set; } = new();

    /// <summary>播出大卡的判定阈值（v0.27，本周报告 AiringFlags 用；只影响画面，不影响数值）。</summary>
    public AiringDef Airing { get; set; } = new();

    // ---- v0.15 全明星的代价（签约金）与外单。----

    /// <summary>签约金 = (周薪 − 职种基础周薪) × signingWeeks，只有高于市场基准的人要付（普通员工为 0）。</summary>
    public int SigningWeeks { get; set; }

    /// <summary>明星稀缺：社里每已有一名明星（带自动明星特质），新签明星的签约金再 +N‰。</summary>
    public int StarSigningEscalation { get; set; }

    /// <summary>外单：每个部门每周收到外单的概率‰（有空闲成员才会收到）。</summary>
    public int ExternalOfferChance { get; set; }

    /// <summary>旺季（每季最后 busySeasonWeeks 周，别家赶开播）外单概率与报酬 × busySeasonMultiplier‰。</summary>
    public int BusySeasonWeeks { get; set; }

    public int BusySeasonMultiplier { get; set; } = 1000;

    /// <summary>外单有效期（周）：不接就过期。</summary>
    public int ExternalOfferWeeks { get; set; } = 2;

    /// <summary>外单成功度 ≥ 此值拿全额，低于按比例；低于 externalFailPower 时被拒收（不给钱，这种外单 clientCooldownWeeks 周不来）。</summary>
    public int ExternalFullPayPower { get; set; } = 800;

    public int ExternalFailPower { get; set; } = 600;

    /// <summary>v0.39 专业部门重修（balance.json 的 department 段）。</summary>
    public DepartmentBalanceDef Department { get; set; } = new();

    /// <summary>v0.40 质量部 + 人力部（balance.json 的 coverage 段）。</summary>
    public CoverageBalanceDef Coverage { get; set; } = new();

    /// <summary>v0.41 周边（balance.json 的 merch 段；题材加成另见 merch_genres.json）。</summary>
    public MerchBalanceDef Merch { get; set; } = new();

    /// <summary>v0.42 版权合作（balance.json 的 collab 段）。</summary>
    public CollabBalanceDef Collab { get; set; } = new();

    /// <summary>v0.44 大事记（balance.json 的 chronicle 段）。</summary>
    public ChronicleBalanceDef Chronicle { get; set; } = new();

    // ---- v0.16 声优与角色星级。----

    /// <summary>声优相关参数（balance.json 的 voice 段）。</summary>
    public VoiceBalanceDef Voice { get; set; } = new();

    /// <summary>分数体系（v0.19，balance.json 的 score 段）。</summary>
    public ScoreBalanceDef Score { get; set; } = new();

    /// <summary>热度与收入渠道（v0.20，balance.json 的 heat 段；baseViewers ≤ 0 = 旧口径）。</summary>
    public HeatBalanceDef Heat { get; set; } = new();

    /// <summary>IP 与版权池（v0.21，balance.json 的 ip 段）。</summary>
    public IpBalanceDef Ip { get; set; } = new();

    /// <summary>人物（v0.38，balance.json 的 characters 段）：适配度、市场系数、CP、名实检查、原作角色生成。</summary>
    public CharacterBalanceDef Characters { get; set; } = new();

    /// <summary>受众人群与播出时段（v0.22，balance.json 的 audience 段；groups / slots 为空 = 不启用）。</summary>
    public AudienceBalanceDef Audience { get; set; } = new();

    /// <summary>宣传（v0.23，balance.json 的 promotion 段；kinds 为空 = 不启用）。</summary>
    public PromotionBalanceDef Promotion { get; set; } = new();

    /// <summary>人才市场、工作室名气、承接外包、年代成本（v0.24）。</summary>
    public TalentBalanceDef Talent { get; set; } = new();

    /// <summary>评论区条数（v0.24.2，balance.json 的 comments 段；纯内容层，不影响模拟）。</summary>
    public CommentBalanceDef Comments { get; set; } = new();

    /// <summary>制作规格：预算档（v0.31 整部一档）、大制作（v0.25，balance.json 的 budget 段；tiers 为空 = 不启用）。</summary>
    public BudgetBalanceDef Budget { get; set; } = new();

    /// <summary>v0.26 出资方式 / 委托公告板（clients 为空 = 不启用，全部自主出资）。</summary>
    public CommissionBalanceDef Commission { get; set; } = new();

    /// <summary>工作室评级（v0.27）。</summary>
    public StudioRatingDef StudioRating { get; set; } = new();

    /// <summary>题材熟练度（v0.27.2，玩家与对手同一套；thresholds 为空 = 不启用）。</summary>
    public GenreMasteryDef GenreMastery { get; set; } = new();

    /// <summary>事件节奏（v0.28）。</summary>
    public IncidentBalanceDef Incidents { get; set; } = new();

    /// <summary>银行信用（v0.29）。</summary>
    public BankDef Bank { get; set; } = new();

    /// <summary>
    /// 角色人气星级门槛（升序）：人气 ≥ 第 i 项 → (i + 2) 星；低于第一项为 1 星。
    /// 星级只是给门槛起的名字，机制读的是人气本身。为空时所有角色 1 星。
    /// </summary>
    public List<int> CharacterStarThresholds { get; set; } = new();


    /// <summary>工序 → 完成度权重（相对值，建议千分比）。每道工序必须出现且为正。</summary>
    public Dictionary<string, int> ProcessWeights { get; set; } = new();
}

/// <summary>
/// 评论区条数（v0.24.2）。x = 本话观众（万人），y = 条数，分段线性；曲线为空时用固定条数（v0.10 口径 8 / 5 / 3）。
/// 现实参照：冷门番一话几十条弹幕，爆款刷屏；游戏里只展示「抽样」，所以 15～60 条就够看出冷热。
/// </summary>
public sealed class CommentBalanceDef
{
    public List<CurvePoint> DanmakuByViewers { get; set; } = new();

    public List<CurvePoint> CommentByViewers { get; set; } = new();

    public List<CurvePoint> TrendByViewers { get; set; } = new();

    /// <summary>每话保证出现的「最贴合本话」句子数（具体度 ≥ guaranteeMinSpecificity 的候选里取最高的几个）。</summary>
    public int Guaranteed { get; set; }

    /// <summary>参与保证的最低具体度（原子条件个数；触发器本身不算）。</summary>
    public int GuaranteeMinSpecificity { get; set; } = 2;

    /// <summary>
    /// 同一作品内同一模板的冷却（话）：上一次被保证选中后，这么多话内不再被保证（仍可按权重自然抽中）。
    /// 用「话号轮换」实现，不存状态：评论区始终是只读的。
    /// </summary>
    public int GuaranteeCooldown { get; set; }
}
