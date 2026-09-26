namespace AnimeStudio.Core.Model;

/// <summary>
/// 待决事项：某话交片周完成度不足 70%，玩家必须三选一（延期/总集篇/未完成版）。
/// 存在待决事项时 Simulation.AdvanceWeek 拒绝推进（抛异常），快照持久化。
/// </summary>
public sealed class PendingDecision
{
    public int Id { get; set; }

    /// <summary>发生周（交片周）。</summary>
    public int WeekIndex { get; set; }

    public int WorkId { get; set; }

    public int EpisodeIndex { get; set; }

    /// <summary>交片时的加权完成度 0～1000（千分比）。</summary>
    public int Completion { get; set; }
}
