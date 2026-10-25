using System.Collections.Generic;

namespace AnimeStudio.Core.Model;

/// <summary>
/// 第 N 话 × 某道工序 的生产进度。
/// 工作量内部用点数，显示层换算为张数（「原画 2,840 / 3,500 张」）。
/// Phase / BlockReason 持久化在快照中，读档后不会重复发事件；
/// Contributions 按员工 ID 排序记录每人累计完成的点数，质量系统（v0.6）按点数加权计算工序质量。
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

    /// <summary>工序质量 0～100，完工时由 QualitySystem.ProcessQuality 写入（一次）；未完工为 0。</summary>
    public int Quality { get; set; }

    /// <summary>工序分数（v0.19，不封顶），完工时与 Quality 一起写入；Quality = 它相对市场基准的 0～100 质量。</summary>
    public int Score { get; set; }

    /// <summary>待叠加的质量加成（v0.7 事件 process.bonus，返修中时暂存，完工写质量时叠加并清零）。</summary>
    public int PendingQualityBonus { get; set; }

    /// <summary>玩家返工次数（v0.20.1，RetakeCommand）。0 不写进快照。</summary>
    [Newtonsoft.Json.JsonProperty(DefaultValueHandling = Newtonsoft.Json.DefaultValueHandling.Ignore)]
    public int Retakes { get; set; }

    /// <summary>v0.28 事件 process.hold：还要暂停几周（流水线跳过这道工序，每跳过一周减 1）。0 不写进快照。</summary>
    [Newtonsoft.Json.JsonProperty(DefaultValueHandling = Newtonsoft.Json.DefaultValueHandling.Ignore)]
    public int HoldWeeks { get; set; }

    public bool IsCompleted => WorkloadDone >= WorkloadTotal;

    /// <summary>完成度 0～1000（千分比，向下取整），UI 进度条用。交片判定走 ScheduleSystem 的整数加权公式。</summary>
    public int Completion => WorkloadTotal <= 0 ? 0 : WorkloadDone * 1000 / WorkloadTotal;
}

/// <summary>
/// 单个贡献者对一道工序的累计贡献（点数）。
/// 员工：EmployeeId &gt; 0、OutsourcerId 为 null；外包（v0.13）：EmployeeId = 0、OutsourcerId = 外包公司 ID。
/// 排序：外包在前（按 ID 序数），员工在后（按 Id 升序）。
/// </summary>
public sealed class Contribution
{
    public int EmployeeId { get; set; }

    public int Points { get; set; }

    /// <summary>外包公司 ID（v0.13）；员工贡献为 null（不写进快照，旧档结构不变）。</summary>
    [Newtonsoft.Json.JsonProperty(NullValueHandling = Newtonsoft.Json.NullValueHandling.Ignore)]
    public string? OutsourcerId { get; set; }

    [Newtonsoft.Json.JsonIgnore]
    public bool IsOutsourced => OutsourcerId is not null;
}
