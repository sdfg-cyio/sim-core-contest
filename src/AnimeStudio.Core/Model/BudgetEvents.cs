using AnimeStudio.Core.Common;

namespace AnimeStudio.Core.Model;

/// <summary>大制作（v0.25）：开播时被当成本季大作（Shrunk = false），或播出中缩水（Shrunk = true）。</summary>
public sealed class BigProductionEvent : GameEvent
{
    public int WorkId { get; }

    public string WorkTitle { get; }

    public bool Shrunk { get; }

    public BigProductionEvent(int weekIndex, int workId, string workTitle, bool shrunk) : base(weekIndex)
    {
        WorkId = workId;
        WorkTitle = workTitle;
        Shrunk = shrunk;
    }
}
