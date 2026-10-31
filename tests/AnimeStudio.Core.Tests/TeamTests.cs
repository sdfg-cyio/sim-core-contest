using System;
using System.IO;
using System.Linq;
using AnimeStudio.Core.Data;
using AnimeStudio.Core.Model;
using AnimeStudio.Core.Sim;
using Xunit;

namespace AnimeStudio.Core.Tests;

/// <summary>v0.5 团队与房间：按团队分池、待命、未指派、命令校验、房间容量。</summary>
public class TeamTests
{
    private static void AddMinimumTeam(GameState state, int teamId, int firstId)
    {
        int id = firstId;
        void Add(string jobId) =>
            state.AddEmployee(new Employee { Id = id++, Name = $"员工{id}", JobId = jobId, TeamId = teamId });

        Add("screenwriter");
        Add("director");
        Add("key-animator");
        Add("key-animator");
        Add("key-animator");
        Add("inbetweener");
        Add("inbetweener");
        Add("compositor");
    }

    private static ProcessState Process(AnimeWork work, string processId) =>
        work.Episodes[0].Processes.Single(p => p.ProcessId == processId);

    [Fact]
    public void NewGame_HasStartingTeamWithBalanceCapacity()
    {
        var state = new GameState(2003, 42, TestEnv.LoadRealData());

        Team team = Assert.Single(state.Teams);
        Assert.Equal(Team.StartingTeamId, team.Id);
        Assert.Equal(state.Data.Balance.StartingRoomCapacity, team.RoomCapacity);
        Assert.Equal(0, team.LeaderId);
    }

    [Fact]
    public void Teams_DoNotShareStaff()
    {
        // 团队 2 无人：其作品 NoStaff；团队 1 的作品照常推进，产能不被借走。
        var state = new GameState(2003, 42, TestEnv.LoadRealData());
        AddMinimumTeam(state, Team.StartingTeamId, 1);
        var sim = new Simulation(state);
        sim.ApplyCommand(new CreateTeamCommand { TeamName = "二号团队", RoomCapacity = 10 });

        AnimeWork mine = ProductionSetup.CreateWork(state, "一队作品", 0, "event");
        AnimeWork other = ProductionSetup.CreateWork(state, "二队作品", 0, "event");
        sim.ApplyCommand(new AssignWorkToTeamCommand { WorkId = other.Id, TeamId = 2 });

        // 对照组：只有一队作品时，第 1 周脚本的进度。
        var solo = new GameState(2003, 42, TestEnv.LoadRealData());
        AddMinimumTeam(solo, Team.StartingTeamId, 1);
        AnimeWork soloWork = ProductionSetup.CreateWork(solo, "一队作品", 0, "event");
        new Simulation(solo).AdvanceWeek();

        sim.AdvanceWeek();

        Assert.Equal(Process(soloWork, "script").WorkloadDone, Process(mine, "script").WorkloadDone);
        ProcessState otherScript = Process(other, "script");
        Assert.Equal(0, otherScript.WorkloadDone);
        Assert.Equal(ProcessPhase.Blocked, otherScript.Phase);
        Assert.Equal(BlockReason.NoStaff, otherScript.BlockReason);
    }

    [Fact]
    public void SecondTeam_WorksOnItsOwnWork()
    {
        var state = new GameState(2003, 42, TestEnv.LoadRealData());
        var sim = new Simulation(state);
        sim.ApplyCommand(new CreateTeamCommand { TeamName = "二号团队", RoomCapacity = 10 });
        AddMinimumTeam(state, 2, 1);

        AnimeWork work = ProductionSetup.CreateWork(state, "二队作品", 0, "event");
        sim.AdvanceWeek();
        Assert.Equal(BlockReason.NoStaff, Process(work, "script").BlockReason); // 仍归团队 1（无人）

        sim.ApplyCommand(new AssignWorkToTeamCommand { WorkId = work.Id, TeamId = 2 });
        sim.AdvanceWeek();
        Assert.True(Process(work, "script").IsCompleted);
    }

    [Fact]
    public void UnassignedWork_IsNoStaffEverywhere_IncludingOutsourced()
    {
        var state = new GameState(2003, 42, TestEnv.LoadRealData());
        AddMinimumTeam(state, Team.StartingTeamId, 1);
        var sim = new Simulation(state);
        AnimeWork work = ProductionSetup.CreateWork(state, "未指派", 0, "event");
        sim.ApplyCommand(new AssignWorkToTeamCommand { WorkId = work.Id, TeamId = Team.NoTeam });

        for (int i = 0; i < 3; i++)
        {
            sim.AdvanceWeek();
        }

        Assert.All(work.Episodes[0].Processes, p => Assert.Equal(0, p.WorkloadDone));
        ProcessState script = Process(work, "script");
        Assert.Equal(ProcessPhase.Blocked, script.Phase);
        Assert.Equal(BlockReason.NoStaff, script.BlockReason);
    }

    [Fact]
    public void StandbyEmployee_IsNotScheduled_AndRecovers()
    {
        var state = new GameState(2003, 42, TestEnv.LoadRealData());
        state.AddEmployee(new Employee { Id = 1, Name = "编剧", JobId = "screenwriter", Fatigue = 500 });
        var sim = new Simulation(state);
        AnimeWork work = ProductionSetup.CreateWork(state, "作品", 0, "event");
        sim.ApplyCommand(new MoveEmployeeToTeamCommand { EmployeeId = 1, TeamId = Team.NoTeam });

        sim.AdvanceWeek();

        Assert.Equal(0, Process(work, "script").WorkloadDone);
        Assert.Equal(BlockReason.NoStaff, Process(work, "script").BlockReason);
        Assert.Equal(500 - state.Data.Balance.FatigueRecoveryPerIdleWeek, state.Employees[0].Fatigue);
        Assert.Equal(0, state.CountMembers(Team.StartingTeamId));
    }

    [Fact]
    public void AddEmployee_RejectsFullRoomAndUnknownTeam()
    {
        var state = new GameState(2003, 42, TestEnv.LoadRealData());
        Team team = state.AddTeam("小房间", 1);
        state.AddEmployee(new Employee { Id = 1, Name = "甲", JobId = "screenwriter", TeamId = team.Id });

        Assert.Throws<ArgumentException>(() =>
            state.AddEmployee(new Employee { Id = 2, Name = "乙", JobId = "screenwriter", TeamId = team.Id }));
        Assert.Throws<ArgumentException>(() =>
            state.AddEmployee(new Employee { Id = 3, Name = "丙", JobId = "screenwriter", TeamId = 99 }));

        // 待命不占房间。
        state.AddEmployee(new Employee { Id = 4, Name = "丁", JobId = "screenwriter", TeamId = Team.NoTeam });
        Assert.Equal(2, state.Employees.Count);
    }

    [Fact]
    public void CreateTeam_AssignsIncreasingIds_AndValidates()
    {
        var state = new GameState(2003, 42, TestEnv.LoadRealData());
        var sim = new Simulation(state);
        sim.ApplyCommand(new CreateTeamCommand { TeamName = "二号", RoomCapacity = 5 });
        sim.ApplyCommand(new CreateTeamCommand { TeamName = "三号", RoomCapacity = 5 });

        Assert.Equal(new[] { 1, 2, 3 }, state.Teams.Select(t => t.Id));
        Assert.Throws<ArgumentException>(() => sim.ApplyCommand(new CreateTeamCommand { TeamName = " ", RoomCapacity = 5 }));
        Assert.Throws<ArgumentException>(() => sim.ApplyCommand(new CreateTeamCommand { TeamName = "四号", RoomCapacity = 0 }));
    }

    [Fact]
    public void AssignWork_RejectsUnknownWorkOrTeam()
    {
        var state = new GameState(2003, 42, TestEnv.LoadRealData());
        var sim = new Simulation(state);
        AnimeWork work = ProductionSetup.CreateWork(state, "作品", 0, "event");

        Assert.Throws<ArgumentException>(() => sim.ApplyCommand(new AssignWorkToTeamCommand { WorkId = 999, TeamId = 1 }));
        Assert.Throws<ArgumentException>(() => sim.ApplyCommand(new AssignWorkToTeamCommand { WorkId = work.Id, TeamId = 99 }));
        Assert.Equal(Team.StartingTeamId, work.TeamId);
    }

    [Fact]
    public void MoveEmployee_RejectsFullRoom_AndClearsLeaderOnLeave()
    {
        var state = new GameState(2003, 42, TestEnv.LoadRealData());
        var sim = new Simulation(state);
        state.AddEmployee(new Employee { Id = 1, Name = "甲", JobId = "director" });
        state.AddEmployee(new Employee { Id = 2, Name = "乙", JobId = "director" });
        sim.ApplyCommand(new CreateTeamCommand { TeamName = "单人间", RoomCapacity = 1 });

        sim.ApplyCommand(new SetTeamLeaderCommand { TeamId = 1, EmployeeId = 1 });
        Assert.Equal(1, state.GetTeam(1)!.LeaderId);

        sim.ApplyCommand(new MoveEmployeeToTeamCommand { EmployeeId = 1, TeamId = 2 });
        Assert.Equal(0, state.GetTeam(1)!.LeaderId);
        Assert.Equal(2, state.Employees[0].TeamId);

        Assert.Throws<ArgumentException>(() => sim.ApplyCommand(new MoveEmployeeToTeamCommand { EmployeeId = 2, TeamId = 2 }));
        Assert.Throws<ArgumentException>(() => sim.ApplyCommand(new MoveEmployeeToTeamCommand { EmployeeId = 2, TeamId = 99 }));
        Assert.Throws<ArgumentException>(() => sim.ApplyCommand(new MoveEmployeeToTeamCommand { EmployeeId = 999, TeamId = 1 }));
        Assert.Equal(1, state.Employees[1].TeamId);

        // 原地调动是空操作（满员也不报错）。
        sim.ApplyCommand(new MoveEmployeeToTeamCommand { EmployeeId = 1, TeamId = 2 });
    }

    [Fact]
    public void SetLeader_RequiresMember_AndZeroRevokes()
    {
        var state = new GameState(2003, 42, TestEnv.LoadRealData());
        var sim = new Simulation(state);
        state.AddEmployee(new Employee { Id = 1, Name = "甲", JobId = "director" });
        sim.ApplyCommand(new CreateTeamCommand { TeamName = "二号", RoomCapacity = 5 });

        Assert.Throws<ArgumentException>(() => sim.ApplyCommand(new SetTeamLeaderCommand { TeamId = 2, EmployeeId = 1 }));
        Assert.Throws<ArgumentException>(() => sim.ApplyCommand(new SetTeamLeaderCommand { TeamId = 99, EmployeeId = 1 }));
        Assert.Throws<ArgumentException>(() => sim.ApplyCommand(new SetTeamLeaderCommand { TeamId = 1, EmployeeId = 999 }));

        sim.ApplyCommand(new SetTeamLeaderCommand { TeamId = 1, EmployeeId = 1 });
        Assert.Equal(1, state.GetTeam(1)!.LeaderId);
        sim.ApplyCommand(new SetTeamLeaderCommand { TeamId = 1, EmployeeId = 0 });
        Assert.Equal(0, state.GetTeam(1)!.LeaderId);
    }

    [Fact]
    public void NonPositiveStartingRoomCapacity_IsRejected()
    {
        string temp = Path.Combine(Path.GetTempPath(), "anime-room-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temp);
        try
        {
            foreach (string file in Directory.GetFiles(TestEnv.FixturePath("data-valid"), "*.json"))
            {
                File.Copy(file, Path.Combine(temp, Path.GetFileName(file)));
            }

            string balancePath = Path.Combine(temp, "balance.json");
            var balance = Newtonsoft.Json.Linq.JObject.Parse(File.ReadAllText(balancePath));
            balance["startingRoomCapacity"] = 0;
            File.WriteAllText(balancePath, balance.ToString());

            DataLoadResult result = DataLoader.Load(temp);

            Assert.False(result.Ok);
            Assert.Contains(result.Errors, e => e.Contains("startingRoomCapacity"));
        }
        finally
        {
            Directory.Delete(temp, recursive: true);
        }
    }
}
