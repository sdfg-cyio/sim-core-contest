using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using AnimeStudio.Core.Common;
using AnimeStudio.Core.Content;
using AnimeStudio.Core.Data;
using AnimeStudio.Core.Model;
using AnimeStudio.Core.Sim;
using Newtonsoft.Json;

namespace AnimeStudio.ConsoleDriver;

/// <summary>
/// 控制台驱动：不开 Unity 跑一局。
/// W3 场景：12 话季番，人员池 + EDF 排班，档期与截止、落下三选一（--on-drop 默认策略自动决断）。
/// 用法：
///   AnimeStudio.Console [--seed N] [--year N] [--data 路径] [--team min|std]
///                       [--preweeks N] [--on-drop delay|recap|unfinished]
///                       [--overtime] [--fingerprint] [--weeks N] [--mods 目录1,目录2]
/// 锚点：
///   --team min  --preweeks 12            → 做不完，第 4 话起落下（待决/强行交片）
///   --team std  （默认前置 10 周）        → 12 话全部交片（存稿 5，1 话强行）
///   --team std  --overtime               → 存稿更多，但全程加班疲劳反噬（3 话强行）
/// （以上为种子 20260926 实测，v0.4.2 数据。）
/// </summary>
internal static class Program
{
    private static int Main(string[] args)
    {
        Dictionary<string, string> options = ParseArgs(args);
        ulong seed = 20260926UL;
        int startYear = 2003;
        string dataPath = "data";
        string team = "min";
        int preweeks = 0;
        string onDrop = "delay";
        bool overtime = false;
        bool fingerprintOnly = false;
        int maxWeeks = 0;

        if (options.TryGetValue("seed", out string? seedText) && ulong.TryParse(seedText, out ulong parsedSeed))
        {
            seed = parsedSeed;
        }

        if (options.TryGetValue("year", out string? yearText) && int.TryParse(yearText, out int parsedYear))
        {
            startYear = parsedYear;
        }

        if (options.TryGetValue("data", out string? path) && !string.IsNullOrWhiteSpace(path))
        {
            dataPath = path;
        }

        // v0.8：--mods 目录1,目录2 按顺序叠加在基础数据之上。
        var dataPaths = new List<string> { dataPath };
        if (options.TryGetValue("mods", out string? modsText) && !string.IsNullOrWhiteSpace(modsText))
        {
            dataPaths.AddRange(modsText.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        }

        if (options.TryGetValue("team", out string? teamText))
        {
            team = teamText;
        }

        if (options.TryGetValue("preweeks", out string? preweeksText) && int.TryParse(preweeksText, out int parsedPreweeks))
        {
            preweeks = parsedPreweeks;
        }

        if (options.TryGetValue("on-drop", out string? dropText))
        {
            onDrop = dropText;
        }

        if (!Enum.TryParse(onDrop, true, out DropOption dropOption))
        {
            Console.WriteLine($"未知落下策略：{onDrop}（可选 delay / recap / unfinished）");
            return 1;
        }

        overtime = options.ContainsKey("overtime");
        fingerprintOnly = options.ContainsKey("fingerprint");
        if (options.TryGetValue("weeks", out string? weeksText) && int.TryParse(weeksText, out int parsedWeeks))
        {
            maxWeeks = parsedWeeks;
        }

        if (preweeks <= 0)
        {
            preweeks = team == "std" ? ScenarioSetup.StandardPreweeks : 12;
        }

        if (maxWeeks <= 0)
        {
            maxWeeks = preweeks + 80;
        }

        DataLoadResult loadResult = DataLoader.Load(dataPaths.ToArray());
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

        AnimeWork work = ScenarioSetup.CreateSeason(state, "放学后，霸王龙在天台等我", preweeks);

        Console.WriteLine($"=== AnimeStudio 控制台驱动（W3：12 话季番）===");
        Console.WriteLine(
            $"种子 {seed} | 团队 {(team == "std" ? "标准" : "最小")} {state.Employees.Count} 人 | 开播前 {preweeks} 周 | " +
            $"落下策略 {dropOption} | 加班 {(overtime ? "全程" : "关")}");
        Console.WriteLine($"作品《{work.Title}》12 话 | 员工 {state.Employees.Count} 人 | 开播周 W{work.AirStartWeekIndex}");
        if (state.Data.Namespaces.Count > 1)
        {
            Console.WriteLine($"数据包：{string.Join(" + ", state.Data.Namespaces)}");
        }

        PrintCast(state, work);
        PrintForecast(ForecastSystem.Run(state, work.Id, dropOption));
        Console.WriteLine();

        int bankedAtStart = -1;
        var dropEpisodes = new List<int>();

        for (int i = 0; i < maxWeeks; i++)
        {
            sim.AdvanceWeek();

            if (bankedAtStart < 0 && state.WeekIndex == work.AirStartWeekIndex)
            {
                bankedAtStart = CountCompleted(work);
            }

            PrintWeek(state, work);

            while (state.PendingDecisions.Count > 0)
            {
                PendingDecision decision = state.PendingDecisions[0];
                int episodeNo = FindEpisodeNo(work, decision.EpisodeId);
                dropEpisodes.Add(episodeNo);
                Console.WriteLine(
                    $"  ⚠ 待决：第{episodeNo}话 交片周完成度 {Pct(decision.Completion)} < 70% → 自动选择 {dropOption}");
                sim.ApplyCommand(new ResolveDeadlineCommand { DecisionId = decision.Id, Option = dropOption });
            }

            if (AllAired(work))
            {
                Console.WriteLine();
                Console.WriteLine($"第 {state.WeekIndex} 周全部话数播出完毕。");
                break;
            }
        }

        PrintSummary(state, work, bankedAtStart, dropEpisodes);

        string json = JsonConvert.SerializeObject(state.Capture());
        if (fingerprintOnly)
        {
            Console.WriteLine("分层指纹（供 Unity 冒烟测试逐层对照，定位差异来源）：");
            Console.WriteLine($"  rng:      sha256:{RngFingerprint(state)}   （三路 RNG 流状态）");
            Console.WriteLine($"  curves:   sha256:{CurveFingerprint(state)}   （曲线整数插值探针）");
            Console.WriteLine($"  snapshot: sha256:{ComputeSha256(json)}   （黄金场景快照）");
        }
        else
        {
            Console.WriteLine("快照（同种子两次运行应完全一致）：");
            Console.WriteLine(JsonConvert.SerializeObject(state.Capture(), Formatting.Indented));
        }

        return 0;
    }

    /// <summary>三路 RNG 流状态指纹：不一致 → 差异在随机数/推进层。</summary>
    private static string RngFingerprint(GameState state)
    {
        string rngJson = JsonConvert.SerializeObject(new
        {
            pipeline = state.PipelineRng.Capture(),
            events = state.EventRng.Capture(),
            content = state.ContentRng.Capture(),
        });
        return ComputeSha256(rngJson);
    }

    /// <summary>曲线整数插值指纹：对两条曲线做固定探针插值。不一致 → 差异在插值/数值层。</summary>
    private static string CurveFingerprint(GameState state)
    {
        var probes = new List<int>();
        for (int x = 0; x <= 1600; x += 100)
        {
            probes.Add(Capacity.Interpolate(state.Data.Balance.SpeedCurve, x));
        }

        for (int x = 0; x <= 1000; x += 100)
        {
            probes.Add(Capacity.Interpolate(state.Data.Balance.FatigueCurve, x));
        }

        return ComputeSha256(string.Join(",", probes));
    }

    /// <summary>EpisodeId → 制作编号 EpisodeNo（仅用于显示）。</summary>
    private static int FindEpisodeNo(AnimeWork work, int episodeId)
    {
        foreach (Episode episode in work.Episodes)
        {
            if (episode.EpisodeId == episodeId)
            {
                return episode.EpisodeNo;
            }
        }

        return -1;
    }

    /// <summary>千分比完成度 → 百分比文本（700 → "70%"）。</summary>
    private static string Pct(int permille) => $"{permille / 10}%";

    private static int CountCompleted(AnimeWork work)
    {
        int count = 0;
        foreach (Episode episode in work.Episodes)
        {
            if (episode.CompletedNotified)
            {
                count++;
            }
        }

        return count;
    }

    private static bool AllAired(AnimeWork work)
    {
        foreach (Episode episode in work.Episodes)
        {
            if (episode.DeliveryStatus != DeliveryStatus.Aired)
            {
                return false;
            }
        }

        return work.Episodes.Count > 0;
    }

    private static void PrintWeek(GameState state, AnimeWork work)
    {
        Console.WriteLine($"第 {state.WeekIndex,3} 周  {GameClock.GetDate(state.WeekIndex, state.StartYear)}");
        foreach (Episode episode in work.Episodes)
        {
            string label = episode.EpisodeNo == 0 ? " 总集 " : $"第{episode.EpisodeNo,2}话";
            Console.Write($"  {label}(槽{episode.AirSlot,2}) ");
            foreach (ProcessState process in episode.Processes)
            {
                ProcessDef def = state.Data.GetProcess(process.ProcessId)!;
                Console.Write($"{def.Name[0]}{RenderProcess(process)} ");
            }

            Console.Write($" {RenderSchedule(state, episode)}");
            Console.WriteLine();
        }

        foreach (GameEvent e in state.PendingEvents)
        {
            if (e is EpisodeAiredEvent airedForComments)
            {
                PrintComments(state, work, airedForComments.EpisodeId);
            }

            string? line = e switch
            {
                ProcessStartedEvent started => $"  事件：[{started.ProcessName}] 开工（第{started.EpisodeNo}话）",
                ProcessCompletedEvent completed => $"  事件：[{completed.ProcessName}] 完工（第{completed.EpisodeNo}话）",
                ProcessWaitingEvent waiting => $"  事件：[{waiting.ProcessName}] 等待上游（第{waiting.EpisodeNo}话）",
                ProcessBlockedEvent blocked => $"  事件：⚠ [{blocked.ProcessName}] 堵塞·{ReasonName(blocked.Reason)}（第{blocked.EpisodeNo}话）",
                EpisodeCompletedEvent done => $"  事件：第{done.EpisodeNo}话全部完成",
                DeadlineApproachingEvent approaching => $"  事件：⏰ 第{approaching.EpisodeNo}话临近交片（W{approaching.DeadlineWeek}，当前完成度 {Pct(approaching.Completion)}）",
                EpisodeForcedDeliveryEvent forced => $"  事件：⚠ 第{forced.EpisodeNo}话强行交片（完成度 {Pct(forced.Completion)}）",
                EpisodeAiredEvent aired => $"  事件：📺 第{aired.EpisodeNo}话播出" +
                    (aired.Forced ? "（强行交片）" : aired.Unfinished ? "（未完成版）" : string.Empty),
                EpisodeQualitySettledEvent quality => $"  事件：第{quality.EpisodeNo}话质量 {quality.OverallQuality}" +
                    $"（剧本/演出/作画/美术/声音 {string.Join("/", quality.Quality)}）" +
                    (quality.Breakdown ? " 作画崩坏" : quality.GodAnimation ? " 神作画" : string.Empty),
                SpecialBroadcastEvent special => $"  事件：📺 特番播出（《{special.WorkTitle}》延期空出的档期）",
                WorkEvaluatedEvent evaluated => $"  事件：《{evaluated.WorkTitle}》综合评价 {evaluated.Evaluation}（作画稳定度 {evaluated.AnimationStability}）" +
                    (evaluated.SoftRuleIds.Count > 0 ? $" 软规则：{string.Join("、", evaluated.SoftRuleIds)}" : string.Empty),
                IncidentTriggeredEvent triggered => $"  事件：❗ #{triggered.PendingId} {triggered.IncidentName}——{triggered.Reason}",
                IncidentResolvedEvent resolved => $"  事件：#{resolved.PendingId} 处理为「{resolved.ChoiceName}」" +
                    (resolved.AutoResolved ? "（未处理，默认选项）" : string.Empty),
                PopularityChangedEvent popularity => $"  人气：第{popularity.EpisodeNo}话后 " + string.Join("  ", popularity.Entries.Select(p =>
                    $"{p.Rank}.{p.Name} {p.Popularity}(+{p.Gain}){(p.Featured ? "★" : string.Empty)}{RankMove(p)}")),
                EpisodeCardSwappedEvent swapped => $"  事件：🔁 第{swapped.EpisodeNo}话换卡 {TypeName(state, swapped.OldTypeId)} → {TypeName(state, swapped.NewTypeId)}" +
                    (swapped.DiscardedWork > 0 ? $"（脚本作废 {swapped.DiscardedWork} 点，重写）" : string.Empty) +
                    (swapped.DisappointedCharacterIds.Count > 0 ? $"（{string.Join("、", swapped.DisappointedCharacterIds.Select(id => state.GetCharacter(id)?.Name))} 的粉丝失望）" : string.Empty),
                AudienceReactionEvent reaction => $"  观众印象：{Notes(state, reaction.Impressions)}\n  期待清单：{Notes(state, reaction.Expectations)}",
                EpisodeIncomeEvent income => $"  收入：第{income.EpisodeNo}话授权费 ¥{income.LicenseFee}万（配音外包 −¥{income.OutsourceCost}万）",
                WeeklyFinanceEvent finance => $"  资金：¥{finance.FundsAfter:N0}万（工资 −{finance.Salaries}、房租 −{finance.Rent}" +
                    (finance.Outsourcing > 0 ? $"、外包 −{finance.Outsourcing}" : string.Empty) +
                    (finance.CompletionRevenue > 0 ? $"、完结收益 +{finance.CompletionRevenue}" : string.Empty) + "）",
                FundsNegativeEvent negative => $"  事件：💸 资金跌破 0（¥{negative.Funds:N0}万）",
                _ => null,
            };

            if (line is not null)
            {
                Console.WriteLine(line);
            }
        }

        state.PendingEvents.Clear();
        Console.WriteLine();
    }

    private static string RenderProcess(ProcessState process)
    {
        if (process.IsCompleted)
        {
            return "✓";
        }

        if (process.Phase == ProcessPhase.Blocked)
        {
            string reason = ReasonChar(process.BlockReason);
            return process.WorkloadDone > 0 ? $"堵{reason}{Pct(process.Completion)}" : $"堵{reason}";
        }

        if (process.WorkloadDone > 0)
        {
            return Pct(process.Completion);
        }

        return "等";
    }

    private static string ReasonChar(BlockReason reason) => reason switch
    {
        BlockReason.NoStaff => "人",
        BlockReason.Exhausted => "疲",
        BlockReason.Queued => "排",
        _ => "?",
    };

    private static string ReasonName(BlockReason reason) => reason switch
    {
        BlockReason.NoStaff => "没人会做",
        BlockReason.Exhausted => "产能为0（疲劳）",
        BlockReason.Queued => "排队（产能被高优先级话占用）",
        _ => "?",
    };

    private static string RenderSchedule(GameState state, Episode episode)
    {
        int deadline = episode.BroadcastWeekIndex - state.Data.Balance.DeliveryLeadWeeks;
        string flags =
            (episode.ForcedDelivery ? "[强行] " : string.Empty) +
            (episode.Unfinished ? "[未完] " : string.Empty);
        string schedule = episode.DeliveryStatus switch
        {
            DeliveryStatus.Aired => "已播出",
            DeliveryStatus.Delivered => $"已交片，播出W{episode.BroadcastWeekIndex}",
            _ when state.WeekIndex == episode.BroadcastWeekIndex => $"本周播出（交片W{deadline}）",
            _ => $"交片W{deadline} 播出W{episode.BroadcastWeekIndex}",
        };
        return flags + schedule;
    }

    /// <summary>话号列表 → "第 4、5 话（2 话）"；空列表 → "无"。</summary>
    private static string EpisodeList(List<int> episodeNos) =>
        episodeNos.Count == 0 ? "无" : $"第 {string.Join("、", episodeNos)} 话（{episodeNos.Count} 话）";

    /// <summary>播出那周的 cilicili（v0.10）：名场面 + 热搜第一 + 最热两条评论。不推进任何随机流。</summary>
    private static void PrintComments(GameState state, AnimeWork work, int episodeId)
    {
        Episode? episode = work.Episodes.Find(ep => ep.EpisodeId == episodeId);
        if (episode is null || state.Data.CommentTemplates.Count == 0)
        {
            return;
        }

        CommentFeed feed = CommentGenerator.ForEpisode(state, work, episode);
        if (feed.Scene.Length > 0)
        {
            Console.WriteLine($"  cilicili：名场面「{feed.Scene}」");
        }

        if (feed.Trends.Count > 0)
        {
            Console.WriteLine($"  cilicili：热搜 {feed.Trends[0].Text}");
        }

        foreach (Comment comment in feed.Comments.Take(2))
        {
            Console.WriteLine($"  cilicili：▲{comment.Likes} {comment.Text}");
        }
    }

    private static string RankMove(PopularityEntry entry) =>
        entry.Rank < entry.PreviousRank ? "▲" : entry.Rank > entry.PreviousRank ? "▼" : string.Empty;

    private static string TypeName(GameState state, string typeId) => state.Data.GetEpisodeType(typeId)?.Name ?? typeId;

    private static string Notes(GameState state, IReadOnlyList<AudienceNote> notes) =>
        notes.Count == 0 ? "（无）" : string.Join("；", notes.Select(n => AudienceSystem.Render(state, n)));

    /// <summary>演员表与各话主角色（v0.8）。</summary>
    private static void PrintCast(GameState state, AnimeWork work)
    {
        if (work.Cast.Count == 0)
        {
            return;
        }

        Console.WriteLine("演员：" + string.Join("、", work.Cast.Select(m =>
        {
            Character c = state.GetCharacter(m.CharacterId)!;
            return $"{c.Name}（{m.Role}，{state.Data.GetArchetype(c.ArchetypeId)?.Name}）";
        })));
        Console.WriteLine("系列构成：" + string.Join(" ", work.Episodes.Select(e =>
            $"{e.EpisodeNo}{TypeName(state, e.EpisodeTypeId)}" +
            (e.CharacterIds.Count > 0 ? "·" + string.Join("×", e.CharacterIds.Select(id => state.GetCharacter(id)?.Name)) : string.Empty))));
    }

    /// <summary>定档预测（副本试跑，不影响本局）。</summary>
    private static void PrintForecast(ScheduleForecast forecast)
    {
        Console.WriteLine(
            $"定档预测（试跑 {forecast.WeeksSimulated} 周{(forecast.Completed ? string.Empty : "，未播完")}）：" +
            $"开播存稿 {Math.Max(0, forecast.BankedAtAirStart)} 话，" +
            $"落下 {EpisodeList(forecast.DroppedEpisodeNos)}，" +
            $"强行交片 {EpisodeList(forecast.ForcedEpisodeNos)}，" +
            $"预计评价 {forecast.Evaluation}" +
            (forecast.SoftRuleIds.Count > 0 ? $"（软规则：{string.Join("、", forecast.SoftRuleIds)}）" : string.Empty));
        Console.WriteLine(
            $"  预计成本 ¥{forecast.Cost:N0}万，预计利润 ¥{forecast.ProjectedProfit:N0}万，资金最低 ¥{forecast.LowestFunds:N0}万" +
            (forecast.LowestFunds < 0 ? " ⚠ 会出现资金缺口" : string.Empty));
    }

    private static void PrintSummary(GameState state, AnimeWork work, int bankedAtStart, List<int> dropEpisodes)
    {
        Console.WriteLine("=== 结算 ===");
        int normal = 0, forced = 0, unfinished = 0, pending = 0, inProduction = 0;
        foreach (Episode episode in work.Episodes)
        {
            switch (episode.DeliveryStatus)
            {
                case DeliveryStatus.Aired:
                    if (episode.Unfinished)
                    {
                        unfinished++;
                    }
                    else if (episode.ForcedDelivery)
                    {
                        forced++;
                    }
                    else
                    {
                        normal++;
                    }

                    break;
                case DeliveryStatus.Delivered:
                    normal++; // 已交片等待播出按正常计
                    break;
                default:
                    if (state.PendingDecisions.Any(d => d.EpisodeId == episode.EpisodeId))
                    {
                        pending++;
                    }
                    else
                    {
                        inProduction++;
                    }

                    break;
            }
        }

        Console.WriteLine(
            $"交片 {normal + forced + unfinished}/{work.Episodes.Count} 话：正常 {normal}、强行 {forced}、未完成 {unfinished}" +
            (pending > 0 ? $"、待决 {pending}" : string.Empty) +
            (inProduction > 0 ? $"、仍在产 {inProduction}" : string.Empty));
        Console.WriteLine($"存稿（开播时已完成）：{Math.Max(0, bankedAtStart)} 话");
        if (dropEpisodes.Count > 0)
        {
            Console.WriteLine($"落下（<70% 待决）话数：{string.Join("、", dropEpisodes)}");
        }

        if (state.IncidentLog.Count > 0)
        {
            Console.WriteLine($"生产事件 {state.IncidentLog.Count} 件（追溯码 → 选项）：");
            foreach (PendingIncident incident in state.IncidentLog)
            {
                Console.WriteLine(
                    $"  W{incident.WeekIndex} #{incident.Id} {incident.IncidentId} [{incident.Cause}] → {incident.ChoiceId}" +
                    (incident.AutoResolved ? "（默认）" : string.Empty));
            }
        }

        Console.WriteLine(
            $"收支：成本 ¥{work.Cost:N0}万，已到账收入 ¥{work.Revenue:N0}万，完结收益 ¥{work.CompletionRevenueTotal:N0}万" +
            $"（已到账 ¥{work.CompletionRevenuePaid:N0}万），预计利润 ¥{EconomySystem.ProjectedProfit(work):N0}万；资金 ¥{state.Funds:N0}万");

        if (work.Cast.Count > 0)
        {
            Console.WriteLine("角色人气（关注度 + 长期喜爱）："+ string.Join("、", PopularitySystem.RankCast(state, work).Select(c =>
                $"{c.Name} {c.Popularity}（{c.Attention}+{c.Affection}，主角色 {c.FeaturedEpisodes} 话）")));
            if (work.Evaluated)
            {
                Console.WriteLine($"观众印象：{Notes(state, work.Impressions)}");
                Console.WriteLine($"期待清单：{Notes(state, work.Expectations)}");
            }
        }

        Employee? maxFatigue = null;
        long fatigueSum = 0;
        foreach (Employee employee in state.Employees)
        {
            fatigueSum += employee.Fatigue;
            if (maxFatigue is null || employee.Fatigue > maxFatigue.Fatigue)
            {
                maxFatigue = employee;
            }
        }

        if (maxFatigue is not null)
        {
            Console.WriteLine(
                $"员工疲劳：最高 {maxFatigue.Name} {maxFatigue.Fatigue}/1000，平均 {fatigueSum / (double)state.Employees.Count:F0}");
        }

        Console.WriteLine();
    }

    private static string ComputeSha256(string text)
    {
        using SHA256 sha = SHA256.Create();
        byte[] hash = sha.ComputeHash(Encoding.UTF8.GetBytes(text));
        var builder = new StringBuilder(hash.Length * 2);
        foreach (byte b in hash)
        {
            builder.Append(b.ToString("x2"));
        }

        return builder.ToString();
    }

    private static Dictionary<string, string> ParseArgs(string[] args)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < args.Length; i++)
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
}
