using System;
using AnimeStudio.Core.Data;
using AnimeStudio.Core.Model;

namespace AnimeStudio.Core.Sim;

/// <summary>
/// 年代成本（v0.24，全程整数）：技能数字永远表示「在当时业界里的位置」，不随年份通胀；
/// 年份上涨的是每话工作量（作画张数、合成量）和工资 / 外包价 / 装修费。市场基准不再随年份涨（score.benchmarkYearGrowth = 0）。
/// v0.27.8：工作量倍率冻结在作品上（AnimeWork.EraWorkload），工序分和市场基准都 × 它（相对质量不变，变的是工期和成本）。
/// 基准年（eraAnchorYear）= 1000‰，之后每年复利。
/// </summary>
public static class EraSystem
{
    public static int Year(GameState state) => GameClock.GetDate(Math.Max(0, state.WeekIndex), state.StartYear).Year;

    /// <summary>每话工作量倍率‰（这一年）。</summary>
    public static int WorkloadFactor(GameState state) => Compound(state.Data.Balance.Talent.EraAnchorYear, Year(state), state.Data.Balance.Talent.WorkloadYearGrowth);

    /// <summary>工资 / 外包价倍率‰（这一年）。</summary>
    public static int CostFactor(GameState state) => Compound(state.Data.Balance.Talent.EraAnchorYear, Year(state), state.Data.Balance.Talent.SalaryYearGrowth);

    /// <summary>按成本倍率放大一个金额（万）。</summary>
    public static long Cost(GameState state, long amount) => amount * CostFactor(state) / 1000;

    public static int Compound(int anchor, int year, int growth)
    {
        long factor = 1000;
        for (int y = anchor; y < year && y < anchor + 200 && growth != 0; y++)
        {
            factor = factor * (1000 + growth) / 1000;
        }

        return (int)Math.Max(1, Math.Min(100_000, factor));
    }
}
