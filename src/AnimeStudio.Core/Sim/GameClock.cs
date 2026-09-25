using AnimeStudio.Core.Model;

namespace AnimeStudio.Core.Sim;

/// <summary>周序号 → 游戏日期 的纯函数换算。</summary>
public static class GameClock
{
    /// <summary>原型简化：1 个月固定 4 周，1 年 48 周。12 话季番恰好占一个季度（3 个月）。</summary>
    public const int WeeksPerMonth = 4;

    public const int WeeksPerYear = WeeksPerMonth * 12;

    public static GameDate GetDate(int weekIndex, int startYear)
    {
        int year = startYear + weekIndex / WeeksPerYear;
        int weekInYear = weekIndex % WeeksPerYear;
        return new GameDate(year, weekInYear / WeeksPerMonth + 1, weekInYear % WeeksPerMonth + 1);
    }
}
