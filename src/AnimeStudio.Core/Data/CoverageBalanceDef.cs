using System.Collections.Generic;

namespace AnimeStudio.Core.Data;

/// <summary>
/// 质量部 + 人力部（v0.40）+ 市场部（v0.41），balance.json 的 coverage 段；见 docs/设计稿/新部门设计.md 第一～四节、Sim/CoverageSystem。
/// 覆盖率‰ = Σ max(0, 成员读数 − memberFloor) × 1000 ÷ (分母人数 × 每人份额)，封顶 1000。
/// 数值都是机制版起点，v0.44 统一平衡版再调。
/// </summary>
public sealed class CoverageBalanceDef
{
    /// <summary>成员读数（主 70% + 副 30%）超过这个才算贡献。</summary>
    public int MemberFloor { get; set; } = 20;

    /// <summary>质量部：每个制作人员（制作组成员）要的份额。</summary>
    public int QualityShare { get; set; } = 12;

    /// <summary>人力部：每个员工（含人事自己）要的份额。</summary>
    public int HrShare { get; set; } = 10;

    /// <summary>市场部（v0.41）：每个员工要的份额。</summary>
    public int MarketShare { get; set; } = 10;

    /// <summary>
    /// 市场部（v0.41）预估区间半宽‰：覆盖率 0（含没有市场部）→ 第一项，满 → 第二项，线性。
    /// 首话观众预估、周边「这个价预计卖多少件」都用。空 = 不给区间（精确值）。
    /// </summary>
    public List<int> EstimateHalfWidth { get; set; } = new();

    /// <summary>各档门槛‰（五档，从低到高）。</summary>
    public List<int> Thresholds { get; set; } = new();

    // ---- 质量部 ----

    /// <summary>60%：外包贡献的崩坏判定概率 × N‰。</summary>
    public int OutsourceBreakdownPermille { get; set; } = 600;

    /// <summary>80%：打码的口碑扣罚 × N‰。</summary>
    public int CensorPenaltyPermille { get; set; } = 500;

    /// <summary>100%：全工作室（本社 + 外包）崩坏判定概率 × N‰。</summary>
    public int StudioBreakdownPermille { get; set; } = 900;

    /// <summary>挂靠修崩坏：每周修复点数 = N × 覆盖率‰ ÷ 1000；每 score.repairCheckPoints 点按修复成功率判一次。</summary>
    public int AttachRepairPoints { get; set; } = 60;

    /// <summary>考证：挂靠作品的元素有这些大类时，每话口碑 +researchWom‰。</summary>
    public List<string> ResearchCategories { get; set; } = new();

    public int ResearchWom { get; set; } = 20;

    // ---- 人力部 ----

    /// <summary>20%：候选人显示主维度天赋上限区间，半宽 N。</summary>
    public int PotentialRangeHalfWidth { get; set; } = 8;

    /// <summary>40% 以下忠诚只显示三档：低于 loyaltyLow 为低、不低于 loyaltyHigh 为高。</summary>
    public int LoyaltyLow { get; set; } = 300;

    public int LoyaltyHigh { get; set; } = 700;

    /// <summary>60%：事件扣忠诚 × N‰；触发涨薪要求的技能差改成 raiseGapHr。</summary>
    public int LoyaltyLossPermille { get; set; } = 500;

    public int RaiseGapHr { get; set; } = 8;

    /// <summary>80%：签约金和招聘费 × N‰。</summary>
    public int SigningPermille { get; set; } = 800;

    /// <summary>100%：解雇时同组士气打击 × N‰。</summary>
    public int FireMoralePermille { get; set; } = 500;

    /// <summary>培训：每名人事带几个学员名额（所有培训班合计）。</summary>
    public int TraineesPerHr { get; set; } = 3;

    /// <summary>潜力课（名师档才有）：第 1、2、3… 次上，主维度天赋上限依次 +N；超出列表按最后一项。</summary>
    public List<int> PotentialGains { get; set; } = new();

    /// <summary>猎头：找到的候选人只给本工作室，留几周。</summary>
    public int HeadhuntListedWeeks { get; set; } = 8;

    /// <summary>猎头：每周成功率 = 档次基础 × 人事平均读数 ÷ headhuntBaseSkill（封顶 1000‰）。</summary>
    public int HeadhuntBaseSkill { get; set; } = 50;

    /// <summary>猎头档次（人才市场档次 id → 费用、每周基础成功率‰）。</summary>
    public List<HeadhuntTierDef> HeadhuntTiers { get; set; } = new();
}

/// <summary>猎头档次（v0.40）。</summary>
public sealed class HeadhuntTierDef
{
    /// <summary>人才市场档次 id（talent.tiers）。</summary>
    public string Tier { get; set; } = string.Empty;

    /// <summary>费用（万，按年代成本），下单时付清。</summary>
    public int Cost { get; set; }

    /// <summary>每周基础成功率‰。</summary>
    public int Chance { get; set; }
}
