using System;
using System.Collections.Generic;
using AnimeStudio.Core.Data;
using AnimeStudio.Core.Model;

namespace AnimeStudio.Core.Sim;

/// <summary>
/// 产能公式（纯函数，便于单测与批量模拟复用）。
/// W2 版：个人周产能 = 基础产能[职种] × 速度系数 × 疲劳系数，向下取整。
/// 加班倍率 W3 接入；质量不计算，留给 W4。
/// </summary>
public static class Capacity
{
    /// <summary>分段线性插值。x 超出曲线范围时取端点值。曲线已由 DataLoader 校验（≥2 点、x 严格递增、y 为正）。</summary>
    public static double Interpolate(List<CurvePoint> curve, double x)
    {
        if (x <= curve[0].X)
        {
            return curve[0].Y;
        }

        for (int i = 1; i < curve.Count; i++)
        {
            if (x <= curve[i].X)
            {
                CurvePoint left = curve[i - 1];
                CurvePoint right = curve[i];
                double t = (x - left.X) / (right.X - left.X);
                return left.Y + t * (right.Y - left.Y);
            }
        }

        return curve[^1].Y;
    }

    /// <summary>员工个人周产能（点数）。基础产能取自其职种，无条目视为 0。</summary>
    public static int WeeklyOutput(Employee employee, BalanceDef balance)
    {
        if (!balance.BaseWeeklyCapacity.TryGetValue(employee.JobId, out int baseCapacity))
        {
            return 0;
        }

        double speedFactor = Interpolate(balance.SpeedCurve, employee.Speed);
        double fatigueFactor = Interpolate(balance.FatigueCurve, Clamp01(employee.Fatigue));
        return (int)Math.Floor(baseCapacity * speedFactor * fatigueFactor);
    }

    private static double Clamp01(double value) => value < 0 ? 0 : (value > 1 ? 1 : value);
}
