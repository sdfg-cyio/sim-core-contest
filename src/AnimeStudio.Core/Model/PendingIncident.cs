using System.Collections.Generic;

namespace AnimeStudio.Core.Model;

/// <summary>
/// 已触发的事件实例（v0.7）。待处理时在 GameState.PendingIncidents；处理后（玩家选择或推进时自动走 default）移入 IncidentLog。
/// 不阻塞推进。Reason 记录触发原因（可追溯到玩家的哪个决定，如加班、排班、定档）。
/// </summary>
public sealed class PendingIncident
{
    public int Id { get; set; }

    /// <summary>触发周。</summary>
    public int WeekIndex { get; set; }

    /// <summary>incidents.json 中的事件 ID。</summary>
    public string IncidentId { get; set; } = string.Empty;

    /// <summary>对象员工（无则 0）。</summary>
    public int EmployeeId { get; set; }

    /// <summary>第二名员工（lowMoralePair，无则 0）。</summary>
    public int OtherEmployeeId { get; set; }

    /// <summary>团队（team 效果的作用范围，无则 0）。</summary>
    public int TeamId { get; set; }

    public int WorkId { get; set; }

    public int EpisodeId { get; set; }

    public string ProcessId { get; set; } = string.Empty;

    /// <summary>对象角色（fanDemand，v0.8；无则 0）。</summary>
    public int CharacterId { get; set; }

    /// <summary>冷却对象键（同 IncidentCooldown.TargetKey）。</summary>
    public string TargetKey { get; set; } = string.Empty;

    /// <summary>
    /// 追溯码：触发它的玩家决定。
    /// overtime:employee / overtime:process:&lt;工序&gt;（加班开关）、schedule（定档）、staffing（团队人员配置）、
    /// incident:&lt;事件实例 Id&gt;（之前某次事件的选择）、composition（系列构成：话型卡与主角色安排，v0.8）、initial（开局状态）。
    /// </summary>
    public string Cause { get; set; } = string.Empty;

    /// <summary>触发原因（可读文本，含追溯到的玩家决定）。</summary>
    public string Reason { get; set; } = string.Empty;

    /// <summary>处理时效果实际作用到的员工（按 Id 升序），用于后续事件追溯。</summary>
    public List<int> AffectedEmployeeIds { get; set; } = new();

    /// <summary>触发时的关键数值（疲劳、完成度、质量、占比等）。</summary>
    public int Value { get; set; }

    /// <summary>已选选项 ID；待处理时为空。</summary>
    public string ChoiceId { get; set; } = string.Empty;

    /// <summary>处理周；待处理时为 -1。</summary>
    public int ResolvedWeek { get; set; } = -1;

    /// <summary>是否由推进时自动走 default。</summary>
    public bool AutoResolved { get; set; }

    /// <summary>v0.28：本周画面里第几刻弹出（0～27，见 IncidentTime；只管先后，不对应周几 / 钟点）。</summary>
    public int Tick { get; set; }

    /// <summary>v0.28：触发时套好占位的标题与正文（存档里留着，改了数据也能看到当时说了什么）。</summary>
    public string Title { get; set; } = string.Empty;

    public string Body { get; set; } = string.Empty;
}

/// <summary>事件冷却：同一事件对同一对象在 ReadyWeek 之前不再触发。</summary>
public sealed class IncidentCooldown
{
    public string IncidentId { get; set; } = string.Empty;

    /// <summary>对象键（如 "e:12"、"ep:5"、"pair:3:7"）。</summary>
    public string TargetKey { get; set; } = string.Empty;

    /// <summary>WeekIndex ≥ ReadyWeek 时可再次触发。</summary>
    public int ReadyWeek { get; set; }
}
