namespace AnimeStudio.Core.Common;

/// <summary>
/// Core 向外输出的模拟事件基类。
/// Core 在 tick 过程中把事件写入 GameState.PendingEvents 队列，
/// 由驱动层（Console / Unity Adapter）在 tick 结束后统一取走——
/// 不使用回调委托，避免驱动层在 tick 中途读中间态、发 Command 造成重入。
/// </summary>
public abstract class GameEvent
{
    /// <summary>事件发生时的周序号（1 起）。</summary>
    public int WeekIndex { get; }

    protected GameEvent(int weekIndex)
    {
        WeekIndex = weekIndex;
    }
}
