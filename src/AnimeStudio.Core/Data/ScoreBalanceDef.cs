using System.Collections.Generic;

namespace AnimeStudio.Core.Data;

/// <summary>
/// 分数体系（v0.19，balance.json 的 score 段）。
/// 分数（Score）不封顶：工序分 = Σ(贡献点数 × 技能分值(有效技能)) ÷ max(Σ点数, 工作量)；
/// 质量（Quality，0～100）= ratingCurve(分数 × 1000 ÷ 市场基准)，所有读「质量 / 评价」的系统（人气、授权费、评论、事件、观众印象）都读这个相对值。
/// skillValueCurve 为空 = 旧口径（质量 = 技能加权平均 0～100），只给不带 score 段的测试 fixture 用。
/// </summary>
public sealed class ScoreBalanceDef
{
    /// <summary>有效技能 → 分值（技能可以超过 100，曲线末段继续上扬）。</summary>
    public List<CurvePoint> SkillValueCurve { get; set; } = new();

    /// <summary>评价比（分数 ÷ 基准，‰）→ 质量 0～100。</summary>
    public List<CurvePoint> RatingCurve { get; set; } = new();

    /// <summary>基准年（含）以前的 TV 动画市场基准分。</summary>
    public int BenchmarkBase { get; set; } = 650;

    public int BenchmarkAnchorYear { get; set; } = 2003;

    /// <summary>基准年以后每年上涨（‰，复利）。</summary>
    public int BenchmarkYearGrowth { get; set; } = 30;

    /// <summary>同季竞品热度：基准按季在 ±rivalSwing‰ 内浮动（由存档种子派生，不抽随机数）。</summary>
    public int RivalSwing { get; set; } = 100;

    /// <summary>事件 / 工程包的「质量 +N」换成分数：每点 = 基准 × bonusRatioPerPoint‰。</summary>
    public int BonusRatioPerPoint { get; set; } = 16;

    public bool Enabled => SkillValueCurve.Count >= 2 && RatingCurve.Count >= 2;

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

    // 完成度层。

    public int ForcedPenalty { get; set; } = 150;

    public int UnfinishedPenalty { get; set; } = 300;

    /// <summary>余裕打磨每点 +N‰（修正上线后由修正取代）。</summary>
    public int PolishPerPoint { get; set; } = 8;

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
