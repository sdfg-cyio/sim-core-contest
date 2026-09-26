using System;
using System.Collections.Generic;
using AnimeStudio.Core.Data;
using AnimeStudio.Core.Model;

namespace AnimeStudio.Core.Sim;

/// <summary>
/// 产能公式（纯函数，便于单测与批量模拟复用）。
/// 个人周产能 = 基础产能[职种] × 速度系数 × 疲劳系数 ×（加班 ? 加班倍率 : 1），向下取整。
/// 未知职种直接抛异常（校验器应保证不发生；运行时兜底）。
/// 质量不计算，留给 W4。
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

    /// <summary>员工个人周产能（点数）。疲劳为 0～1000 整数，曲线输入为 fatigue/1000。</summary>
    public static int WeeklyOutput(Employee employee, BalanceDef balance, bool isOvertime = false)
    {
        if (!balance.BaseWeeklyCapacity.TryGetValue(employee.JobId, out int baseCapacity))
        {
            throw new InvalidOperationException(
                $"未知职种 {employee.JobId}：balance.baseWeeklyCapacity 无条目（数据校验应拦截此情况）。");
        }

        double speedFactor = Interpolate(balance.SpeedCurve, employee.Speed);
        double fatigueFactor = Interpolate(balance.FatigueCurve, Clamp01(employee.Fatigue / 1000.0));
        double output = baseCapacity * speedFactor * fatigueFactor;
        if (isOvertime)
        {
            output *= balance.OvertimeMultiplier;
        }

        return (int)Math.Floor(output);
    }

    private static double Clamp01(double value) => value < 0 ? 0 : (value > 1 ? 1 : value);
}
