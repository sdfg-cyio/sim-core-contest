using System.Linq;
using AnimeStudio.Core.Data;
using AnimeStudio.Core.Model;
using AnimeStudio.Core.Sim;
using Xunit;

namespace AnimeStudio.Core.Tests;

/// <summary>v0.40 质量部 + 人力部（新部门设计.md 第一～三节）：覆盖率条、五档、挂靠、猎头、培训并入人力部、潜力课、迁移。</summary>
public class CoverageTests
{
    private static GameState NewState() => new(2003, 42, TestEnv.LoadRealData());

    private static Employee Add(GameState state, int id, string job, int teamId, int skill = 50)
    {
        var e = new Employee { Id = id, Name = $"员工{id}", JobId = job, TeamId = teamId, Stability = 600, Loyalty = 500 };
        e.Skills.Set(TalentSystem.MainDimension(state, job), skill);
        e.Potential.Set(TalentSystem.MainDimension(state, job), 90);
        state.AddEmployee(e);
        return e;
    }

    /// <summary>检查（主管理、副研究）两项都设成 reading，读数正好 = reading。</summary>
    private static Employee Inspector(GameState state, int id, int teamId, int reading)
    {
        Employee e = Add(state, id, "inspector", teamId);
        e.Skills.Management = reading;
        e.Skills.Research = reading;
        return e;
    }

    private static Employee HrStaff(GameState state, int id, int teamId, int reading)
    {
        Employee e = Add(state, id, "hr", teamId);
        e.Skills.Social = reading;
        e.Skills.Management = reading;
        return e;
    }

    /// <summary>15 个制作人员 + 质量部。</summary>
    private static (GameState State, int Quality) WithQuality(params int[] readings)
    {
        GameState s = NewState();
        for (int i = 1; i <= 15; i++)
        {
            Add(s, i, "inbetweener", Team.StartingTeamId);
        }

        int q = ScenarioSetup.AddFreeDepartment(s, "quality-dept", "质量部", 6);
        for (int i = 0; i < readings.Length; i++)
        {
            Inspector(s, 100 + i, q, readings[i]);
        }

        return (s, q);
    }

    [Fact]
    public void Coverage_Formula_FloorAndShare()
    {
        // 15 人 × 12 = 180；一名读数 60 的检查贡献 40 → 222‰，一档。
        (GameState s, int _) = WithQuality(60);
        Assert.Equal(222, CoverageSystem.Permille(s, CoverageSystem.Quality));
        Assert.Equal(1, CoverageSystem.Tier(s, CoverageSystem.Quality));

        // 读数不到 memberFloor（20）的人不算。
        (GameState weak, int _) = WithQuality(15, 20);
        Assert.Equal(0, CoverageSystem.Permille(weak, CoverageSystem.Quality));

        // 5 名中坚 → 封顶 1000。
        (GameState full, int _) = WithQuality(60, 60, 60, 60, 60);
        Assert.Equal(1000, CoverageSystem.Permille(full, CoverageSystem.Quality));
        Assert.Equal(5, CoverageSystem.Tier(full, CoverageSystem.Quality));
    }

    [Fact]
    public void Coverage_DropsBelowThreshold_LosesFeature_ThenRecovers()
    {
        (GameState s, int q) = WithQuality(60);
        Assert.True(QualitySystem.BreakdownCountVisible(s));

        Employee inspector = s.Employees.Single(e => e.TeamId == q);
        inspector.LeaveWeeks = 2; // 休假的人不算
        Assert.False(QualitySystem.BreakdownCountVisible(s));
        inspector.LeaveWeeks = 0;
        Assert.True(QualitySystem.BreakdownCountVisible(s));

        for (int i = 16; i <= 20; i++)
        {
            Add(s, i, "inbetweener", Team.StartingTeamId); // 工作室扩大，分母变大
        }

        Assert.False(QualitySystem.BreakdownCountVisible(s));
    }

    [Fact]
    public void Quality_Tiers_BreakdownAndCensor()
    {
        (GameState none, int _) = WithQuality();
        Assert.Equal(1000, CoverageSystem.BreakdownPermille(none, outsourced: true));
        Assert.Equal(50, CoverageSystem.CensorPenalty(none, 50));

        (GameState three, int _) = WithQuality(60, 60, 60); // 666‰ → 三档
        Assert.Equal(600, CoverageSystem.BreakdownPermille(three, outsourced: true));
        Assert.Equal(1000, CoverageSystem.BreakdownPermille(three, outsourced: false));
        Assert.Equal(50, CoverageSystem.CensorPenalty(three, 50));

        (GameState full, int _) = WithQuality(60, 60, 60, 60, 60);
        Assert.Equal(540, CoverageSystem.BreakdownPermille(full, outsourced: true));
        Assert.Equal(900, CoverageSystem.BreakdownPermille(full, outsourced: false));
        Assert.Equal(25, CoverageSystem.CensorPenalty(full, 50));
    }

    [Fact]
    public void Attach_RepairsBreakdowns_DetachesWhenEvaluated()
    {
        (GameState s, int q) = WithQuality(70, 70, 70, 70, 70);
        AnimeWork w = ScenarioSetup.CreateSeason(s, "x", 2, ScenarioSetup.ThoughtfulSeason);
        Episode ep = w.Episodes.First(e => e.EpisodeNo > 0);
        ep.BroadcastWeekIndex = 30;
        foreach (ProcessState p in ep.Processes)
        {
            p.WorkloadDone = p.WorkloadTotal;
        }

        ProcessState target = ep.Processes[0];
        target.Breakdowns = 5;
        Assert.True(QualitySystem.CanPolish(ep));

        new AttachQualityCommand { TeamId = q, WorkId = w.Id }.Apply(s);
        Assert.True(CoverageSystem.Attached(s, w));
        Assert.Same(w, s.Works.Single(x => x.Id == w.Id));
        Assert.Single(w.Episodes, e => QualitySystem.CanPolish(e) && e.Processes.Any(p => p.Breakdowns > 0));
        // 只跑挂靠（不推进周，流水线和自动精修不掺和）。同一周本地 Rng 一样，所以一次给足修复点。
        s.Data.Balance.Coverage.AttachRepairPoints = 400;
        CoverageSystem.RunWeek(s);

        Assert.True(target.Breakdowns < 5, $"挂靠 20 次还剩 {target.Breakdowns} 处，覆盖率 {CoverageSystem.Permille(s, CoverageSystem.Quality)}，"
            + $"修复点 {s.GetTeam(q)!.RepairPoints}，成功率 {QualitySystem.RepairChance(s.Data.Balance, 70, 600, 0)}，每周点 {s.Data.Balance.Coverage.AttachRepairPoints}");
        Assert.Contains(s.PendingEvents, x => x is QualityRepairEvent);
        Assert.Equal(5 - target.Breakdowns, target.Repaired);

        w.Evaluated = true;
        CoverageSystem.RunWeek(s);
        Assert.Equal(0, s.GetTeam(q)!.AttachedWorkId);
        Assert.NotNull(CoverageSystem.ValidateAttach(s, q, w.Id));
    }

    [Fact]
    public void Attach_ResearchWom_OnlyForHistoryMilitaryProfession()
    {
        (GameState s, int q) = WithQuality(60);
        AnimeWork w = ScenarioSetup.CreateSeason(s, "x", 2, ScenarioSetup.ThoughtfulSeason);
        ElementDef history = s.Data.Elements.First(e => e.Category == "history");
        ElementDef other = s.Data.Elements.First(e => e.Category == "life");
        w.ElementIds.Clear();
        w.ElementIds.Add(other.Id);
        new AttachQualityCommand { TeamId = q, WorkId = w.Id }.Apply(s);
        Assert.Equal(0, CoverageSystem.ResearchWom(s, w));

        w.ElementIds.Add(history.Id);
        Assert.Equal(s.Data.Balance.Coverage.ResearchWom, CoverageSystem.ResearchWom(s, w));

        new AttachQualityCommand { TeamId = q, WorkId = 0 }.Apply(s);
        Assert.Equal(0, CoverageSystem.ResearchWom(s, w));
    }

    [Fact]
    public void Hr_Tiers_LoyaltySigningFire()
    {
        GameState s = NewState();
        for (int i = 1; i <= 10; i++)
        {
            Add(s, i, "inbetweener", Team.StartingTeamId);
        }

        Employee probe = s.Employees[0];
        probe.Loyalty = 250;
        Assert.Equal("低", CoverageSystem.LoyaltyText(s, probe)); // 没有人力部只给三档
        Assert.Equal(1000, CoverageSystem.SigningFee(s, 1000));

        int hr = ScenarioSetup.AddFreeDepartment(s, "hr-dept", "人力部", 6);
        for (int i = 0; i < 5; i++)
        {
            HrStaff(s, 200 + i, hr, 70); // 每人 50；15 人 × 10 = 150 → 满
        }

        Assert.Equal(5, CoverageSystem.Tier(s, CoverageSystem.Hr));
        Assert.Equal("25", CoverageSystem.LoyaltyText(s, probe));
        Assert.Equal(-50, CoverageSystem.LoyaltyDelta(s, -100));
        Assert.Equal(100, CoverageSystem.LoyaltyDelta(s, 100));
        Assert.Equal(s.Data.Balance.Coverage.RaiseGapHr, CoverageSystem.RaiseGap(s));
        Assert.Equal(800, CoverageSystem.SigningFee(s, 1000));
        Assert.Equal(1, CoverageSystem.FireMoraleHit(s, 3));
    }

    [Fact]
    public void Hr_PotentialRange_ContainsTruth()
    {
        GameState s = NewState();
        new Simulation(s);
        TalentSystem.Refresh(s);
        TalentCandidate c = s.Candidates.First();
        Assert.Null(CoverageSystem.PotentialRange(s, c));

        int hr = ScenarioSetup.AddFreeDepartment(s, "hr-dept", "人力部", 6);
        HrStaff(s, 300, hr, 70);
        Assert.True(CoverageSystem.Has(s, CoverageSystem.Hr, 1));
        foreach (TalentCandidate x in s.Candidates)
        {
            (int min, int max) = CoverageSystem.PotentialRange(s, x)!.Value;
            int truth = x.Employee.Potential.Get(TalentSystem.MainDimension(s, x.Employee.JobId));
            Assert.InRange(truth, min, max);
            Assert.True(max - min <= s.Data.Balance.Coverage.PotentialRangeHalfWidth * 2);
        }
    }

    [Fact]
    public void Headhunt_FindsExclusiveCandidate_SurvivesRefresh()
    {
        GameState s = NewState();
        TalentSystem.Refresh(s);
        int hr = ScenarioSetup.AddFreeDepartment(s, "hr-dept", "人力部", 6);
        HrStaff(s, 300, hr, 90);
        long funds = s.Funds;
        new StartHeadhuntCommand { TeamId = hr, JobId = "artist", Tier = "rookie" }.Apply(s);
        Assert.Equal(funds - EraSystem.Cost(s, 50), s.Funds);
        Assert.NotNull(CoverageSystem.ValidateHeadhunt(s, hr, "artist", "rookie")); // 一次一单

        var sim = new Simulation(s);
        for (int i = 0; i < 60 && s.GetTeam(hr)!.HeadhuntJob is not null; i++)
        {
            sim.AdvanceWeek();
        }

        TalentCandidate found = Assert.Single(s.Candidates, c => c.Exclusive);
        Assert.Equal("artist", found.Employee.JobId);
        Assert.Equal("rookie", found.TierId);
        Assert.Null(s.GetTeam(hr)!.HeadhuntJob);

        s.TalentPeriod = TalentSystem.Period(s, out _) - 1; // 强制下一次刷新
        TalentSystem.Refresh(s);
        Assert.Contains(s.Candidates, c => c.Id == found.Id);
    }

    [Fact]
    public void Unlock_NeedsResearch_TrainingNeedsHr()
    {
        GameState s = NewState();
        s.Research = new ResearchState();
        string Try(string type) => new Simulation(s).TryApplyCommand(new CreateDepartmentCommand { DepartmentTypeId = type, TeamName = type, RoomCapacity = 4 }) ?? "";

        Assert.Contains("研究", Try("quality-dept"));
        Assert.Contains("人力部", Try("training-room"));

        ResearchDef hrItem = s.Data.Research.First(r => r.Kind == ResearchKinds.Department && r.Target.EndsWith("hr-dept"));
        s.Research.Done.Add(hrItem.Id);
        Assert.Equal("", Try("hr-dept"));
        Assert.Equal("", Try("training-room"));

        // 名额 = 人事人数 × 3：没有人事时一个学员都进不去。
        Team room = s.Teams.Last();
        Employee trainee = Add(s, 1, "inbetweener", Team.StartingTeamId);
        Assert.NotNull(new Simulation(s).TryApplyCommand(new MoveEmployeeToTeamCommand { EmployeeId = trainee.Id, TeamId = room.Id }));
        HrStaff(s, 50, s.Teams.First(t => CoverageSystem.IsKind(s, t, CoverageSystem.Hr)).Id, 40);
        Assert.Null(new Simulation(s).TryApplyCommand(new MoveEmployeeToTeamCommand { EmployeeId = trainee.Id, TeamId = room.Id }));
    }

    [Fact]
    public void PotentialCourse_MasterOnly_DiminishingGains()
    {
        GameState s = NewState();
        Add(s, 1, "inbetweener", Team.StartingTeamId);
        int room = ScenarioSetup.AddFreeDepartment(s, "training-room", "培训班", 4);
        new SetCourseCommand { TeamId = room, Course = CoverageSystem.PotentialCourse }.Apply(s);
        Assert.Equal(CoverageSystem.MasterTier, s.GetTeam(room)!.CourseTier);
        Assert.ThrowsAny<System.ArgumentException>(() => new SetCourseTierCommand { TeamId = room, Tier = "basic" }.Apply(s));

        Employee e = s.Employees[0];
        e.Potential.Animation = 60;
        int skill = e.Skills.Animation;
        var sim = new Simulation(s);
        for (int round = 0; round < 2; round++)
        {
            new MoveEmployeeToTeamCommand { EmployeeId = e.Id, TeamId = room }.Apply(s);
            for (int i = 0; i < GrowthSystem.TrainingWeeks(s, s.GetTeam(room)) && e.TeamId == room; i++)
            {
                sim.AdvanceWeek();
            }
        }

        Assert.Equal(60 + 6 + 4, e.Potential.Animation);
        Assert.Equal(2, e.PotentialClasses);
        Assert.Equal(skill, e.Skills.Animation); // 潜力课不涨技能
    }

    [Fact]
    public void Migrate_TrainingRoom_MarksHrResearched_AddsHrDept()
    {
        GameState s = NewState();
        s.Research = new ResearchState();
        ScenarioSetup.AddFreeDepartment(s, "training-room", "培养室", 4);
        s.IgnorePackageUnlocks = false;
        CoverageSystem.MigrateLegacy(s);
        Assert.Contains(s.Research.Done, id => s.Data.GetResearch(id)?.Target.EndsWith("hr-dept") == true);
        Assert.Contains(s.Teams, t => CoverageSystem.IsKind(s, t, CoverageSystem.Hr));

        // 不开研究的局不动。
        GameState plain = NewState();
        ScenarioSetup.AddFreeDepartment(plain, "training-room", "培养室", 4);
        CoverageSystem.MigrateLegacy(plain);
        Assert.DoesNotContain(plain.Teams, t => CoverageSystem.IsKind(plain, t, CoverageSystem.Hr));
    }
}
