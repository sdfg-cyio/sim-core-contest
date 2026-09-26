using Newtonsoft.Json;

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

    /// <summary>落下的那一话（Episode.EpisodeId，全局唯一）。</summary>
    public int EpisodeId { get; set; }

    /// <summary>交片时的加权完成度 0～1000（千分比）。</summary>
    public int Completion { get; set; }

    /// <summary>schema v1 字段 "EpisodeIndex"（制作编号）。只写不读，由 SnapshotMigrations v1→v2 映射为 EpisodeId。</summary>
    [JsonProperty("EpisodeIndex")]
    private int LegacyEpisodeIndexSetter
    {
        set => LegacyEpisodeIndex = value;
    }

    [JsonIgnore]
    internal int LegacyEpisodeIndex { get; set; }
}
