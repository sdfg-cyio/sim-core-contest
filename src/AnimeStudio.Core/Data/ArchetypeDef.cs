using System.Collections.Generic;

namespace AnimeStudio.Core.Data;

/// <summary>
/// 角色原型（archetypes.json，v0.8）。原型只提供「设定」这一项：人气 = 设定 × 表现机会（话型卡）× 呈现质量。
/// 标签只定义角色能被怎么表现（评论素材，W7），不直接产出人气。
/// </summary>
public sealed class ArchetypeDef
{
    public string Id { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    /// <summary>设定魅力（千分比，1000 = 标准）。</summary>
    public int Appeal { get; set; } = 1000;

    /// <summary>可表现的标签（内容层用，不影响模拟）。</summary>
    public List<string> Tags { get; set; } = new();
}
