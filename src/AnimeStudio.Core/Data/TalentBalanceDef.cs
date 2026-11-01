using System.Collections.Generic;

namespace AnimeStudio.Core.Data;

/// <summary>
/// 人才市场、工作室名气、承接外包、年代成本（v0.24，balance.json 的 talent 段）。见 TalentSystem / EraSystem。
/// tiers 为空 = 人才市场不启用（不刷候选人、不生外单）；年代成本三项为 0 = 不随年份变化。
/// </summary>
public sealed class TalentBalanceDef
{
    // ---- 年代成本（EraSystem）：技能数字不随年份通胀，成本随年份涨 ----

    /// <summary>年代基准年（这一年 = 1000‰）。</summary>
    public int EraAnchorYear { get; set; } = 2003;

    /// <summary>每话工作量每年上涨‰（复利）。</summary>
    public int WorkloadYearGrowth { get; set; }

    /// <summary>工资、外包价、装修费每年上涨‰（复利）。</summary>
    public int SalaryYearGrowth { get; set; }

    // ---- 人才市场 ----

    /// <summary>候选人档位（按 tiers 顺序生成）。</summary>
    public List<TalentTierDef> Tiers { get; set; } = new();

    public bool Enabled => Tiers.Count > 0;

    /// <summary>刷新月份（这些月份的第一周刷新；默认 1 / 4 / 7 / 10）。</summary>
    public List<int> RefreshMonths { get; set; } = new() { 1, 4, 7, 10 };

    /// <summary>新卒月（新人档按 springCount 生成）。</summary>
    public int SpringMonth { get; set; } = 4;

    /// <summary>每次刷新保证每个有工序的职种至少一名这一档的候选人（空 = 不保证）。</summary>
    public string GuaranteeTier { get; set; } = "regular";

    /// <summary>开局第一次刷新的人数倍率‰（资金开局要有人可招）。</summary>
    public int FirstRefreshFactor { get; set; } = 1500;

    /// <summary>主维度天赋上限分布：按权重抽一段，段内均匀。</summary>
    public List<PotentialBandDef> PotentialBands { get; set; } = new();

    /// <summary>非主维度的天赋上限范围。</summary>
    public int OffPotentialMin { get; set; } = 35;

    public int OffPotentialMax { get; set; } = 55;

    /// <summary>非主维度的当前技能范围。</summary>
    public int OffSkillMin { get; set; } = 10;

    public int OffSkillMax { get; set; } = 35;

    /// <summary>专业职种（v0.33）的五项制作技能上限：0～本值（接近 0）。</summary>
    public int SpecialistProductionMax { get; set; } = 5;

    /// <summary>职种权重（‰ 不必和为 1000）。</summary>
    public Dictionary<string, int> JobWeights { get; set; } = new();

    /// <summary>无名候选人技能显示区间半宽。</summary>
    public int RangeHalfWidth { get; set; } = 6;

    /// <summary>开价倍率‰：名气差一档时可以加价破例（只能降一档）。</summary>
    public int PremiumOffer { get; set; } = 2000;

    /// <summary>解雇：遣散费周数、同组士气 −N。</summary>
    public int SeveranceWeeks { get; set; } = 4;

    public int FireMoraleHit { get; set; } = 3;

    /// <summary>
    /// v0.27 每年定期涨薪‰（跨年第一周，所有在职员工；0 = 不涨）。现实里日本动画公司的年度调薪只有 1～3%，
    /// 真正的涨薪靠事件（要求加薪）、转职和跳槽。周薪是整数万，不到 1 万的零头记在 Employee.RaiseCarry 里攒着。
    /// </summary>
    public int AnnualRaisePermille { get; set; }

    /// <summary>扩建：每次 +roomExpandSeats 座，装修费（万，随年代涨）。</summary>
    public int RoomExpandSeats { get; set; } = 5;

    public int RoomExpandCost { get; set; } = 150;

    /// <summary>候选人名字（姓 / 名，组合生成）。</summary>
    public List<string> FamilyNames { get; set; } = new();

    public List<string> GivenNames { get; set; } = new();

    /// <summary>知名员工履历用的作品名。</summary>
    public List<string> CreditTitles { get; set; } = new();

    // ---- 工作室名气 ----

    /// <summary>名气 = 最好评价档 + IP 评级档 + 外单信誉档，钳制 [0, 4]。评价 ≥ 这些门槛各 +1。</summary>
    public List<int> ReputationEvaluation { get; set; } = new() { 50, 65, 80 };

    /// <summary>IP 评级（0～5）≥ 这些值各 +1。</summary>
    public List<int> ReputationIpRating { get; set; } = new() { 3 };

    /// <summary>外单信誉 ≥ 这些值各 +1（每张外单按完成质量 ±）。</summary>
    public List<int> ReputationContract { get; set; } = new() { 100 };

    public List<string> ReputationNames { get; set; } = new() { "无人知晓", "小有名气", "业界知名", "一线", "顶级" };

    // ---- v0.24.1 成长与培养室（GrowthSystem）。growthExp ≤ 0 = 不成长 ----

    /// <summary>本周在某一维干了活（工序 / 工程包）→ 这一维经验 +growthExp × 带教倍率‰。</summary>
    public int GrowthExp { get; set; }

    public bool GrowthEnabled => GrowthExp > 0;

    /// <summary>制作班有作品在做、本周轮不到自己工序的人：经验 × idleExp‰（在现场看着也学一点）。</summary>
    public int IdleExp { get; set; } = 400;

    /// <summary>技能 +1 需要的经验（按当前技能插值）。</summary>
    public List<CurvePoint> GrowthCost { get; set; } = new();

    /// <summary>离天赋上限 ≤ nearCapGap 时，所需经验 × nearCapFactor‰（越接近越慢）。</summary>
    public int NearCapGap { get; set; } = 3;

    public int NearCapFactor { get; set; } = 2000;

    /// <summary>
    /// 好作品额外加速（v0.40 取消 70 封顶后）：评价 ≥ workBonusEvaluation 的作品完结，本作出过力的人那一维 +workBonus（不超过天赋上限）。
    /// </summary>
    public int WorkBonus { get; set; } = 1;

    public int WorkBonusEvaluation { get; set; } = 60;

    /// <summary>带教：同队有这一维比自己高 mentorGap 以上的人 → × mentorFactor‰；班长带「带新人」特质 → × mentorTraitFactor‰。</summary>
    public int MentorGap { get; set; } = 10;

    public int MentorFactor { get; set; } = 1300;

    public int MentorTraitFactor { get; set; } = 1600;

    public string MentorTrait { get; set; } = "mentor";

    /// <summary>骨干以上候选人带「带新人」特质的概率‰。</summary>
    public int MentorTraitPermille { get; set; } = 150;

    /// <summary>v0.28：候选人带「完美主义」特质的概率‰（各档都可能；0 = 不发，事件「完美主义者的执念」就不会出现）。</summary>
    public int PerfectionistTraitPermille { get; set; }

    public string PerfectionistTrait { get; set; } = "perfectionist";

    /// <summary>
    /// （v0.27.4）培养档次：花钱买时间。每名学员每周交 fee 万（随年代涨），经验 × exp‰，weeks 周结业；
    /// 一直练到天赋上限，没有讲师。第一档是默认。为空 = 旧口径（12 周、×2500‰、不收费）。
    /// v0.40：名师档（id = master）另有潜力课（CoverageSystem.PotentialCourse）。
    /// </summary>
    public List<TrainingTierDef> TrainingTiers { get; set; } = new();

    /// <summary>旧口径的结业周数（TrainingTiers 为空时用）。</summary>
    public int TrainingWeeks { get; set; } = 12;

    /// <summary>培养室里只发津贴：工资 × trainingPay‰（不干活；讲师照常发）。</summary>
    public int TrainingPay { get; set; } = 1000;

    /// <summary>培养室结业：忠诚 +（在一个地方被带出来的人更有归属感）。</summary>
    public int TrainingLoyalty { get; set; } = 100;

    /// <summary>衰退：入行满 declineYears 年后每年第一周所有维度 −1（上限也 −1）。进修：入行满 refresherYears 年可以进修，每 refresherWeeks 周抵消 1 年。</summary>
    public int DeclineYears { get; set; } = 15;

    public int RefresherYears { get; set; } = 10;

    public int RefresherWeeks { get; set; } = 8;

    /// <summary>主技能比上次定薪时高 raiseGap 以上 → 要求加薪（事件 skillGrowth）。</summary>
    public int RaiseGap { get; set; } = 5;

    /// <summary>转职：职种 → 可转去的职种与门槛（目标职种主维度 ≥ min）。</summary>
    public List<JobChangeDef> JobChanges { get; set; } = new();

    // ---- 承接外包（グロス請け，制作班接别家的话） ----

    /// <summary>每周生成外单的概率‰（名气每档 +contractChancePerRep）；同时最多 contractMax 张。</summary>
    public int ContractChance { get; set; }

    public int ContractChancePerRep { get; set; } = 30;

    public int ContractMax { get; set; } = 2;

    /// <summary>外单人数、周数范围。</summary>
    public int ContractStaffMin { get; set; } = 3;

    public int ContractStaffMax { get; set; } = 5;

    public int ContractWeeksMin { get; set; } = 3;

    public int ContractWeeksMax { get; set; } = 5;

    /// <summary>报酬（万）= 人数 × 周数 × contractPayPerStaffWeek × 年代 × (700 + 成功度 ÷ 2)‰ 结算。</summary>
    public int ContractPayPerStaffWeek { get; set; } = 14;

    /// <summary>外单挂几周没人接就作废。</summary>
    public int ContractOfferWeeks { get; set; } = 3;

    /// <summary>成功度 ≥ good：信誉 +contractRepGain；&lt; bad：信誉 −contractRepLoss、报酬只拿一半。</summary>
    public int ContractGoodPower { get; set; } = 900;

    public int ContractBadPower { get; set; } = 650;

    public int ContractRepGain { get; set; } = 25;

    public int ContractRepLoss { get; set; } = 40;

    /// <summary>委托方名字。</summary>
    public List<string> ContractClients { get; set; } = new();
}

/// <summary>一条转职路线（v0.24.1）。</summary>
public sealed class JobChangeDef
{
    public string From { get; set; } = string.Empty;

    public string To { get; set; } = string.Empty;

    /// <summary>目标职种主维度的技能门槛。</summary>
    public int Min { get; set; }
}

/// <summary>一档候选人。</summary>
public sealed class TalentTierDef
{
    public string Id { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    /// <summary>主维度当前技能范围。</summary>
    public int SkillMin { get; set; }

    public int SkillMax { get; set; }

    /// <summary>平时每季人数范围；新卒月用 springMin / springMax（0 = 同平时）。</summary>
    public int CountMin { get; set; }

    public int CountMax { get; set; }

    public int SpringMin { get; set; }

    public int SpringMax { get; set; }

    /// <summary>不按人数、按概率出现（‰，每季判一次，出现 1 人；&gt; 0 时忽略 count）。</summary>
    public int ChancePermille { get; set; }

    /// <summary>要求工作室名气（0～4）。</summary>
    public int MinReputation { get; set; }

    /// <summary>知名概率‰（知名 = 技能准确显示 + 履历；1000 = 一定知名）。</summary>
    public int FamousPermille { get; set; }

    /// <summary>稳定性范围。</summary>
    public int StabilityMin { get; set; } = 400;

    public int StabilityMax { get; set; } = 600;

    /// <summary>中介 / 入职费（v0.24.1）：周薪 × recruitFeeWeeks，招进来时一次付清（新卒 0）。</summary>
    public int RecruitFeeWeeks { get; set; }

    /// <summary>挂牌周数（0 = 挂到下次刷新）。</summary>
    public int ListedWeeks { get; set; }

    /// <summary>true = 天赋上限按 potentialBands 抽（新人 / 中坚）；false = 当前技能 + 0～3（已经接近顶点）。</summary>
    public bool RollPotential { get; set; }
}

/// <summary>培养档次（v0.27.4）：基础班 / 进阶班 / 名师班……</summary>
public sealed class TrainingTierDef
{
    public string Id { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    /// <summary>每名学员每周的学费（万，随年代涨），另付工资 × trainingPay‰。</summary>
    public int Fee { get; set; }

    /// <summary>每周经验 = growthExp × exp‰。</summary>
    public int Exp { get; set; } = 1000;

    /// <summary>一期多少周。</summary>
    public int Weeks { get; set; } = 12;
}

/// <summary>天赋上限的一段。</summary>
public sealed class PotentialBandDef
{
    public int Min { get; set; }

    public int Max { get; set; }

    public int Weight { get; set; }
}
