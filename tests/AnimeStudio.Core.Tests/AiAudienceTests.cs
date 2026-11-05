using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AnimeStudio.Core.Ai;
using AnimeStudio.Core.Content;
using AnimeStudio.Core.Data;
using AnimeStudio.Core.Model;
using AnimeStudio.Core.Sim;
using Newtonsoft.Json;
using Xunit;

namespace AnimeStudio.Core.Tests;

/// <summary>
/// AI 观众：事实单可追溯、输出逐行校验（防编造）、流式回调、失败退回模板、回放逐字复现、不改模拟状态。
/// 用假客户端，不联网。
/// </summary>
public class AiAudienceTests
{
    private const string System = "测试用系统提示";

    [Fact]
    public void Brief_EveryRefIsResolvable_AndCoversTheEpisode()
    {
        (GameState state, AnimeWork work) = RunSeason();
        foreach (Episode ep in work.Episodes.Where(e => e.EpisodeNo > 0))
        {
            EpisodeBrief brief = EpisodeBrief.Build(state, work, ep);
            Assert.All(brief.Facts, f => Assert.True(CommentGenerator.IsResolvable(state, f.Ref), f.Ref));
            Assert.Contains($"episode:{ep.EpisodeId}", brief.Refs);
            Assert.Contains(brief.Facts, f => f.Label == "角色");
        }
    }

    [Fact]
    public async Task ValidLines_AreKept_AndStreamedInOrder()
    {
        (GameState state, AnimeWork work) = RunSeason();
        Episode ep = work.Episodes[1];
        string reply = string.Join("\n", L("mood", "开播热度还在，但作画小崩让人担心"), L("d", "纪子摔得好真实", "character:1"), L("d", "这帧崩了吧", $"episode:{ep.EpisodeId}"), L("c", "校园加恐龙的组合意外地顺，就是作画要稳住", "element:core:dinosaur"), L("t", "霸王龙天台", "work:1"));

        var streamed = new List<AiLine>();
        AiFeedResult result = await new AiAudience(new FakeClient(reply, chunk: 7), "fake", System)
            .GenerateAsync(state, work, ep, streamed.Add);

        Assert.True(result.UsedAi);
        Assert.Equal(new[] { "mood", "d", "d", "c", "t" }, streamed.Select(l => l.Channel));
        Assert.Equal("开播热度还在，但作画小崩让人担心", Assert.Single(result.Mood));
        Assert.Equal(new[] { "纪子摔得好真实", "这帧崩了吧" }, result.Feed.Danmaku.Take(2).Select(c => c.Text));
        Assert.Single(result.Feed.Comments);
        Assert.Single(result.Feed.Trends);
        Assert.Equal(0, result.Dropped);
    }

    [Fact]
    public async Task InventedFacts_BadChannels_TooLong_AndDuplicates_AreDropped()
    {
        (GameState state, AnimeWork work) = RunSeason();
        Episode ep = work.Episodes[1];
        string reply = "```json\n" + string.Join("\n", L("d", "正常的一条", "character:1"), L("d", "提到了不存在的角色", "character:999"), L("d", "没有引用"), L("x", "未知频道", "character:1"), L("d", new string('啊', AiAudience.DanmakuMaxChars + 1), "character:1"), L("d", "正常的一条", "character:1")) + "\n这一行不是 JSON\n```";

        var audience = new AiAudience(new FakeClient(reply), "fake", System);
        AiFeedResult result = await audience.GenerateAsync(state, work, ep);

        Assert.True(result.UsedAi);
        Assert.Equal(1, result.AiLines);
        Assert.Equal(6, result.Dropped);
        Assert.All(result.Feed.All(), c => Assert.All(c.Facts, f => Assert.True(CommentGenerator.IsResolvable(state, f), f)));
    }

    [Fact]
    public async Task Failures_FallBackToTemplates_WithAReason()
    {
        (GameState state, AnimeWork work) = RunSeason();
        Episode ep = work.Episodes[2];
        string templates = Texts(CommentGenerator.ForEpisode(state, work, ep));

        AiFeedResult thrown = await new AiAudience(new FakeClient(error: "断网"), "fake", System).GenerateAsync(state, work, ep);
        Assert.False(thrown.UsedAi);
        Assert.Contains("断网", thrown.FallbackReason);
        Assert.Equal(templates, Texts(thrown.Feed));

        AiFeedResult garbage = await new AiAudience(new FakeClient("我是一段散文，不守格式"), "fake", System).GenerateAsync(state, work, ep);
        Assert.False(garbage.UsedAi);
        Assert.Equal(templates, Texts(garbage.Feed));
    }

    [Fact]
    public async Task TooFewDanmaku_AreToppedUpFromTemplates()
    {
        (GameState state, AnimeWork work) = RunSeason();
        Episode ep = work.Episodes[3];
        string reply = string.Join("\n", L("d", "只写了一条弹幕", "character:1"));

        AiFeedResult result = await new AiAudience(new FakeClient(reply), "fake", System).GenerateAsync(state, work, ep);

        Assert.Equal("只写了一条弹幕", result.Feed.Danmaku[0].Text);
        Assert.Equal(CommentGenerator.DanmakuCount, result.Feed.Danmaku.Count);
        Assert.Equal(CommentGenerator.DanmakuCount - 1, result.TemplateFilled);
    }

    [Fact]
    public async Task TruncatedStream_IsRetriedOnce_AndOnlyTheSecondAttemptIsShown()
    {
        (GameState state, AnimeWork work) = RunSeason();
        Episode ep = work.Episodes[2];
        // 实测：第 5 话的流在 307 字处断开，只剩 4 行
        string cut = string.Join("\n", L("mood", "断流前的情绪"), L("d", "第一条", "character:1"), L("d", "第二条", "character:2")) + "\n{\"ch\":\"d\",\"text\":\"断在这";
        string full = string.Join("\n", Enumerable.Range(1, AiAudience.MinGoodLines + 2).Select(i => L("d", $"完整的第 {i} 条", "character:1")));
        var client = new SequenceClient(cut, full);
        var audience = new AiAudience(client, "fake", System);
        var shown = new List<AiLine>(); // 模拟界面：重置时清空
        int resets = 0;

        AiFeedResult result = await audience.RunAsync(audience.Prepare(state, work, ep), shown.Add, default, () => { resets++; shown.Clear(); });

        Assert.Equal(2, client.Calls);
        Assert.Equal(1, resets);
        Assert.True(result.Retried);
        Assert.Equal(AiAudience.MinGoodLines + 2, result.AiLines);
        Assert.DoesNotContain(result.Feed.Danmaku, c => c.Text == "第一条");
        Assert.Equal(AiAudience.MinGoodLines + 2, shown.Count); // 界面最后只剩第二次的行
    }

    [Fact]
    public async Task StreamThatEndsWithoutDone_IsRetried_AndNotRecorded()
    {
        (GameState state, AnimeWork work) = RunSeason();
        Episode ep = work.Episodes[2];
        string full = string.Join("\n", Enumerable.Range(1, AiAudience.MinGoodLines).Select(i => L("d", $"第 {i} 条", "character:1")));
        var flaky = new FlakyClient(full); // 第一次抛「中断」，第二次正常
        string dir = Path.Combine(Path.GetTempPath(), "sim-ai-flaky-" + Guid.NewGuid().ToString("N"));
        try
        {
            AiFeedResult r = await new AiAudience(ReplayCache.Record(dir, flaky), "fake", System).GenerateAsync(state, work, ep);
            Assert.True(r.UsedAi);
            Assert.True(r.Retried);
            Assert.Equal(2, flaky.Calls);
            Assert.Single(Directory.GetFiles(dir)); // 只录下完整的那次
        }
        finally
        {
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, true);
            }
        }
    }

    [Fact]
    public async Task RecordThenReplay_GivesTheSameFeed_WithoutTheLiveClient()
    {
        (GameState state, AnimeWork work) = RunSeason();
        Episode ep = work.Episodes[4];
        string reply = string.Join("\n", L("mood", "关系回，CP 党在狂欢"), L("d", "学姐这个眼神", "character:2"), L("c", "这一话把两个人的距离写得刚好", "character:1", "character:2"));
        string dir = Path.Combine(Path.GetTempPath(), "sim-ai-replay-" + Guid.NewGuid().ToString("N"));
        try
        {
            var live = new FakeClient(reply);
            AiFeedResult recorded = await new AiAudience(ReplayCache.Record(dir, live), "fake", System).GenerateAsync(state, work, ep);
            Assert.Equal(1, live.Calls);

            AiFeedResult replayed = await new AiAudience(ReplayCache.Replay(dir), "fake", System).GenerateAsync(state, work, ep);
            Assert.True(replayed.UsedAi);
            Assert.Equal("回放", replayed.Source);
            Assert.Equal(Texts(recorded.Feed), Texts(replayed.Feed));
            Assert.Equal(recorded.RequestKey, replayed.RequestKey);

            // 换一话 = 换一份事实单 = 缓存没命中 → 退回模板
            AiFeedResult miss = await new AiAudience(ReplayCache.Replay(dir), "fake", System).GenerateAsync(state, work, work.Episodes[5]);
            Assert.False(miss.UsedAi);
        }
        finally
        {
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, true);
            }
        }
    }

    [Fact]
    public async Task Generating_DoesNotTouchSimulationState()
    {
        (GameState state, AnimeWork work) = RunSeason();
        string before = JsonConvert.SerializeObject(state.Capture());
        Episode ep = work.Episodes[1];
        string reply = string.Join("\n", L("d", "随便一条", "character:1"));

        await new AiAudience(new FakeClient(reply), "fake", System).GenerateAsync(state, work, ep);

        Assert.Equal(before, JsonConvert.SerializeObject(state.Capture()));
    }

    [Fact]
    public void SseFrames_AreParsed_AndHeartbeatsIgnored()
    {
        Assert.Equal("你好", OpenAiCompatibleClient.ParseDelta("{\"choices\":[{\"delta\":{\"content\":\"你好\"}}]}"));
        Assert.Null(OpenAiCompatibleClient.ParseDelta("{\"choices\":[{\"delta\":{}}]}"));
        Assert.Null(OpenAiCompatibleClient.ParseDelta(": keep-alive"));
        Assert.Null(OpenAiCompatibleClient.ParseDelta("{\"choices\":[],\"usage\":{\"total_tokens\":9}}")); // 实测第 6 话的最后一帧
    }

    [Fact]
    public void SystemPrompt_ShipsWithTheData()
    {
        string prompt = AiAudience.LoadSystemPrompt(Path.Combine(FindRoot(), "data"));
        Assert.Contains("refs", prompt);
        Assert.Contains("JSON Lines", prompt);
    }

    // ---- 辅助 ----

    /// <summary>一行模型输出（JSON Lines）。refs 为空时不写 refs 字段。</summary>
    private static string L(string ch, string text, params string[] refs)
    {
        var obj = new Dictionary<string, object> { ["ch"] = ch, ["text"] = text };
        if (refs.Length > 0)
        {
            obj["refs"] = refs;
        }

        return JsonConvert.SerializeObject(obj);
    }

    private static string Texts(CommentFeed feed) => string.Join("|", feed.All().Select(c => c.Channel + ":" + c.Text));

    private static (GameState, AnimeWork) RunSeason()
    {
        GameData data = TestEnv.LoadRealData();
        var state = new GameState(2003, 20260926UL, data);
        ScenarioSetup.AddStandardTeam(state);
        AnimeWork work = ScenarioSetup.CreateSeason(state, "AI 观众", ScenarioSetup.StandardPreweeks);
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

        Assert.True(work.Evaluated);
        return (state, work);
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

    /// <summary>第一次吐一点字后抛 IncompleteStreamException（模拟连接中断），之后正常。</summary>
    private sealed class FlakyClient : IChatClient
    {
        private readonly string _reply;

        public FlakyClient(string reply) => _reply = reply;

        public int Calls { get; private set; }

        public string Source => "假模型";

        public Task<string> CompleteAsync(ChatRequest request, Action<string>? onDelta, CancellationToken ct)
        {
            Calls++;
            if (Calls == 1)
            {
                onDelta?.Invoke("{\"ch\":\"mood\",\"text\":\"断");
                throw new IncompleteStreamException(12);
            }

            onDelta?.Invoke(_reply);
            return Task.FromResult(_reply);
        }
    }

    /// <summary>每次调用依次返回下一段回复。</summary>
    private sealed class SequenceClient : IChatClient
    {
        private readonly string[] _replies;

        public SequenceClient(params string[] replies) => _replies = replies;

        public int Calls { get; private set; }

        public string Source => "假模型";

        public Task<string> CompleteAsync(ChatRequest request, Action<string>? onDelta, CancellationToken ct)
        {
            string reply = _replies[Math.Min(Calls, _replies.Length - 1)];
            Calls++;
            onDelta?.Invoke(reply);
            return Task.FromResult(reply);
        }
    }

    /// <summary>假模型：按固定字数切块吐字（模拟流式）；或直接抛错。</summary>
    private sealed class FakeClient : IChatClient
    {
        private readonly string _reply;
        private readonly string? _error;
        private readonly int _chunk;

        public FakeClient(string reply = "", string? error = null, int chunk = 5)
        {
            _reply = reply;
            _error = error;
            _chunk = chunk;
        }

        public int Calls { get; private set; }

        public string Source => "假模型";

        public Task<string> CompleteAsync(ChatRequest request, Action<string>? onDelta, CancellationToken ct)
        {
            Calls++;
            if (_error is not null)
            {
                throw new InvalidOperationException(_error);
            }

            for (int i = 0; i < _reply.Length; i += _chunk)
            {
                onDelta?.Invoke(_reply.Substring(i, Math.Min(_chunk, _reply.Length - i)));
            }

            return Task.FromResult(_reply);
        }
    }
}
