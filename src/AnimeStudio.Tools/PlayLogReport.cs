using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AnimeStudio.Core.Data;
using Newtonsoft.Json.Linq;

namespace AnimeStudio.Tools;

/// <summary>
/// playlog：把 Unity 写的试玩日志（JSONL，见 Core/Telemetry/PlayLog）汇总成可读文本，给测试会话分析试玩用。
///   playlog [文件]           不给文件 = Unity 日志目录里最新的一个
///   playlog --list           列出日志目录里的全部日志
///   playlog --cmds           额外列出全部命令
/// </summary>
internal static partial class Program
{
    /// <summary>Unity 的 Application.persistentDataPath（Windows）+ playlogs。</summary>
    private static string PlayLogDir => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "AppData", "LocalLow", "ACGNstudio", "ACGN Studio", "playlogs");

    private static int RunPlayLog(string[] args)
    {
        Dictionary<string, string> options = ParseArgs(args);
        string? file = args.Length > 1 && !args[1].StartsWith('-') ? args[1] : null;
        if (options.ContainsKey("list"))
        {
            foreach (FileInfo f in new DirectoryInfo(PlayLogDir).GetFiles("*.jsonl").OrderBy(f => f.LastWriteTime))
            {
                Console.WriteLine($"{f.LastWriteTime:MM-dd HH:mm}  {f.Length / 1024,6} KB  {f.FullName}");
            }

            return 0;
        }

        if (file is null)
        {
            FileInfo? latest = Directory.Exists(PlayLogDir)
                ? new DirectoryInfo(PlayLogDir).GetFiles("*.jsonl").OrderByDescending(f => f.LastWriteTime).FirstOrDefault()
                : null;
            if (latest is null)
            {
                Console.WriteLine($"没有试玩日志：{PlayLogDir}");
                return 1;
            }

            file = latest.FullName;
        }

        var lines = new List<JObject>();
        int broken = 0;
        foreach (string raw in File.ReadLines(file))
        {
            if (raw.Length == 0) continue;
            try { lines.Add(JObject.Parse(raw)); }
            catch (Newtonsoft.Json.JsonException) { broken++; } // 游戏被强关时最后一行可能不完整
        }

        Console.WriteLine($"# 试玩日志 {Path.GetFileName(file)}（{lines.Count} 行{(broken > 0 ? $"，{broken} 行损坏" : "")}）");
        foreach (JObject s in lines.Where(l => T(l) == "start"))
        {
            Console.WriteLine($"- {(string?)s["kind"]} 第 {(int?)s["w"]} 周：{(string?)s["studio"]} {(string?)s["startType"]} 种子 {(string?)s["seed"]} 开局 {(int?)s["startYear"]} 年，"
                + $"资金 {(long?)s["funds"]} 万，员工 {((JArray?)s["employees"])?.Count} 人，版本 {(string?)s["app"]} {(string?)s["build"]}");
        }

        int lastWeek = lines.Where(l => l["w"] != null).Select(l => (int)l["w"]!).DefaultIfEmpty(0).Max();
        JObject? lastWeekLine = lines.LastOrDefault(l => T(l) == "week");
        Console.WriteLine($"- 玩到第 {lastWeek} 周，资金 {(long?)lastWeekLine?["funds"]} 万");
        // v0.27 R1：墙钟秒数 "s"（旧日志没有）。读档会开新文件，所以一份文件就是一段连续游玩。
        long? seconds = lines.Where(l => l["s"] != null).Select(l => (long)l["s"]!).DefaultIfEmpty(-1).Max() is long max && max >= 0 ? max : null;
        if (seconds is long sec)
        {
            int weeks = Math.Max(1, lastWeek - lines.Where(l => l["w"] != null).Select(l => (int)l["w"]!).DefaultIfEmpty(0).Min());
            Console.WriteLine($"- 真实时长 {sec / 3600} 小时 {sec % 3600 / 60} 分（含暂停），平均每周 {sec / weeks} 秒");
        }

        // 命令
        List<JObject> cmds = lines.Where(l => T(l) == "cmd").ToList();
        Console.WriteLine();
        Console.WriteLine($"## 命令 {cmds.Count} 条（被拒 {cmds.Count(c => c["error"] != null)}）");
        foreach (IGrouping<string?, JObject> g in cmds.GroupBy(c => (string?)c["name"]).OrderByDescending(g => g.Count()))
        {
            Console.WriteLine($"- {g.Key} ×{g.Count()}");
        }

        foreach (JObject c in cmds.Where(c => c["error"] != null))
        {
            Console.WriteLine($"  - 第 {(int?)c["w"]} 周被拒 {(string?)c["name"]}：{(string?)c["error"]}");
        }

        if (options.ContainsKey("cmds"))
        {
            foreach (JObject c in cmds)
            {
                long delta = ((long?)c["fundsAfter"] ?? 0) - ((long?)c["fundsBefore"] ?? 0);
                Console.WriteLine($"  - w{(int?)c["w"]} {(string?)c["name"]} {c["args"]?.ToString(Newtonsoft.Json.Formatting.None)}{(delta != 0 ? $" 资金 {delta:+#;-#}" : "")}");
            }
        }

        // 资金：按类别、按作品合计
        var byKind = new Dictionary<string, long>();
        var byWork = new Dictionary<int, Dictionary<string, long>>();
        foreach (JObject w in lines.Where(l => T(l) == "week"))
        {
            foreach (JToken f in (JArray?)w["report"]?["Finance"] ?? new JArray())
            {
                string kind = (string?)f["Kind"] ?? "?";
                long amount = (long?)f["Amount"] ?? 0;
                byKind[kind] = byKind.GetValueOrDefault(kind) + amount;
                int? workId = (int?)f["WorkId"];
                if (workId is int id)
                {
                    if (!byWork.TryGetValue(id, out Dictionary<string, long>? m)) byWork[id] = m = new Dictionary<string, long>();
                    m[kind] = m.GetValueOrDefault(kind) + amount;
                }
            }
        }

        long commandFunds = cmds.Sum(c => ((long?)c["fundsAfter"] ?? 0) - ((long?)c["fundsBefore"] ?? 0));
        Console.WriteLine();
        Console.WriteLine("## 资金流水合计（万，周结算 + 命令即时扣款）");
        foreach (KeyValuePair<string, long> kv in byKind.OrderBy(kv => kv.Value))
        {
            Console.WriteLine($"- {kv.Key} {kv.Value:+#;-#;0}");
        }

        Console.WriteLine($"- 命令即时（签声优、下单等） {commandFunds:+#;-#;0}");

        // 作品与单话
        Dictionary<int, List<JObject>> episodesByWork = lines.Where(l => T(l) == "episode")
            .GroupBy(l => (int)l["workId"]!).ToDictionary(g => g.Key, g => g.ToList());
        var workLines = lines.Where(l => T(l) == "work").ToDictionary(l => (int)l["work"]!["Id"]!, l => l);
        foreach (int workId in episodesByWork.Keys.Union(workLines.Keys).OrderBy(x => x))
        {
            List<JObject> eps = episodesByWork.GetValueOrDefault(workId) ?? new List<JObject>();
            string title = (string?)workLines.GetValueOrDefault(workId)?["work"]?["Title"] ?? (string?)eps.FirstOrDefault()?["title"] ?? $"作品 {workId}";
            Console.WriteLine();
            Console.WriteLine($"## 《{title}》");
            if (workLines.TryGetValue(workId, out JObject? wl))
            {
                JToken work = wl["work"]!;
                Console.WriteLine($"- 第 {(int?)wl["w"]} 周完结：作品分 {(int?)work["Score"]}，汇总分 {(int?)work["AggregateScore"]}，"
                    + $"成本 {(long?)work["Cost"]}，已到账 {(long?)work["Revenue"]}，"
                    + (wl["projectedProfit"] is JToken pp
                        ? $"预计利润 {(long)pp}（含待回款 {(long?)work["CompletionRevenueTotal"] - (long?)work["CompletionRevenuePaid"]}；已到账口径 {(long?)wl["profit"]}）"
                        : $"利润 {(long?)wl["profit"]}（旧日志：不含待回款）"));
                Console.WriteLine($"- 收入：授权 {(long?)work["LicenseRevenue"]} 配信 {(long?)work["StreamingRevenue"]} BD/商品 {(long?)work["AftermarketRevenue"]} "
                    + $"完结 {(long?)work["CompletionRevenueTotal"]}（已到 {(long?)work["CompletionRevenuePaid"]}） 委托 {(long?)work["CommissionRevenue"]}");
                Console.WriteLine($"- 作品因子：{Factors(work["ScoreFactors"])}");
                Console.WriteLine($"- 期待因子：{Factors(work["HypeFactors"])}");
            }

            if (byWork.TryGetValue(workId, out Dictionary<string, long>? money))
            {
                Console.WriteLine($"- 周结算流水：{string.Join("，", money.OrderBy(kv => kv.Value).Select(kv => $"{kv.Key} {kv.Value:+#;-#;0}"))}");
            }

            if (eps.Count > 0)
            {
                Console.WriteLine($"- 单话（维度顺序 {string.Join("/", Dimensions.All)}）：");
                foreach (JObject e in eps)
                {
                    JToken ep = e["episode"]!;
                    string dims = string.Join("/", ((JArray?)ep["DimensionScores"] ?? new JArray()).Select(x => (string?)x));
                    Console.WriteLine($"  - #{(int?)ep["EpisodeNo"]} {(string?)ep["EpisodeTypeId"]} 第 {(int?)e["w"]} 周播：分 {(int?)ep["Score"]} 制作 {(int?)ep["CraftScore"]} [{dims}] "
                        + $"观众 {(long?)ep["Viewers"]} 口碑 {(int?)ep["ViewerChange"]}‰{Flag(ep, "ForcedDelivery", " 强交")}{Flag(ep, "Unfinished", " 未完成")}{Flag(ep, "Breakdown", " 崩坏")}{Flag(ep, "GodAnimation", " 神作画")}");
                    Console.WriteLine($"    因子：{Factors(ep["ScoreFactors"])}");
                }
            }
        }

        // 事件
        List<JObject> incidents = lines.Where(l => T(l) == "incident").ToList();
        Console.WriteLine();
        Console.WriteLine($"## 事件 {incidents.Count(i => (string?)i["phase"] == "open")} 个");
        foreach (JObject r in incidents.Where(i => (string?)i["phase"] == "resolved"))
        {
            JToken inc = r["incident"]!;
            Console.WriteLine($"- 第 {(int?)inc["WeekIndex"]} 周 {(string?)inc["IncidentId"]} → {(string?)inc["ChoiceId"]}（第 {(int?)inc["ResolvedWeek"]} 周）：{(string?)inc["Reason"]}");
        }

        List<JObject> notes = lines.Where(l => T(l) == "note").ToList();
        if (notes.Count > 0)
        {
            Console.WriteLine();
            Console.WriteLine($"## 界面动作：{string.Join("，", notes.GroupBy(n => (string?)n["what"]).Select(g => $"{g.Key} ×{g.Count()}"))}");
        }

        return 0;
    }

    private static string? T(JObject line) => (string?)line["t"];

    private static string Flag(JToken token, string name, string text) => (bool?)token[name] == true ? text : string.Empty;

    private static string Factors(JToken? factors)
    {
        if (factors is not JArray list || list.Count == 0)
        {
            return "无";
        }

        return string.Join("，", list.Select(f =>
            $"{(string?)f["Layer"]}:{(string?)f["Id"]}{((string?)f["Arg"] is string arg ? "(" + arg + ")" : "")} {(int?)f["Value"]:+#;-#;0}‰"));
    }
}
