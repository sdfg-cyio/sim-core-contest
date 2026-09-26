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

/// <summary>覆盖某话的排班优先级（越大越优先；相同优先级才按截止日 EDF）。</summary>
public sealed class SetEpisodePriorityCommand : Command
{
    public int WorkId { get; set; }

    public int EpisodeIndex { get; set; }

    public int Priority { get; set; }

    public override string Name => "set-episode-priority";

    public override void Apply(GameState state)
    {
        Episode episode = CommandLookup.FindEpisode(state, WorkId, EpisodeIndex);
        episode.Priority = Priority;
    }
}

/// <summary>把员工固定到某道工序（覆盖自动人员池）。ProcessId 为空 = 回人员池。
/// 注意：固定到职种不允许的工序等于让其待命（不参与任何池）。</summary>
public sealed class ReassignStaffCommand : Command
{
    public int EmployeeId { get; set; }

    public string ProcessId { get; set; } = string.Empty;

    public override string Name => "reassign-staff";

    public override void Apply(GameState state)
    {
        Employee? employee = state.Employees.FirstOrDefault(e => e.Id == EmployeeId);
        if (employee is null)
        {
            throw new ArgumentException($"员工不存在：{EmployeeId}");
        }

        if (ProcessId.Length > 0 && state.Data.GetProcess(ProcessId) is null)
        {
            throw new ArgumentException($"工序不存在：{ProcessId}");
        }

        employee.OverrideProcessId = ProcessId;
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

internal static class CommandLookup
{
    internal static Episode FindEpisode(GameState state, int workId, int episodeIndex)
    {
        AnimeWork? work = state.Works.FirstOrDefault(w => w.Id == workId)
            ?? throw new ArgumentException($"作品不存在：{workId}");
        return work.Episodes.FirstOrDefault(e => e.Index == episodeIndex)
            ?? throw new ArgumentException($"作品 {workId} 不存在第 {episodeIndex} 话。");
    }
}
