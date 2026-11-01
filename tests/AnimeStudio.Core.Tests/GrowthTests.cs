using System;
using System.Linq;
using AnimeStudio.Core.Data;
using AnimeStudio.Core.Model;
using AnimeStudio.Core.Sim;
using Xunit;

namespace AnimeStudio.Core.Tests;

/// <summary>
/// v0.24.1 成长与培养室：边干边学（只在干活时、越接近上限越慢、不超过天赋上限、70 封顶）、带教、闲着不涨；
/// 70 以上只靠好作品；培养室（不进排班、更快、讲师决定上限、结业回原团队、只发津贴）；衰退与进修；转职；练出来要加薪。
/// </summary>
public class GrowthTests
{
    /// <summary>v0.40：培养室归人力部管的规则在 CoverageTests 里测，这里不看解锁（培养室照旧独立）。</summary>
    private static GameState Mid(ulong seed = 1)
    {
        GameState s = NewGame.Create(TestEnv.LoadWithTestIncidents(), seed, 2003, StartType.Mid);
        s.IgnorePackageUnlocks = true;
        return s;
    }

    private static void Run(GameState s, Simulation sim, int weeks)
    {
        for (int i = 0; i < weeks; i++)
        {
            try
            {
                sim.AdvanceWeek();
            }
            catch (InvalidOperationException) when (s.PendingDecisions.Count > 0)
            {
            }

            while (s.PendingDecisions.Count > 0)
            {
                sim.ApplyCommand(new ResolveDeadlineCommand { DecisionId = s.PendingDecisions[0].Id, Option = DropOption.Delay });
            }

            s.PendingEvents.Clear();
        }
    }

    [Fact]
    public void LearningByDoing_GrowsWorkers_NeverPastPotentialOrCap()
    {
        GameState s = Mid();
        AnimeWork w = ScenarioSetup.CreateSeason(s, "成长", ScenarioSetup.MidPreweeks, ScenarioSetup.ThoughtfulSeason);
        ScenarioSetup.ApplyMidStudioOutsourcing(s, w);
        Employee rookie = s.Employees.First(e => e.Name == "中村"); // 动画 38，天赋 74
        int before = rookie.Skills.Animation;
        var sim = new Simulation(s);
        Run(s, sim, 48);

        Assert.InRange(rookie.Skills.Animation - before, 3, 9); // 一年 +6 左右
        Assert.All(s.Employees, e => Assert.False(BatchSimulation.OverPotential(e)));
    }

    [Fact]
    public void Gain_SlowsNearPotential_StopsAtCap()
    {
        GameState s = Mid();
        TalentBalanceDef t = s.Data.Balance.Talent;
        var e = ScenarioSetup.CreateEmployee(s, 0, "x", "inbetweener");
        e.Skills.Animation = 40;
        e.Potential.Animation = 80;
        int far = GrowthSystem.Gain(s, e, Dimensions.Animation, 5000, int.MaxValue);
        Assert.True(far >= 3);

        var near = ScenarioSetup.CreateEmployee(s, 0, "y", "inbetweener");
        near.Skills.Animation = 40;
        near.Potential.Animation = 42; // 离上限 2 → 所需经验翻倍
        int slow = GrowthSystem.Gain(s, near, Dimensions.Animation, 5000, int.MaxValue);
        Assert.True(slow < far && near.Skills.Animation <= 42);

        // v0.40 取消 70 封顶：70 以上照样涨，但每点比 40 时贵得多（growthCost 曲线）。
        var high = ScenarioSetup.CreateEmployee(s, 0, "z", "key-animator");
        high.Skills.Animation = 70;
        high.Potential.Animation = 90;
        int above = GrowthSystem.Gain(s, high, Dimensions.Animation, 5000, int.MaxValue);
        Assert.True(above >= 1 && above < far, $"70 起 5000 经验涨 {above}，40 起涨 {far}");
        Assert.True(t.GrowthCost.Count > 0);
    }

    [Fact]
    public void Mentor_SpeedsUp_StrongerTeammate()
    {
        GameState s = Mid();
        Employee rookie = s.Employees.First(e => e.Name == "中村");
        Assert.Equal(s.Data.Balance.Talent.MentorFactor, GrowthSystem.MentorFactor(s, rookie, Dimensions.Animation)); // 小林 64 比他高 26

        Employee kobayashi = s.Employees.First(e => e.Name == "小林");
        kobayashi.Traits.Add("mentor");
        new SetTeamLeaderCommand { TeamId = 1, EmployeeId = kobayashi.Id }.Apply(s);
        Assert.Equal(s.Data.Balance.Talent.MentorTraitFactor, GrowthSystem.MentorFactor(s, rookie, Dimensions.Animation));
        Assert.Equal(1000, GrowthSystem.MentorFactor(s, kobayashi, Dimensions.Animation)); // 自己最强，没人带
    }

    [Fact]
    public void NoWork_NoGrowth()
    {
        GameState s = Mid(); // 没有作品
        var before = s.Employees.ToDictionary(e => e.Id, e => e.Skills.Top());
        Run(s, new Simulation(s), 20);
        Assert.All(s.Employees, e => Assert.Equal(before[e.Id], e.Skills.Top()));
    }

    [Fact]
    public void TrainingRoom_TiersBuyTime_NoLecturer_GraduatesHome()
    {
        // v0.27.4：没有讲师；档次 = 学费 + 经验倍率 + 周数，越贵练得越快。
        GameState s = Mid(2);
        TalentBalanceDef t = s.Data.Balance.Talent;
        long funds = s.Funds;
        new CreateDepartmentCommand { DepartmentTypeId = "training-room", TeamName = "培养室", RoomCapacity = 5 }.Apply(s);
        Assert.Equal(funds - 300, s.Funds); // 建造费
        Team room = s.Teams.Last();
        Assert.Equal(Dimensions.Animation, room.Course);
        Assert.Same(t.TrainingTiers[0], GrowthSystem.TierOf(s, room)); // 默认第一档

        Employee trainee = s.Employees.First(e => e.Name == "中村");
        new MoveEmployeeToTeamCommand { EmployeeId = trainee.Id, TeamId = room.Id }.Apply(s);
        new SetTeamLeaderCommand { TeamId = room.Id, EmployeeId = trainee.Id }.Apply(s);
        Assert.Equal(1, trainee.TrainingFrom);
        Assert.True(GrowthSystem.IsTrainee(s, trainee)); // 班长也是学员

        int before = trainee.Skills.Animation;
        var sim = new Simulation(s);
        Run(s, sim, GrowthSystem.TrainingWeeks(s, room) - 1);
        Assert.Equal(room.Id, trainee.TeamId);
        sim.AdvanceWeek();
        Assert.Contains(s.PendingEvents.OfType<TrainingFinishedEvent>(), e => e.EmployeeId == trainee.Id && e.Before == before);
        s.PendingEvents.Clear();
        Assert.Equal(1, trainee.TeamId); // 结业回原团队
        Assert.True(trainee.Loyalty >= 500 + t.TrainingLoyalty);
        int basicGain = trainee.Skills.Animation - before;
        Assert.True(basicGain >= 3, $"基础班 {before} → {trainee.Skills.Animation}，应快于边干边学（一年 +6）");

        // 同一个人从同样起点上名师班：练得更多。
        GameState m = Mid(2);
        new CreateDepartmentCommand { DepartmentTypeId = "training-room", TeamName = "培养室", RoomCapacity = 5 }.Apply(m);
        Team room2 = m.Teams.Last();
        new SetCourseTierCommand { TeamId = room2.Id, Tier = t.TrainingTiers.Last().Id }.Apply(m);
        Employee again = m.Employees.First(e => e.Name == "中村");
        new MoveEmployeeToTeamCommand { EmployeeId = again.Id, TeamId = room2.Id }.Apply(m);
        Run(m, new Simulation(m), GrowthSystem.TrainingWeeks(m, room2) - 1);
        Assert.True(again.Skills.Animation - before > basicGain, $"名师班 {before} → {again.Skills.Animation}，基础班 +{basicGain}");
        Assert.True(again.Skills.Animation <= again.Potential.Animation);
    }

    [Fact]
    public void TrainingRoom_GrowsPast70_UpToPotential()
    {
        GameState s = Mid(2);
        new CreateDepartmentCommand { DepartmentTypeId = "training-room", TeamName = "培养室", RoomCapacity = 5 }.Apply(s);
        Team room = s.Teams.Last();
        Employee vet = s.Employees.First(e => e.Name == "小林");
        vet.Skills.Set(Dimensions.Animation, 70);
        vet.Potential.Set(Dimensions.Animation, 73);
        new MoveEmployeeToTeamCommand { EmployeeId = vet.Id, TeamId = room.Id }.Apply(s);
        for (int i = 0; i < 40; i++)
        {
            GrowthSystem.Gain(s, vet, Dimensions.Animation, 100_000, int.MaxValue);
        }

        Assert.Equal(73, vet.Skills.Animation); // 到天赋上限为止
    }

    [Fact]
    public void TrainingRoom_TraineeIsPaidStipend_AndSkipsPipeline()
    {
        GameState s = Mid(3);
        new CreateDepartmentCommand { DepartmentTypeId = "training-room", TeamName = "培养室", RoomCapacity = 5 }.Apply(s);
        Team room = s.Teams.Last();
        Employee trainee = s.Employees.First(e => e.Name == "中村");
        new MoveEmployeeToTeamCommand { EmployeeId = trainee.Id, TeamId = room.Id }.Apply(s);
        AnimeWork w = ScenarioSetup.CreateSeason(s, "x", 4, ScenarioSetup.ThoughtfulSeason);
        var sim = new Simulation(s);
        Run(s, sim, 8);
        Assert.DoesNotContain(w.Episodes.SelectMany(e => e.Processes).SelectMany(p => p.Contributions), c => c.EmployeeId == trainee.Id);

        long full = s.Employees.Sum(e => (long)e.WeeklySalary);
        s.PendingEvents.Clear();
        sim.AdvanceWeek();
        WeeklyFinanceEvent fin = s.PendingEvents.OfType<WeeklyFinanceEvent>().First();
        Assert.Equal(full - trainee.WeeklySalary + trainee.WeeklySalary * s.Data.Balance.Talent.TrainingPay / 1000
            + GrowthSystem.TrainingFee(s, trainee), fin.Salaries); // v0.27.4：另交学费
        Assert.True(GrowthSystem.TrainingFee(s, trainee) > 0);
    }

    [Fact]
    public void GoodWorks_GiveExtraPoint()
    {
        GameState s = Mid();
        AnimeWork w = ScenarioSetup.CreateSeason(s, "x", 4, ScenarioSetup.ThoughtfulSeason);
        Employee vet = s.Employees.First(e => e.Name == "小林");
        vet.Skills.Animation = 74;
        vet.Potential.Animation = 80;
        w.Episodes[0].Processes.First(p => p.ProcessId == "animation").Contributions.Add(new Contribution { EmployeeId = vet.Id, Points = 100 });

        w.Evaluation = s.Data.Balance.Talent.WorkBonusEvaluation - 1;
        GrowthSystem.OnWorkEvaluated(s, w);
        Assert.Equal(74, vet.Skills.Animation);

        w.Evaluation = s.Data.Balance.Talent.WorkBonusEvaluation;
        GrowthSystem.OnWorkEvaluated(s, w);
        Assert.Equal(75, vet.Skills.Animation);

        vet.Skills.Animation = 80;
        GrowthSystem.OnWorkEvaluated(s, w);
        Assert.Equal(80, vet.Skills.Animation); // 到天赋上限了

        vet.Skills.Animation = 40; // v0.40：70 以下也加（额外加速，不再是 70 以上的唯一途径）
        GrowthSystem.OnWorkEvaluated(s, w);
        Assert.Equal(41, vet.Skills.Animation);
    }

    [Fact]
    public void Decline_AfterLongCareer_RefresherShields()
    {
        GameState s = Mid();
        TalentBalanceDef t = s.Data.Balance.Talent;
        Employee old = s.Employees.First(e => e.Name == "铃木");
        Employee shielded = s.Employees.First(e => e.Name == "宫森");
        old.CareerStartYear = s.StartYear - t.DeclineYears;
        shielded.CareerStartYear = s.StartYear - t.DeclineYears;
        shielded.DeclineShield = 1;
        int a = old.Skills.Direction;
        int b = shielded.Skills.Script;
        int pa = old.Potential.Direction;
        Run(s, new Simulation(s), GameClock.WeeksPerYear);
        Assert.Equal(a - 1, old.Skills.Direction);
        Assert.Equal(pa - 1, old.Potential.Direction); // 上限一起降，练不回来
        Assert.Equal(b, shielded.Skills.Script);
        Assert.Equal(0, shielded.DeclineShield);
    }

    [Fact]
    public void Refresher_BuildsShield_ForVeterans()
    {
        GameState s = Mid();
        TalentBalanceDef t = s.Data.Balance.Talent;
        new CreateDepartmentCommand { DepartmentTypeId = "training-room", TeamName = "培养室", RoomCapacity = 5 }.Apply(s);
        Team room = s.Teams.Last();
        new SetCourseCommand { TeamId = room.Id, Course = GrowthSystem.Refresher }.Apply(s);
        Employee vet = s.Employees.First(e => e.Name == "铃木");
        vet.CareerStartYear = s.StartYear - t.RefresherYears;
        new MoveEmployeeToTeamCommand { EmployeeId = vet.Id, TeamId = room.Id }.Apply(s);
        Run(s, new Simulation(s), t.RefresherWeeks);
        Assert.Equal(1, vet.DeclineShield);
    }

    [Fact]
    public void JobChange_NeedsThreshold_SalaryNeverDrops()
    {
        GameState s = Mid();
        Employee e = s.Employees.First(x => x.Name == "山本"); // 动画师 52
        Assert.Contains("还不到", GrowthSystem.ValidateJobChange(s, e.Id, "key-animator"));
        Assert.NotNull(GrowthSystem.ValidateJobChange(s, e.Id, "director")); // 没有这条路线
        e.Skills.Animation = 60;
        int salary = e.WeeklySalary;
        new ChangeJobCommand { EmployeeId = e.Id, JobId = "key-animator" }.Apply(s);
        Assert.Equal("key-animator", e.JobId);
        Assert.True(e.WeeklySalary >= salary);
        Assert.Equal(60, e.SalarySkill);
    }

    [Fact]
    public void Growth_TriggersRaiseDemand()
    {
        GameState s = Mid();
        Employee e = s.Employees.First(x => x.Name == "中村");
        e.Skills.Animation = e.SalarySkill + s.Data.Balance.Talent.RaiseGap;
        var sim = new Simulation(s);
        bool asked = false;
        for (int i = 0; i < 4 && !asked; i++)
        {
            sim.AdvanceWeek();
            asked = s.PendingIncidents.Exists(p => p.IncidentId == "test:growth_raise" && p.EmployeeId == e.Id);
            s.PendingEvents.Clear();
        }

        Assert.True(asked);
    }
}
