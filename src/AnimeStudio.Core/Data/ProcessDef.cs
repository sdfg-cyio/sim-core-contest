namespace AnimeStudio.Core.Data;

/// <summary>
/// 工序定义（processes.json）。原型 5 道合并工序，正式版再拆分。
/// 工序按 <see cref="Order"/> 串行推进：上一道完成才轮到下一道（一话内部）。
/// </summary>
public sealed class ProcessDef
{
    public string Id { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    /// <summary>顺序，从 1 连续编号。</summary>
    public int Order { get; set; }

    /// <summary>该工序产出质量主要看哪个技能维度（Dimensions 键）。</summary>
    public string SkillDimension { get; set; } = string.Empty;

    /// <summary>一话标准工作量（点数），实际 = 基线 × 话型负担等修正（W2 公式）。</summary>
    public int WorkloadPerEpisode { get; set; }
}
