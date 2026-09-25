using System;
using System.Collections.Generic;
using System.IO;
using AnimeStudio.Core.Common;
using AnimeStudio.Core.Data;
using AnimeStudio.Core.Model;
using AnimeStudio.Core.Sim;
using Newtonsoft.Json;

namespace AnimeStudio.ConsoleDriver;

/// <summary>
/// 控制台驱动：不开 Unity 跑一局。
/// W2 场景：最小团队（1 编剧、1 演出、3 原画、2 动画、1 仕上摄影，配音外包）
/// 制作一话标准负担（load 2），锚点约 10 周、作画约占一半。
/// 用法：AnimeStudio.Console [--seed 12345] [--weeks 48] [--year 2003] [--data 路径]
/// </summary>
internal static class Program
{
    private static int Main(string[] args)
    {
        Dictionary<string, string> options = ParseArgs(args);
        ulong seed = 20260925UL;
        int weeks = 48;
        int startYear = 2003;
        string dataPath = "data";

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

        if (options.TryGetValue("data", out string? path) && !string.IsNullOrWhiteSpace(path))
        {
            dataPath = path;
        }

        DataLoadResult loadResult = DataLoader.Load(dataPath);
        if (!loadResult.Ok)
        {
            Console.WriteLine($"数据加载失败（{loadResult.Errors.Count} 个错误）：");
            foreach (string error in loadResult.Errors)
            {
                Console.WriteLine($"  - {error}");
            }

            return 1;
        }

        var state = new GameState(startYear, seed, loadResult.Data!);
        var sim = new Simulation(state);
        SetupMinimumTeam(state);
        AnimeWork work = ProductionSetup.CreateWork(state, "放学后，霸王龙在天台等我", "event");
        ProductionSetup.AutoAssignStaff(state, work);

        Console.WriteLine($"=== AnimeStudio 控制台驱动（W2：单话流水线）===");
        Console.WriteLine($"种子 {seed} | 开局 {startYear} 年 | 作品《{work.Title}》1 话 | 员工 {state.Employees.Count} 人");
        Console.WriteLine();

        for (int i = 0; i < weeks; i++)
        {
            sim.AdvanceWeek();
            PrintWeek(state, work);
            if (work.Episodes[0].CompletedNotified)
            {
                Console.WriteLine();
                Console.WriteLine($"第 {state.WeekIndex} 周全部工序完成。");
                break;
            }
        }

        Console.WriteLine();
        Console.WriteLine("快照指纹（同种子两次运行应完全一致）：");
        Console.WriteLine(JsonConvert.SerializeObject(state.Capture(), Formatting.Indented));
        return 0;
    }

    /// <summary>W2 数值锚点团队：配音外包（dubbing 无内部职种）。</summary>
    private static void SetupMinimumTeam(GameState state)
    {
        int id = 1;
        void Add(string name, string jobId) =>
            state.Employees.Add(new Employee { Id = id++, Name = name, JobId = jobId });

        Add("宫森", "screenwriter");
        Add("铃木", "director");
        Add("小林", "key-animator");
        Add("佐佐木", "key-animator");
        Add("田中", "key-animator");
        Add("山本", "inbetweener");
        Add("中村", "inbetweener");
        Add("井上", "finisher");
    }

    private static void PrintWeek(GameState state, AnimeWork work)
    {
        Console.WriteLine($"第 {state.WeekIndex,3} 周  {GameClock.GetDate(state.WeekIndex, state.StartYear)}");
        foreach (Episode episode in work.Episodes)
        {
            Console.Write($"  第{episode.Index}话  ");
            foreach (ProcessState process in episode.Processes)
            {
                ProcessDef def = state.Data.GetProcess(process.ProcessId)!;
                Console.Write($"{def.Name} {RenderProcess(state, process)}  ");
            }

            Console.WriteLine();
        }

        foreach (GameEvent e in state.PendingEvents)
        {
            string line = e switch
            {
                ProcessStartedEvent started => $"  事件：[{started.ProcessName}] 开工（第{started.EpisodeIndex}话）",
                ProcessCompletedEvent completed => $"  事件：[{completed.ProcessName}] 完工（第{completed.EpisodeIndex}话）",
                ProcessWaitingEvent waiting => $"  事件：[{waiting.ProcessName}] 等待上游（第{waiting.EpisodeIndex}话）",
                ProcessBlockedEvent blocked => $"  事件：⚠ [{blocked.ProcessName}] 堵塞：无人可做（第{blocked.EpisodeIndex}话）",
                EpisodeCompletedEvent done => $"  事件：第{done.EpisodeIndex}话全部完成 🎉",
                _ => null!,
            };

            if (line is not null)
            {
                Console.WriteLine(line);
            }
        }

        state.PendingEvents.Clear();
        Console.WriteLine();
    }

    /// <summary>工序渲染：完成 / 4 格进度条 + 点数 / 等待中 / ⚠堵塞。</summary>
    private static string RenderProcess(GameState state, ProcessState process)
    {
        if (process.IsCompleted)
        {
            return "完成";
        }

        if (process.WorkloadDone == 0)
        {
            return process.BlockedNotified ? "⚠堵塞" : "等待中";
        }

        const int blocks = 4;
        int filled = (int)Math.Floor(process.Completion * blocks + 1e-9);
        string bars = new string('█', filled) + new string('░', blocks - filled);
        return $"{bars} {process.WorkloadDone}/{process.WorkloadTotal}";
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
