using System;
using System.Linq;
using AnimeStudio.Core.Model;

namespace AnimeStudio.Core.Sim;

/// <summary>
/// Command 体系（W3 起第一批）：驱动层在 tick 之间调用 Simulation.ApplyCommand 立即应用并记录日志。
/// 命令对象只持参数、不持状态引用，可安全跨两局复用（守护测试的回放依赖这一点）。
/// </summary>
public abstract class Command
{
    public abstract string Name { get; }

    /// <summary>立即应用到状态。校验失败抛异常（由驱动层捕获展示）。</summary>
    public abstract void Apply(GameState state);
}

/// <summary>命令日志条目：第几周应用了哪条命令（调试回放用，不进快照）。</summary>
public sealed class CommandLogEntry
{
    public int WeekIndex { get; }

    public Command Command { get; }

    public CommandLogEntry(int weekIndex, Command command)
    {
        WeekIndex = weekIndex;
        Command = command;
    }
}

/// <summary>加班开关。Target 为员工 ID（整数）或工序 ID：员工级与工序级加班叠加判定。</summary>
public sealed class SetOvertimeCommand : Command
{
    public string Target { get; set; } = string.Empty;

    public bool On { get; set; }

    public override string Name => "set-overtime";

    public override void Apply(GameState state)
    {
        if (int.TryParse(Target, out int employeeId))
        {
            Employee? employee = state.Employees.FirstOrDefault(e => e.Id == employeeId);
            if (employee is null)
            {
                throw new ArgumentException($"员工不存在：{employeeId}");
            }

            employee.IsOvertime = On;
            return;
        }

        if (state.Data.GetProcess(Target) is null)
        {
            throw new ArgumentException($"工序不存在：{Target}");
        }

        if (On)
        {
            if (!state.OvertimeProcessIds.Contains(Target))
            {
                state.OvertimeProcessIds.Add(Target);
            }
        }
        else
        {
            state.OvertimeProcessIds.Remove(Target);
        }
    }
}

/// <summary>处理交片日落下的待决事项（三选一：延期 / 总集篇 / 未完成版）。</summary>
public sealed class ResolveDeadlineCommand : Command
{
    public int DecisionId { get; set; }

    public DropOption Option { get; set; }

    public override string Name => "resolve-deadline";

    public override void Apply(GameState state)
    {
        PendingDecision decision =
            state.PendingDecisions.FirstOrDefault(d => d.Id == DecisionId)
            ?? throw new ArgumentException($"待决事项不存在：{DecisionId}");
        ScheduleSystem.ResolveDrop(state, decision, Option);
    }
}

/// <summary>处理生产事件：选择 incidents.json 中该事件的某个选项。不处理则下次推进时走默认选项。</summary>
public sealed class ResolveIncidentCommand : Command
{
    public int IncidentId { get; set; }

    public string ChoiceId { get; set; } = string.Empty;

    public override string Name => "resolve-incident";

    public override void Apply(GameState state)
    {
        PendingIncident incident = state.PendingIncidents.FirstOrDefault(i => i.Id == IncidentId)
            ?? throw new ArgumentException($"事件实例不存在：{IncidentId}");
        IncidentSystem.Resolve(state, incident, ChoiceId, autoResolved: false);
    }
}

/// <summary>
/// 换卡（v0.8）：给脚本未开工的正片换话型卡和 / 或主角色。EpisodeTypeId 不带命名空间视为 core。
/// 已锁卡、总集篇、主角色人数不符 / 不是本作演员、与原卡相同时拒绝。代价见 CardSystem。
/// </summary>
public sealed class SwapEpisodeCardCommand : Command
{
    public int EpisodeId { get; set; }

    public string EpisodeTypeId { get; set; } = string.Empty;

    public int[] CharacterIds { get; set; } = new int[0];

    public override string Name => "swap-card";

    public override void Apply(GameState state)
    {
        if (!CardSystem.TryFind(state, EpisodeId, out AnimeWork work, out Episode episode))
        {
            throw new ArgumentException($"话不存在：EpisodeId = {EpisodeId}");
        }

        CardSystem.Swap(state, work, episode, EpisodeTypeId, CharacterIds ?? new int[0]);
    }
}

/// <summary>新建团队（开一间新房间）。新团队 Id = 现有最大 Id + 1，初始无成员、无作品。</summary>
public sealed class CreateTeamCommand : Command
{
    public string TeamName { get; set; } = string.Empty;

    public int RoomCapacity { get; set; }

    public override string Name => "create-team";

    public override void Apply(GameState state) => state.AddTeam(TeamName, RoomCapacity);
}

/// <summary>把作品交给某个团队。TeamId = 0 表示收回（未指派，全部工序 NoStaff）。已有进度保留。</summary>
public sealed class AssignWorkToTeamCommand : Command
{
    public int WorkId { get; set; }

    public int TeamId { get; set; }

    public override string Name => "assign-work";

    public override void Apply(GameState state)
    {
        AnimeWork work = state.Works.FirstOrDefault(w => w.Id == WorkId)
            ?? throw new ArgumentException($"作品不存在：{WorkId}");
        if (TeamId != Team.NoTeam && state.GetTeam(TeamId) is null)
        {
            throw new ArgumentException($"团队不存在：{TeamId}");
        }

        work.TeamId = TeamId;
    }
}

/// <summary>把员工调到某个团队（TeamId = 0 = 待命，不排班）。目标房间满员时拒绝；调走班长会清空原团队班长。</summary>
public sealed class MoveEmployeeToTeamCommand : Command
{
    public int EmployeeId { get; set; }

    public int TeamId { get; set; }

    public override string Name => "move-employee";

    public override void Apply(GameState state)
    {
        Employee employee = state.Employees.FirstOrDefault(e => e.Id == EmployeeId)
            ?? throw new ArgumentException($"员工不存在：{EmployeeId}");
        if (employee.TeamId == TeamId)
        {
            return;
        }

        if (TeamId != Team.NoTeam)
        {
            Team target = state.GetTeam(TeamId) ?? throw new ArgumentException($"团队不存在：{TeamId}");
            if (state.CountMembers(TeamId) >= target.RoomCapacity)
            {
                throw new ArgumentException($"团队 {TeamId}（{target.Name}）房间已满（容量 {target.RoomCapacity}）。");
            }
        }

        Team? source = state.GetTeam(employee.TeamId);
        if (source is not null && source.LeaderId == employee.Id)
        {
            source.LeaderId = 0;
        }

        employee.TeamId = TeamId;
    }
}

/// <summary>任命班长（必须是本队成员）。EmployeeId = 0 表示撤销。班长效果（v0.6）：本队作品工序质量向班长最高技能拉动 leaderPull‰。</summary>
public sealed class SetTeamLeaderCommand : Command
{
    public int TeamId { get; set; }

    public int EmployeeId { get; set; }

    public override string Name => "set-leader";

    public override void Apply(GameState state)
    {
        Team team = state.GetTeam(TeamId) ?? throw new ArgumentException($"团队不存在：{TeamId}");
        if (EmployeeId != 0)
        {
            Employee employee = state.Employees.FirstOrDefault(e => e.Id == EmployeeId)
                ?? throw new ArgumentException($"员工不存在：{EmployeeId}");
            if (employee.TeamId != TeamId)
            {
                throw new ArgumentException($"员工 {EmployeeId} 不是团队 {TeamId} 的成员。");
            }
        }

        team.LeaderId = EmployeeId;
    }
}
