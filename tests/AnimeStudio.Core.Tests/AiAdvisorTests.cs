using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AnimeStudio.Core.Ai;
using AnimeStudio.Core.Data;
using AnimeStudio.Core.Model;
using AnimeStudio.Core.Sim;
using Newtonsoft.Json;
using Xunit;

namespace AnimeStudio.Core.Tests;

/// <summary>
/// 制片顾问：思考 → 调工具 → 回答 的循环；推荐必须来自工具结果（防编造）；格式错 / 乱推荐会被要求重答；
/// 工具快照只读状态。用按轮次回复的假模型，不联网。
/// </summary>
public class AiAdvisorTests
{
    private static readonly Dictionary<string, string> Snapshot = new()
    {
        [AdvisorTools.Genres] = "机甲 [element:core:mecha] | 潮 | 700 | ★\n恐龙 [element:core:dinosaur] | 饱和 | 400 | 无",
        [AdvisorTools.Rivals] = "本季：月读《恐龙物语》 恐龙",
        [AdvisorTools.Studio] = "资金：1800 万日元",
        [AdvisorTools.History] = "《第一部》[work:1] 校园×恐龙，评价 48",
    };

    [Fact]
    public async Task ThinksCallsToolsThenAnswers_AndEveryStepIsReported()
    {
        var client = new ScriptedClient(
            "{\"think\":\"先看风向\",\"tool\":\"genres\"}",
            "{\"think\":\"再看对手\",\"tool\":\"rivals\"}",
            "{\"think\":\"机甲是潮流且对手没做\",\"answer\":\"做机甲。\",\"picks\":[\"element:core:mecha\"]}");
        var steps = new List<AdvisorStep>();

        AdvisorResult r = await new AiAdvisor(client, "fake", "sys").AskAsync("下一部做什么？", Snapshot, steps.Add);

        Assert.True(r.Ok);
        Assert.Equal("做机甲。", r.Answer);
        Assert.Equal(new[] { "element:core:mecha" }, r.Picks);
        Assert.Equal(
            new[] { "think", "call", "observe", "think", "call", "observe", "think", "answer" },
            steps.Select(s => s.Kind));
        Assert.Equal(3, client.Requests.Count);
        // 第 3 轮的输入里带着前两次工具结果
        Assert.Contains("element:core:mecha", client.Requests[2].User);
        Assert.Contains("恐龙物语", client.Requests[2].User);
    }

    [Fact]
    public async Task PicksNotSeenInToolResults_AreRejected_AndTheModelIsAskedAgain()
    {
        var client = new ScriptedClient(
            "{\"think\":\"凭感觉\",\"answer\":\"做机甲。\",\"picks\":[\"element:core:mecha\"]}",       // 没查过工具就推荐
            "{\"think\":\"查一下\",\"tool\":\"genres\"}",
            "{\"think\":\"编一个\",\"answer\":\"做赛博。\",\"picks\":[\"element:core:cyberpunk\"]}",    // 工具结果里没有
            "{\"think\":\"好\",\"answer\":\"做机甲。\",\"picks\":[\"element:core:mecha\"]}");
        var steps = new List<AdvisorStep>();

        AdvisorResult r = await new AiAdvisor(client, "fake", "sys").AskAsync("下一部？", Snapshot, steps.Add);

        Assert.True(r.Ok);
        Assert.Equal(new[] { "element:core:mecha" }, r.Picks);
        Assert.Equal(2, steps.Count(s => s.Kind == AdvisorStep.Invalid));
        Assert.Contains("element:core:cyberpunk", steps.Where(s => s.Kind == AdvisorStep.Invalid).Last().Text);
    }

    [Fact]
    public async Task GarbageAndUnknownTools_AreRecoverable_ButRoundsAreCapped()
    {
        var recover = new ScriptedClient(
            "我觉得可以做机甲",                              // 不是 JSON
            "```json\n{\"think\":\"查\",\"tool\":\"weather\"}\n```", // 未知工具（包在代码块里）
            "{\"think\":\"查\",\"tool\":\"genres\"}",
            "{\"answer\":\"做机甲。\",\"picks\":[\"element:core:mecha\"]}");
        var steps = new List<AdvisorStep>();
        AdvisorResult ok = await new AiAdvisor(recover, "fake", "sys").AskAsync("？", Snapshot, steps.Add);
        Assert.True(ok.Ok);
        Assert.Contains(steps, s => s.Kind == AdvisorStep.Observe && s.Text.StartsWith("没有这个工具", StringComparison.Ordinal));

        var stuck = new ScriptedClient(Enumerable.Repeat("{\"think\":\"再想想\"}", AiAdvisor.MaxRounds + 2).ToArray());
        AdvisorResult fail = await new AiAdvisor(stuck, "fake", "sys").AskAsync("？", Snapshot);
        Assert.False(fail.Ok);
        Assert.Equal(AiAdvisor.MaxRounds, stuck.Requests.Count);
    }

    [Fact]
    public async Task NetworkErrors_EndTheRunWithAReason()
    {
        AdvisorResult r = await new AiAdvisor(new ScriptedClient(), "fake", "sys").AskAsync("？", Snapshot);
        Assert.False(r.Ok);
        Assert.Contains("没有更多回复", r.Error);
    }

    [Fact]
    public void Snapshot_ListsEveryGenreWithARef_AndDoesNotTouchState()
    {
        GameData data = TestEnv.LoadRealData();
        var state = new GameState(2003, 20260926UL, data);
        ScenarioSetup.AddStandardTeam(state);
        ScenarioSetup.CreateSeason(state, "顾问", ScenarioSetup.StandardPreweeks);
        var sim = new Simulation(state);
        for (int i = 0; i < 20; i++)
        {
            sim.AdvanceWeek();
            state.PendingEvents.Clear();
            while (state.PendingDecisions.Count > 0)
            {
                sim.ApplyCommand(new ResolveDeadlineCommand { DecisionId = state.PendingDecisions[0].Id, Option = DropOption.Delay });
            }
        }

        string before = JsonConvert.SerializeObject(state.Capture());
        Dictionary<string, string> snap = AdvisorTools.Snapshot(state);

        Assert.Equal(before, JsonConvert.SerializeObject(state.Capture()));
        Assert.Equal(AdvisorTools.All.Select(t => t.Name).OrderBy(n => n), snap.Keys.OrderBy(k => k));
        Assert.All(data.Elements, e => Assert.Contains($"[element:{e.Id}]", snap[AdvisorTools.Genres]));
        Assert.Contains("[work:", snap[AdvisorTools.Studio]);
    }

    [Fact]
    public void SystemPrompt_ListsTheTools()
    {
        string prompt = AiAdvisor.LoadSystemPrompt(Path.Combine(FindRoot(), "data"));
        Assert.DoesNotContain("{tools}", prompt);
        Assert.All(AdvisorTools.All, t => Assert.Contains($"`{t.Name}`", prompt));
    }

    private static string FindRoot()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !File.Exists(Path.Combine(dir, "AnimeStudio.sln")))
        {
            dir = Path.GetDirectoryName(dir);
        }

        return dir ?? throw new InvalidOperationException("找不到仓库根目录");
    }

    /// <summary>按顺序一轮一个回复；用完再请求就抛错（模拟断网）。</summary>
    private sealed class ScriptedClient : IChatClient
    {
        private readonly Queue<string> _replies;

        public ScriptedClient(params string[] replies)
        {
            _replies = new Queue<string>(replies);
        }

        public List<ChatRequest> Requests { get; } = new();

        public string Source => "假模型";

        public Task<string> CompleteAsync(ChatRequest request, Action<string>? onDelta, CancellationToken ct)
        {
            Requests.Add(request);
            if (_replies.Count == 0)
            {
                throw new InvalidOperationException("没有更多回复");
            }

            return Task.FromResult(_replies.Dequeue());
        }
    }
}
