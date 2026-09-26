using System;
using System.Collections.Generic;
using AnimeStudio.Core.Common;
using AnimeStudio.Core.Data;
using AnimeStudio.Core.Model;

namespace AnimeStudio.Core.Sim;

/// <summary>
/// 工序流水线周推进（模拟核心，W3 版）。
///
/// 周为原子单位：本周只推进「周初（上周结束时）依赖已满足」的工序——
/// 上游周中完成后，下游从下一周开工，不存在同周串联。
///
/// 人员池 + EDF（v0.5 按团队分池）：团队按 Id 升序各自结算，池 = 本队职种匹配的成员，
/// 需求 = 指派给本队的作品（AnimeWork.TeamId）；团队之间互不借人。待命员工（TeamId = 0）不排班，
/// 未指派 / 团队不存在的作品全部工序 NoStaff（外包也不推进）。
/// 需求话按（截止周, 作品 ID, 播出槽位, EpisodeId）完全确定排序；
/// 员工产能按排序逐话分配，剩余产能可在同一工序内结转到下一话，不跨工序。
/// 纯外包工序按 balance.outsourcedWeeklyCapacity 推进。
///
/// 状态机：每话每工序每周算出目标 Phase（Waiting/Blocked/InProgress/Completed），
/// 只有与上周不同才发事件；Blocked 带 NoStaff/Exhausted/Queued 原因。
/// 已交片（Delivered/Aired）的话不再投入产能。
///
/// 疲劳在产能计算之后结算：加班 +overtimeNetFatiguePerWeek；正常工时 +normalNetFatiguePerWeek
/// （封顶 normalFatigueCap，可长期维持；高于封顶时每周 −normalFatigueDeclinePerWeek 逐步回落）；
/// 空闲 −fatigueRecoveryPerIdleWeek。
///
/// 质量（v0.6）：工序迁移到 Completed 时由 QualitySystem.ProcessQuality 写入 ProcessState.Quality（一次，消耗 PipelineRng）。
/// </summary>
public sealed class PipelineSystem
{
    private readonly GameState _state;

    public PipelineSystem(GameState state)
    {
        _state = state ?? throw new ArgumentNullException(nameof(state));
    }

    private sealed class Demand
    {
        public Demand(AnimeWork work, Episode episode, ProcessState process)
        {
            Work = work;
            Episode = episode;
            Process = process;
        }

        public AnimeWork Work { get; }
        public Episode Episode { get; }
        public ProcessState Process { get; }
    }

    public void RunWeek()
    {
        var worked = new Dictionary<int, bool>(); // employeeId → 本周是否加班工作

        // 周初完成集：本周开工资格以此判定（取消同周串联的关键）。
        var completedAtStart = new Dictionary<Episode, HashSet<string>>();
        foreach (AnimeWork work in _state.Works)
        {
            foreach (Episode episode in work.Episodes)
            {
                var set = new HashSet<string>();
                foreach (ProcessState process in episode.Processes)
                {
                    if (process.IsCompleted)
                    {
                        set.Add(process.ProcessId);
                    }
                }

                completedAtStart[episode] = set;
            }
        }

        // Data.Processes 保证按 Order 有序，且 Order 是合法拓扑序（校验器强制）。
        foreach (ProcessDef def in _state.Data.Processes)
        {
            RunProcess(def, completedAtStart, worked);
        }

        SettleFatigue(worked);
    }

    private void RunProcess(
        ProcessDef def,
        Dictionary<Episode, HashSet<string>> completedAtStart,
        Dictionary<int, bool> worked)
    {
        // 收集需求：未交片、未完成的工序实例。
        var demand = new List<Demand>();
        foreach (AnimeWork work in _state.Works)
        {
            foreach (Episode episode in work.Episodes)
            {
                if (episode.DeliveryStatus != DeliveryStatus.InProduction)
                {
                    continue;
                }

                ProcessState? process = FindProcess(episode, def.Id);
                if (process is null || process.IsCompleted)
                {
                    continue;
                }

                demand.Add(new Demand(work, episode, process));
            }
        }

        var allocated = new Dictionary<Episode, int>();
        foreach (Demand d in demand)
        {
            allocated[d.Episode] = 0;
        }

        // 每个团队本工序的池状态（本地临时量，不进快照）。未指派 / 团队不存在的作品视为无人（NoStaff）。
        var poolEmptyByTeam = new Dictionary<int, bool>();
        var poolOutputByTeam = new Dictionary<int, int>();

        if (def.AllowedJobs.Count == 0)
        {
            // 纯外包工序：每话独立按外包周产能推进（不共享池，无需按团队拆分），校验器保证产能为正。
            // 仍要求作品已指派给存在的团队（外包需要团队发包）。
            int capacity = _state.Data.Balance.OutsourcedWeeklyCapacity.TryGetValue(def.Id, out int outsourced)
                ? outsourced
                : 0;
            foreach (Team team in _state.Teams)
            {
                poolEmptyByTeam[team.Id] = false;
                poolOutputByTeam[team.Id] = capacity;
            }

            foreach (Demand d in demand)
            {
                if (_state.GetTeam(d.Work.TeamId) is null || !DepsReady(completedAtStart[d.Episode], def))
                {
                    continue;
                }

                int alloc = Math.Min(capacity, d.Process.WorkloadTotal - d.Process.WorkloadDone);
                if (alloc > 0)
                {
                    d.Process.WorkloadDone += alloc;
                    allocated[d.Episode] += alloc;
                }
            }
        }
        else
        {
            // EDF 排序完全确定：截止周 → 作品 ID → 播出槽位 → EpisodeId。
            demand.Sort(CompareDemand);

            // 按团队分池（团队按 Id 升序，互不干涉）：团队只用本队成员、只做指派给本队的作品。
            foreach (Team team in _state.Teams)
            {
                var pool = new List<Employee>();
                foreach (Employee employee in _state.Employees)
                {
                    if (employee.TeamId != team.Id || employee.LeaveWeeks > 0)
                    {
                        continue;
                    }

                    JobDef? job = _state.Data.GetJob(employee.JobId);
                    if (job is null || !job.Processes.Contains(def.Id))
                    {
                        continue;
                    }

                    pool.Add(employee);
                }

                pool.Sort((a, b) => a.Id.CompareTo(b.Id));
                int poolOutput = 0;
                foreach (Employee employee in pool)
                {
                    poolOutput += Capacity.WeeklyOutput(employee, _state.Data.Balance, IsOvertime(employee, def.Id));
                }

                poolEmptyByTeam[team.Id] = pool.Count == 0;
                poolOutputByTeam[team.Id] = poolOutput;

                var teamDemand = new List<Demand>();
                foreach (Demand d in demand)
                {
                    if (d.Work.TeamId == team.Id)
                    {
                        teamDemand.Add(d);
                    }
                }

                AllocatePool(def, pool, teamDemand, completedAtStart, allocated, worked);
            }
        }

        // 状态迁移与事件：按作品/话自然序遍历，事件顺序确定。
        foreach (AnimeWork work in _state.Works)
        {
            bool poolEmpty = !poolEmptyByTeam.TryGetValue(work.TeamId, out bool empty) || empty;
            poolOutputByTeam.TryGetValue(work.TeamId, out int poolOutput);
            foreach (Episode episode in work.Episodes)
            {
                if (episode.DeliveryStatus != DeliveryStatus.InProduction)
                {
                    continue;
                }

                ProcessState? process = FindProcess(episode, def.Id);
                if (process is null)
                {
                    continue;
                }

                // 已完成的工序实例不在 demand 里（无产能分配），用 TryGetValue 取 0；
                // 它们仍要走状态迁移（NotStarted/InProgress → Completed 的事件只发一次）。
                allocated.TryGetValue(episode, out int episodeAllocated);
                TransitionPhase(work, episode, process, def, completedAtStart[episode], episodeAllocated, poolEmpty, poolOutput);
            }
        }
    }

    /// <summary>员工按 ID 顺序、需求按 EDF 顺序逐话分配；剩余产能在同工序内结转到下一话。</summary>
    private void AllocatePool(
        ProcessDef def,
        List<Employee> pool,
        List<Demand> demand,
        Dictionary<Episode, HashSet<string>> completedAtStart,
        Dictionary<Episode, int> allocated,
        Dictionary<int, bool> worked)
    {
        foreach (Employee employee in pool)
        {
            bool overtime = IsOvertime(employee, def.Id);
            int remaining = Capacity.WeeklyOutput(employee, _state.Data.Balance, overtime);
            if (remaining <= 0)
            {
                continue;
            }

            foreach (Demand d in demand)
            {
                if (remaining <= 0)
                {
                    break;
                }

                if (d.Process.IsCompleted || !DepsReady(completedAtStart[d.Episode], def))
                {
                    continue;
                }

                int alloc = Math.Min(remaining, d.Process.WorkloadTotal - d.Process.WorkloadDone);
                if (alloc <= 0)
                {
                    continue;
                }

                d.Process.WorkloadDone += alloc;
                AddContribution(d.Process, employee.Id, alloc);
                allocated[d.Episode] += alloc;
                remaining -= alloc;
                worked[employee.Id] = overtime;
            }
        }
    }

    private void TransitionPhase(
        AnimeWork work,
        Episode episode,
        ProcessState process,
        ProcessDef def,
        HashSet<string> completedAtStart,
        int allocated,
        bool poolEmpty,
        int poolOutput)
    {
        ProcessPhase newPhase;
        BlockReason reason = BlockReason.None;

        if (process.IsCompleted)
        {
            newPhase = ProcessPhase.Completed;
        }
        else if (!DepsReady(completedAtStart, def))
        {
            newPhase = ProcessPhase.Waiting;
        }
        else if (allocated > 0)
        {
            newPhase = ProcessPhase.InProgress;
        }
        else
        {
            newPhase = ProcessPhase.Blocked;
            reason = poolEmpty
                ? BlockReason.NoStaff
                : poolOutput <= 0 ? BlockReason.Exhausted : BlockReason.Queued;
        }

        if (newPhase == process.Phase)
        {
            if (newPhase == ProcessPhase.Blocked && process.BlockReason != reason)
            {
                process.BlockReason = reason; // 原因变化不算状态变化，不发事件
            }

            return;
        }

        process.Phase = newPhase;
        process.BlockReason = reason;
        switch (newPhase)
        {
            case ProcessPhase.Waiting:
                Emit(new ProcessWaitingEvent(_state.WeekIndex, work.Title, episode.EpisodeId, episode.EpisodeNo, def.Id, def.Name));
                break;
            case ProcessPhase.Blocked:
                Emit(new ProcessBlockedEvent(_state.WeekIndex, work.Title, episode.EpisodeId, episode.EpisodeNo, def.Id, def.Name, reason));
                break;
            case ProcessPhase.InProgress:
                Emit(new ProcessStartedEvent(_state.WeekIndex, work.Title, episode.EpisodeId, episode.EpisodeNo, def.Id, def.Name));
                break;
            case ProcessPhase.Completed:
                process.Quality = Math.Min(100, QualitySystem.ProcessQuality(_state, work, process, def) + process.PendingQualityBonus);
                process.PendingQualityBonus = 0;
                Emit(new ProcessCompletedEvent(_state.WeekIndex, work.Title, episode.EpisodeId, episode.EpisodeNo, def.Id, def.Name));
                break;
        }

        if (!episode.CompletedNotified && AllCompleted(episode))
        {
            episode.CompletedNotified = true;
            Emit(new EpisodeCompletedEvent(_state.WeekIndex, work.Title, episode.EpisodeId, episode.EpisodeNo));
        }
    }

    private int CompareDemand(Demand x, Demand y)
    {
        int c = DeadlineWeek(x.Episode).CompareTo(DeadlineWeek(y.Episode));
        if (c != 0)
        {
            return c;
        }

        c = x.Work.Id.CompareTo(y.Work.Id);
        if (c != 0)
        {
            return c;
        }

        // 同作品同截止周：按播出槽位（与旧版「话数」排序在无总集篇时等价），再以 EpisodeId 兜底保证全序。
        c = x.Episode.AirSlot.CompareTo(y.Episode.AirSlot);
        if (c != 0)
        {
            return c;
        }

        return x.Episode.EpisodeId.CompareTo(y.Episode.EpisodeId);
    }

    /// <summary>交片周 = 播出周 − deliveryLeadWeeks；未定档排在最后。</summary>
    private int DeadlineWeek(Episode episode)
    {
        return episode.BroadcastWeekIndex > 0
            ? episode.BroadcastWeekIndex - _state.Data.Balance.DeliveryLeadWeeks
            : int.MaxValue;
    }

    private bool IsOvertime(Employee employee, string processId)
    {
        return employee.IsOvertime || _state.OvertimeProcessIds.Contains(processId);
    }

    private static void AddContribution(ProcessState process, int employeeId, int points)
    {
        foreach (Contribution contribution in process.Contributions)
        {
            if (contribution.EmployeeId == employeeId)
            {
                contribution.Points += points;
                return;
            }
        }

        int insertAt = 0;
        while (insertAt < process.Contributions.Count && process.Contributions[insertAt].EmployeeId < employeeId)
        {
            insertAt++;
        }

        process.Contributions.Insert(insertAt, new Contribution { EmployeeId = employeeId, Points = points });
    }

    private static ProcessState? FindProcess(Episode episode, string processId)
    {
        foreach (ProcessState process in episode.Processes)
        {
            if (process.ProcessId == processId)
            {
                return process;
            }
        }

        return null;
    }

    private static bool DepsReady(HashSet<string> completed, ProcessDef def)
    {
        foreach (string upstream in def.DependsOn)
        {
            if (!completed.Contains(upstream))
            {
                return false;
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

    private void SettleFatigue(Dictionary<int, bool> worked)
    {
        BalanceDef balance = _state.Data.Balance;
        foreach (Employee employee in _state.Employees)
        {
            if (worked.TryGetValue(employee.Id, out bool overtime))
            {
                if (overtime)
                {
                    employee.Fatigue = Math.Min(balance.MaxFatigue, employee.Fatigue + balance.OvertimeNetFatiguePerWeek);
                }
                else if (employee.Fatigue > balance.NormalFatigueCap)
                {
                    // 高于正常工时平衡点（长期加班后恢复正常工时）：逐步回落，不瞬间清空。
                    employee.Fatigue = Math.Max(balance.NormalFatigueCap, employee.Fatigue - balance.NormalFatigueDeclinePerWeek);
                }
                else if (employee.Fatigue < balance.NormalFatigueCap)
                {
                    // 正常工时的平衡点：到 normalFatigueCap 后不再累积，可长期维持。
                    employee.Fatigue = Math.Min(balance.NormalFatigueCap, employee.Fatigue + balance.NormalNetFatiguePerWeek);
                }
            }
            else
            {
                employee.Fatigue = Math.Max(0, employee.Fatigue - balance.FatigueRecoveryPerIdleWeek);
            }
        }
    }

    private void Emit(GameEvent gameEvent) => _state.PendingEvents.Add(gameEvent);
}
