using System;
using System.Collections.Generic;
using System.Linq;
using AnimeStudio.Core.Common;
using AnimeStudio.Core.Content;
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
internal static partial class Program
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
                return RunPreview(args);

            case "validate":
                return RunValidate(args);

            case "batch":
                return RunBatch(args);

            case "score":
                return RunScore(args);

            case "review":
                return RunReview(args);

            case "playlog":
                return RunPlayLog(args);

            case "market":
                return RunMarket(args);

            case "incidents":
                return RunIncidentCatalog(args);

            case "finance":
                return RunFinance(args);

            case "conditions":
                return RunConditions(args);

            case "ai-audience":
                return RunAiAudience(args);

            case "ai-advisor":
                return RunAiAdvisor(args);

            case "demo-save":
                return RunDemoSave(args);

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

        Console.WriteLine($"=== 季扫描（编剧 1、演出 1、动画 {inbetweeners}、摄影·CG {finishers}；Delay；种子 {seed}）===");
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
        Add("compositor", finishers);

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

    /// <summary>
    /// preview（v0.10）：用指定题材跑一季（默认标准团队、JK × 恐龙），打印选定话的评论区与完结总评。
    ///   --elements a,b   题材元素（不带命名空间视为 core）
    ///   --team std|min   团队（min 会有赶工、崩坏类评论）
    ///   --episodes 4,6   要看的话（默认：第 1 话、所有角色回 / 关系回、高潮回、最终话）
    ///   --refresh N      每话刷新 N 次，只统计「不重复文字数」和追溯是否全部成立（打磨素材用），并打印第一次的结果
    /// 评论生成不推进任何随机流，模拟结果与不看评论时完全相同。
    /// </summary>
    private static int RunPreview(string[] args)
    {
        Dictionary<string, string> options = ParseArgs(args);
        ulong seed = options.TryGetValue("seed", out string? s) && ulong.TryParse(s, out ulong sv) ? sv : 20260926UL;
        int refresh = options.TryGetValue("refresh", out string? r) && int.TryParse(r, out int rv) ? Math.Max(1, rv) : 1;
        bool min = options.TryGetValue("team", out string? t) && t == "min";
        DataLoadResult loadResult = DataLoader.Load(options.TryGetValue("data", out string? dataPath) ? dataPath : "data");
        if (!loadResult.Ok)
        {
            Console.WriteLine($"数据加载失败：{string.Join("\n", loadResult.Errors)}");
            return 1;
        }

        GameData data = loadResult.Data!;
        var state = new GameState(2003, seed, data);
        if (min)
        {
            ScenarioSetup.AddMinimumTeam(state);
        }
        else
        {
            ScenarioSetup.AddStandardTeam(state);
        }

        AnimeWork work = ScenarioSetup.CreateSeason(state, "放学后，霸王龙在天台等我", min ? 12 : ScenarioSetup.StandardPreweeks);
        if (options.ContainsKey("overtime"))
        {
            state.Employees.ForEach(e => e.IsOvertime = true);
        }
        if (options.TryGetValue("elements", out string? elementsText) && !string.IsNullOrWhiteSpace(elementsText))
        {
            work.ElementIds.Clear();
            foreach (string id in elementsText.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                ElementDef? def = data.GetElement(id);
                if (def is null)
                {
                    Console.WriteLine($"未知题材元素：{id}（可用：{string.Join("、", data.Elements.Select(e => e.Id))}）");
                    return 1;
                }

                work.ElementIds.Add(def.Id);
            }
        }

        var sim = new Simulation(state);
        for (int i = 0; i < 120 && !work.Evaluated; i++)
        {
            sim.AdvanceWeek();
            state.PendingEvents.Clear();
            while (state.PendingDecisions.Count > 0)
            {
                sim.ApplyCommand(new ResolveDeadlineCommand { DecisionId = state.PendingDecisions[0].Id, Option = DropOption.Delay });
            }
        }

        var episodeNos = new List<int>();
        if (options.TryGetValue("episodes", out string? epText) && !string.IsNullOrWhiteSpace(epText))
        {
            episodeNos.AddRange(epText.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(x => int.Parse(x.Trim())));
        }
        else
        {
            foreach (Episode e in work.Episodes)
            {
                EpisodeTypeDef? type = data.GetEpisodeType(e.EpisodeTypeId);
                if (e.EpisodeNo == 1 || e.CharacterIds.Count > 0 || e.GodAnimation || e.Breakdown
                    || (type is not null && type.Tags.Contains("god-episode-candidate")) || e.EpisodeNo == 12)
                {
                    episodeNos.Add(e.EpisodeNo);
                }
            }
        }

        Console.WriteLine($"=== 评论区预览：《{work.Title}》｜题材 {string.Join(" × ", work.ElementIds.Select(id => data.Text.Name("element", id, data.GetElement(id)!.Name)))}" +
            $"｜{(min ? "最小团队" : "标准团队")}｜评价 {work.Evaluation} ===");
        int totalComments = 0;
        int untraceable = 0;
        foreach (int no in episodeNos.Distinct())
        {
            Episode? episode = work.Episodes.Find(e => e.EpisodeNo == no);
            if (episode is null)
            {
                continue;
            }

            CommentFeed feed = CommentGenerator.ForEpisode(state, work, episode);
            Console.WriteLine();
            Console.WriteLine($"── 第 {no} 话 {data.GetEpisodeType(episode.EpisodeTypeId)?.Name}" +
                (episode.CharacterIds.Count > 0 ? "·" + string.Join("×", episode.CharacterIds.Select(id => state.GetCharacter(id)?.Name)) : string.Empty) +
                $"｜质量 {episode.OverallQuality}{(episode.GodAnimation ? " ✨神作画" : string.Empty)}{(episode.Breakdown ? " 💥崩坏" : string.Empty)}" +
                $"{(episode.ForcedDelivery ? " [强行]" : string.Empty)} ──");
            if (feed.Scene.Length > 0)
            {
                Console.WriteLine($"  名场面：{feed.Scene}");
            }

            PrintFeed(feed);
            var unique = new HashSet<string>();
            for (int salt = 0; salt < refresh; salt++)
            {
                foreach (Comment c in CommentGenerator.ForEpisode(state, work, episode, salt).All())
                {
                    unique.Add(c.Text);
                    totalComments++;
                    if (c.Facts.Count == 0 || c.Facts.Any(f => !CommentGenerator.IsResolvable(state, f)))
                    {
                        untraceable++;
                    }
                }
            }

            if (refresh > 1)
            {
                Console.WriteLine($"  （刷新 {refresh} 次：不重复文字 {unique.Count} 条）");
            }
        }

        Console.WriteLine();
        Console.WriteLine("── 完结总评 ──");
        PrintFeed(CommentGenerator.ForWork(state, work));
        Console.WriteLine();
        Console.WriteLine($"追溯检查：共 {totalComments} 条评论，{(untraceable == 0 ? "全部能追溯到模拟事实" : $"{untraceable} 条追溯失败")}");
        return untraceable == 0 ? 0 : 1;
    }

    private static void PrintFeed(CommentFeed feed)
    {
        if (feed.Trends.Count > 0)
        {
            Console.WriteLine("  热搜：" + string.Join("  ", feed.Trends.Select(c => $"{c.Text} {FormatLikes(c.Likes)}")));
        }

        if (feed.Danmaku.Count > 0)
        {
            Console.WriteLine("  弹幕：" + string.Join(" ／ ", feed.Danmaku.Select(c => c.Text)));
        }

        foreach (Comment c in feed.Comments)
        {
            Console.WriteLine($"  ▲{FormatLikes(c.Likes),-6} {c.Text}");
        }
    }

    /// <summary>显示用：12345 → 1.2万。</summary>
    private static string FormatLikes(int likes) =>
        likes >= 10000 ? $"{likes / 10000}.{likes % 10000 / 1000}万" : likes >= 1000 ? $"{likes / 1000}千" : likes.ToString();

    /// <summary>
    /// batch（v0.12）：八种做法 × N 个种子（默认 20），只打印汇总表与优势矩阵。
    ///   --seeds N   种子数
    ///   --only a,b  只跑指定做法
    /// </summary>
    /// <summary>
    /// score --only a,b [--seed N]（v0.19）：每种做法跑一个种子，打印每话「制作分 → 因子 → 单话分 / 质量」与作品汇总、作品因子、评价。调评分用。
    /// </summary>
    private static int RunScore(string[] args)
    {
        Dictionary<string, string> options = ParseArgs(args);
        ulong seed = options.TryGetValue("seed", out string? s) && ulong.TryParse(s, out ulong sv) ? sv : 1UL;
        DataLoadResult loadResult = DataLoader.Load(options.TryGetValue("data", out string? dataPath) ? dataPath : "data");
        if (!loadResult.Ok)
        {
            Console.WriteLine($"数据加载失败：{string.Join("\n", loadResult.Errors)}");
            return 1;
        }

        string[] only = options.TryGetValue("only", out string? o) ? o.Split(',') : new[] { "std" };
        foreach (BatchStrategy strategy in BatchSimulation.Strategies.Where(x => only.Contains(x.Id)))
        {
            AnimeWork work = BatchSimulation.Run(loadResult.Data!, strategy, seed).Work!;
            Console.WriteLine($"=== {strategy.Id}（种子 {seed}）基准 {work.Benchmark} ===");
            foreach (Episode e in work.Episodes.Where(e => e.EpisodeNo > 0).OrderBy(e => e.EpisodeNo))
            {
                string factors = string.Join(" ", e.ScoreFactors.Select(f => $"{f.Id}{(f.Arg == null ? "" : "(" + f.Arg + ")")}{f.Value:+0;-0}"));
                Console.WriteLine($"  {e.EpisodeNo,2} {e.EpisodeTypeId,-18} 制作 {e.CraftScore,5} → {e.Score,5} 质量 {e.OverallQuality,3}  观众 {e.Viewers / 10000.0,5:F1}万 {e.ViewerChange,4:+0;-0}‰  {factors}");
                // v0.31：交片方式、崩坏处数、各工序完成度 / 崩坏（处/判定次数）
                string how = e.Unfinished ? "未完成版" : e.ForcedDelivery ? "强行交片" : "做完";
                string procs = string.Join(" ", e.Processes.Select(p =>
                    $"{p.ProcessId}:{(p.WorkloadTotal == 0 ? 0 : (long)p.WorkloadDone * 100 / p.WorkloadTotal)}%/{p.Breakdowns}崩/{QualitySystem.CheckCount(loadResult.Data!.Balance, p)}判"));
                Console.WriteLine($"       {how} 崩坏 {e.BreakdownCount} 处{(e.MajorBreakdown ? "（大崩坏）" : "")} 五维 [{string.Join(",", e.Quality)}]  {procs}");
            }

            if (work.Hype > 0)
            {
                Console.WriteLine($"  期待 {work.Hype}‰（{string.Join(" ", work.HypeFactors.Select(f => $"{f.Id}{(f.Arg == null ? "" : "(" + f.Arg + ")")}{f.Value:+0;-0}"))}）" +
                    $" 首话 {work.PremiereViewers / 10000.0:F1}万 最高 {work.PeakViewers / 10000.0:F1}万 最终 {work.Viewers / 10000.0:F1}万 核心粉丝 {work.CoreFans / 10000.0:F1}万");
                Console.WriteLine($"  收入：授权 {work.LicenseRevenue} 配信 {work.StreamingRevenue} 完结 {work.AftermarketRevenue}，成本 {work.Cost}");
                if (work.Pool > 0)
                {
                    // 构成只读数据与作品自身（年份取作品开播周），用同一开局年份的空状态即可。
                    var view = new GameState(strategy.StartYear, seed, loadResult.Data!);
                    Console.WriteLine($"  观众眼中：{DemographicSystem.MoodName(work.Mood)}·{DemographicSystem.RelationName(work.Relation)}（突变 {work.MoodShifts}）" +
                        $" 盘子 {work.PremierePool / 10000.0:F1}万 → {work.Pool / 10000.0:F1}万 付费意愿 {DemographicSystem.SpendPermille(view, work)}‰ 构成 " +
                        string.Join(" ", DemographicSystem.Composition(view, work).Where(c => c.People > 0).Select(c => $"{c.Group.Name}{c.People / 10000.0:F1}")));
                }
            }

            Console.WriteLine($"  汇总 {work.AggregateScore} → 作品 {work.Score}（{string.Join(" ", work.ScoreFactors.Select(f => $"{f.Id}{(f.Arg == null ? "" : "(" + f.Arg + ")")}{f.Value:+0;-0}"))}）评价 {work.Evaluation}");
        }

        return 0;
    }

    /// <summary>incidents [--data 目录] [--out 文件]：按 incidents.json 重写事件清单（默认 docs/事件/事件清单.md）。</summary>
    private static int RunIncidentCatalog(string[] args)
    {
        Dictionary<string, string> options = ParseArgs(args);
        DataLoadResult loadResult = DataLoader.Load(options.TryGetValue("data", out string? dataPath) ? dataPath : "data");
        if (!loadResult.Ok)
        {
            Console.WriteLine($"数据加载失败：{string.Join("\n", loadResult.Errors)}");
            return 1;
        }

        string path = options.TryGetValue("out", out string? o) ? o : IncidentCatalog.DefaultPath;
        System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(path))!);
        System.IO.File.WriteAllText(path, IncidentCatalog.Render(loadResult.Data!), new System.Text.UTF8Encoding(false));
        Console.WriteLine($"事件清单已写到 {path}（{loadResult.Data!.Incidents.Count} 个事件）");
        return 0;
    }

    private static int RunBatch(string[] args)
    {
        Dictionary<string, string> options = ParseArgs(args);
        int seeds = options.TryGetValue("seeds", out string? s) && int.TryParse(s, out int sv) ? Math.Max(1, sv) : 20;
        DataLoadResult loadResult = DataLoader.Load(options.TryGetValue("data", out string? dataPath) ? dataPath : "data");
        if (!loadResult.Ok)
        {
            Console.WriteLine($"数据加载失败：{string.Join("\n", loadResult.Errors)}");
            return 1;
        }

        if (options.ContainsKey("growth"))
        {
            return RunGrowthBatch(loadResult.Data!, seeds);
        }

        if (options.ContainsKey("selling"))
        {
            return RunSellingBatch(loadResult.Data!, seeds, BatchSimulation.SellingPointStrategies, "看点对照");
        }

        if (options.ContainsKey("mechanism"))
        {
            return RunSellingBatch(loadResult.Data!, seeds, BatchSimulation.MechanismStrategies, "机制组对照");
        }

        if (options.ContainsKey("career"))
        {
            int works = options.TryGetValue("works", out string? wv) && int.TryParse(wv, out int wn) ? Math.Max(1, wn) : 0;
            string[]? onlyCareer = options.TryGetValue("only", out string? oc) && !string.IsNullOrWhiteSpace(oc)
                ? oc.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) : null;
            return RunCareerBatch(loadResult.Data!, seeds, options.ContainsKey("detail"), works, onlyCareer, options.ContainsKey("incidents"));
        }

        List<BatchStrategy> strategies = BatchSimulation.Strategies.ToList();
        if (options.TryGetValue("only", out string? only) && !string.IsNullOrWhiteSpace(only))
        {
            var ids = only.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            strategies = strategies.Where(x => ids.Contains(x.Id)).ToList();
        }

        List<BatchRun> runs = BatchSimulation.RunAll(loadResult.Data!, seeds, strategies);
        Console.WriteLine($"=== 批量模拟：{strategies.Count} 种做法 × {seeds} 个种子（落下一律延期，事件一律默认）===");
        Console.WriteLine($"{"做法",-9}{"人数",4}{"评价 均/低/高",14}{"利润(万) 均/低/高",22}{"盈利率",7}{"赶工",6}{"落下",6}{"大崩",6}{"处/话",6}{"周数",6}{"事件",6}");
        foreach (BatchStrategy strategy in strategies)
        {
            List<BatchRun> r = runs.Where(x => x.StrategyId == strategy.Id).ToList();
            Console.WriteLine(
                $"{strategy.Id,-9}{r[0].Headcount,4}" +
                $"{$"{r.Average(x => x.Evaluation):F1}/{r.Min(x => x.Evaluation)}/{r.Max(x => x.Evaluation)}",14}" +
                $"{$"{r.Average(x => x.Profit):F0}/{r.Min(x => x.Profit)}/{r.Max(x => x.Profit)}",22}" +
                $"{r.Count(x => x.Profit > 0) * 100 / r.Count,6}%" +
                $"{r.Average(x => x.Forced + x.Unfinished),6:F1}{r.Average(x => x.Drops),6:F1}{r.Average(x => x.Breakdowns),6:F1}" +
                $"{r.Average(x => x.RegularEpisodes == 0 ? 0 : x.BreakdownSpots / (double)x.RegularEpisodes),6:F1}" +
                $"{r.Average(x => x.Weeks),6:F0}{r.Average(x => x.Incidents),6:F1}" +
                (r.All(x => x.Completed) ? string.Empty : "  ⚠ 有未完结"));
        }

        if (runs.Any(x => x.PremiereViewers > 0))
        {
            // v0.20：热度与分渠道收入（均值）。
            Console.WriteLine();
            Console.WriteLine($"{"做法",-9}{"首话(万人)",10}{"最终(万人)",10}{"授权",8}{"配信",8}{"完结",8}  观众眼中（v0.22，种子 1）");
            foreach (BatchStrategy strategy in strategies)
            {
                List<BatchRun> r = runs.Where(x => x.StrategyId == strategy.Id).ToList();
                AnimeWork? w = r[0].Work;
                string seen = w is null || string.IsNullOrEmpty(w.Mood) ? string.Empty
                    : $"  {DemographicSystem.MoodName(w.Mood)}·{DemographicSystem.RelationName(w.Relation)}（突变 {w.MoodShifts}，打码 {w.Episodes.Count(e => e.Censored)}）";
                if (w?.Promotion is PromotionPlan plan)
                {
                    // v0.23：宣传定位判定、平均破圈度（所有种子）。
                    seen += $" 定位 {plan.Judgement} 破圈 {r.Average(x => x.Work?.Promotion?.Breakout ?? 0):F0}‰";
                }
                Console.WriteLine($"{strategy.Id,-9}{r.Average(x => x.PremiereViewers) / 10000,10:F1}{r.Average(x => x.FinalViewers) / 10000,10:F1}" +
                    $"{r.Average(x => x.License),8:F0}{r.Average(x => x.Streaming),8:F0}{r.Average(x => x.Aftermarket),8:F0}{seen}");
            }
        }

        Console.WriteLine();
        Console.WriteLine("优势矩阵（行压倒列的种子比例 %，同时评价与利润都不差且至少一项更好；≥90% 标 ★）：");
        Console.WriteLine($"{"",-9}" + string.Concat(strategies.Select(x => $"{x.Id,9}")));
        var dominant = new List<string>();
        foreach (BatchStrategy a in strategies)
        {
            var line = new System.Text.StringBuilder($"{a.Id,-9}");
            foreach (BatchStrategy b in strategies)
            {
                if (a.Id == b.Id)
                {
                    line.Append($"{"—",9}");
                    continue;
                }

                int p = BatchSimulation.DominancePermille(runs, a.Id, b.Id);
                line.Append($"{(p >= 900 ? "★" : string.Empty) + (p / 10).ToString(),9}");
            }

            Console.WriteLine(line);
            if (strategies.Where(b => b.Id != a.Id).All(b => BatchSimulation.DominancePermille(runs, a.Id, b.Id) >= 900))
            {
                dominant.Add(a.Id);
            }
        }

        Console.WriteLine();
        Console.WriteLine(dominant.Count == 0 ? "万能解检查：没有一种做法压倒所有其他做法。" : $"⚠ 万能解：{string.Join("、", dominant)} 压倒了所有其他做法。");
        return 0;
    }

    /// <summary>
    /// batch --selling（v0.36）：看点对照，打印每种做法比同队基线多几分评价、多赚多少（交叉点：弱队定分 &gt; 修正，全明星反过来）。
    /// batch --mechanism（v0.37）：机制组对照，同一张表（基线 = 标准队不加技法）。
    /// </summary>
    private static int RunSellingBatch(GameData data, int seeds, IReadOnlyList<BatchStrategy> strategies, string title)
    {
        List<BatchRun> runs = BatchSimulation.RunAll(data, seeds, strategies);
        Console.WriteLine($"=== {title}：{strategies.Count} 种做法 × {seeds} 个种子（基线 = 同一队不加看点）===");
        Console.WriteLine($"{"做法",-12}{"评价",8}{"比基线",8}{"利润(万)",10}{"比基线",9}  说明");
        string? baseline = null;
        double baseEval = 0;
        double baseProfit = 0;
        foreach (BatchStrategy strategy in strategies)
        {
            List<BatchRun> r = runs.Where(x => x.StrategyId == strategy.Id).ToList();
            double eval = r.Average(x => x.Evaluation);
            double profit = r.Average(x => x.Profit);
            if (strategy.Setup is null)
            {
                baseline = strategy.Id;
                baseEval = eval;
                baseProfit = profit;
            }

            string delta = strategy.Id == baseline ? "" : $"{eval - baseEval:+0.0;-0.0}";
            string deltaProfit = strategy.Id == baseline ? "" : $"{profit - baseProfit:+0;-0}";
            Console.WriteLine($"{strategy.Id,-12}{eval,8:F1}{delta,8}{profit,10:F0}{deltaProfit,9}  {strategy.Name}");
        }

        return 0;
    }

    /// <summary>batch --growth（v0.24.1）：连做 6 部的成长做法，打印每部评价、全程利润、最终最高技能。</summary>
    private static int RunGrowthBatch(GameData data, int seeds)
    {
        List<BatchRun> runs = BatchSimulation.RunAll(data, seeds, BatchSimulation.GrowthStrategies);
        Console.WriteLine($"=== 连做多部：{BatchSimulation.GrowthStrategies.Count} 种做法 × {seeds} 个种子 ===");
        Console.WriteLine($"{"做法",-10}{"人数",5}{"第1部",7}{"第2部",7}{"最后",7}{"全程利润(万) 均/低/高",24}{"盈利率",7}{"周数",6}{"最高技能",8}{"超上限",7}");
        foreach (BatchStrategy strategy in BatchSimulation.GrowthStrategies)
        {
            List<BatchRun> r = runs.Where(x => x.StrategyId == strategy.Id).ToList();
            string Eval(int i) => r.Average(x => x.Evaluations[i < 0 ? x.Evaluations.Count - 1 : Math.Min(i, x.Evaluations.Count - 1)]).ToString("F1");
            Console.WriteLine($"{strategy.Id,-10}{r.Average(x => x.Headcount),5:F0}{Eval(0),7}{Eval(1),7}{Eval(-1),7}" +
                $"{$"{r.Average(x => x.Profit):F0}/{r.Min(x => x.Profit)}/{r.Max(x => x.Profit)}",24}" +
                $"{r.Count(x => x.Profit > 0) * 100 / r.Count,6}%{r.Average(x => x.Weeks),6:F0}{r.Max(x => x.TopSkill),8}{r.Sum(x => x.OverPotential),7}" +
                (r.All(x => x.Completed) ? string.Empty : "  ⚠ 有未完结"));
        }

        return 0;
    }

    /// <summary>
    /// batch --career [--detail]（v0.27 大测试）：连做 6 部、按策略在自主出资和真公告板委托之间选。
    /// 打印全程利润 / 最低资金 / 名气 / 外单信誉、承包占比与条款达成率、接不了的原因；--detail 打印种子 1 每一部。
    /// </summary>
    private static int RunCareerBatch(GameData data, int seeds, bool detail, int workCount, string[]? only = null, bool showIncidents = false)
    {
        IReadOnlyList<CareerStrategy> strategies = only is null
            ? CareerSimulation.Strategies
            : CareerSimulation.Strategies.Where(x => only.Contains(x.Id)).ToList();
        List<CareerRun> runs = CareerSimulation.RunAll(data, seeds, strategies, workCount);
        Console.WriteLine($"=== 生涯模拟：{strategies.Count} 种策略 × {seeds} 个种子，每局连做 {(workCount > 0 ? workCount : strategies[0].Works)} 部 ===");
        Console.WriteLine($"{"策略",-15}{"评价均",7}{"全程利润(万) 均/低/高",24}{"盈利率",7}{"最低资金均",10}{"星数",6}{"信誉",6}{"承包",6}{"等单周",7}{"年数",6}");
        foreach (CareerStrategy strategy in strategies)
        {
            List<CareerRun> r = runs.Where(x => x.StrategyId == strategy.Id).ToList();
            List<CareerWork> works = r.SelectMany(x => x.Works).ToList();
            Console.WriteLine($"{strategy.Id,-15}{works.Average(w => w.Evaluation),7:F1}" +
                $"{$"{r.Average(x => x.Profit):F0}/{r.Min(x => x.Profit)}/{r.Max(x => x.Profit)}",24}" +
                $"{r.Count(x => x.Profit > 0) * 100 / r.Count,6}%{r.Average(x => x.MinFunds),10:F0}" +
                $"{r.Average(x => x.FinalStars),6:F1}{r.Average(x => x.FinalStanding),6:F0}" +
                $"{works.Count(w => w.Commissioned) * 100 / works.Count,5}%{works.Average(w => w.WaitWeeks),7:F1}{r.Average(x => x.Weeks) / 48.0,6:F1}" +
                (r.All(x => x.Completed) ? string.Empty : "  ⚠ 有未完结"));
        }

        Console.WriteLine();
        Console.WriteLine($"{"策略",-15}{"自制 部/评价/利润",20}{"承包 部/评价/利润",20}{"改编",6}{"对赌 达成/失败",16}{"加分 达成/失败",16}{"底线失守",9}{"条款净额",9}{"赶工",6}{"落下",6}");
        foreach (CareerStrategy strategy in strategies)
        {
            List<CareerWork> works = runs.Where(x => x.StrategyId == strategy.Id).SelectMany(x => x.Works).ToList();
            List<CareerWork> self = works.Where(w => !w.Commissioned).ToList();
            List<CareerWork> cm = works.Where(w => w.Commissioned).ToList();
            string Part(List<CareerWork> p) => p.Count == 0 ? "—" : $"{p.Count}/{p.Average(w => w.Evaluation):F0}/{p.Average(w => w.Profit):F0}";
            Console.WriteLine($"{strategy.Id,-15}{Part(self),20}{Part(cm),20}{cm.Count(w => w.Adaptation),6}" +
                $"{$"{cm.Sum(w => w.KpiMet)}/{cm.Sum(w => w.KpiFailed)}",16}{$"{cm.Sum(w => w.BonusMet)}/{cm.Sum(w => w.BonusFailed)}",16}" +
                $"{cm.Count(w => w.FloorFailed),9}{(cm.Count == 0 ? 0 : cm.Average(w => w.ClauseNet)),9:F0}{works.Average(w => w.Forced),6:F1}{works.Average(w => w.Unfinished),6:F1}");
        }

        Console.WriteLine();
        Console.WriteLine("工作室评级（v0.27）：最终星数分布；升到 n★ 的局数 / 平均第几年（开局 1★，老牌 3★ 不在这里）：");
        foreach (CareerStrategy strategy in strategies)
        {
            List<CareerRun> r = runs.Where(x => x.StrategyId == strategy.Id).ToList();
            string dist = string.Join(" ", r.GroupBy(x => x.FinalStars).OrderBy(g => g.Key).Select(g => $"{g.Key}★×{g.Count()}"));
            string reach = string.Join("  ", Enumerable.Range(2, 4).Select(n =>
            {
                var hit = r.Where(x => x.StarWeeks[n] > 0).ToList();
                return hit.Count == 0 ? $"{n}★ —" : $"{n}★ {hit.Count}局/第{hit.Average(x => x.StarWeeks[n]) / 48.0 + 1:F1}年";
            }));
            Console.WriteLine($"  {strategy.Id,-15} {dist,-20} {reach}");
        }

        Console.WriteLine();
        Console.WriteLine("看过的委托书 / 接不了的原因（全部种子合计，每张只记第一次）：");
        foreach (CareerStrategy strategy in strategies.Where(s => s.Policy != FundingPolicy.Self))
        {
            List<CareerRun> r = runs.Where(x => x.StrategyId == strategy.Id).ToList();
            var reasons = new Dictionary<string, int>();
            foreach (KeyValuePair<string, int> kv in r.SelectMany(x => x.Rejections))
            {
                reasons[kv.Key] = reasons.TryGetValue(kv.Key, out int n) ? n + kv.Value : kv.Value;
            }

            var grades = r.SelectMany(x => x.Works).Where(w => w.Commissioned).GroupBy(w => w.Grade).OrderBy(g => g.Key).Select(g => $"档{g.Key}×{g.Count()}");
            Console.WriteLine($"  {strategy.Id,-15} 看过 {r.Sum(x => x.OffersSeen)} 张，等不到退回自制 {r.Sum(x => x.Fallbacks)} 次；接的档次 {string.Join(" ", grades)}；" +
                string.Join("，", reasons.OrderByDescending(kv => kv.Value).Select(kv => $"{kv.Key} {kv.Value}")));
        }

        Console.WriteLine();
        Console.WriteLine("按委托档次（部数 / 话数均 / 评价 / 每部利润 / 每话利润），自制作对照：");
        foreach (CareerStrategy strategy in strategies)
        {
            List<CareerWork> works = runs.Where(x => x.StrategyId == strategy.Id).SelectMany(x => x.Works).ToList();
            string Cell(IEnumerable<CareerWork> g)
            {
                var l = g.ToList();
                return l.Count == 0 ? "—" : $"{l.Count}/{l.Average(w => w.Episodes):F0}/{l.Average(w => w.Evaluation):F0}/{l.Average(w => w.Profit):F0}/{l.Sum(w => w.Profit) / Math.Max(1, l.Sum(w => w.Episodes))}";
            }

            Console.WriteLine($"  {strategy.Id,-15} 自制 {Cell(works.Where(w => !w.Commissioned)),-20}" +
                string.Concat(works.Where(w => w.Commissioned).GroupBy(w => w.Grade).OrderBy(g => g.Key).Select(g => $" 档{g.Key} {Cell(g),-20}")));
        }

        // 拆账（v0.27）：每部作品记账的收入 / 成本 / 利润率，自制与各档委托分开，看是收入高还是成本低。
        Console.WriteLine();
        Console.WriteLine("拆账（每部均：收入 / 成本 / 作品毛利率；制作费 = 委托方付的）：");
        foreach (CareerStrategy strategy in strategies)
        {
            List<CareerWork> works = runs.Where(x => x.StrategyId == strategy.Id).SelectMany(x => x.Works).ToList();
            string Split(IEnumerable<CareerWork> g)
            {
                var l = g.ToList();
                if (l.Count == 0) return "—";
                double rev = l.Average(w => w.WorkRevenue), cost = l.Average(w => w.WorkCost);
                string fee = l[0].Commissioned ? $" 制作费{l.Average(w => w.Fee):F0}" : "";
                return $"收{rev:F0}/本{cost:F0}/毛利{(rev - cost) * 100 / Math.Max(1, cost):F0}%{fee}";
            }

            Console.WriteLine($"  {strategy.Id,-15} 自制 {Split(works.Where(w => !w.Commissioned))}" +
                string.Concat(works.Where(w => w.Commissioned).GroupBy(w => w.Grade).OrderBy(g => g.Key).Select(g => $"  档{g.Key} {Split(g)}")));
        }

        // v0.27.6 节奏与天花板：一年出几部、每年赚多少；评价分档；霸权（≥ 75，同对手 hitEvaluation）第一次出现在第几年。
        Console.WriteLine();
        Console.WriteLine("节奏与天花板（制作周 = 立项到正片做完，只有接力 / 并行记；霸权 = 评价 ≥ 75）：");
        foreach (CareerStrategy strategy in strategies)
        {
            List<CareerRun> r = runs.Where(x => x.StrategyId == strategy.Id).ToList();
            List<CareerWork> works = r.SelectMany(x => x.Works).ToList();
            double years = Math.Max(0.1, r.Average(x => x.Weeks) / 48.0);
            List<CareerWork> timed = works.Where(w => w.ProducedWeek > 0).ToList();
            string made = timed.Count == 0 ? "—" : $"{timed.Average(w => w.ProducedWeek - w.GreenlitWeek):F0}周";
            string bands = $"B+以上{works.Count(w => w.Evaluation >= 70) * 100 / works.Count}% B{works.Count(w => w.Evaluation is >= 60 and < 70) * 100 / works.Count}% " +
                $"C+{works.Count(w => w.Evaluation is >= 50 and < 60) * 100 / works.Count}% C以下{works.Count(w => w.Evaluation < 50) * 100 / works.Count}%";
            var firstHit = r.Select(x => x.Works.FirstOrDefault(w => w.Evaluation >= 75)).Where(w => w is not null).ToList();
            string hit = firstHit.Count == 0 ? "霸权 —"
                : $"霸权 {firstHit.Count}/{r.Count}局 首部第{firstHit.Average(w => w!.Year - strategy.StartYear + 1):F1}年 每部利润{works.Where(w => w.Evaluation >= 75).Average(w => w.Profit):F0}";
            Console.WriteLine($"  {strategy.Id,-15} 每年{r.Average(x => x.Works.Count) / years:F1}部 年利润{r.Average(x => x.Profit) / years:F0} 制作{made} 最高{works.Max(w => w.Evaluation)}  {bands}  {hit}");
        }

        // 诊断：真正的「季霸权」（FashionSystem：同季首话第一 + 评价 ≥ 70 + 观众 ≥ 中位数 3 倍）是谁拿的；本社作品和同季对手比。
        Console.WriteLine();
        Console.WriteLine("季霸权与同季对手（本社霸权 / 对手霸权：全程季数；名次 = 同季首话观众名次；对手最高 = 同季对手最高评价）：");
        foreach (CareerStrategy strategy in strategies)
        {
            List<CareerRun> r = runs.Where(x => x.StrategyId == strategy.Id).ToList();
            List<CareerWork> works = r.SelectMany(x => x.Works).Where(w => w.SeasonRank > 0).ToList();
            if (works.Count == 0)
            {
                continue;
            }

            var mine = r.SelectMany(x => x.Works.Where(w => x.HegemonWorkIds.Contains(w.WorkId))).ToList();
            var first = r.Where(x => x.FirstHegemonWeek > 0).ToList();
            string mineNote = (mine.Count == 0 ? "" : $" 本社霸权作品评价{mine.Average(w => w.Evaluation):F0}/利润{mine.Average(w => w.Profit):F0}")
                + (first.Count == 0 ? "" : $"  首次霸权 {first.Count}/{r.Count}局 平均第{first.Average(x => x.FirstHegemonWeek / 48.0 + 1):F1}年 4年内{r.Count(x => x.FirstHegemonWeek > 0 && x.FirstHegemonWeek < 4 * 48)}局 5年内{r.Count(x => x.FirstHegemonWeek > 0 && x.FirstHegemonWeek < 5 * 48)}局");
            var strong = works.Where(w => w.Evaluation >= 75).ToList();
            if (strong.Count > 0)
            {
                Console.WriteLine($"  {strategy.Id,-15} 本社 ≥ 75 分的作品：首话{strong.Average(w => w.PremiereViewers) / 10000:F1}万 最高{strong.Average(w => w.PeakViewers) / 10000:F1}万 vs 同季对手首话最多{strong.Average(w => w.SeasonRivalTopViewers) / 10000:F1}万");
            }

            Console.WriteLine($"  {strategy.Id,-15} 本社霸权{r.Average(x => x.PlayerHegemons):F1} 对手霸权{r.Average(x => x.RivalHegemons):F1}  " +
                $"名次第一{works.Count(w => w.SeasonRank == 1) * 100 / works.Count}% 平均名次{works.Average(w => w.SeasonRank):F1}  " +
                $"本社评价{works.Average(w => w.Evaluation):F0} vs 同季对手最高{works.Average(w => w.SeasonRivalBest):F0}  " +
                $"评价高过同季所有对手{works.Count(w => w.Evaluation > w.SeasonRivalBest) * 100 / works.Count}%{mineNote}");

            // v0.27.10 季度榜：有霸权的季占比、第一没过门槛（互啄）、被隔季挡住、高手如云（过门槛 ≥ 2 部）、整年没霸权的年数。
            int seasons = r.Sum(x => x.ChartVerdicts.Values.Sum());
            if (seasons > 0)
            {
                int V(string k) => r.Sum(x => x.ChartVerdicts.TryGetValue(k, out int n) ? n : 0);
                List<int> years = r.SelectMany(x => x.HegemonsByYear.Skip(1).Take(Math.Max(0, x.HegemonsByYear.Count - 2))).ToList(); // 去掉头尾不满一年的
                string dist = years.Count == 0 ? "" : string.Join(" ", Enumerable.Range(0, 5).Select(k => $"{k}{(k == 4 ? "+" : "")}部{years.Count(y => k == 4 ? y >= 4 : y == k) * 100 / years.Count}%"));
                Console.WriteLine($"  {strategy.Id,-15} 季度榜 {seasons}季：霸权{V("hegemon") * 100 / seasons}% 互啄{V("weak") * 100 / seasons}% 隔季挡住{V("gap") * 100 / seasons}% " +
                    $"高手如云{r.Sum(x => x.CrowdedSeasons) * 100 / seasons}%  每年霸权 {dist}  本社进前十{r.Average(x => x.PlayerTopTen):F1}次 榜单点数{r.Average(x => x.ChartPoints):F0}");
            }

            // v0.27.14 星级进度从哪来（每局均）。
            var keys = new[] { "评价", "榜单", "霸权", "承包", "IP", "外单" };
            double total = r.Average(x => x.StarSources.Values.Sum());
            if (total > 0)
            {
                Console.WriteLine($"  {strategy.Id,-15} 星级进度来源（每局均）：共{total:F0}  " + string.Join(" ", keys
                    .Select(k => (k, v: r.Average(x => x.StarSources.TryGetValue(k, out int n) ? n : 0))).Where(t => t.v > 0)
                    .Select(t => $"{t.k}{t.v:F0}（{t.v * 100 / total:F0}%）")));
            }

            // v0.28 事件节奏：每季（13 周）均值 / 中位 / 最高、零事件季占比、最常见事件占比、风味事件数、最后士气。
            List<int> perSeason = r.SelectMany(x => x.IncidentsPerSeason).OrderBy(x => x).ToList();
            int incidentTotal = r.Sum(x => x.IncidentCounts.Values.Sum());
            if (perSeason.Count > 0 && incidentTotal > 0)
            {
                var byId = r.SelectMany(x => x.IncidentCounts).GroupBy(p => p.Key).Select(g => (id: g.Key, n: g.Sum(p => p.Value)))
                    .OrderByDescending(t => t.n).ToList();
                Console.WriteLine($"  {strategy.Id,-15} 事件：每季均{perSeason.Average():F1} 中位{perSeason[perSeason.Count / 2]} 最高{perSeason[^1]} " +
                    $"零事件季{perSeason.Count(x => x == 0) * 100 / perSeason.Count}%  最常见 {byId[0].id.Replace("core:", "")} {byId[0].n * 100 / incidentTotal}%  " +
                    $"出现过 {byId.Count} 种  风味每局{r.Average(x => x.FlavorIncidents):F1}  最后士气{r.Average(x => x.FinalMorale):F0}");
                if (showIncidents)
                {
                    Console.WriteLine("    " + string.Join(" ", byId.Select(t => $"{t.id.Replace("core:", "")}={t.n}")));
                }
            }

            // v0.27.11 口径：本社平均观众 ÷ 同条件对手（同题材 / 时段 / 评价 / 季）的观众，按中位数看（1.0 = 两边一个口径）。
            List<double> ratios = works.Where(w => w.TwinViewers > 0 && w.AverageViewers > 0)
                .Select(w => (double)w.AverageViewers / w.TwinViewers).OrderBy(x => x).ToList();
            if (ratios.Count > 0)
            {
                Console.WriteLine($"  {strategy.Id,-15} 观众口径：本社 ÷ 同条件对手 中位{ratios[ratios.Count / 2]:F2} 四分位{ratios[ratios.Count / 4]:F2}～{ratios[ratios.Count * 3 / 4]:F2}  " +
                    $"本社平均观众{works.Average(w => w.AverageViewers) / 10000:F1}万 同条件对手{works.Average(w => w.TwinViewers) / 10000:F1}万 同季对手最多{works.Average(w => w.SeasonRivalTopViewers) / 10000:F1}万" +
                    $"  全季均÷首话{works.Where(w => w.PremiereViewers > 0).Average(w => (double)w.AverageViewers / w.PremiereViewers):F2}");
            }
        }

        if (detail)
        {
            // 长期曲线：第 n 部（所有种子平均），看哪一部开始变差、是市场还是团队的原因。
            foreach (CareerStrategy strategy in strategies)
            {
                List<CareerRun> r = runs.Where(x => x.StrategyId == strategy.Id).ToList();
                Console.WriteLine();
                Console.WriteLine($"--- {strategy.Id} 第 n 部（{r.Count} 种子平均）---");
                Console.WriteLine($"  {"部",3}{"年",6}{"评价",6}{"利润",7}{"首话万人",9}{"成本",7}{"人数",5}{"技能",5}{"周薪",6}{"士气",5}{"承包%",6}{"星",5}");
                int count = r.Max(x => x.Works.Count);
                for (int n = 0; n < count; n++)
                {
                    List<CareerWork> w = r.Where(x => x.Works.Count > n).Select(x => x.Works[n]).ToList();
                    List<int> stars = r.Where(x => x.Works.Count > n).Select(x => x.Works[n].Reputation + 1).ToList();
                    Console.WriteLine($"  {n + 1,3}{w.Average(x => x.Year),6:F1}{w.Average(x => x.Evaluation),6:F1}{w.Average(x => x.Profit),7:F0}" +
                        $"{w.Average(x => x.PremiereViewers) / 10000,9:F1}{w.Average(x => x.Cost),7:F0}{w.Average(x => x.Headcount),5:F0}{w.Average(x => x.AvgTopSkill),5:F0}" +
                        $"{w.Average(x => x.WeeklyWages),6:F0}{w.Average(x => x.AvgMorale),5:F0}{w.Count(x => x.Commissioned) * 100 / w.Count,6}{stars.Average(),5:F1}");
                }
            }

            // v0.27.2 诊断：自制作品的开播期待因子 / 放大 / 潮流命中（全部种子平均），看追潮流到底输在哪。
            Console.WriteLine();
            Console.WriteLine("自制作品诊断（全部种子；期待因子 ‰ 均值；潮流命中 = 开播时主题材仍是潮流）：");
            foreach (CareerStrategy strategy in strategies)
            {
                List<CareerWork> self = runs.Where(x => x.StrategyId == strategy.Id).SelectMany(x => x.Works).Where(w => !w.Commissioned).ToList();
                if (self.Count == 0)
                {
                    continue;
                }

                double Factor(string id) => self.Average(w => w.HypeNote.Split(' ').Where(t => t.StartsWith(id) && t.Length > id.Length && (t[id.Length] == '+' || t[id.Length] == '-'))
                    .Sum(t => int.TryParse(t.Substring(id.Length), out int v) ? v : 0));
                int chasing = self.Count(w => w.FashionAtGreenlight.Length > 0 && w.MainElement == w.FashionAtGreenlight);
                int hit = self.Count(w => w.FashionAtAir.Length > 0);
                var mains = self.GroupBy(w => w.MainElement).OrderByDescending(g => g.Count()).Take(4)
                    .Select(g => $"{data.GetElement(g.Key)?.Name ?? g.Key}×{g.Count()}（首话{g.Average(w => w.PremiereViewers) / 10000:F0}万/利{g.Average(w => w.Profit):F0}）");
                Console.WriteLine($"  {strategy.Id,-16} 拆账 授权{self.Average(w => w.LicenseRevenue):F0} 配信{self.Average(w => w.StreamingRevenue):F0} " +
                    $"BD{self.Average(w => w.DiscRevenue):F0} 周边{self.Average(w => w.MerchRevenue):F0} 福利度{self.Average(w => w.Service):F0}");
                Console.WriteLine($"  {strategy.Id,-16} 评价{self.Average(w => w.Evaluation):F1} 首话{self.Average(w => w.PremiereViewers) / 10000:F1}万 收{self.Average(w => w.WorkRevenue):F0} 本{self.Average(w => w.WorkCost):F0} " +
                    $"期待{self.Average(w => w.Hype):F0}（潮流{Factor("fashion"):+0;-0} 竞品{Factor("rival"):+0;-0} 导视{Factor("season-start"):+0}）放大{self.Average(w => w.Spread):F0} " +
                    $"立项时追潮流{chasing * 100 / self.Count}%→开播仍命中{hit * 100 / self.Count}%  主题材 {string.Join(" ", mains)}");
            }

            // 续作诊断：按第几季分组（只看自制）。整体修正 / 首话口碑因子取均值，看续作是不是「因为是续作」被扣。
            foreach (CareerStrategy strategy in strategies)
            {
                List<CareerWork> self = runs.Where(x => x.StrategyId == strategy.Id).SelectMany(x => x.Works).Where(w => !w.Commissioned).ToList();
                if (!self.Exists(w => w.SeasonNo > 1))
                {
                    continue;
                }

                static double Note(IEnumerable<CareerWork> ws, Func<CareerWork, string> note, string id) => ws.Average(w => note(w).Split(' ')
                    .Where(t => t.StartsWith(id) && t.Length > id.Length && (t[id.Length] == '+' || t[id.Length] == '-'))
                    .Sum(t => int.TryParse(t.Substring(id.Length), out int v) ? v : 0));
                Console.WriteLine();
                Console.WriteLine($"续作诊断 {strategy.Id}（第几季：部数 评价 首话 期待 利润｜期待落差 续作落差｜首话口碑 名气放大 续作首话落差）：");
                foreach (var g in self.GroupBy(w => Math.Min(w.SeasonNo, 6)).OrderBy(g => g.Key))
                {
                    Console.WriteLine($"  第{g.Key}{(g.Key == 6 ? "+" : "")}季 ×{g.Count(),-3} 评价{g.Average(w => w.Evaluation):F1} 首话{g.Average(w => w.PremiereViewers) / 10000:F1}万 " +
                        $"期待{g.Average(w => w.Hype):F0} 利润{g.Average(w => w.Profit):F0}｜落差{Note(g, w => w.WorkNote, "expectation-gap"):+0;-0;0} " +
                        $"续作{Note(g, w => w.WorkNote, "sequel-letdown"):+0;-0;0}｜首话口碑{Note(g, w => w.PremiereWomNote, "wom-quality"):+0;-0;0} " +
                        $"名气{Note(g, w => w.PremiereWomNote, "wom-fame"):+0;-0;0} 续作首话{Note(g, w => w.PremiereWomNote, "wom-sequel-letdown"):+0;-0;0}");
                }
            }

            foreach (CareerStrategy strategy in strategies)
            {
                CareerRun run = runs.First(x => x.StrategyId == strategy.Id);
                Console.WriteLine();
                Console.WriteLine($"--- {strategy.Id} 种子 {run.Seed}：{strategy.Name} ---");
                foreach (CareerWork w in run.Works)
                {
                    string mode = w.Commissioned ? $"承包 {w.ClientId} 档{w.Grade} 费{w.Fee}{(w.Adaptation ? " 改编" : string.Empty)} 对赌{w.KpiMet}/{w.KpiFailed} 加分{w.BonusMet}/{w.BonusFailed} 条款{w.ClauseNet:+0;-0}" : "自制";
                    Console.WriteLine($"  {w.Title,-14} {w.Episodes}话 等{w.WaitWeeks}周 评价{w.Evaluation} 利润{w.Profit,6} 信誉{w.Standing}({w.StandingDelta:+0;-0}) 名气{w.Reputation}  {mode}" +
                        $"  首话{w.PremiereViewers / 10000}万 期待{w.Hype}[{w.HypeNote}]{(w.Spread > 0 ? $" 放大{w.Spread}" : "")}");
                }
            }
        }

        return 0;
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
                $"{data.Incidents.Count} 个事件，{data.CharacterTags.Count} 个人物标签，{data.AudienceNotes.Count} 条观众印象规则。");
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
        Console.WriteLine("  preview   评论区预览器：preview --elements jk,dinosaur --team std|min --episodes 4,6,10 --refresh 50 --seed N");
        Console.WriteLine("  validate  数据校验器：validate [基础目录] [叠加目录…]");
        Console.WriteLine("  review    弹幕审阅页：review --data <目录> --base data --out <html> --works 8（浏览器打开审阅）");
        Console.WriteLine("  playlog   试玩日志汇总：playlog [文件] [--cmds] [--list]（不给文件 = Unity 最新一局）");
        Console.WriteLine("  market    业界模拟：market [--years 30] [--seed N] | market --seeds 20（对手工作室跑 N 年，玩家不做事）");
        Console.WriteLine("  finance   收支测试：finance --only a,b [--seeds 8] [--years 10] [--out 每季明细.md]（生涯模拟按季分项记账，只读）");
        Console.WriteLine("  conditions 委托需求自检：conditions <条件.json> [--seed N]（校验 + 默认企划做到完结后逐条列 ✓ / ✗，含 where 里每个角色 / 每话）");
        Console.WriteLine("  incidents 事件清单：按 data/incidents.json 重写 docs/事件/事件清单.md（改完事件必跑；测试检查两边一致）");
    }
}
