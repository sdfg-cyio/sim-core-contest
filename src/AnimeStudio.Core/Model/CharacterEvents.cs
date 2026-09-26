using System.Collections.Generic;
using AnimeStudio.Core.Common;

namespace AnimeStudio.Core.Model;

/// <summary>一名演员在本话播出后的人气（v0.8）。Rank 1 起，作品内按人气降序、Id 升序。</summary>
public sealed class PopularityEntry
{
    public int CharacterId { get; set; }

    public string Name { get; set; } = string.Empty;

    public int Popularity { get; set; }

    /// <summary>本话带来的关注度（点）。</summary>
    public int Gain { get; set; }

    public int Rank { get; set; }

    public int PreviousRank { get; set; }

    /// <summary>是否本话主角色。</summary>
    public bool Featured { get; set; }
}

/// <summary>一话播出后演员人气榜（v0.8）。总集篇不发。</summary>
public sealed class PopularityChangedEvent : GameEvent
{
    public string WorkTitle { get; }

    public int EpisodeId { get; }

    public int EpisodeNo { get; }

    public IReadOnlyList<PopularityEntry> Entries { get; }

    public PopularityChangedEvent(int weekIndex, string workTitle, int episodeId, int episodeNo, List<PopularityEntry> entries)
        : base(weekIndex)
    {
        WorkTitle = workTitle;
        EpisodeId = episodeId;
        EpisodeNo = episodeNo;
        Entries = entries;
    }
}

/// <summary>换卡（v0.8）：未开工的话换了话型卡或主角色。</summary>
public sealed class EpisodeCardSwappedEvent : GameEvent
{
    public string WorkTitle { get; }

    public int EpisodeId { get; }

    public int EpisodeNo { get; }

    public string OldTypeId { get; }

    public string NewTypeId { get; }

    public IReadOnlyList<int> OldCharacterIds { get; }

    public IReadOnlyList<int> NewCharacterIds { get; }

    /// <summary>开播后换卡时被撤下、失去关注度的原主角色。</summary>
    public IReadOnlyList<int> DisappointedCharacterIds { get; }

    /// <summary>作废的已完成工作量（点数，锁卡工序之前的进度，如脚本；v0.8.1）。</summary>
    public int DiscardedWork { get; }

    public EpisodeCardSwappedEvent(
        int weekIndex, string workTitle, int episodeId, int episodeNo, string oldTypeId, string newTypeId,
        List<int> oldCharacterIds, List<int> newCharacterIds, List<int> disappointedCharacterIds, int discardedWork)
        : base(weekIndex)
    {
        DiscardedWork = discardedWork;
        WorkTitle = workTitle;
        EpisodeId = episodeId;
        EpisodeNo = episodeNo;
        OldTypeId = oldTypeId;
        NewTypeId = newTypeId;
        OldCharacterIds = oldCharacterIds;
        NewCharacterIds = newCharacterIds;
        DisappointedCharacterIds = disappointedCharacterIds;
    }
}

/// <summary>作品完结后的观众印象与期待清单（v0.8），紧跟 WorkEvaluatedEvent。</summary>
public sealed class AudienceReactionEvent : GameEvent
{
    public int WorkId { get; }

    public string WorkTitle { get; }

    public IReadOnlyList<AudienceNote> Impressions { get; }

    public IReadOnlyList<AudienceNote> Expectations { get; }

    public AudienceReactionEvent(int weekIndex, int workId, string workTitle, List<AudienceNote> impressions, List<AudienceNote> expectations)
        : base(weekIndex)
    {
        WorkId = workId;
        WorkTitle = workTitle;
        Impressions = impressions;
        Expectations = expectations;
    }
}
