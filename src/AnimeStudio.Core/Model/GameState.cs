using System;
using System.Collections.Generic;
using AnimeStudio.Core.Common;
using AnimeStudio.Core.Data;
using AnimeStudio.Core.Sim;

namespace AnimeStudio.Core.Model;

/// <summary>
/// 一局游戏的全部可变状态（聚合根）。
/// 存档读档以 <see cref="Capture"/> 快照为权威数据；Command 日志仅用于调试回放（不进快照、不承诺跨平台一致）。
/// 配置（GameData）不属于可变状态，不进快照，读档时重新加载。
/// 快照内禁止字典：所有集合都是有序 List。
/// </summary>
public sealed class GameState
{
    /// <summary>RNG 流编号：模拟主流程（产能、稳定性波动）。</summary>
    public const ulong StreamPipeline = 1;

    /// <summary>RNG 流编号：事件触发。</summary>
    public const ulong StreamEvents = 2;

    /// <summary>RNG 流编号：内容生成（评论、名场面、作品名）。只读模拟状态，绝不影响模拟结果。</summary>
    public const ulong StreamContent = 3;

    public int StartYear { get; }

    /// <summary>已推进的周数。0 = 开局第一周开始前。</summary>
    public int WeekIndex { get; internal set; }

    /// <summary>模拟主流程随机流（产能、W4 稳定性波动）。</summary>
    public Rng PipelineRng { get; private set; }

    /// <summary>事件触发随机流。</summary>
    public Rng EventRng { get; private set; }

    /// <summary>内容生成随机流。原则：内容层的任何改动都不能改变模拟结果。</summary>
    public Rng ContentRng { get; private set; }

    /// <summary>只读配置（话型卡、工序、职种、平衡数值）。</summary>
    public GameData Data { get; }

    /// <summary>本 tick 产生的事件。驱动层在 tick 结束后统一取走并清空。</summary>
    public List<GameEvent> PendingEvents { get; } = new();

    /// <summary>全部团队（一个团队对应一间房），按 Id 升序。新开局自动创建团队 1。</summary>
    public List<Team> Teams { get; } = new();

    /// <summary>全部在职员工。</summary>
    public List<Employee> Employees { get; } = new();

    /// <summary>全部作品（含进行中与完结）。</summary>
    public List<AnimeWork> Works { get; } = new();

    /// <summary>待决事项（交片日落下）。非空时 Simulation.AdvanceWeek 拒绝推进。</summary>
    public List<PendingDecision> PendingDecisions { get; } = new();

    /// <summary>开启加班的工序 ID 列表（工序级加班；员工级见 Employee.IsOvertime）。有序 List，无字典。</summary>
    public List<string> OvertimeProcessIds { get; } = new();

    /// <summary>待处理事件（v0.7）。不阻塞推进：推进时自动按 default 结算。</summary>
    public List<PendingIncident> PendingIncidents { get; } = new();

    /// <summary>已处理事件记录（v0.7），按处理顺序。</summary>
    public List<PendingIncident> IncidentLog { get; } = new();

    /// <summary>事件冷却（v0.7）。</summary>
    public List<IncidentCooldown> IncidentCooldowns { get; } = new();

    /// <summary>命令日志（含周序号），调试回放用。不进快照。</summary>
    public List<CommandLogEntry> CommandLog { get; } = new();

    public GameState(int startYear, ulong seed, GameData data)
    {
        StartYear = startYear;
        Data = data ?? throw new ArgumentNullException(nameof(data));
        PipelineRng = new Rng(seed, StreamPipeline);
        EventRng = new Rng(seed, StreamEvents);
        ContentRng = new Rng(seed, StreamContent);
        Teams.Add(new Team
        {
            Id = Team.StartingTeamId,
            Name = Team.StartingTeamName,
            RoomCapacity = data.Balance.StartingRoomCapacity,
        });
    }

    private GameState(int startYear, GameData data)
    {
        StartYear = startYear;
        Data = data;
        PipelineRng = null!;
        EventRng = null!;
        ContentRng = null!;
    }

    /// <summary>员工统一入口：职种必须存在于 jobs.json（校验器之外的运行时兜底）。</summary>
    public void AddEmployee(Employee employee)
    {
        if (employee is null)
        {
            throw new ArgumentNullException(nameof(employee));
        }

        if (Data.GetJob(employee.JobId) is null)
        {
            throw new ArgumentException($"未知职种：{employee.JobId}（jobs.json 无此条目）。", nameof(employee));
        }

        if (employee.TeamId != Team.NoTeam)
        {
            Team team = GetTeam(employee.TeamId)
                ?? throw new ArgumentException($"员工 {employee.Id} 指向不存在的团队 {employee.TeamId}。", nameof(employee));
            if (CountMembers(team.Id) >= team.RoomCapacity)
            {
                throw new ArgumentException(
                    $"团队 {team.Id}（{team.Name}）房间已满（容量 {team.RoomCapacity}），员工 {employee.Id} 无法入队。", nameof(employee));
            }
        }

        Employees.Add(employee);
    }

    /// <summary>新建团队（新房间）。Id = 现有最大 Id + 1，保持 Teams 按 Id 升序。</summary>
    public Team AddTeam(string name, int roomCapacity)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new ArgumentException("团队名不能为空。", nameof(name));
        }

        if (roomCapacity <= 0)
        {
            throw new ArgumentException($"房间容量必须为正，当前 {roomCapacity}。", nameof(roomCapacity));
        }

        int nextId = Team.StartingTeamId;
        foreach (Team existing in Teams)
        {
            if (existing.Id >= nextId)
            {
                nextId = existing.Id + 1;
            }
        }

        var team = new Team { Id = nextId, Name = name, RoomCapacity = roomCapacity };
        Teams.Add(team);
        return team;
    }

    /// <summary>按 Id 查团队；不存在返回 null。</summary>
    public Team? GetTeam(int teamId)
    {
        foreach (Team team in Teams)
        {
            if (team.Id == teamId)
            {
                return team;
            }
        }

        return null;
    }

    /// <summary>团队当前人数（成员关系只存在 Employee.TeamId 上）。</summary>
    public int CountMembers(int teamId)
    {
        int count = 0;
        foreach (Employee employee in Employees)
        {
            if (employee.TeamId == teamId)
            {
                count++;
            }
        }

        return count;
    }

    public GameSnapshot Capture()
    {
        return new GameSnapshot
        {
            SchemaVersion = SnapshotMigrations.CurrentVersion,
            WeekIndex = WeekIndex,
            StartYear = StartYear,
            PipelineRng = PipelineRng.Capture(),
            EventRng = EventRng.Capture(),
            ContentRng = ContentRng.Capture(),
            Teams = Teams,
            Employees = Employees,
            Works = Works,
            PendingDecisions = PendingDecisions,
            OvertimeProcessIds = OvertimeProcessIds,
            PendingIncidents = PendingIncidents,
            IncidentLog = IncidentLog,
            IncidentCooldowns = IncidentCooldowns,
        };
    }

    /// <summary>从快照恢复（快照通常来自 JSON 反序列化）。旧版本快照先经迁移链升到当前版本。</summary>
    public static GameState Restore(GameSnapshot snapshot, GameData data)
    {
        if (snapshot is null)
        {
            throw new ArgumentNullException(nameof(snapshot));
        }

        SnapshotMigrations.Migrate(snapshot);

        var state = new GameState(snapshot.StartYear, data ?? throw new ArgumentNullException(nameof(data)))
        {
            WeekIndex = snapshot.WeekIndex,
            PipelineRng = Rng.FromState(snapshot.PipelineRng),
            EventRng = Rng.FromState(snapshot.EventRng),
            ContentRng = Rng.FromState(snapshot.ContentRng),
        };
        state.Teams.AddRange(snapshot.Teams);
        state.Employees.AddRange(snapshot.Employees);
        state.Works.AddRange(snapshot.Works);
        state.PendingDecisions.AddRange(snapshot.PendingDecisions);
        state.OvertimeProcessIds.AddRange(snapshot.OvertimeProcessIds);
        state.PendingIncidents.AddRange(snapshot.PendingIncidents);
        state.IncidentLog.AddRange(snapshot.IncidentLog);
        state.IncidentCooldowns.AddRange(snapshot.IncidentCooldowns);
        return state;
    }
}
