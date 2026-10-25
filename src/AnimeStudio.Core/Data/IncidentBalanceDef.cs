namespace AnimeStudio.Core.Data;

/// <summary>
/// 事件节奏（v0.28，balance.json 的 incidents 段）。
///   每周最多 perWeek 个事件，其中风味事件（oncePerGame）最多 flavorPerWeek 个；超出的按 incidents.json 顺序丢弃（不排队、不抽随机数）。
///   process.assist 由 assistOutsourcer 这家外包接手（按它的单价收费）。
/// </summary>
public sealed class IncidentBalanceDef
{
    public int PerWeek { get; set; } = 2;

    public int FlavorPerWeek { get; set; } = 1;

    public string AssistOutsourcer { get; set; } = "freelance";
}
