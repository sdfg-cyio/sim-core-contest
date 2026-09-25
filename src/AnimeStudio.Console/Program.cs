using System;
using System.Collections.Generic;
using AnimeStudio.Core.Common;
using AnimeStudio.Core.Model;
using AnimeStudio.Core.Sim;
using Newtonsoft.Json;

namespace AnimeStudio.ConsoleDriver;

/// <summary>
/// 控制台驱动：不开 Unity 跑一局。
/// 用法：AnimeStudio.Console [--seed 12345] [--weeks 48] [--year 2003]
/// </summary>
internal static class Program
{
    private static int Main(string[] args)
    {
        Dictionary<string, string> options = ParseArgs(args);
        ulong seed = 20260925UL;
        int weeks = 48;
        int startYear = 2003;

        if (options.TryGetValue("seed", out string? seedText) && ulong.TryParse(seedText, out ulong parsedSeed))
        {
            seed = parsedSeed;
        }

        if (options.TryGetValue("weeks", out string? weeksText) && int.TryParse(weeksText, out int parsedWeeks))
        {
            weeks = parsedWeeks;
        }

        if (options.TryGetValue("year", out string? yearText) && int.TryParse(yearText, out int parsedYear))
        {
            startYear = parsedYear;
        }

        var state = new GameState(startYear, seed);
        var sim = new Simulation(state);

        Console.WriteLine($"=== AnimeStudio 控制台驱动 === 种子 {seed} | 开局 {startYear} 年 | 推进 {weeks} 周");
        Console.WriteLine();

        for (int i = 0; i < weeks; i++)
        {
            sim.AdvanceWeek();
            DrainEvents(state);
        }

        Console.WriteLine();
        Console.WriteLine($"完成 {weeks} 周，最终日期 {GameClock.GetDate(state.WeekIndex, state.StartYear)}");
        Console.WriteLine("快照指纹（同种子两次运行应完全一致）：");
        Console.WriteLine(JsonConvert.SerializeObject(state.Capture(), Formatting.Indented));
        return 0;
    }

    /// <summary>tick 结束后统一取走事件——驱动层不介入模拟过程。</summary>
    private static void DrainEvents(GameState state)
    {
        foreach (GameEvent e in state.PendingEvents)
        {
            if (e is WeekPassedEvent week)
            {
                Console.WriteLine($"  第 {week.WeekIndex,3} 周  {week.Date}");
            }
        }

        state.PendingEvents.Clear();
    }

    private static Dictionary<string, string> ParseArgs(string[] args)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i + 1 < args.Length; i += 2)
        {
            map[args[i].TrimStart('-')] = args[i + 1];
        }

        return map;
    }
}
