using System.Collections.Generic;

namespace AnimeStudio.Core.Data;

/// <summary>
/// 分数体系（v0.19；v0.31 累加制，balance.json 的 score 段，必填）。
/// 贡献分 = 点数 × 技能分值(当时的有效技能) ÷ contributionDivisor，每周干活时当场记下；工序分 = Σ贡献分（不封顶，人多只是做得快）。
/// 维度基准 = 立项时的标准工作量 × 基准技能值(benchmarkBase × 年增长 × 同季竞品) ÷ contributionDivisor；
/// 质量（Quality，0～100）= ratingCurve(分 × 1000 ÷ 基准)，所有读「质量 / 评价」的系统都读这个相对值。
/// </summary>
public sealed class ScoreBalanceDef
{
    /// <summary>有效技能 → 分值（技能可以超过 100，曲线末段继续上扬）。</summary>
    public List<CurvePoint> SkillValueCurve { get; set; } = new();

    /// <summary>评价比（分数 ÷ 基准，‰）→ 质量 0～100。</summary>
    public List<CurvePoint> RatingCurve { get; set; } = new();

    /// <summary>v0.31：贡献分 = 点数 × 技能分值 ÷ 这个（只为让头上冒的数字落在「前期几百、后期上万」）。基准用同一个除数，质量不受影响。</summary>
    public int ContributionDivisor { get; set; } = 100;

    /// <summary>基准技能分值（v0.31 起的含义）：基准年（含）以前「普通 TV 动画」每点工作量值多少分值。</summary>
    public int BenchmarkBase { get; set; } = 650;

    public int BenchmarkAnchorYear { get; set; } = 2003;

    /// <summary>基准年以后每年上涨（‰，复利）。</summary>
    public int BenchmarkYearGrowth { get; set; } = 30;

    /// <summary>同季竞品热度：基准按季在 ±rivalSwing‰ 内浮动（由存档种子派生，不抽随机数）。</summary>
    public int RivalSwing { get; set; } = 100;

    /// <summary>事件 / 工程包的「质量 +N」换成分数：每点 = 基准 × bonusRatioPerPoint‰。</summary>
    public int BonusRatioPerPoint { get; set; } = 16;

    public bool Enabled => SkillValueCurve.Count >= 2 && RatingCurve.Count >= 2;

    /// <summary>没配曲线时补默认曲线（与 data/balance.json 相同）。</summary>
    public void FillDefaultCurves()
    {
        if (SkillValueCurve.Count < 2)
        {
            SkillValueCurve = new List<CurvePoint>
            {
                new() { X = 0, Y = 1 }, new() { X = 40, Y = 300 }, new() { X = 60, Y = 600 },
                new() { X = 80, Y = 1000 }, new() { X = 100, Y = 1500 }, new() { X = 150, Y = 3000 },
            };
        }

        if (BreakdownSkillCurve.Count < 2)
        {
            BreakdownSkillCurve = new List<CurvePoint>
            {
                new() { X = 30, Y = 3000 }, new() { X = 40, Y = 1800 }, new() { X = 50, Y = 1000 },
                new() { X = 60, Y = 600 }, new() { X = 75, Y = 300 },
            };
        }

        if (BreakdownPenaltyCurve.Count < 2)
        {
            BreakdownPenaltyCurve = new List<CurvePoint>
            {
                new() { X = 0, Y = 0 }, new() { X = 20, Y = 30 }, new() { X = 50, Y = 80 }, new() { X = 100, Y = 150 },
                new() { X = 200, Y = 250 }, new() { X = 400, Y = 400 },
            };
        }

        if (RatingCurve.Count < 2)
        {
            RatingCurve = new List<CurvePoint>
            {
                new() { X = 0, Y = 1 }, new() { X = 400, Y = 10 }, new() { X = 600, Y = 25 }, new() { X = 800, Y = 38 },
                new() { X = 1000, Y = 50 }, new() { X = 1250, Y = 62 }, new() { X = 1500, Y = 75 }, new() { X = 2000, Y = 90 },
                new() { X = 3000, Y = 100 },
            };
        }
    }

    // ---- 因子层（v0.19）：同层因子相加后钳制在 [min, max]‰，层与层相乘。新系统往层里加因子，不改公式。----

    /// <summary>各层上下限（‰）。层 ID 见 ScoreLayers；缺省的层不钳制。</summary>
    public List<ScoreLayerDef> Layers { get; set; } = new();

    /// <summary>作品汇总权重（峰终定律）：全季均值 / 前三话 / 最终话 / 最好两话 / 最差两话。</summary>
    public int WeightAll { get; set; } = 400;

    public int WeightEarly { get; set; } = 150;

    public int WeightFinale { get; set; } = 150;

    public int WeightBest { get; set; } = 150;

    public int WeightWorst { get; set; } = 150;

    // 表演层：声优。

    /// <summary>
    /// 演技 → 表演修正（‰，再乘话型表演权重；v0.19.1 起是凸曲线）：低星声优和无名声优差不多（≈ 0），
    /// 三星起才明显，四星、五星的加成最大。y 必须为正，使用时减去 performanceCurveOffset。
    /// </summary>
    public List<CurvePoint> PerformanceCurve { get; set; } = new();

    /// <summary>performanceCurve 的 y 减去这个值才是修正（曲线 y 必须为正，所以整体抬高）。</summary>
    public int PerformanceCurveOffset { get; set; } = 1000;

    /// <summary>声优擅长这个角色的原型时，演技按 +N 算。</summary>
    public int ArchetypeMatchActing { get; set; } = 10;

    /// <summary>没签声优（无名声优）的演技。</summary>
    public int NamelessActing { get; set; } = 45;

    // 单话企划层。

    /// <summary>话型卡位置契合规则（如「第 1 话是引入 +」「最终话是日常 −」）。</summary>
    public List<SlotRuleDef> SlotRules { get; set; } = new();

    /// <summary>主角色人设魅力：(魅力 − 1000) × N ÷ 1000（‰）。</summary>
    public int FeaturedAppealScale { get; set; } = 300;

    /// <summary>主题材擅长这个话型 +N‰；副题材减半。</summary>
    public int ElementTypeBonus { get; set; } = 50;

    // 作品企划层。

    /// <summary>每条系列构成软规则 −N‰。</summary>
    public int SoftRulePenalty { get; set; } = 50;

    /// <summary>一条软规则都没犯 +N‰。</summary>
    public int CleanStructureBonus { get; set; } = 40;

    /// <summary>主题材带 rare 标签 +N‰ / 带 saturated 标签 −N‰；副题材减半。</summary>
    public int NoveltyRare { get; set; } = 60;

    public int NoveltySaturated { get; set; } = 40;

    /// <summary>调性冲突表：两个题材分别带有 A、B 调性时 +value‰（通常为负）。</summary>
    public List<ToneClashDef> ToneClashes { get; set; } = new();

    /// <summary>角色数在 [castMin, castMax] 之外 −castSizePenalty‰。</summary>
    public int CastMin { get; set; } = 3;

    public int CastMax { get; set; } = 6;

    public int CastSizePenalty { get; set; } = 40;

    /// <summary>每多一个重复的人设原型 −N‰。</summary>
    public int DuplicateArchetypePenalty { get; set; } = 30;

    // 完成度层：v0.31 起强行交片 / 未完成版改为「少攒的分 + 缺工作量折算的崩坏」，余裕打磨改为自动精修，这一层暂时没有因子（槽位保留）。

    // ---- v0.31 崩坏（按处数，见 QualitySystem）----

    /// <summary>每做完这么多点工作量判定一次崩坏。</summary>
    public int BreakdownCheckPoints { get; set; } = 10;

    /// <summary>
    /// 每次判定的基础崩坏概率（百万分之一，15000 = 1.5%）。实际概率 = 基础 × 技能 × 稳定性 × 疲劳 × 加班 × 负担（崩坏设计.md §二）。
    /// 0 = 只有缺工作量会崩，不抽随机数。
    /// </summary>
    public int BreakdownBaseChance { get; set; }

    /// <summary>技能系数‰：x = 做这份活时的有效技能（和行业平均 50 比）。</summary>
    public List<CurvePoint> BreakdownSkillCurve { get; set; } = new();

    /// <summary>稳定性系数‰ = breakdownStabilityBase − 稳定性（0～1000）。1500 → 稳定性 500 时 ×1.0、900 时 ×0.6。</summary>
    public int BreakdownStabilityBase { get; set; } = 1500;

    /// <summary>疲劳系数‰ = 1000 + 疲劳 / 疲劳上限 × 它。2000 → 累到顶 ×3。</summary>
    public int BreakdownFatigueScale { get; set; } = 2000;

    /// <summary>加班系数‰。</summary>
    public int BreakdownOvertimeFactor { get; set; } = 1500;

    /// <summary>负担系数‰ = 它 + 话型负担 × breakdownLoadPerLevel。600 + 2×200 = 日常 ×1.0。</summary>
    public int BreakdownLoadBase { get; set; } = 600;

    public int BreakdownLoadPerLevel { get; set; } = 200;

    /// <summary>
    /// 维度合成的实际权重（v0.31）= dimensionBaseWeight + 话型卡权重 × dimensionFocusWeight。
    /// 话型卡只表示「这种话偏看哪几维」，每一维都至少有底权重：上色、配音做烂了哪种话都看得出来。
    /// </summary>
    public int DimensionBaseWeight { get; set; } = 1;

    public int DimensionFocusWeight { get; set; } = 2;

    /// <summary>崩坏扣分曲线（整话修正，完成度层）：x = 全话崩坏处数 ÷ 全话判定次数（‰），y = 单话分扣分‰。</summary>
    public List<CurvePoint> BreakdownPenaltyCurve { get; set; } = new();

    /// <summary>大崩坏（标签）：全话崩坏 ≥ max(majorBreakdownMin, 判定次数 × majorBreakdownPermille‰)。</summary>
    public int MajorBreakdownMin { get; set; } = 5;

    public int MajorBreakdownPermille { get; set; } = 50;

    /// <summary>交片时缺的工作量：缺的判定次数 × 它‰ 记为崩坏（直接算，不抽随机数），落在缺工作量的那道工序。</summary>
    public int ShortfallBreakdownPermille { get; set; } = 400;

    /// <summary>神作画要求作画崩坏比例低于它‰。</summary>
    public int GodAnimationMaxBreakdownPermille { get; set; } = 10;

    // ---- v0.31 自动精修（完工到交片之间，闲着的人自动打磨）----

    /// <summary>精修效率‰：闲人周产能 × 它 = 精修点数（不能高于新做一份活）。0 = 不精修。</summary>
    public int AutoPolishEfficiency { get; set; } = 300;

    /// <summary>精修加分上限：本话该维度基准（该维度各工序基准之和）× 它‰（v0.32 起按维度，崩坏设计.md §四）。</summary>
    public int AutoPolishCap { get; set; } = 50;

    /// <summary>
    /// v0.32 修崩坏按概率：每攒 repairCheckPoints 点精修量判一次能不能修掉 1 处（和产生崩坏对称）。修失败不产生新崩坏。
    /// 修复概率‰ = repairBaseChance × 技能曲线 × (repairStabilityBase + 稳定性) ÷ 1000 × (1 − repairFatigueScale × 疲劳 / 上限)，上限 1000‰。
    /// 起点：技能 50、稳定 500、不累 → 125‰ → 期望约 80 点精修量修 1 处（v0.31 定额锚点；开局作画组整周精修约修 3～5 处）。
    /// 事后修比当初做贵（修 1 处折原始产能约 267 点，缺工作量折算 25 点 / 处）是有意的，倍数留给统一平衡版。
    /// </summary>
    public int RepairCheckPoints { get; set; } = 10;

    public int RepairBaseChance { get; set; } = 125;

    /// <summary>修复概率的技能系数‰（有效技能，和崩坏的技能曲线方向相反）。</summary>
    public List<CurvePoint> RepairSkillCurve { get; set; } = new();

    public int RepairStabilityBase { get; set; } = 500;

    /// <summary>累到上限时修复概率少它‰。</summary>
    public int RepairFatigueScale { get; set; } = 500;

    // ---- v0.32 维度加成层（累加制改造计划.md §二）----
    // 维度分 = 工序分 × (1 + 软钳(Σ百分比)) + 软钳(Σ固定加点) 换成分。超出界限的部分第一段（同样长）只算 50%，再往上只算 25%。

    /// <summary>维度百分比加成的软界限‰（部门全作包 + 看点修正之和）。</summary>
    public int DimensionPercentSoftCap { get; set; } = 300;

    /// <summary>维度百分比的硬下限‰（扣到再多也只扣这么多）。</summary>
    public int DimensionPercentFloor { get; set; } = -500;

    /// <summary>每维固定加点的软界限（质量点）。</summary>
    public int BonusPointsSoftCap { get; set; } = 30;

    /// <summary>每维固定加点的硬下限（质量点）。</summary>
    public int BonusPointsFloor { get; set; } = -30;

    // 作品整体修正层。

    /// <summary>作画稳定度每低 1 点 −N‰。</summary>
    public int VolatilityPerPoint { get; set; } = 4;

    /// <summary>最终话比全季均值低超过 N‰ 才算烂尾。</summary>
    public int BadEndingThreshold { get; set; } = 100;

    /// <summary>烂尾：超过阈值的部分 × N ÷ 1000（‰）。</summary>
    public int BadEndingScale { get; set; } = 500;
}

/// <summary>一层因子的上下限（‰）。</summary>
public sealed class ScoreLayerDef
{
    public string Id { get; set; } = string.Empty;

    public int Min { get; set; }

    public int Max { get; set; }
}

/// <summary>
/// 话型卡位置契合：EpisodeTypeId 放在 Position 时 +Value‰。
/// Position：first（第 1 话）/ early（第 1～3 话）/ late（后三分之一）/ last（最终话）/ notLate（前三分之二）。
/// </summary>
public sealed class SlotRuleDef
{
    public string EpisodeTypeId { get; set; } = string.Empty;

    public string Position { get; set; } = string.Empty;

    public int Value { get; set; }
}

/// <summary>调性冲突：一个题材带 A、另一个带 B（顺序无关）时 +Value‰。</summary>
public sealed class ToneClashDef
{
    public string A { get; set; } = string.Empty;

    public string B { get; set; } = string.Empty;

    public int Value { get; set; }
}
