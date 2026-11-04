using System.Collections.Generic;

namespace AnimeStudio.Core.Data;

/// <summary>
/// 大事记（v0.44，balance.json 的 chronicle 段；见 Sim/ChronicleSystem、docs/versions/v0.44-大事记.md）。
/// 数值都是机制版起点，v0.46 统一平衡版再调。
/// </summary>
public sealed class ChronicleBalanceDef
{
    /// <summary>题材热度（Market.Trends，100～1000，基线 500）季结算后从线下涨到 ≥ N 记 market.trendRise。</summary>
    public int TrendHot { get; set; } = 700;

    /// <summary>从线上跌到 ≤ N 记 market.trendFall。</summary>
    public int TrendCold { get; set; } = 300;

    /// <summary>省工技法白名单（compare work.saveTechniques 数的；不带命名空间视为 core）。</summary>
    public List<string> SaveTechniques { get; set; } = new();
}
