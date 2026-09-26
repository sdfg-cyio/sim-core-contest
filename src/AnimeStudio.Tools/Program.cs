using System;
using System.Collections.Generic;
using System.Linq;
using AnimeStudio.Core.Common;
using AnimeStudio.Core.Data;
using AnimeStudio.Core.Model;
using AnimeStudio.Core.Sim;

namespace AnimeStudio.Tools;

/// <summary>
/// 开发工具集，零依赖手写解析，子命令形式：
///   simulate  场景模拟器：跑 12 话季番，输出结算与瓶颈报告（调平衡时靠它）
///   preview   评论区预览器（W7）：随机组合一键生成评论区
///   validate  数据校验器（W1～W2）：结构校验走 Core/Data 加载器，这里附加开发专用检查
/// </summary>
internal static class Program
{
    private static int Main(string[] args)
    {
        if (args.Length == 0)
        {
            PrintHelp();
            return 1;
        }

        switch (args[0].ToLowerInvariant())
        {
            case "simulate":
                return RunSimulate(args);

            case "preview":
                Console.WriteLine("评论区预览器：W7 实现。预期用法 preview --elements jk,dinosaur");
                return 0;

            case "validate":
                return RunValidate(args);

            default:
                Console.WriteLine($"未知命令：{args[0]}");
                PrintHelp();
                return 1;
        }
    }

    /// <summary>
    /// simulate [--team min|std] [--preweeks N] [--on-drop delay|recap|unfinished] [--overtime] [--seed N] [--weeks N] [--report bottleneck]
    /// 逐周采样状态，输出各工序利用率与排队/堵塞情况。
    /// </summary>
    private static int RunSimulate(string[] args)
    {
        Dictionary<string, string> options = ParseArgs(args);
        string team = options.TryGetValue("team", out string? t) && t == "std" ? "std" : "min";
        int preweeks = options.TryGetValue("preweeks", out string? p) && int.TryParse(p, out int pw) ? pw : 12;
        string onDrop = options.TryGetValue("on-drop", out string? d) ? d : "delay";
        bool overtime = options.ContainsKey("overtime");
        ulong seed = options.TryGetValue("seed", out string? s) && ulong.TryParse(s, out ulong sv) ? sv : 20260926UL;
        int maxWeeks = options.TryGetValue("weeks", out string? w) && int.TryParse(w, out int wv) ? wv : preweeks + 80;
        bool report = options.TryGetValue("report", out string? r) && r == "bottleneck";

        if (!Enum.TryParse(onDrop, true, out DropOption dropOption))
        {
            Console.WriteLine($"未知落下策略：{onDrop}");
            return 1;
        }

        DataLoadResult loadResult = DataLoader.Load(options.TryGetValue("data", out string? dataPath) ? dataPath : "data");
        if (!loadResult.Ok)
        {
            Console.WriteLine($"数据加载失败：{string.Join("\n", loadResult.Errors)}");
            return 1;
        }

        var state = new GameState(2003, seed, loadResult.Data!);
        var sim = new Simulation(state);
        if (team == "std")
        {
            ScenarioSetup.AddStandardTeam(state);
        }
        else
        {
            ScenarioSetup.AddMinimumTeam(state);
        }

        if (overtime)
        {
            foreach (Employee employee in state.Employees)
            {
                employee.IsOvertime = true;
            }
        }

        AnimeWork work = ScenarioSetup.CreateSeason(state, "模拟作品", preweeks);

        // 逐周采样：各工序 busy 周（有话 InProgress）/ demand 周（InProgress 或 Blocked）、堵塞原因计数。
        var busyWeeks = new Dictionary<string, int>();
        var demandWeeks = new Dictionary<string, int>();
        var blockedByReason = new Dictionary<string, Dictionary<BlockReason, int>>();
        foreach (ProcessDef process in state.Data.Processes)
        {
            busyWeeks[process.Id] = 0;
            demandWeeks[process.Id] = 0;
            blockedByReason[process.Id] = new Dictionary<BlockReason, int>();
        }

        var dropEpisodes = new List<int>();
        int bankedAtStart = -1;

        for (int i = 0; i < maxWeeks && !AllAired(work); i++)
        {
            sim.AdvanceWeek();

            if (bankedAtStart < 0 && state.WeekIndex == work.AirStartWeekIndex)
            {
                bankedAtStart = work.Episodes.Count(e => e.CompletedNotified);
            }

            while (state.PendingDecisions.Count > 0)
            {
                PendingDecision decision = state.PendingDecisions[0];
                dropEpisodes.Add(decision.EpisodeIndex);
                sim.ApplyCommand(new ResolveDeadlineCommand { DecisionId = decision.Id, Option = dropOption });
            }

            // 采样周末相位
            foreach (ProcessDef def in state.Data.Processes)
            {
                bool busy = false, demand = false;
                foreach (Episode episode in work.Episodes)
                {
                    ProcessState? process = episode.Processes.FirstOrDefault(pr => pr.ProcessId == def.Id);
                    if (process is null || process.IsCompleted)
                    {
                        continue;
                    }

                    if (process.Phase == ProcessPhase.InProgress)
                    {
                        busy = true;
                        demand = true;
                    }
                    else if (process.Phase == ProcessPhase.Blocked)
                    {
                        demand = true;
                    }
                }

                if (busy)
                {
                    busyWeeks[def.Id]++;
                }

                if (demand)
                {
                    demandWeeks[def.Id]++;
                }
            }

            // 堵塞事件（状态迁移）按原因计数
            foreach (GameEvent e in state.PendingEvents)
            {
                if (e is ProcessBlockedEvent blocked)
                {
                    Dictionary<BlockReason, int> counts = blockedByReason[blocked.ProcessId];
                    counts.TryGetValue(blocked.Reason, out int count);
                    counts[blocked.Reason] = count + 1;
                }
            }

            state.PendingEvents.Clear();
        }

        Console.WriteLine($"=== 模拟结果（{(team == "std" ? "标准团队" : "最小团队")} / 前置 {preweeks} 周 / {dropOption}" +
            $"{(overtime ? " / 全程加班" : string.Empty)} / 种子 {seed}）===");
        int aired = work.Episodes.Count(e => e.DeliveryStatus == DeliveryStatus.Aired);
        int forced = work.Episodes.Count(e => e.ForcedDelivery);
        int unfinished = work.Episodes.Count(e => e.Unfinished);
        Console.WriteLine($"共 {state.WeekIndex} 周 | 播出 {aired}/{work.Episodes.Count} 话（强行 {forced}、未完成 {unfinished}）");
        Console.WriteLine($"存稿（开播时已完成）：{Math.Max(0, bankedAtStart)} 话");
        if (dropEpisodes.Count > 0)
        {
            Console.WriteLine($"落下话数：{string.Join("、", dropEpisodes)}");
        }

        Employee? maxFatigue = state.Employees.OrderByDescending(e => e.Fatigue).FirstOrDefault();
        if (maxFatigue is not null)
        {
            Console.WriteLine(
                $"疲劳：最高 {maxFatigue.Name} {maxFatigue.Fatigue}/1000，平均 {state.Employees.Average(e => e.Fatigue):F0}");
        }

        if (report)
        {
            Console.WriteLine();
            Console.WriteLine("=== 工序瓶颈报告 ===");
            Console.WriteLine($"{"工序",-8} {"利用率",8} {"忙周",6} {"需求周",6} {"堵·没人",8} {"堵·疲劳",8} {"堵·排队",8}");
            foreach (ProcessDef def in state.Data.Processes)
            {
                int demand = demandWeeks[def.Id];
                int busy = busyWeeks[def.Id];
                double utilization = demand > 0 ? (double)busy / demand : 0;
                Dictionary<BlockReason, int> counts = blockedByReason[def.Id];
                counts.TryGetValue(BlockReason.NoStaff, out int noStaff);
                counts.TryGetValue(BlockReason.Exhausted, out int exhausted);
                counts.TryGetValue(BlockReason.Queued, out int queued);
                Console.WriteLine(
                    $"{def.Name,-8} {utilization,7:P0} {busy,6} {demand,6} {noStaff,8} {exhausted,8} {queued,8}");
            }
        }

        return 0;
    }

    private static bool AllAired(AnimeWork work)
    {
        return work.Episodes.Count > 0 && work.Episodes.All(e => e.DeliveryStatus == DeliveryStatus.Aired);
    }

    /// <summary>validate [data 路径]（默认 ./data）。结构校验走 Core/Data 加载器。</summary>
    private static int RunValidate(string[] args)
    {
        string dataPath = args.Length > 1 && !args[1].StartsWith('-') ? args[1] : "data";
        DataLoadResult result = DataLoader.Load(dataPath);

        if (result.Ok)
        {
            Console.WriteLine($"数据校验通过：{result.Data!.EpisodeTypes.Count} 张话型卡，{result.Data.Processes.Count} 道工序。");
            return 0;
        }

        Console.WriteLine($"数据校验失败（{result.Errors.Count} 个错误）：");
        foreach (string error in result.Errors)
        {
            Console.WriteLine($"  - {error}");
        }

        return 1;
    }

    private static Dictionary<string, string> ParseArgs(string[] args)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        for (int i = 1; i < args.Length; i++)
        {
            string key = args[i].TrimStart('-');
            if (i + 1 < args.Length && !args[i + 1].StartsWith('-'))
            {
                map[key] = args[i + 1];
                i++;
            }
            else
            {
                map[key] = string.Empty;
            }
        }

        return map;
    }

    private static void PrintHelp()
    {
        Console.WriteLine("AnimeStudio.Tools 子命令：");
        Console.WriteLine("  simulate  场景模拟器：simulate --team min|std --preweeks N --on-drop delay --report bottleneck");
        Console.WriteLine("  preview   评论区预览器（W7）");
        Console.WriteLine("  validate  数据校验器：validate [data 路径]");
    }
}
