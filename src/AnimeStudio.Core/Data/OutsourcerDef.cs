using System.Collections.Generic;

namespace AnimeStudio.Core.Data;

/// <summary>
/// 外包公司（outsourcers.json，v0.13）。外包作为「外部贡献者」进入人员池：
/// 按周产能推进被委托的工序，贡献点数参与质量加权平均，按点数计费。
/// </summary>
public sealed class OutsourcerDef
{
    public string Id { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    /// <summary>可承接的工序（必须是有职种可做的工序，如 animation / visual）。</summary>
    public List<string> Processes { get; set; } = new();

    /// <summary>每个订单每周的产能（点）。同一作品的一张订单按截止周顺序分给各话；整话外包每话单独一份产能。</summary>
    public int WeeklyCapacity { get; set; }

    /// <summary>质量均值 0～100。</summary>
    public int Quality { get; set; }

    /// <summary>稳定性‰（同员工：波动幅度 = (1000 − 稳定性) × qualityVariance ÷ 1000）。</summary>
    public int Stability { get; set; } = 500;

    /// <summary>每 100 点工作量的费用（万日元）。</summary>
    public int PricePer100Points { get; set; }
}
