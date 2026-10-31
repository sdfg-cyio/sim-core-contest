using System.Collections.Generic;
using Newtonsoft.Json;

namespace AnimeStudio.Core.Model;

/// <summary>
/// 研究进度（v0.34，见 ResearchSystem）。GameState.Research 为 null = 这一局不开研究（测试场景、批量、生涯 bot、旧档原样）：
/// 题材全部可用，工艺跟着业界走（作品分和市场基准同乘，等于不起作用）。
/// </summary>
public sealed class ResearchState
{
    /// <summary>已完成的研究项 id（按完成顺序；开局自带的在最前）。</summary>
    public List<string> Done { get; set; } = new();

    /// <summary>排队（第一个 = 正在研究）。</summary>
    public List<string> Queue { get; set; } = new();

    /// <summary>各项已有进度（换项目时保留）、是否已付费（已付的不退、再开不再付）。按开始的先后。</summary>
    public List<ResearchProgress> Progress { get; set; } = new();

    /// <summary>队列空了自动接下一项（挑当前能研究、最短的那项）。</summary>
    [JsonProperty(DefaultValueHandling = DefaultValueHandling.Ignore)]
    public bool AutoNext { get; set; }

    /// <summary>上周研究部一共出了多少研究点（界面、标记用）。</summary>
    [JsonProperty(DefaultValueHandling = DefaultValueHandling.Ignore)]
    public int LastWeekPoints { get; set; }
}

public sealed class ResearchProgress
{
    public string Id { get; set; } = string.Empty;

    public int Points { get; set; }

    public bool Paid { get; set; }
}
