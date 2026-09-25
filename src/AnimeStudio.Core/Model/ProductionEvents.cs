using AnimeStudio.Core.Common;

namespace AnimeStudio.Core.Model;

// 按类型分文件更清晰，但生产事件字段高度同构，集中放一处。

/// <summary>工序开工：第一次有产能投入时发出。</summary>
public sealed class ProcessStartedEvent : GameEvent
{
    public string WorkTitle { get; }

    public int EpisodeIndex { get; }

    public string ProcessId { get; }

    public string ProcessName { get; }

    public ProcessStartedEvent(int weekIndex, string workTitle, int episodeIndex, string processId, string processName)
        : base(weekIndex)
    {
        WorkTitle = workTitle;
        EpisodeIndex = episodeIndex;
        ProcessId = processId;
        ProcessName = processName;
    }
}

/// <summary>工序完工。</summary>
public sealed class ProcessCompletedEvent : GameEvent
{
    public string WorkTitle { get; }

    public int EpisodeIndex { get; }

    public string ProcessId { get; }

    public string ProcessName { get; }

    public ProcessCompletedEvent(int weekIndex, string workTitle, int episodeIndex, string processId, string processName)
        : base(weekIndex)
    {
        WorkTitle = workTitle;
        EpisodeIndex = episodeIndex;
        ProcessId = processId;
        ProcessName = processName;
    }
}

/// <summary>上游未完成，本工序等待中。属于正常情况，不是瓶颈（每话只报一次）。</summary>
public sealed class ProcessWaitingEvent : GameEvent
{
    public string WorkTitle { get; }

    public int EpisodeIndex { get; }

    public string ProcessId { get; }

    public string ProcessName { get; }

    public ProcessWaitingEvent(int weekIndex, string workTitle, int episodeIndex, string processId, string processName)
        : base(weekIndex)
    {
        WorkTitle = workTitle;
        EpisodeIndex = episodeIndex;
        ProcessId = processId;
        ProcessName = processName;
    }
}

/// <summary>上游已完成但没有分配人员（也无可参与的产能），这才是瓶颈（每话只报一次）。</summary>
public sealed class ProcessBlockedEvent : GameEvent
{
    public string WorkTitle { get; }

    public int EpisodeIndex { get; }

    public string ProcessId { get; }

    public string ProcessName { get; }

    public ProcessBlockedEvent(int weekIndex, string workTitle, int episodeIndex, string processId, string processName)
        : base(weekIndex)
    {
        WorkTitle = workTitle;
        EpisodeIndex = episodeIndex;
        ProcessId = processId;
        ProcessName = processName;
    }
}

/// <summary>一话的全部工序完成。</summary>
public sealed class EpisodeCompletedEvent : GameEvent
{
    public string WorkTitle { get; }

    public int EpisodeIndex { get; }

    public EpisodeCompletedEvent(int weekIndex, string workTitle, int episodeIndex)
        : base(weekIndex)
    {
        WorkTitle = workTitle;
        EpisodeIndex = episodeIndex;
    }
}
