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
/// </summary>
public sealed class BalanceDef
{
    /// <summary>速度系数曲线：员工 Speed → 产能倍率，分段线性。</summary>
    public List<CurvePoint> SpeedCurve { get; set; } = new();

    /// <summary>疲劳系数曲线：员工当前疲劳 0～1 → 产能倍率，分段线性。</summary>
    public List<CurvePoint> FatigueCurve { get; set; } = new();

    /// <summary>话型卡作画负担 0～4 → 工作量倍率。恰好 5 项。</summary>
    public List<double> LoadMultipliers { get; set; } = new();

    /// <summary>职种 → 基础周产能（点数）。jobs.json 里每个职种都必须出现（可为 0）。</summary>
    public Dictionary<string, int> BaseWeeklyCapacity { get; set; } = new();

    /// <summary>外包工序 ID → 外包周产能。allowedJobs 为空（纯外包）的工序必须出现且为正。</summary>
    public Dictionary<string, int> OutsourcedWeeklyCapacity { get; set; } = new();

    /// <summary>工作一周增加的疲劳。</summary>
    public double FatiguePerWorkWeek { get; set; }

    /// <summary>空闲一周恢复的疲劳。</summary>
    public double FatigueRecoveryPerIdleWeek { get; set; }

    /// <summary>加班产能倍率（≥1）。W2 不启用，W3 接入。</summary>
    public double OvertimeMultiplier { get; set; } = 1.0;
}
