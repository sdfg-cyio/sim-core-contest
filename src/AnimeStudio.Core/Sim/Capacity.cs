using System;
using System.Collections.Generic;
using AnimeStudio.Core.Data;
using AnimeStudio.Core.Model;

namespace AnimeStudio.Core.Sim;

/// <summary>
/// 产能公式（纯函数，便于单测与批量模拟复用）。全程整数运算：
///   个人周产能 = 基础产能[职种] × 速度系数‰ × 疲劳系数‰ ÷ 1000000（再按加班倍率‰ ÷1000），向下取整。
/// 连乘先乘后除、中间量用 long，保证 .NET / Mono / IL2CPP 逐位一致（浮点在 IL2CPP→clang 下可能被 FMA 融合）。
/// 未知职种直接抛异常（校验器应保证不发生；运行时兜底）。
/// 只算产能；质量见 QualitySystem（v0.6）。
/// </summary>
public static class Capacity
{
    /// <summary>
    /// 分段线性插值（整数千分比版）。x 超出曲线范围时取端点值。
    /// 曲线已由 DataLoader 校验（≥2 点、x 严格递增、y 为正）。段内公式 y0 + (x−x0)×(y1−y0)÷(x1−x0)，
    /// 先乘后除（long 中间量），非负值域下即向下取整。
    /// </summary>
    public static int Interpolate(List<CurvePoint> curve, int x)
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
                return left.Y + (int)((long)(x - left.X) * (right.Y - left.Y) / (right.X - left.X));
            }
        }

        return curve[^1].Y;
    }

    /// <summary>员工个人周产能（点数）。疲劳为 0～maxFatigue 整数，曲线端点自动截断超界输入。</summary>
    public static int WeeklyOutput(Employee employee, BalanceDef balance, bool isOvertime = false)
    {
        if (!balance.BaseWeeklyCapacity.TryGetValue(employee.JobId, out int baseCapacity))
        {
            throw new InvalidOperationException(
                $"未知职种 {employee.JobId}：balance.baseWeeklyCapacity 无条目（数据校验应拦截此情况）。");
        }

        int speedFactor = Interpolate(balance.SpeedCurve, employee.Speed);
        int fatigueFactor = Interpolate(balance.FatigueCurve, employee.Fatigue);
        long output = (long)baseCapacity * speedFactor * fatigueFactor / 1_000_000;

        // v0.9：士气系数（曲线为空时 ×1.0）。默认士气 500 在默认曲线上为 1000，锚点场景不受影响。
        if (balance.MoraleCurve.Count >= 2)
        {
            output = output * Interpolate(balance.MoraleCurve, employee.Morale) / 1000;
        }
        if (isOvertime)
        {
            output = output * balance.OvertimeMultiplier / 1000;
        }

        return (int)output;
    }
}
