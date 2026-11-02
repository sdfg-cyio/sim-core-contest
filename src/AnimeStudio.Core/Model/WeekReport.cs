using System;
using System.Collections.Generic;

namespace AnimeStudio.Core.Model;

/// <summary>
/// 本周报告（v0.27，表现层用，只读）：Simulation.AdvanceWeek 末尾由 WeekReportBuilder 生成，挂在 GameState.LastWeekReport。
/// 不进快照 / 存档（读档后为 null，画面按「无本周数据」处理），不抽随机数、不改任何状态，所以指纹不变。
/// 画面用它在一周的演出时间里冒字、摆空座、亮加班灯、门牌倒计时、电视与播出大卡、深夜结算（开发.txt §15.3）。
/// </summary>
public sealed class WeekReport
{
    public int WeekIndex { get; set; }

    /// <summary>每个员工一条（含待命、请假），按员工 Id 升序。</summary>
    public List<StaffWeek> Staff { get; set; } = new();

    /// <summary>每个团队 / 专业部门一条，按团队 Id 升序。</summary>
    public List<RoomWeek> Rooms { get; set; } = new();

    /// <summary>本周播出的每一话（按播出事件顺序）。</summary>
    public List<AiringReport> Airings { get; set; } = new();

    /// <summary>本周资金变动明细；各条之和 = 本周资金变化（对不上的差额记在 kind = other）。</summary>
    public List<FinanceLine> Finance { get; set; } = new();
}

/// <summary>员工本周：在岗状态、按工序拆的贡献、产能倍率与成因。</summary>
public sealed class StaffWeek
{
    public int EmployeeId { get; set; }

    public Presence Presence { get; set; }

    /// <summary>本周贡献，按（话, 工序）拆；Σ Points = 本周实际投入的点数，Σ Score = 本周攒的分。</summary>
    public List<ProcessPoints> Points { get; set; } = new();

    /// <summary>v0.31 本周自动精修（没排上工序时）。</summary>
    public List<PolishPoints> Polish { get; set; } = new();

    /// <summary>实际产能 / 标称产能‰（标称 = 职种基础 × 速度；含疲劳、士气、加班）。</summary>
    public int CapacityPermille { get; set; }

    /// <summary>疲劳曲线‰（1000 = 不影响）。</summary>
    public int FatiguePermille { get; set; }

    /// <summary>士气曲线‰（1000 = 不影响，> 1000 = 高士气加成）。</summary>
    public int MoralePermille { get; set; }

    public CapacityCause Causes { get; set; }

    /// <summary>本周在加班（个人加班或所在工序全员加班）。</summary>
    public bool Overtime { get; set; }
}

/// <summary>一条贡献：OvertimePoints 是 Points 里加班带来的那部分（包含关系，不是另加）。</summary>
public sealed class ProcessPoints
{
    public string ProcessId { get; set; } = string.Empty;

    public int WorkId { get; set; }

    public int EpisodeId { get; set; }

    public int Points { get; set; }

    public int OvertimePoints { get; set; }

    /// <summary>v0.31：本周这条贡献攒下的分（头上冒的数字）。Σ Score = 本周贡献分。</summary>
    public int Score { get; set; }
}

/// <summary>v0.31 一条自动精修：修了几处崩坏、加了多少分（冒「修」字）。</summary>
public sealed class PolishPoints
{
    public string ProcessId { get; set; } = string.Empty;

    public int WorkId { get; set; }

    public int EpisodeId { get; set; }

    public int Repaired { get; set; }

    public int Score { get; set; }
}

/// <summary>在岗状态。表现层遇到不认识的值按 Working 处理（以后会加 Sick 等）。</summary>
public enum Presence
{
    /// <summary>这周出了点数（或在做工程包）。</summary>
    Working,

    /// <summary>在团队里但这周没活 / 待命。</summary>
    Idle,

    /// <summary>请假（LeaveWeeks > 0）。</summary>
    Leave,

    /// <summary>外派做外单。</summary>
    External,

    /// <summary>在培养室当学员。</summary>
    Training,

    /// <summary>v0.31：没排上工序，在给做完的话自动精修（StaffWeek.Polish）。</summary>
    Polishing,
}

/// <summary>产能被压低 / 抬高的原因。</summary>
[Flags]
public enum CapacityCause
{
    None = 0,

    /// <summary>疲劳曲线 &lt; 1000。</summary>
    Fatigue = 1,

    /// <summary>士气曲线 &lt; 1000。</summary>
    Morale = 2,

    /// <summary>在加班。</summary>
    Overtime = 4,
}

/// <summary>团队 / 部门本周。</summary>
public sealed class RoomWeek
{
    public int TeamId { get; set; }

    public bool IsDepartment { get; set; }

    /// <summary>挂在这个团队、还没播完的作品。</summary>
    public List<int> WorkIds { get; set; } = new();

    /// <summary>部门 / 外单在做的事：package:&lt;作品Id&gt;、external:&lt;工程包Id&gt;、contract:&lt;外单Id&gt;；没有为 null。</summary>
    public string? Activity { get; set; }

    /// <summary>距最近一话交片的周数（0 = 本周交）；没有待交的话为 null。</summary>
    public int? NextDeliveryWeeks { get; set; }

    /// <summary>按本周进度推算，最近一话到交片时达不到强行交片线。</summary>
    public bool AtRisk { get; set; }
}

/// <summary>本周播出的一话。</summary>
public sealed class AiringReport
{
    public int EpisodeId { get; set; }

    public int WorkId { get; set; }

    public int EpisodeNo { get; set; }

    public string EpisodeTypeId { get; set; } = string.Empty;

    /// <summary>本话评价 0～100（= Episode.OverallQuality；字母等级用 EventText.Grade）。</summary>
    public int Evaluation { get; set; }

    public long Viewers { get; set; }

    /// <summary>比上一话（同作品上一个播出的话）的观众变化；第一话 = Viewers。</summary>
    public long ViewersDelta { get; set; }

    /// <summary>本周名次上升最多的角色（都没变时取第一名）；作品没有角色为 null。</summary>
    public int? TopCharacterId { get; set; }

    public int TopCharacterRankFrom { get; set; }

    public int TopCharacterRankTo { get; set; }

    public AiringFlags Flags { get; set; }
}

/// <summary>播出标志（Core 判定；大卡触发条件）。</summary>
[Flags]
public enum AiringFlags
{
    None = 0,
    First = 1,
    Final = 2,
    GodAnimation = 4,
    Breakdown = 8,

    /// <summary>口碑爆：本话口碑带来的观众变化 ≥ balance.airing.viralPermille。</summary>
    Viral = 16,

    /// <summary>炎上：本话口碑带来的观众变化 ≤ −balance.airing.flamePermille。</summary>
    Flame = 32,

    /// <summary>v0.39 神曲。</summary>
    GodSong = 64,
}

/// <summary>资金变动一条（万，正 = 进账）。</summary>
public sealed class FinanceLine
{
    public string Kind { get; set; } = string.Empty;

    public long Amount { get; set; }

    public int? WorkId { get; set; }
}

/// <summary>FinanceLine.Kind 常量。</summary>
public static class FinanceKinds
{
    public const string Salary = "salary";
    public const string Rent = "rent";
    public const string License = "license";
    public const string Streaming = "streaming";
    public const string Commission = "commission";
    public const string Completion = "completion";
    public const string Outsource = "outsource";
    public const string Signing = "signing";
    public const string Package = "package";
    public const string Contract = "contract";

    /// <summary>v0.41 周边销售。</summary>
    public const string Merch = "merch";

    /// <summary>v0.42 版权合作（授权金 + 分成）。</summary>
    public const string Collab = "collab";
    public const string Other = "other";
}
