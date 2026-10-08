using System;
using AnimeStudio.Core.Common;
using AnimeStudio.Core.Data;
using AnimeStudio.Core.Model;

namespace AnimeStudio.Core.Sim;

/// <summary>
/// 年度定期涨薪（v0.27，全程整数，不消耗随机流）：跨年后的第一周，所有在职员工周薪 + annualRaisePermille‰。
/// 周薪是整数万，涨幅的零头（千分之一万）记在 Employee.RaiseCarry，攒满 1 万才真涨——低薪员工几年涨 1 万，和现实的 1～3% 一致。
/// 大幅涨薪留给事件（要求加薪，不频繁）、转职和人才市场，这里只保证「工资不会一辈子不动」。
/// </summary>
public static class SalarySystem
{
    /// <summary>AdvanceWeek（发工资之前）：这一周和上一周不在同一年 → 涨薪。</summary>
    public static void RunWeek(GameState state)
    {
        int permille = Math.Min(1000, state.Data.Balance.Talent.AnnualRaisePermille); // 一年最多翻倍（数据写错时兜底）
        if (permille <= 0 || state.WeekIndex <= 1)
        {
            return;
        }

        int year = GameClock.GetDate(state.WeekIndex, state.StartYear).Year;
        if (GameClock.GetDate(state.WeekIndex - 1, state.StartYear).Year != year)
        {
            Raise(state, year, permille);
        }
    }

    /// <summary>给所有在职员工涨一次 permille‰（零头进 RaiseCarry），发一条 AnnualRaiseEvent。</summary>
    public static void Raise(GameState state, int year, int permille)
    {
        int raised = 0;
        long total = 0;
        foreach (Employee e in state.Employees)
        {
            if (e.WeeklySalary <= 0)
            {
                continue; // 还没定薪的第一次发薪时按市价补定，不在这里涨
            }

            long carry = e.RaiseCarry + (long)e.WeeklySalary * permille;
            int delta = (int)(carry / 1000);
            e.RaiseCarry = (int)(carry % 1000);
            if (delta > 0)
            {
                e.WeeklySalary += delta;
                raised++;
                total += delta;
            }
        }

        state.PendingEvents.Add(new AnnualRaiseEvent(state.WeekIndex, year, permille, raised, total));
    }
}

/// <summary>年度定期涨薪（v0.27）：这一年涨了几个人、周薪合计多付多少。</summary>
public sealed class AnnualRaiseEvent : GameEvent
{
    public int Year { get; }

    public int Permille { get; }

    public int Employees { get; }

    /// <summary>周薪合计增加（万 / 周）。</summary>
    public long WeeklyTotal { get; }

    public AnnualRaiseEvent(int weekIndex, int year, int permille, int employees, long weeklyTotal)
        : base(weekIndex)
    {
        Year = year;
        Permille = permille;
        Employees = employees;
        WeeklyTotal = weeklyTotal;
    }

    public override string ToString() => $"{Year} 年定期涨薪 {Permille / 10}.{Permille % 10}%：{Employees} 人，周薪合计 +{WeeklyTotal}";
}
