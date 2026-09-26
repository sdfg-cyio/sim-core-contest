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
