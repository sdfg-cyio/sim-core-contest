namespace AnimeStudio.Core.Model;

/// <summary>
/// GameState 的可序列化快照（存档权威数据）。
/// 序列化使用 Newtonsoft.Json；字段只增不改语义，保证旧档可读。
/// </summary>
public sealed class GameSnapshot
{
    public int WeekIndex { get; set; }
    public int StartYear { get; set; }
    public ulong RngState { get; set; }
    public ulong RngIncrement { get; set; }
}
