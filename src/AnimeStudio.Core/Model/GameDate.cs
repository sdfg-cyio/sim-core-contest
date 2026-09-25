namespace AnimeStudio.Core.Model;

/// <summary>游戏内日期。原型简化：1 个月 = 4 周，1 年 = 48 周（见 GameClock）。</summary>
public readonly struct GameDate
{
    public int Year { get; }
    public int Month { get; }
    public int WeekOfMonth { get; }

    public GameDate(int year, int month, int weekOfMonth)
    {
        Year = year;
        Month = month;
        WeekOfMonth = weekOfMonth;
    }

    public override string ToString() => $"{Year}年{Month}月 第{WeekOfMonth}周";
}
