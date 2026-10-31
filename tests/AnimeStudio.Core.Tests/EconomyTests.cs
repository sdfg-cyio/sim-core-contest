using System;
using System.Collections.Generic;
using System.Linq;
using AnimeStudio.Core.Data;
using AnimeStudio.Core.Model;
using AnimeStudio.Core.Sim;
using Xunit;

namespace AnimeStudio.Core.Tests;

/// <summary>
/// v0.9 验收：人越多开销越大；标准团队小赚，最小团队与全程加班亏钱；好评价能回本；
/// 存稿多的话由自动精修加分且有上限（v0.31 替代余裕打磨）；士气影响产能；涨薪事件的选择会影响后续挖角。
/// </summary>
public class EconomyTests
{
    private const ulong Seed = 20260926UL;

    [Fact]
    public void Salary_ScalesWithSkill_AndIsFixedAtHire()
    {
        GameState state = NewState();
        Employee normal = ScenarioSetup.CreateEmployee(state, 1, "普通", "key-animator");
        Employee ace = ScenarioSetup.CreateEmployee(state, 2, "王牌", "key-animator");
        ace.Skills.Set(Dimensions.Animation, 90);
        state.AddEmployee(normal);
        state.AddEmployee(ace);

        Assert.Equal(8, normal.WeeklySalary);
        Assert.True(ace.WeeklySalary >= normal.WeeklySalary * 2, $"技能 90 应至少是 60 的两倍：{ace.WeeklySalary}");

        ace.Skills.Set(Dimensions.Animation, 40);
        new Simulation(state).AdvanceWeek();
        Assert.True(ace.WeeklySalary >= 16, "技能下降不自动降薪，工资只随事件变化");
    }

    [Fact]
    public void WeeklyPayroll_IsChargedToActiveWork_OvertimeCostsMore_IdleTeamIsOverhead()
    {
        GameState state = NewState();
        ScenarioSetup.AddMinimumTeam(state);
        long payroll = 0;
        foreach (Employee e in state.Employees)
        {
            payroll += e.WeeklySalary;
        }

        long rent = state.Teams[0].RoomCapacity * state.Data.Balance.RentPerSeat;
        var sim = new Simulation(state);

        // 没有作品：全部计入工作室开销。
        sim.AdvanceWeek();
        WeeklyFinanceEvent idle = Finance(state);
        Assert.Equal(payroll, idle.Salaries);
        Assert.Equal(payroll + rent, idle.StudioOverhead);
        Assert.Equal(3000 - payroll - rent, state.Funds);

        // 有作品：计入作品成本；加班那周工资 ×1.25。
        AnimeWork work = ScenarioSetup.CreateSeason(state, "记账", 12);
        state.Employees[0].IsOvertime = true;
        int overtimePay = state.Employees[0].WeeklySalary * 1250 / 1000;
        state.PendingEvents.Clear();
        sim.AdvanceWeek();
        WeeklyFinanceEvent active = Finance(state);
        Assert.Equal(payroll - state.Employees[0].WeeklySalary + overtimePay, active.Salaries);
        Assert.Equal(0, active.StudioOverhead);
        Assert.Equal(active.Salaries + rent, work.Cost);
    }

    [Fact]
    public void LicenseFee_FollowsEpisodeQuality_RecapEarnsNothing()
    {
        GameState state = NewState();
        AnimeWork work = ProductionSetup.CreateWork(state, "授权", 0, EpisodeTypeIds.Daily, EpisodeTypeIds.Daily);
        Episode low = work.Episodes[0];
        Episode high = work.Episodes[1];
        low.OverallQuality = 15;
        high.OverallQuality = 80;

        EconomySystem.OnEpisodeAired(state, work, low);
        long lowFee = work.Revenue;
        EconomySystem.OnEpisodeAired(state, work, high);
        long highFee = work.Revenue - lowFee;
        EconomySystem.OnEpisodeAired(state, work, high); // 只结算一次

        Assert.True(highFee > lowFee * 2, $"{lowFee} vs {highFee}");
        Assert.Equal(lowFee + highFee, work.Revenue);
        Assert.Equal(2 * 30, work.Cost); // 每话配音外包 30

        Episode recap = ProductionSetup.CreateCompletedEpisode(state, state.Data.GetEpisodeType(EpisodeTypeIds.Recap)!, 0);
        long before = work.Revenue;
        EconomySystem.OnEpisodeAired(state, work, recap);
        Assert.Equal(before, work.Revenue);
    }

    [Fact]
    public void CompletionRevenue_IsPaidInInstallments_AndScalesWithEvaluation()
    {
        (GameState state, AnimeWork work) = RunStandardSeason(null);
        Assert.True(work.CompletionRevenueTotal > 0);
        var sim = new Simulation(state);
        int weeks = state.Data.Balance.CompletionRevenueWeeks;
        for (int i = 0; i < weeks + 2; i++)
        {
            sim.AdvanceWeek();
        }

        Assert.Equal(work.CompletionRevenueTotal, work.CompletionRevenuePaid);
        Assert.Equal(0, work.CompletionWeeksLeft);

        // v0.20：完结收益按核心粉丝（最终观众 × 评价曲线），同样的观众，评价高的远多。
        var bad = new AnimeWork { Evaluation = 30, Viewers = 300000 };
        var good = new AnimeWork { Evaluation = 80, Viewers = 300000 };
        EconomySystem.OnWorkEvaluated(state, bad);
        EconomySystem.OnWorkEvaluated(state, good);
        Assert.True(good.CompletionRevenueTotal > bad.CompletionRevenueTotal * 3);
    }

    [Fact]
    public void Anchors_StandardTeamProfits_MinimumTeamAndFullOvertimeLose()
    {
        (_, AnimeWork standard) = RunStandardSeason(null);
        (_, AnimeWork overtime) = RunStandardSeason(s => s.Employees.ForEach(e => e.IsOvertime = true));
        (_, AnimeWork minimum) = RunSeason(ScenarioSetup.AddMinimumTeam, 12, null);

        Assert.True(EconomySystem.ProjectedProfit(standard) > -600, $"v0.19 临时经济：标准团队（C）应接近持平：{EconomySystem.ProjectedProfit(standard)}");
        Assert.True(EconomySystem.ProjectedProfit(minimum) < 0, $"最小团队做不完应亏钱：{EconomySystem.ProjectedProfit(minimum)}");
        Assert.True(EconomySystem.ProjectedProfit(overtime) < EconomySystem.ProjectedProfit(standard), "全程加班不划算");
    }

    [Fact]
    public void Forecast_ReportsCostAndProfit_MatchingActualRun()
    {
        GameState state = NewState();
        ScenarioSetup.AddStandardTeam(state);
        AnimeWork work = ScenarioSetup.CreateSeason(state, "预测", ScenarioSetup.StandardPreweeks);

        ScheduleForecast forecast = ForecastSystem.Run(state, work.Id);
        RunToEnd(state, work, null);

        Assert.Equal(forecast.Cost, work.Cost);
        Assert.Equal(forecast.ProjectedProfit, EconomySystem.ProjectedProfit(work));
        Assert.True(forecast.LowestFunds > 0);
    }

    [Fact]
    public void FundsNegative_IsReported_AndGameContinues()
    {
        GameState state = NewState();
        ScenarioSetup.AddStandardTeam(state);
        var sim = new Simulation(state);
        var negatives = new List<FundsNegativeEvent>();
        for (int i = 0; i < 40; i++)
        {
            sim.AdvanceWeek();
            negatives.AddRange(state.PendingEvents.FindAll(e => e is FundsNegativeEvent).ConvertAll(e => (FundsNegativeEvent)e));
            state.PendingEvents.Clear();
        }

        Assert.True(state.Funds < 0);
        FundsNegativeEvent first = Assert.Single(negatives); // 只在跌破的那一周报一次
        Assert.True(first.Funds < 0);
        Assert.Equal(40, state.WeekIndex);
    }

    [Fact]
    public void AutoPolish_RaisesQualityOfEarlyFinishedEpisodes_Slightly()
    {
        // v0.31 自动精修替代余裕打磨：做完、没交片的话，闲着的人打磨；效率低、有上限。
        (_, AnimeWork polished) = RunStandardSeason(null);
        GameData noPolish = TestEnv.LoadRealData();
        noPolish.Balance.Score.AutoPolishEfficiency = 0;
        (_, AnimeWork plain) = RunSeason(ScenarioSetup.AddStandardTeam, ScenarioSetup.StandardPreweeks, null, noPolish);

        bool anyHigher = false;
        foreach (Episode a in polished.Episodes.Where(e => e.Quality.Count > 0))
        {
            Episode b = plain.Episodes.First(e => e.EpisodeNo == a.EpisodeNo);
            Assert.True(a.OverallQuality - b.OverallQuality <= 8, $"第 {a.EpisodeNo} 话精修加太多：{b.OverallQuality} → {a.OverallQuality}");
            if (a.ForcedDelivery)
            {
                Assert.All(a.Processes, p => Assert.Equal(0, p.PolishScore)); // 没做完的话没有余裕
            }

            anyHigher |= a.OverallQuality > b.OverallQuality;
        }

        Assert.True(anyHigher);
        Assert.True(polished.Evaluation >= plain.Evaluation);
    }

    [Fact]
    public void LowMorale_ReducesCapacity()
    {
        GameState state = NewState();
        Employee e = ScenarioSetup.CreateEmployee(state, 1, "画师", "key-animator");
        int normal = Capacity.WeeklyOutput(e, state.Data.Balance);
        e.Morale = 20;
        int low = Capacity.WeeklyOutput(e, state.Data.Balance);
        e.Morale = 90;
        int high = Capacity.WeeklyOutput(e, state.Data.Balance);

        Assert.Equal(100, normal);
        Assert.True(low < normal && high > normal, $"{low} / {normal} / {high}");
    }

    [Fact]
    public void SalaryDemand_Accept_RaisesPay_Refuse_LeadsToTraceablePoaching()
    {
        (GameState accepted, AnimeWork _) = RunStandardSeason(null, "accept");
        PendingIncident accept = accepted.IncidentLog.Find(i => i.IncidentId == "test:salary_demand")!;
        Assert.NotNull(accept);
        Assert.Equal("staffing", accept.Cause);
        Employee star = accepted.Employees.Find(e => e.Id == accept.EmployeeId)!;
        Assert.Equal(8, star.WeeklySalary); // 摄影·CG 7 万 × 1.2 = 8.4 → 8（v0.33 前是仕上 6 万 → 7）
        Assert.Equal(600, star.Loyalty);

        (GameState refused, AnimeWork _) = RunStandardSeason(null, "refuse");
        PendingIncident refuse = refused.IncidentLog.Find(i => i.IncidentId == "test:salary_demand")!;
        Employee angry = refused.Employees.Find(e => e.Id == refuse.EmployeeId)!;
        Assert.Equal(7, angry.WeeklySalary);
        Assert.Equal(500 - 150, angry.Loyalty);

        // 再被扣一次忠诚跌破 300 → 可能被挖角，追溯到拒绝涨薪那次选择之后的事件。
        angry.Loyalty = 290;
        var incidents = new IncidentSystem(refused);
        PendingIncident? poaching = null;
        for (int i = 0; i < 60 && poaching is null; i++)
        {
            incidents.RunWeek();
            poaching = refused.PendingIncidents.Find(p => p.IncidentId == "test:poaching_offer" && p.EmployeeId == angry.Id);
        }

        Assert.NotNull(poaching);
        Assert.Equal($"incident:{refuse.Id}", poaching!.Cause);
    }

    [Fact]
    public void SaveRoundTrip_KeepsFundsSalariesAndLedger()
    {
        (GameState state, AnimeWork work) = RunStandardSeason(null);
        GameState copy = ForecastSystem.Clone(state);

        Assert.Equal(state.Funds, copy.Funds);
        Assert.Equal(state.Employees[0].WeeklySalary, copy.Employees[0].WeeklySalary);
        Assert.Equal(work.Cost, copy.Works[0].Cost);
        Assert.Equal(work.CompletionWeeksLeft, copy.Works[0].CompletionWeeksLeft);
    }

    // ---- 工具 ----

    private static GameState NewState(GameData? data = null) => new(2003, Seed, data ?? TestEnv.LoadWithTestIncidents());

    private static WeeklyFinanceEvent Finance(GameState state) =>
        (WeeklyFinanceEvent)state.PendingEvents.Find(e => e is WeeklyFinanceEvent)!;

    private static (GameState, AnimeWork) RunStandardSeason(Action<GameState>? tweak, string? salaryChoice = null) =>
        RunSeason(ScenarioSetup.AddStandardTeam, ScenarioSetup.StandardPreweeks, tweak, null, salaryChoice);

    private static (GameState, AnimeWork) RunSeason(
        Action<GameState> team, int preweeks, Action<GameState>? tweak, GameData? data = null, string? salaryChoice = null)
    {
        GameState state = NewState(data);
        team(state);
        AnimeWork work = ScenarioSetup.CreateSeason(state, "经济", preweeks);
        tweak?.Invoke(state);
        RunToEnd(state, work, salaryChoice);
        return (state, work);
    }

    /// <summary>跑到作品评价；如果给了 salaryChoice，就在涨薪要求出现时立即这样处理。</summary>
    private static void RunToEnd(GameState state, AnimeWork work, string? salaryChoice)
    {
        var sim = new Simulation(state);
        for (int i = 0; i < 100 && !work.Evaluated; i++)
        {
            sim.AdvanceWeek();
            state.PendingEvents.Clear();
            while (state.PendingDecisions.Count > 0)
            {
                sim.ApplyCommand(new ResolveDeadlineCommand { DecisionId = state.PendingDecisions[0].Id, Option = DropOption.Delay });
            }
        }

        Assert.True(work.Evaluated);
        PendingIncident? demand = state.PendingIncidents.Find(p => p.IncidentId == "test:salary_demand");
        if (salaryChoice is not null && demand is not null)
        {
            sim.ApplyCommand(new ResolveIncidentCommand { IncidentId = demand.Id, ChoiceId = salaryChoice });
        }
    }
}
