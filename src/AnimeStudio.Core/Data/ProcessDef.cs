using System.Collections.Generic;

namespace AnimeStudio.Core.Data;

/// <summary>
/// 工序定义（processes.json）。原型 5 道合并工序，正式版再拆分。
/// 工序推进规则：dependsOn 全部完成后才能开工；order 只用于界面显示排序。
/// allowedJobs 为空 = 纯外包工序，按 balance.json 的外包周产能推进。
/// </summary>
public sealed class ProcessDef
{
    public string Id { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    /// <summary>界面显示排序，从 1 连续编号。</summary>
    public int Order { get; set; }

    /// <summary>该工序产出质量主要看哪个技能维度（Dimensions 键）。</summary>
    public string SkillDimension { get; set; } = string.Empty;

    /// <summary>一话标准工作量（点数），实际 = 基线 × 话型负担倍率（balance.json loadMultipliers）。</summary>
    public int WorkloadPerEpisode { get; set; }

    /// <summary>前置工序 ID 列表（processes.json）。必须存在且无环。</summary>
    public List<string> DependsOn { get; set; } = new();

    /// <summary>可参与的职种 ID 列表（jobs.json）。空 = 纯外包。</summary>
    public List<string> AllowedJobs { get; set; } = new();
}
