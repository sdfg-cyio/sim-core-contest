using System;
using System.Collections.Generic;
using AnimeStudio.Core.Common;
using AnimeStudio.Core.Data;
using AnimeStudio.Core.Model;

namespace AnimeStudio.Core.Sim;

/// <summary>
/// 工序流水线周推进（模拟核心）。
/// 每周对每部作品的每话，按工序 order 依次：
///   已完成 → 跳过
///   依赖未全完成 → Waiting（正常情况，每话只报一次）
///   依赖完成但产能为 0（无人且非外包）→ Blocked（瓶颈，每话只报一次）
///   有产能 → 推进工作量；首次投入发 ProcessStarted；达标发 ProcessCompleted
/// 全部工序完成 → EpisodeCompleted（一次）。
/// 工序在周中完成时，剩余产能本周直接浪费（W2 简化，不结转）。
/// 疲劳在产能计算之后结算：本周投入的员工 +fatiguePerWorkWeek，其余 -recovery。
/// 遍历顺序全部是有序 List，保证确定性。
/// </summary>
public sealed class PipelineSystem
{
    private readonly GameState _state;

    public PipelineSystem(GameState state)
    {
        _state = state ?? throw new ArgumentNullException(nameof(state));
    }

    public void RunWeek()
    {
        var workedEmployeeIds = new HashSet<int>();

        foreach (AnimeWork work in _state.Works)
        {
            foreach (Episode episode in work.Episodes)
            {
                RunEpisode(work, episode, workedEmployeeIds);
            }
        }

        SettleFatigue(workedEmployeeIds);
    }

    private void RunEpisode(AnimeWork work, Episode episode, HashSet<int> workedEmployeeIds)
    {
        foreach (ProcessState process in episode.Processes)
        {
            ProcessDef? def = _state.Data.GetProcess(process.ProcessId);
            if (def is null || process.IsCompleted)
            {
                continue;
            }

            if (!DependenciesCompleted(episode, def))
            {
                if (!process.WaitingNotified)
                {
                    process.WaitingNotified = true;
                    Emit(new ProcessWaitingEvent(
                        _state.WeekIndex, work.Title, episode.Index, def.Id, def.Name));
                }

                continue;
            }

            int output = WeeklyOutput(process, def, workedEmployeeIds);
            if (output <= 0)
            {
                if (!process.BlockedNotified)
                {
                    process.BlockedNotified = true;
                    Emit(new ProcessBlockedEvent(
                        _state.WeekIndex, work.Title, episode.Index, def.Id, def.Name));
                }

                continue;
            }

            bool justStarted = process.WorkloadDone == 0;
            process.WorkloadDone = Math.Min(process.WorkloadTotal, process.WorkloadDone + output);
            if (justStarted)
            {
                Emit(new ProcessStartedEvent(
                    _state.WeekIndex, work.Title, episode.Index, def.Id, def.Name));
            }

            if (process.IsCompleted)
            {
                Emit(new ProcessCompletedEvent(
                    _state.WeekIndex, work.Title, episode.Index, def.Id, def.Name));
            }
        }

        if (!episode.CompletedNotified && AllCompleted(episode))
        {
            episode.CompletedNotified = true;
            Emit(new EpisodeCompletedEvent(_state.WeekIndex, work.Title, episode.Index));
        }
    }

    /// <summary>本工序本周产能：内部员工逐人计算后求和（每人对每话只投入一项任务，由排班保证）；
    /// 纯外包工序（allowedJobs 为空）取 balance 的外包周产能。参与产能大于 0 的员工记为本周工作。</summary>
    private int WeeklyOutput(ProcessState process, ProcessDef def, HashSet<int> workedEmployeeIds)
    {
        if (def.AllowedJobs.Count == 0)
        {
            return _state.Data.Balance.OutsourcedWeeklyCapacity.TryGetValue(def.Id, out int capacity)
                ? capacity
                : 0;
        }

        int total = 0;
        foreach (int employeeId in process.AssignedEmployeeIds)
        {
            Employee? employee = FindEmployee(employeeId);
            if (employee is null)
            {
                continue;
            }

            int output = Capacity.WeeklyOutput(employee, _state.Data.Balance);
            if (output > 0)
            {
                total += output;
                workedEmployeeIds.Add(employeeId);
            }
        }

        return total;
    }

    private Employee? FindEmployee(int id)
    {
        foreach (Employee employee in _state.Employees)
        {
            if (employee.Id == id)
            {
                return employee;
            }
        }

        return null;
    }

    private bool DependenciesCompleted(Episode episode, ProcessDef def)
    {
        foreach (string upstreamId in def.DependsOn)
        {
            foreach (ProcessState process in episode.Processes)
            {
                if (process.ProcessId == upstreamId && !process.IsCompleted)
                {
                    return false;
                }
            }
        }

        return true;
    }

    private static bool AllCompleted(Episode episode)
    {
        foreach (ProcessState process in episode.Processes)
        {
            if (!process.IsCompleted)
            {
                return false;
            }
        }

        return episode.Processes.Count > 0;
    }

    private void SettleFatigue(HashSet<int> workedEmployeeIds)
    {
        BalanceDef balance = _state.Data.Balance;
        foreach (Employee employee in _state.Employees)
        {
            if (workedEmployeeIds.Contains(employee.Id))
            {
                employee.Fatigue = Math.Min(1.0, employee.Fatigue + balance.FatiguePerWorkWeek);
            }
            else
            {
                employee.Fatigue = Math.Max(0.0, employee.Fatigue - balance.FatigueRecoveryPerIdleWeek);
            }
        }
    }

    private void Emit(GameEvent gameEvent) => _state.PendingEvents.Add(gameEvent);
}
