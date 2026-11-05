using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using AnimeStudio.Core.Ai;
using AnimeStudio.Core.Content;
using AnimeStudio.Core.Data;
using AnimeStudio.Core.Model;
using AnimeStudio.Core.Sim;

namespace AnimeStudio.Tools;

internal static partial class Program
{
    /// <summary>
    /// ai-audience [--data 目录] [--episodes 1,6,12] [--seed N] [--show-brief] [--show-drops]
    /// 跑一季，然后对选中的话调用 AI 观众，边流式收边打印。模式见 STUDIO_AI_MODE（off / live / record / replay）。
    /// </summary>
    private static int RunAiAudience(string[] args)
    {
        Dictionary<string, string> options = ParseArgs(args);
        string dataDir = options.TryGetValue("data", out string? d) ? d : "data";
        ulong seed = options.TryGetValue("seed", out string? s) && ulong.TryParse(s, out ulong sv) ? sv : 20260926UL;
        DataLoadResult load = DataLoader.Load(dataDir);
        if (!load.Ok)
        {
            Console.WriteLine($"数据加载失败：{string.Join("\n", load.Errors)}");
            return 1;
        }

        AiConfig config = AiConfig.FromEnvironment(dataDir);
        IChatClient? client = config.CreateClient(out string? problem);
        Console.WriteLine($"AI 模式：{config.Mode}{(problem is null ? string.Empty : $"（{problem}，将使用模板评论）")}");

        GameData data = load.Data!;
        var state = new GameState(2003, seed, data);
        ScenarioSetup.AddStandardTeam(state);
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

        List<int> episodeNos = options.TryGetValue("episodes", out string? ep)
            ? ep.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(x => int.Parse(x.Trim())).ToList()
            : new List<int> { 1 };

        string system = AiAudience.LoadSystemPrompt(dataDir);
        var audience = client is null ? null : new AiAudience(client, config.Model, system);
        int failures = 0;
        foreach (int no in episodeNos)
        {
            Episode? episode = work.Episodes.Find(e => e.EpisodeNo == no);
            if (episode is null)
            {
                Console.WriteLine($"没有第 {no} 话");
                continue;
            }

            EpisodeBrief brief = EpisodeBrief.Build(state, work, episode);
            Console.WriteLine();
            Console.WriteLine($"── 《{work.Title}》第 {no} 话｜质量 {brief.Quality}（{brief.QualityDelta:+0;-0;±0}）｜观众 {brief.ViewersWan} 万 ──");
            if (options.ContainsKey("show-brief"))
            {
                foreach (BriefFact f in brief.Facts)
                {
                    Console.WriteLine($"  [事实] {f.Ref,-26} {f.Label}：{f.Text}");
                }
            }

            if (audience is null)
            {
                PrintFeed(CommentGenerator.ForEpisode(state, work, episode));
                continue;
            }

            AiFeedResult result = audience.GenerateAsync(state, work, episode, line =>
            {
                string tag = line.Channel switch
                {
                    AiLine.Mood => "思考",
                    AiLine.Danmaku => "弹幕",
                    AiLine.Comment => "长评",
                    _ => "热搜",
                };
                Console.WriteLine($"  {tag}｜{line.Text}   ← {string.Join(" ", line.Refs)}");
            }, CancellationToken.None).GetAwaiter().GetResult();

            if (!result.UsedAi)
            {
                failures++;
                Console.WriteLine($"  ⚠ 退回模板：{result.FallbackReason}");
                PrintFeed(result.Feed);
            }

            Console.WriteLine($"  [{result.Source}] 请求 {result.RequestKey}｜合格 {result.AiLines} 行，丢弃 {result.Dropped} 行，模板补 {result.TemplateFilled} 条弹幕");
        }

        return failures == 0 ? 0 : 2;
    }
}
