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
                if (Array.Exists(args, a => a == "--sweep"))
                {
                    return RunSweep(args);
                }

                return RunSimulate(args);

            case "sweep":
                return RunSweep(args);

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
                dropEpisodes.Add(work.Episodes.Single(e => e.EpisodeId == decision.EpisodeId).EpisodeNo);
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

    /// <summary>
    /// sweep [--seed N] [--inb N] [--fin N] [--ka-min N] [--ka-max N] [--pw 12,13,14]
    /// 1) 原画人数 × 前置周数二维扫描：输出 存稿/强行/落下首话（Delay 策略）。
    /// 2) 加班 1～12 周盈亏：单编剧先加班 K 周再正常工时，直到疲劳回到平衡点（计入恢复期），
    ///    与同周数全程正常工时的产出对比。
    /// </summary>
    private static int RunSweep(string[] args)
    {
        Dictionary<string, string> options = ParseArgs(args);
        ulong seed = options.TryGetValue("seed", out string? s) && ulong.TryParse(s, out ulong sv) ? sv : 20260926UL;
        int inbetweeners = options.TryGetValue("inb", out string? ib) && int.TryParse(ib, out int ibv) ? ibv : 2;
        int finishers = options.TryGetValue("fin", out string? fn) && int.TryParse(fn, out int fnv) ? fnv : 2;

        DataLoadResult loadResult = DataLoader.Load(options.TryGetValue("data", out string? dataPath) ? dataPath : "data");
        if (!loadResult.Ok)
        {
            Console.WriteLine($"数据加载失败：{string.Join("\n", loadResult.Errors)}");
            return 1;
        }

        GameData data = loadResult.Data!;
        int[] preweekList = options.TryGetValue("pw", out string? pwList) && pwList.Length > 0
            ? Array.ConvertAll(pwList.Split(','), int.Parse)
            : new[] { 8, 10, 12, 14, 16, 18, 20 };

        Console.WriteLine($"=== 季扫描（编剧 1、演出 1、动画 {inbetweeners}、仕上 {finishers}；Delay；种子 {seed}）===");
        Console.WriteLine("格式：存稿/强行/首落（- 表示未落下）");
        Console.Write($"{"原画\\前置",-10}");
        foreach (int pw in preweekList)
        {
            Console.Write($"{pw,12}");
        }

        Console.WriteLine();
        int kaMin = options.TryGetValue("ka-min", out string? kmin) && int.TryParse(kmin, out int kminv) ? kminv : 2;
        int kaMax = options.TryGetValue("ka-max", out string? kmax) && int.TryParse(kmax, out int kmaxv) ? kmaxv : 8;
        for (int ka = kaMin; ka <= kaMax; ka++)
        {
            Console.Write($"{ka,-10}");
            foreach (int pw in preweekList)
            {
                SeasonResult r = RunSeasonQuiet(data, seed, ka, inbetweeners, finishers, pw);
                string first = r.FirstDrop > 0 ? r.FirstDrop.ToString() : "-";
                Console.Write($"{$"{r.Banked}/{r.Forced}/{first}",12}");
            }

            Console.WriteLine();
        }

        Console.WriteLine();
        Console.WriteLine("=== 加班盈亏（单编剧，加班 K 周后正常工时至疲劳回到平衡点）===");
        Console.WriteLine($"{"K",4} {"总周数",6} {"加班产出",8} {"正常产出",8} {"净",6} {"峰值疲劳",8}");
        for (int k = 1; k <= 12; k++)
        {
            (int horizon, int overtimeOutput, int peak) = RunOvertimeBurst(data, seed, k);
            int normalOutput = RunNormalOutput(data, seed, horizon);
            Console.WriteLine($"{k,4} {horizon,6} {overtimeOutput,8} {normalOutput,8} {overtimeOutput - normalOutput,6} {peak,8}");
        }

        return 0;
    }

    private readonly struct SeasonResult
    {
        public SeasonResult(int banked, int forced, int firstDrop)
        {
            Banked = banked;
            Forced = forced;
            FirstDrop = firstDrop;
        }

        public int Banked { get; }
        public int Forced { get; }
        public int FirstDrop { get; }
    }

    private static SeasonResult RunSeasonQuiet(GameData data, ulong seed, int keyAnimators, int inbetweeners, int finishers, int preweeks)
    {
        var state = new GameState(2003, seed, data);
        // 扫描可能超过默认房间容量：把团队 1 的房间放大到本次人数。
        state.Teams[0].RoomCapacity = Math.Max(state.Teams[0].RoomCapacity, 2 + keyAnimators + inbetweeners + finishers);
        var sim = new Simulation(state);
        int id = 1;
        void Add(string jobId, int count)
        {
            for (int i = 0; i < count; i++)
            {
                state.AddEmployee(ScenarioSetup.CreateEmployee(state, id, $"{jobId}-{id}", jobId));
                id++;
            }
        }

        Add("screenwriter", 1);
        Add("director", 1);
        Add("key-animator", keyAnimators);
        Add("inbetweener", inbetweeners);
        Add("finisher", finishers);

        AnimeWork work = ScenarioSetup.CreateSeason(state, "扫描", preweeks);
        int banked = -1, firstDrop = 0;
        for (int i = 0; i < preweeks + 80 && !AllAired(work); i++)
        {
            sim.AdvanceWeek();
            if (banked < 0 && state.WeekIndex == work.AirStartWeekIndex)
            {
                banked = work.Episodes.Count(e => e.CompletedNotified);
            }

            while (state.PendingDecisions.Count > 0)
            {
                PendingDecision decision = state.PendingDecisions[0];
                if (firstDrop == 0)
                {
                    firstDrop = work.Episodes.Single(e => e.EpisodeId == decision.EpisodeId).EpisodeNo;
                }

                sim.ApplyCommand(new ResolveDeadlineCommand { DecisionId = decision.Id, Option = DropOption.Delay });
            }

            state.PendingEvents.Clear();
        }

        return new SeasonResult(Math.Max(0, banked), work.Episodes.Count(e => e.ForcedDelivery), firstDrop);
    }

    /// <summary>单编剧、足量未定档脚本，返回 (state, sim, work)。</summary>
    private static (GameState, Simulation, AnimeWork) NewScriptBench(GameData data, ulong seed)
    {
        var state = new GameState(2003, seed, data);
        state.AddEmployee(ScenarioSetup.CreateEmployee(state, 1, "编剧", "screenwriter"));
        var sim = new Simulation(state);
        var types = new string[60];
        Array.Fill(types, "event");
        AnimeWork work = ProductionSetup.CreateWork(state, "盈亏", 0, types);
        foreach (Episode episode in work.Episodes)
        {
            episode.BroadcastWeekIndex = 0;
        }

        return (state, sim, work);
    }

    private static int ScriptOutput(AnimeWork work) =>
        work.Episodes.Sum(e => e.Processes.Single(p => p.ProcessId == "script").WorkloadDone);

    private static (int Horizon, int Output, int Peak) RunOvertimeBurst(GameData data, ulong seed, int overtimeWeeks)
    {
        (GameState state, Simulation sim, AnimeWork work) = NewScriptBench(data, seed);
        Employee writer = state.Employees[0];
        writer.IsOvertime = true;
        int peak = 0, weeks = 0;
        for (; weeks < overtimeWeeks; weeks++)
        {
            sim.AdvanceWeek();
            state.PendingEvents.Clear();
            peak = Math.Max(peak, writer.Fatigue);
        }

        writer.IsOvertime = false;
        while (writer.Fatigue > data.Balance.NormalFatigueCap && weeks < 200)
        {
            sim.AdvanceWeek();
            state.PendingEvents.Clear();
            weeks++;
        }

        return (weeks, ScriptOutput(work), peak);
    }

    private static int RunNormalOutput(GameData data, ulong seed, int weeks)
    {
        (GameState state, Simulation sim, AnimeWork work) = NewScriptBench(data, seed);
        for (int i = 0; i < weeks; i++)
        {
            sim.AdvanceWeek();
            state.PendingEvents.Clear();
        }

        return ScriptOutput(work);
    }

    private static bool AllAired(AnimeWork work)
    {
        return work.Episodes.Count > 0 && work.Episodes.All(e => e.DeliveryStatus == DeliveryStatus.Aired);
    }

    /// <summary>validate [data 路径]（默认 ./data）。结构校验走 Core/Data 加载器。</summary>
    private static int RunValidate(string[] args)
    {
        // validate [基础目录] [叠加目录…]：v0.8 起可以一次校验叠加后的结果（Mod 作者用）。
        var dataPaths = new List<string>();
        for (int i = 1; i < args.Length && !args[i].StartsWith('-'); i++)
        {
            dataPaths.Add(args[i]);
        }

        if (dataPaths.Count == 0)
        {
            dataPaths.Add("data");
        }

        DataLoadResult result = DataLoader.Load(dataPaths.ToArray());

        if (result.Ok)
        {
            GameData data = result.Data!;
            Console.WriteLine(
                $"数据校验通过（{string.Join(" + ", data.Namespaces)}）：{data.EpisodeTypes.Count} 张话型卡，{data.Processes.Count} 道工序，" +
                $"{data.Incidents.Count} 个事件，{data.Archetypes.Count} 个角色原型，{data.AudienceNotes.Count} 条观众印象规则。");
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
        Console.WriteLine("  sweep     参数扫描：原画×前置二维表 + 加班 1～12 周盈亏（等价 simulate --sweep）");
        Console.WriteLine("  preview   评论区预览器（W7）");
        Console.WriteLine("  validate  数据校验器：validate [基础目录] [叠加目录…]");
    }
}
