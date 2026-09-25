using AnimeStudio.Core.Model;

namespace AnimeStudio.Core.Common;

/// <summary>一周推进完成。</summary>
public sealed class WeekPassedEvent : GameEvent
{
    public GameDate Date { get; }

    public WeekPassedEvent(int weekIndex, GameDate date) : base(weekIndex)
    {
        Date = date;
    }
}
