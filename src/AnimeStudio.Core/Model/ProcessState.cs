using System.Collections.Generic;

namespace AnimeStudio.Core.Model;

/// <summary>
/// 第 N 话 × 某道工序 的生产进度。
/// 工作量内部用点数，显示层换算为张数（「原画 2,840 / 3,500 张」）。
/// </summary>
public sealed class ProcessState
{
    /// <summary>工序 ID（processes.json）。</summary>
    public string ProcessId { get; set; } = string.Empty;

    /// <summary>本话该工序总工作量（点数），立项时由基线 × 话型负担等确定。</summary>
    public int WorkloadTotal { get; set; }

    /// <summary>已完成工作量（点数）。</summary>
    public int WorkloadDone { get; set; }

    /// <summary>参与者员工 ID 列表（当前排班）。</summary>
    public List<int> AssignedEmployeeIds { get; } = new();

    /// <summary>工序质量 0～100，W4 产能/质量公式接入时写入。</summary>
    public double Quality { get; set; }

    public bool IsCompleted => WorkloadDone >= WorkloadTotal;

    /// <summary>完成度 0～1，强行交片判定（70% 阈值）与 UI 进度条用。</summary>
    public double Completion => WorkloadTotal <= 0 ? 0 : (double)WorkloadDone / WorkloadTotal;
}
