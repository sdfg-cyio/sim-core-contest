using System.Collections.Generic;
using Newtonsoft.Json;

namespace AnimeStudio.Core.Model;

/// <summary>
/// 第 N 话 × 某道工序 的生产进度。
/// 工作量内部用点数，显示层换算为张数（「原画 2,840 / 3,500 张」）。
/// Phase / BlockReason 持久化在快照中，读档后不会重复发事件；
/// Contributions 按员工 ID 排序记录每人累计完成的点数和贡献分（v0.31 累加制：贡献分在干活那周当场算好）。
/// </summary>
public sealed class ProcessState
{
    /// <summary>工序 ID（processes.json）。</summary>
    public string ProcessId { get; set; } = string.Empty;

    /// <summary>本话该工序总工作量（点数），立项时由基线 × 话型负担 × 预算档确定；部门工程包、事件可以再改。</summary>
    public int WorkloadTotal { get; set; }

    /// <summary>已完成工作量（点数）。</summary>
    public int WorkloadDone { get; set; }

    /// <summary>
    /// v0.31 基准工作量（点数）：立项（或换卡）时的「标准工作量 × 预算档基准‰」，之后工程包、事件改工作量都不动它（对齐决议第 26 条）。
    /// 维度基准分 = 它 × 基准技能分值 ÷ contributionDivisor。
    /// </summary>
    public int BenchmarkLoad { get; set; }

    /// <summary>当前生命周期状态（持久化；只有变化时才发事件）。</summary>
    public ProcessPhase Phase { get; set; } = ProcessPhase.NotStarted;

    /// <summary>Blocked 原因（仅 Phase == Blocked 时有意义）。</summary>
    public BlockReason BlockReason { get; set; } = BlockReason.None;

    /// <summary>外包在前、员工按 ID 升序的累计贡献列表（每人一条，点数和贡献分都累加）。</summary>
    public List<Contribution> Contributions { get; set; } = new();

    /// <summary>工序质量 0～100 = Rating(工序分 + 固定加点, 基准)，完工、加成时写入；未完工为 0。</summary>
    public int Quality { get; set; }

    /// <summary>
    /// 工序分（v0.31 累加制）= Σ贡献分 + 纯外包分 + 自动精修分。不含固定加点（固定加点在百分比加成之后才加，见 BonusPoints）。
    /// </summary>
    public int Score { get; set; }

    /// <summary>固定加点（质量点，v0.31）：事件 bonus、工程包的「质量 +N」。1 点 = 该工序基准 × bonusRatioPerPoint‰，在百分比之后加。0 不写。</summary>
    [JsonProperty(DefaultValueHandling = DefaultValueHandling.Ignore)]
    public int BonusPoints { get; set; }

    /// <summary>v29 及以前的「待叠加质量加成」：读档时并入 BonusPoints（只读不写）。</summary>
    [JsonProperty("PendingQualityBonus")]
    private int LegacyPendingQualityBonus
    {
        set => BonusPoints += value;
    }

    /// <summary>v0.31 崩坏处数（这道工序 = 这一维）：干活时每 breakdownCheckPoints 点判定一次 + 交片时缺工作量折算。0 不写。</summary>
    [JsonProperty(DefaultValueHandling = DefaultValueHandling.Ignore)]
    public int Breakdowns { get; set; }

    /// <summary>v0.31 已判定过的崩坏次数（按完成量计，重做退回的部分不重复判定）。0 不写。</summary>
    [JsonProperty(DefaultValueHandling = DefaultValueHandling.Ignore)]
    public int BreakdownChecks { get; set; }

    /// <summary>v0.31 自动精修已经加到工序分里的分（上限 = 基准 × autoPolishCap‰）。0 不写。</summary>
    [JsonProperty(DefaultValueHandling = DefaultValueHandling.Ignore)]
    public int PolishScore { get; set; }

    /// <summary>自动精修攒下、还不够判一次修复（repairCheckPoints）的零头点数（v0.32 起；v0.31 是攒满 80 点必修 1 处的余数）。0 不写。</summary>
    [JsonProperty(DefaultValueHandling = DefaultValueHandling.Ignore)]
    public int RepairPoints { get; set; }

    /// <summary>v0.32 自动精修已经修掉的崩坏处数（Breakdowns 已经减去）。标记 episodeFlag repaired、字段 episode.repaired 读它。0 不写。</summary>
    [JsonProperty(DefaultValueHandling = DefaultValueHandling.Ignore)]
    public int Repaired { get; set; }

    /// <summary>v0.28 事件 process.hold：还要暂停几周（流水线跳过这道工序，每跳过一周减 1）。0 不写进快照。</summary>
    [JsonProperty(DefaultValueHandling = DefaultValueHandling.Ignore)]
    public int HoldWeeks { get; set; }

    public bool IsCompleted => WorkloadDone >= WorkloadTotal;

    /// <summary>完成度 0～1000（千分比，向下取整），UI 进度条用。交片判定走 ScheduleSystem 的整数加权公式。</summary>
    public int Completion => WorkloadTotal <= 0 ? 0 : WorkloadDone * 1000 / WorkloadTotal;
}

/// <summary>
/// 单个贡献者对一道工序的累计贡献。
/// 员工：EmployeeId &gt; 0、OutsourcerId 为 null；外包（v0.13）：EmployeeId = 0、OutsourcerId = 外包公司 ID。
/// 排序：外包在前（按 ID 序数），员工在后（按 Id 升序）。
/// </summary>
public sealed class Contribution
{
    public int EmployeeId { get; set; }

    public int Points { get; set; }

    /// <summary>累计贡献分（v0.31）：每周干活时按当时的技能当场算（点数 × 技能分值 ÷ contributionDivisor）。</summary>
    [JsonProperty(DefaultValueHandling = DefaultValueHandling.Ignore)]
    public int Score { get; set; }

    /// <summary>外包公司 ID（v0.13）；员工贡献为 null（不写进快照，旧档结构不变）。</summary>
    [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
    public string? OutsourcerId { get; set; }

    [JsonIgnore]
    public bool IsOutsourced => OutsourcerId is not null;
}
