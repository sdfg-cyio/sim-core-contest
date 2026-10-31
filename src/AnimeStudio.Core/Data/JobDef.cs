using System.Collections.Generic;

namespace AnimeStudio.Core.Data;

/// <summary>
/// 职种定义（jobs.json）。职种 = 这个人会做什么（长期）；职位 = 在某部作品里担任什么（每项目重排，W3+ 接入）。
/// v0.33：职种只是门槛（能进哪道工序、基础产能、人才市场怎么出人），分数差别只来自个人技能值。
/// </summary>
public sealed class JobDef
{
    public string Id { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    /// <summary>该职种可以参与的工序 ID 列表（processes.json）。空 = 不直接产出（如音响、专业职种）。</summary>
    public List<string> Processes { get; set; } = new();

    /// <summary>主技能维度（v0.24 人才市场、天赋上限用）。空 = 第一道工序的维度。</summary>
    public string Dimension { get; set; } = string.Empty;

    /// <summary>副属性（v0.33 专业职种：人才市场出人时第二高）。空 = 没有。</summary>
    public string SubDimension { get; set; } = string.Empty;

    /// <summary>
    /// 年代系数曲线（v0.33，x = 年份，y = ‰，两端外取端点值）：这个职种每点工作量的分 × 系数。
    /// 空 = 恒 1000‰。研究和工艺不改它（对齐决议第 12 条）。
    /// </summary>
    public List<CurvePoint> EraCurve { get; set; } = new();

    /// <summary>专业职种（v0.33）：主属性是研究 / 交际 / 管理，不能进制作工序和制作组，只能进新部门和宣传部。</summary>
    public bool IsSpecialist => Processes.Count == 0 && Dimensions.IsAttribute(Dimension);
}
