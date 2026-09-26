using System;
using AnimeStudio.Core.Data;
using AnimeStudio.Core.Model;
using AnimeStudio.Core.Sim;
using Xunit;

namespace AnimeStudio.Core.Tests;

/// <summary>产能公式纯函数测试。数值取自 data/balance.json 与 fixtures/data-valid/balance.json 一致的部分。</summary>
public class CapacityTests
{
    private static BalanceDef Balance() => new()
    {
        SpeedCurve = { new CurvePoint { X = 0.5, Y = 0.6 }, new CurvePoint { X = 1.0, Y = 1.0 }, new CurvePoint { X = 1.5, Y = 1.4 } },
        FatigueCurve = { new CurvePoint { X = 0.0, Y = 1.0 }, new CurvePoint { X = 0.5, Y = 0.85 }, new CurvePoint { X = 1.0, Y = 0.5 } },
        BaseWeeklyCapacity = { ["screenwriter"] = 100, ["key-animator"] = 100, ["inbetweener"] = 65 },
        OvertimeMultiplier = 1.4,
    };

    [Theory]
    [InlineData(0.0, 0.6)]     // 低于下端点 → 端点值
    [InlineData(0.5, 0.6)]
    [InlineData(0.75, 0.8)]    // (0.5,1.0) 中点线性
    [InlineData(1.0, 1.0)]
    [InlineData(1.25, 1.2)]    // (1.0,1.5) 线性
    [InlineData(1.5, 1.4)]
    [InlineData(2.0, 1.4)]     // 超出上端点 → 端点值
    public void Interpolate_IsPiecewiseLinear(double x, double expected)
    {
        Assert.Equal(expected, Capacity.Interpolate(Balance().SpeedCurve, x), 10);
    }

    [Fact]
    public void WeeklyOutput_BaseCase_FullCapacity()
    {
        var employee = new Employee { JobId = "screenwriter", Speed = 1.0, Fatigue = 0 };
        Assert.Equal(100, Capacity.WeeklyOutput(employee, Balance()));
    }

    [Fact]
    public void WeeklyOutput_SpeedAndFatigueMultiply()
    {
        // speed 1.25 → 1.2；疲劳 250/1000 → 0.925；100 × 1.2 × 0.925 = 111
        var employee = new Employee { JobId = "screenwriter", Speed = 1.25, Fatigue = 250 };
        Assert.Equal(111, Capacity.WeeklyOutput(employee, Balance()));
    }

    [Fact]
    public void WeeklyOutput_FatigueIsClamped()
    {
        var employee = new Employee { JobId = "screenwriter", Speed = 1.0, Fatigue = 2000 };
        Assert.Equal(50, Capacity.WeeklyOutput(employee, Balance())); // 疲劳 1000/1000 → 0.5
    }

    [Fact]
    public void WeeklyOutput_UnknownJob_Throws()
    {
        // 不能静默返回 0：未知职种直接抛异常（校验器应保证不发生，此为运行时兜底）。
        var employee = new Employee { JobId = "ninja", Speed = 1.0 };
        Assert.Throws<InvalidOperationException>(() => Capacity.WeeklyOutput(employee, Balance()));
    }

    [Fact]
    public void WeeklyOutput_OvertimeMultiplies()
    {
        var employee = new Employee { JobId = "screenwriter", Speed = 1.0, Fatigue = 0 };
        Assert.Equal(140, Capacity.WeeklyOutput(employee, Balance(), isOvertime: true)); // 100 × 1.4
    }

    [Fact]
    public void WeeklyOutput_TinyBaseCanFloorToZero()
    {
        // 见习生基础产能 1、速度 0.5 → 1 × 0.6 = 0.6 → 取整 0（Exhausted 堵塞的来源）。
        var balance = Balance();
        balance.BaseWeeklyCapacity["trainee"] = 1;
        var employee = new Employee { JobId = "trainee", Speed = 0.5, Fatigue = 0 };
        Assert.Equal(0, Capacity.WeeklyOutput(employee, balance));
    }
}
