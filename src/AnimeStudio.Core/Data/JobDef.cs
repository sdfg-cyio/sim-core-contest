using System.Collections.Generic;

namespace AnimeStudio.Core.Data;

/// <summary>
/// 职种定义（jobs.json）。职种 = 这个人会做什么（长期）；职位 = 在某部作品里担任什么（每项目重排，W3+ 接入）。
/// </summary>
public sealed class JobDef
{
    public string Id { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    /// <summary>该职种可以参与的工序 ID 列表（processes.json）。空 = 不直接产出（如音响、宣传）。</summary>
    public List<string> Processes { get; set; } = new();

    /// <summary>主技能维度（v0.24 人才市场、天赋上限用）。空 = 第一道工序的维度。</summary>
    public string Dimension { get; set; } = string.Empty;
}
