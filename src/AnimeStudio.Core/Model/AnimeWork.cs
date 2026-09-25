using System.Collections.Generic;

namespace AnimeStudio.Core.Model;

/// <summary>
/// 一部作品（一季 12 话）。立项信息（题材、出资方等）W3+ 随立项流程逐步补充，
/// 这里先放生产模拟需要的骨架。
/// </summary>
public sealed class AnimeWork
{
    public int Id { get; set; }

    public string Title { get; set; } = string.Empty;

    /// <summary>各话状态，Index 1 起、有序。</summary>
    public List<Episode> Episodes { get; } = new();

    /// <summary>开播周序号（全局周），0 = 未定档。W3 截止规则接入。</summary>
    public int AirStartWeekIndex { get; set; }
}
