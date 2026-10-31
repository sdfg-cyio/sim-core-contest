using AnimeStudio.Core.Common;

namespace AnimeStudio.Core.Model;

/// <summary>研究项开始推进、付了费（v0.34）。</summary>
public sealed class ResearchStartedEvent : GameEvent
{
    public string ResearchId { get; }

    public string Name { get; }

    /// <summary>付了多少（万日元）。</summary>
    public long Cost { get; }

    public ResearchStartedEvent(int weekIndex, string researchId, string name, long cost) : base(weekIndex)
    {
        ResearchId = researchId;
        Name = name;
        Cost = cost;
    }
}

/// <summary>研究项完成（v0.34）。</summary>
public sealed class ResearchCompletedEvent : GameEvent
{
    public string ResearchId { get; }

    public string Name { get; }

    /// <summary>题材在现实首次年份之前做出来（先驱）。</summary>
    public bool Pioneer { get; }

    public ResearchCompletedEvent(int weekIndex, string researchId, string name, bool pioneer) : base(weekIndex)
    {
        ResearchId = researchId;
        Name = name;
        Pioneer = pioneer;
    }
}
