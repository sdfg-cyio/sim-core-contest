using System.Collections.Generic;

namespace AnimeStudio.Core.Model;

/// <summary>
/// 第 N 话 × 某道工序 的生产进度。
/// 工作量内部用点数，显示层换算为张数（「原画 2,840 / 3,500 张」）。
/// Phase / BlockReason 持久化在快照中，读档后不会重复发事件；
/// Contributions 按员工 ID 排序记录每人累计完成的点数，W4 按工作量加权计算质量用。
/// </summary>
public sealed class ProcessState
{
    /// <summary>工序 ID（processes.json）。</summary>
    public string ProcessId { get; set; } = string.Empty;

    /// <summary>本话该工序总工作量（点数），立项时由基线 × 话型负担等确定。</summary>
    public int WorkloadTotal { get; set; }

    /// <summary>已完成工作量（点数）。</summary>
    public int WorkloadDone { get; set; }

    /// <summary>当前生命周期状态（持久化；只有变化时才发事件）。</summary>
    public ProcessPhase Phase { get; set; } = ProcessPhase.NotStarted;

    /// <summary>Blocked 原因（仅 Phase == Blocked 时有意义）。</summary>
    public BlockReason BlockReason { get; set; } = BlockReason.None;

    /// <summary>按员工 ID 升序的累计贡献列表（每人一条，点数累加）。</summary>
    public List<Contribution> Contributions { get; set; } = new();

    /// <summary>工序质量 0～100，W4 产能/质量公式接入时写入。</summary>
    public int Quality { get; set; }

    public bool IsCompleted => WorkloadDone >= WorkloadTotal;

    /// <summary>完成度 0～1000（千分比，向下取整），UI 进度条用。交片判定走 ScheduleSystem 的整数加权公式。</summary>
    public int Completion => WorkloadTotal <= 0 ? 0 : WorkloadDone * 1000 / WorkloadTotal;
}

/// <summary>单个员工对一道工序的累计贡献（点数）。</summary>
public sealed class Contribution
{
    public int EmployeeId { get; set; }

    public int Points { get; set; }
}
