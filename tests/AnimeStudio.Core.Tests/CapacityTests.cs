using System;
using AnimeStudio.Core.Data;
using AnimeStudio.Core.Model;
using AnimeStudio.Core.Sim;
using Xunit;

namespace AnimeStudio.Core.Tests;

/// <summary>
/// 产能公式纯函数测试（v0.4.1 起全程千分比整数）。数值取自 data/balance.json 与 fixtures/data-valid/balance.json 一致的部分。
/// </summary>
public class CapacityTests
{
    private static BalanceDef Balance() => new()
    {
        SpeedCurve = { new CurvePoint { X = 500, Y = 600 }, new CurvePoint { X = 1000, Y = 1000 }, new CurvePoint { X = 1500, Y = 1400 } },
        FatigueCurve = { new CurvePoint { X = 0, Y = 1000 }, new CurvePoint { X = 500, Y = 850 }, new CurvePoint { X = 1000, Y = 500 } },
        BaseWeeklyCapacity = { ["screenwriter"] = 100, ["key-animator"] = 100, ["inbetweener"] = 65 },
        OvertimeMultiplier = 1400,
    };

    [Theory]
    [InlineData(0, 600)]      // 低于下端点 → 端点值
    [InlineData(500, 600)]
    [InlineData(750, 800)]    // (500,1000) 中点线性
    [InlineData(1000, 1000)]
    [InlineData(1250, 1200)]  // (1000,1500) 线性
    [InlineData(1500, 1400)]
    [InlineData(2000, 1400)]  // 超出上端点 → 端点值
    public void Interpolate_IsPiecewiseLinear(int x, int expected)
    {
        Assert.Equal(expected, Capacity.Interpolate(Balance().SpeedCurve, x));
    }

    [Fact]
    public void WeeklyOutput_BaseCase_FullCapacity()
    {
        var employee = new Employee { JobId = "screenwriter", Speed = 1000, Fatigue = 0 };
        Assert.Equal(100, Capacity.WeeklyOutput(employee, Balance()));
    }

    [Fact]
    public void WeeklyOutput_SpeedAndFatigueMultiply()
    {
        // speed 1250‰ → 1200‰；疲劳 250 → 925‰；100 × 1200 × 925 / 1000000 = 111
        var employee = new Employee { JobId = "screenwriter", Speed = 1250, Fatigue = 250 };
        Assert.Equal(111, Capacity.WeeklyOutput(employee, Balance()));
    }

    [Fact]
    public void WeeklyOutput_FatigueIsClamped()
    {
        var employee = new Employee { JobId = "screenwriter", Speed = 1000, Fatigue = 2000 };
        Assert.Equal(50, Capacity.WeeklyOutput(employee, Balance())); // 疲劳超出曲线上端 → 500‰
    }

    [Fact]
    public void WeeklyOutput_UnknownJob_Throws()
    {
        // 不能静默返回 0：未知职种直接抛异常（校验器应保证不发生，此为运行时兜底）。
        var employee = new Employee { JobId = "ninja", Speed = 1000 };
        Assert.Throws<InvalidOperationException>(() => Capacity.WeeklyOutput(employee, Balance()));
    }

    [Fact]
    public void WeeklyOutput_OvertimeMultiplies()
    {
        var employee = new Employee { JobId = "screenwriter", Speed = 1000, Fatigue = 0 };
        Assert.Equal(140, Capacity.WeeklyOutput(employee, Balance(), isOvertime: true)); // 100 × 1400‰
    }

    [Fact]
    public void WeeklyOutput_TinyBaseCanFloorToZero()
    {
        // 见习生基础产能 1、速度 500‰ → 1 × 600 × 1000 / 1000000 = 0.6 → 取整 0（Exhausted 堵塞的来源）。
        var balance = Balance();
        balance.BaseWeeklyCapacity["trainee"] = 1;
        var employee = new Employee { JobId = "trainee", Speed = 500, Fatigue = 0 };
        Assert.Equal(0, Capacity.WeeklyOutput(employee, balance));
    }
}
