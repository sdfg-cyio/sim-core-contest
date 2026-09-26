using System.Collections.Generic;

namespace AnimeStudio.Core.Data;

/// <summary>分段线性曲线的一个控制点（x 升序）。</summary>
public sealed class CurvePoint
{
    public double X { get; set; }

    public double Y { get; set; }
}

/// <summary>
/// 平衡数值（balance.json）。代码里不写魔法数字，调平衡只改这个文件。
/// 疲劳为整数（0～maxFatigue，千分比），快照中没有需要累加的浮点状态。
/// </summary>
public sealed class BalanceDef
{
    /// <summary>速度系数曲线：员工 Speed → 产能倍率，分段线性。</summary>
    public List<CurvePoint> SpeedCurve { get; set; } = new();

    /// <summary>疲劳系数曲线：疲劳 0～1（fatigue/1000）→ 产能倍率，分段线性。</summary>
    public List<CurvePoint> FatigueCurve { get; set; } = new();

    /// <summary>话型卡作画负担 0～4 → 工作量倍率。恰好 5 项。</summary>
    public List<double> LoadMultipliers { get; set; } = new();

    /// <summary>职种 → 基础周产能（点数）。jobs.json 里每个职种都必须出现（可为 0）。</summary>
    public Dictionary<string, int> BaseWeeklyCapacity { get; set; } = new();

    /// <summary>外包工序 ID → 外包周产能。allowedJobs 为空（纯外包）的工序必须出现且为正。</summary>
    public Dictionary<string, int> OutsourcedWeeklyCapacity { get; set; } = new();

    /// <summary>空闲一周恢复的疲劳（整数）。</summary>
    public int FatigueRecoveryPerIdleWeek { get; set; }

    /// <summary>正常工时每周净增疲劳（整数）。累倒应是加班的代价，正常上班可长期维持。</summary>
    public int NormalNetFatiguePerWeek { get; set; }

    /// <summary>正常工时的疲劳累积上限（整数）。加班累积可超过此值。</summary>
    public int NormalFatigueCap { get; set; }

    /// <summary>加班每周净增疲劳（整数）。</summary>
    public int OvertimeNetFatiguePerWeek { get; set; }

    /// <summary>疲劳上限。</summary>
    public int MaxFatigue { get; set; } = 1000;

    /// <summary>加班产能倍率（≥1）。</summary>
    public double OvertimeMultiplier { get; set; } = 1.0;

    /// <summary>交片提前量：第 i 话交片周 = 播出周 − deliveryLeadWeeks。</summary>
    public int DeliveryLeadWeeks { get; set; } = 2;

    /// <summary>截止预警提前周数（DeadlineApproaching 事件，一次）。</summary>
    public int DeadlineWarningWeeks { get; set; } = 3;

    /// <summary>交片周完成度达到此值（默认 0.7）可强行交片；低于则进入待决（三选一）。</summary>
    public double ForcedDeliveryThreshold { get; set; } = 0.7;

    /// <summary>工序 → 完成度权重（加权完成度 = Σ 权重×完成度 / Σ 权重）。每道工序必须出现且为正。</summary>
    public Dictionary<string, double> ProcessWeights { get; set; } = new();
}
