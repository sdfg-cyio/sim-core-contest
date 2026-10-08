using System.Linq;
using AnimeStudio.Core.Common;
using AnimeStudio.Core.Model;
using AnimeStudio.Core.Sim;
using Xunit;

namespace AnimeStudio.Core.Tests;

/// <summary>v0.27 年度定期涨薪：只在跨年第一周涨 annualRaisePermille‰，零头攒着，满 1 万才涨。</summary>
public class SalaryTests
{
    private static GameState Fresh()
    {
        var s = new GameState(2003, 3UL, TestEnv.LoadRealData());
        ScenarioSetup.AddStandardTeam(s);
        foreach (Employee e in s.Employees)
        {
            e.WeeklySalary = EconomySystem.MarketSalary(s, e);
        }

        return s;
    }

    [Fact]
    public void Raise_AccumulatesCarry_UntilOneMan()
    {
        GameState s = Fresh();
        int permille = s.Data.Balance.Talent.AnnualRaisePermille;
        Assert.True(permille > 0);
        Employee e = s.Employees[0];
        e.WeeklySalary = 10;
        e.RaiseCarry = 0;

        long carry = 0;
        int salary = 10;
        for (int year = 0; year < 6; year++)
        {
            SalarySystem.Raise(s, 2004 + year, permille);
            carry += (long)salary * permille;
            salary += (int)(carry / 1000);
            carry %= 1000;
            Assert.Equal(salary, e.WeeklySalary);
            Assert.Equal(carry, e.RaiseCarry);
        }

        Assert.InRange(e.WeeklySalary, 11, 16); // 6 年涨了，但只是一点点
        Assert.Equal(6, s.PendingEvents.OfType<AnnualRaiseEvent>().Count());
    }

    /// <summary>真推进：一年里只在跨年那一周涨一次；当周就按新周薪发工资。</summary>
    [Fact]
    public void Raise_HappensOncePerYear_AtYearStart()
    {
        GameState s = Fresh();
        foreach (Employee e in s.Employees)
        {
            e.RaiseCarry = 999; // 零头差 1 就满：跨年时人人都 +1 以上
        }

        int[] before = s.Employees.Select(x => x.WeeklySalary).ToArray();
        var sim = new Simulation(s);
        int raiseWeek = -1;
        for (int i = 0; i < 60 && raiseWeek < 0; i++)
        {
            sim.AdvanceWeek();
            if (s.PendingEvents.OfType<AnnualRaiseEvent>().Any())
            {
                raiseWeek = s.WeekIndex;
            }
        }

        Assert.True(raiseWeek > 1);
        Assert.NotEqual(GameClock.GetDate(raiseWeek - 1, s.StartYear).Year, GameClock.GetDate(raiseWeek, s.StartYear).Year);
        int[] after = s.Employees.Select(x => x.WeeklySalary).ToArray();
        Assert.All(after.Zip(before), p => Assert.True(p.First > p.Second));

        for (int i = 0; i < 20; i++)
        {
            sim.AdvanceWeek(); // 同一年的后面几周不再涨
        }

        Assert.Equal(after, s.Employees.Select(x => x.WeeklySalary).ToArray());
        Assert.Single(s.PendingEvents.OfType<AnnualRaiseEvent>());
    }

    [Fact]
    public void Raise_Disabled_WhenZero()
    {
        GameState s = Fresh();
        s.Data.Balance.Talent.AnnualRaisePermille = 0;
        int[] before = s.Employees.Select(x => x.WeeklySalary).ToArray();
        var sim = new Simulation(s);
        for (int i = 0; i < 60; i++)
        {
            sim.AdvanceWeek();
        }

        Assert.Equal(before, s.Employees.Select(x => x.WeeklySalary).ToArray());
        Assert.Empty(s.PendingEvents.OfType<AnnualRaiseEvent>());
    }
}
