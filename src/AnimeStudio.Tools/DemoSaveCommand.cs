using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using AnimeStudio.Core.Ai;
using AnimeStudio.Core.Data;
using AnimeStudio.Core.Model;
using AnimeStudio.Core.Sim;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace AnimeStudio.Tools;

internal static partial class Program
{
    /// <summary>
    /// demo-save [--data 目录] [--out data/demo/demo-save.json] [--weeks 40] [--no-ai]
    /// 生成评委用的演示存档：标准开局，自动做一部作品播到完结，存成 Unity 能读的存档格式。
    /// 然后从存档重新恢复局面（与 Unity 读档同一条路），对每一话调用 AI 观众、对默认问题调用制片顾问，
    /// 结果录进回放缓存——评委读这份存档，不联网也能看到真实的 AI 输出。
    /// </summary>
    private static int RunDemoSave(string[] args)
    {
        Dictionary<string, string> options = ParseArgs(args);
        string dataDir = options.TryGetValue("data", out string? d) ? d : "data";
        string outPath = options.TryGetValue("out", out string? o) ? o : Path.Combine(dataDir, "demo", "demo-save.json");
        DataLoadResult load = DataLoader.Load(dataDir);
        if (!load.Ok)
        {
            Console.WriteLine($"数据加载失败：{string.Join("\n", load.Errors)}");
            return 1;
        }

        GameData data = load.Data!;
        GameState state = NewGame.Create(data, 20261118UL, 2003, StartType.Standard);
        AnimeWork work = ScenarioSetup.CreateSeason(state, "放学后，霸王龙在天台等我", ScenarioSetup.StandardPreweeks);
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

        // 与 Unity GameSession.SaveFile 同结构：StudioName / StartType / Snapshot
        var save = new JObject
        {
            ["StudioName"] = "白垩纪动画",
            ["StartType"] = (int)StartType.Standard,
            ["Snapshot"] = JToken.FromObject(state.Capture()),
        };
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outPath))!);
        File.WriteAllText(outPath, save.ToString(Formatting.None), new UTF8Encoding(false));
        Console.WriteLine($"演示存档：{outPath}（第 {state.WeekIndex} 周，《{work.Title}》{(work.Evaluated ? $"已完结，评价 {work.Evaluation}" : "未完结")}）");

        if (options.ContainsKey("no-ai"))
        {
            return 0;
        }

        // 按 Unity 读档的路径恢复，保证事实单与玩家读档后看到的一致
        GameSnapshot snapshot = JsonConvert.DeserializeObject<JObject>(File.ReadAllText(outPath))!["Snapshot"]!.ToObject<GameSnapshot>()!;
        SnapshotMigrations.Migrate(snapshot);
        GameState restored = GameState.Restore(snapshot, data);
        AnimeWork demoWork = restored.Works.First(w => w.Id == work.Id);

        AiConfig config = AiConfig.FromEnvironment(dataDir);
        IChatClient? client = config.CreateClient(out string? problem);
        if (client is null)
        {
            Console.WriteLine($"跳过 AI 录制：{problem}");
            return 0;
        }

        // 录制模式下已经录过的请求直接读缓存，只补缺的（重跑不重复花钱）
        if (config.Mode == "record")
        {
            client = new CacheFirst(ReplayCache.Replay(config.CacheDir), client);
        }

        var audience = new AiAudience(client, config.Model, AiAudience.LoadSystemPrompt(dataDir));
        int ok = 0;
        List<Episode> aired = demoWork.Episodes.Where(e => e.DeliveryStatus == DeliveryStatus.Aired && e.EpisodeNo > 0).OrderBy(e => e.AirSlot).ToList();
        foreach (Episode ep in aired)
        {
            AiFeedResult r = audience.GenerateAsync(restored, demoWork, ep).GetAwaiter().GetResult();
            Console.WriteLine($"  第 {ep.EpisodeNo} 话：{(r.UsedAi ? $"{r.Source} 合格 {r.AiLines} 丢弃 {r.Dropped}" : "失败 " + r.FallbackReason)}");
            if (r.UsedAi) ok++;
        }

        var advisor = new AiAdvisor(client, config.Model, AiAdvisor.LoadSystemPrompt(dataDir));
        AdvisorResult a = advisor.AskAsync(AiAdvisor.DefaultQuestion, AdvisorTools.Snapshot(restored), null, CancellationToken.None).GetAwaiter().GetResult();
        Console.WriteLine($"  制片顾问：{(a.Ok ? $"{a.RequestKeys.Count} 轮，推荐 {string.Join("、", a.Picks)}" : "失败 " + a.Error)}");
        Console.WriteLine($"AI 观众 {ok}/{aired.Count} 话录好；模式 {config.Mode}，缓存 {config.CacheDir}");
        return ok == aired.Count && a.Ok ? 0 : 2;
    }

    /// <summary>先查回放缓存，没有再走录制客户端。</summary>
    private sealed class CacheFirst : IChatClient
    {
        private readonly ReplayCache _cache;
        private readonly IChatClient _record;

        public CacheFirst(ReplayCache cache, IChatClient record)
        {
            _cache = cache;
            _record = record;
        }

        public string Source => _record.Source;

        public System.Threading.Tasks.Task<string> CompleteAsync(ChatRequest request, Action<string>? onDelta, CancellationToken ct) =>
            _cache.Has(request) ? _cache.CompleteAsync(request, onDelta, ct) : _record.CompleteAsync(request, onDelta, ct);
    }
}
