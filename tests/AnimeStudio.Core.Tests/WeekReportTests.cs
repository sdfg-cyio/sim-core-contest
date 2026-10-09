using System.Collections.Generic;
using System.Linq;
using AnimeStudio.Core.Model;
using AnimeStudio.Core.Sim;
using Newtonsoft.Json;
using Xunit;

namespace AnimeStudio.Core.Tests;

/// <summary>
/// v0.27 本周报告（表现层只读）：点数守恒、资金守恒、在岗状态、播出标志；不进存档、不影响模拟结果。
/// </summary>
public class WeekReportTests
{
    private static (GameState, Simulation, AnimeWork) Season(ulong seed = 7UL)
    {
        var s = new GameState(2003, seed, TestEnv.LoadRealData());
        ScenarioSetup.AddStandardTeam(s);
        AnimeWork work = ScenarioSetup.CreateSeason(s, "报告测试", 10);
        return (s, new Simulation(s), work);
    }

    /// <summary>一直推进到作品全部播完（落下一律延期），每周回调一次。</summary>
    private static void RunAll(GameState s, Simulation sim, AnimeWork work, System.Action<WeekReport> onWeek)
    {
        for (int i = 0; i < 120 && work.Episodes.Exists(e => e.DeliveryStatus != DeliveryStatus.Aired); i++)
        {
            while (s.PendingDecisions.Count > 0)
            {
                PendingDecision d = s.PendingDecisions[0];
                sim.ApplyCommand(new ResolveDeadlineCommand { DecisionId = d.Id, Option = DropOption.Delay });
            }

            sim.AdvanceWeek();
            onWeek(s.LastWeekReport!);
        }
    }

    [Fact]
    public void Airings_FlagFirstAndFinal_StaffPointsConsistent()
    {
        (GameState s, Simulation sim, AnimeWork work) = Season();
        Assert.Null(s.LastWeekReport);
        var airings = new List<AiringReport>();
        RunAll(s, sim, work, report =>
        {
            Assert.Equal(s.WeekIndex, report.WeekIndex);
            Assert.Equal(s.Employees.Count, report.Staff.Count);
            Assert.Equal(s.Teams.Count, report.Rooms.Count);
            foreach (StaffWeek staff in report.Staff)
            {
                foreach (ProcessPoints p in staff.Points)
                {
                    Assert.True(p.Points > 0);
                    Assert.InRange(p.OvertimePoints, 0, p.Points);
                }

                if (staff.Points.Count > 0)
                {
                    Assert.Equal(Presence.Working, staff.Presence); // 出了点数就是在岗
                }
            }

            airings.AddRange(report.Airings);
        });

        Assert.Equal(work.Episodes.Count, airings.Count);
        Assert.Contains(airings, a => a.Flags.HasFlag(AiringFlags.First) && a.EpisodeNo == 1);
        Assert.Single(airings, a => a.Flags.HasFlag(AiringFlags.Final));
        Assert.Equal(airings.Last().EpisodeId, airings.Single(a => a.Flags.HasFlag(AiringFlags.Final)).EpisodeId);
        Assert.All(airings, a => Assert.InRange(a.Evaluation, 0, 100));
    }

    [Fact]
    public void Points_SumToCumulativeContributions()
    {
        (GameState s, Simulation sim, AnimeWork work) = Season();
        long reported = 0;
        RunAll(s, sim, work, report => reported += report.Staff.Sum(x => x.Points.Sum(p => (long)p.Points)));
        long total = work.Episodes.Sum(e => e.Processes.Sum(p => p.Contributions.Where(c => !c.IsOutsourced).Sum(c => (long)c.Points)));
        Assert.Equal(total, reported);
    }

    [Fact]
    public void Finance_SumsToFundsChange()
    {
        (GameState s, Simulation sim, AnimeWork work) = Season();
        long before = s.Funds;
        RunAll(s, sim, work, report =>
        {
            long sum = report.Finance.Sum(f => f.Amount);
            Assert.Equal(s.Funds - before, sum);
            Assert.Contains(report.Finance, f => f.Kind == FinanceKinds.Salary && f.Amount < 0);
            before = s.Funds;
        });
    }

    [Fact]
    public void Presence_ReflectsLeaveAndOvertime()
    {
        (GameState s, Simulation sim, AnimeWork work) = Season();
        Employee resting = s.Employees[0];
        Employee crunching = s.Employees[1];
        resting.LeaveWeeks = 3;
        crunching.IsOvertime = true;
        crunching.Fatigue = 0;
        sim.AdvanceWeek();
        WeekReport report = s.LastWeekReport!;

        StaffWeek rest = report.Staff.Single(x => x.EmployeeId == resting.Id);
        Assert.Equal(Presence.Leave, rest.Presence);
        Assert.Empty(rest.Points);

        StaffWeek crunch = report.Staff.Single(x => x.EmployeeId == crunching.Id);
        Assert.True(crunch.Overtime);
        Assert.True(crunch.Causes.HasFlag(CapacityCause.Overtime));
        if (crunch.Points.Count > 0)
        {
            Assert.All(crunch.Points, p => Assert.True(p.OvertimePoints > 0));
            Assert.True(crunch.CapacityPermille > 1000 * crunch.FatiguePermille / 1000 * crunch.MoralePermille / 1000);
        }
    }

    /// <summary>报告只读：有没有人看报告，模拟结果逐字节相同；也不进存档。</summary>
    [Fact]
    public void Report_DoesNotAffectSimulation_NorSave()
    {
        (GameState a, Simulation simA, AnimeWork workA) = Season(11UL);
        (GameState b, Simulation simB, AnimeWork workB) = Season(11UL);
        RunAll(a, simA, workA, _ => { });
        RunAll(b, simB, workB, r => _ = JsonConvert.SerializeObject(r)); // 读一遍报告（序列化遍历全部字段）
        string json = JsonConvert.SerializeObject(a.Capture());
        Assert.Equal(json, JsonConvert.SerializeObject(b.Capture()));
        Assert.DoesNotContain("LastWeekReport", json);

        GameState loaded = GameState.Restore(JsonConvert.DeserializeObject<GameSnapshot>(json)!, a.Data);
        Assert.Null(loaded.LastWeekReport);
    }
}
