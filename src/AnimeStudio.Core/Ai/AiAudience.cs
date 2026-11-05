using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using AnimeStudio.Core.Content;
using AnimeStudio.Core.Model;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace AnimeStudio.Core.Ai;

/// <summary>
/// AI 观众：把一话的事实单交给大模型，让它以不同观众的口吻写弹幕 / 评论 / 热搜。
///
/// 分工（不变量）：
///   - 数值由规则引擎算，AI 不改任何状态，也不影响评分、观众、收入——它只负责「读懂并说出来」；
///   - 每条输出必须引用事实单里的 ref，引用不到就丢弃（防编造）；
///   - 任何失败（没配置、断网、超时、格式全错）都退回模板评论，游戏照常进行。
///
/// 输出协议：JSON Lines，一行一个对象，便于流式边收边显示。
///   {"ch":"mood","text":"观众情绪的一句判断"}            ← 思考过程，先输出
///   {"ch":"d","text":"弹幕","refs":["character:3"]}
///   {"ch":"c","text":"长评","refs":["episode:12","voice:core:x"]}
///   {"ch":"t","text":"热搜词条","refs":["element:core:mecha"]}
/// </summary>
public sealed class AiAudience
{
    public const int MaxDanmaku = 16;
    public const int MaxComments = 5;
    public const int MaxTrends = 3;
    public const int DanmakuMaxChars = 30;
    public const int CommentMaxChars = 120;
    public const int TrendMaxChars = 20;

    /// <summary>流被截断（最后半行不完整）且合格行少于这个数时，自动重试一次。</summary>
    public const int MinGoodLines = 8;

    private readonly IChatClient _client;
    private readonly string _model;
    private readonly string _systemPrompt;

    public AiAudience(IChatClient client, string model, string systemPrompt)
    {
        _client = client;
        _model = model;
        _systemPrompt = systemPrompt;
    }

    /// <summary>提示词放在数据目录 ai/audience.system.md，随数据版本管理。</summary>
    public static string LoadSystemPrompt(string dataDir) =>
        File.ReadAllText(Path.Combine(dataDir, "ai", "audience.system.md"), Encoding.UTF8);

    public ChatRequest RequestFor(EpisodeBrief brief) => new()
    {
        Model = _model,
        System = _systemPrompt,
        User = JsonConvert.SerializeObject(brief, Formatting.Indented),
    };

    /// <summary>
    /// 生成一话的评论区。onLine：每解析出一条合格输出就回调一次（界面据此逐条刷出）。
    /// 返回值永远可用：AI 失败时是模板评论区，并在 FallbackReason 里写明原因。
    /// </summary>
    public Task<AiFeedResult> GenerateAsync(
        GameState state, AnimeWork work, Episode episode, Action<AiLine>? onLine = null, CancellationToken ct = default) =>
        RunAsync(Prepare(state, work, episode), onLine, ct);

    /// <summary>
    /// 读状态的部分（事实单、模板评论、请求）。必须在模拟所在的线程调用；
    /// 之后的 <see cref="RunAsync"/> 不再碰 GameState，可以放到后台线程，期间模拟照常推进也安全。
    /// </summary>
    public AiJob Prepare(GameState state, AnimeWork work, Episode episode)
    {
        EpisodeBrief brief = EpisodeBrief.Build(state, work, episode);
        return new AiJob(brief, CommentGenerator.ForEpisode(state, work, episode), RequestFor(brief));
    }

    /// <param name="onReset">第一次输出太少要重试时回调一次：界面清掉已显示的行，接着显示第二次的流。</param>
    public async Task<AiFeedResult> RunAsync(AiJob job, Action<AiLine>? onLine = null, CancellationToken ct = default, Action? onReset = null)
    {
        EpisodeBrief brief = job.Brief;
        CommentFeed templates = job.Templates;
        ChatRequest request = job.Request;
        LineParser parser;
        string reply;
        bool retried = false;
        try
        {
            // 流可能半路断开（实测：第 5 话两次分别断在 307 字和 39 字）。断了或尾巴不完整就重来一次，取多的那次。
            bool incomplete = false;
            try
            {
                (parser, reply) = await AttemptAsync(request, brief.Refs, onLine, ct).ConfigureAwait(false);
            }
            catch (IncompleteStreamException)
            {
                (parser, reply) = (new LineParser(brief.Refs), string.Empty);
                incomplete = true;
            }

            if (incomplete || (parser.TruncatedTail && Good(parser) < MinGoodLines))
            {
                retried = true;
                onReset?.Invoke();
                (LineParser second, string secondReply) = await AttemptAsync(request, brief.Refs, onLine, ct).ConfigureAwait(false);
                if (Good(second) >= Good(parser))
                {
                    (parser, reply) = (second, secondReply);
                }
            }
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            return AiFeedResult.Fallback(templates, request.Key, e.Message);
        }

        if (parser.Accepted.Count(l => l.Channel != AiLine.Mood) == 0)
        {
            return AiFeedResult.Fallback(templates, request.Key, $"模型输出没有合格的行（丢弃 {parser.Dropped} 行）");
        }

        AiFeedResult result = Merge(parser, templates, brief, request.Key, _client.Source, reply.Length);
        result.Retried = retried;
        return result;
    }

    private static int Good(LineParser p) => p.Accepted.Count(l => l.Channel != AiLine.Mood);

    /// <summary>一次请求：流式解析，合格的行实时回调。返回解析器和完整回复。</summary>
    private async Task<(LineParser Parser, string Reply)> AttemptAsync(ChatRequest request, HashSet<string> refs, Action<AiLine>? onLine, CancellationToken ct)
    {
        var parser = new LineParser(refs);
        string reply = await _client.CompleteAsync(request, delta =>
        {
            foreach (AiLine line in parser.Feed(delta))
            {
                onLine?.Invoke(line);
            }
        }, ct).ConfigureAwait(false);
        foreach (AiLine line in parser.Flush())
        {
            onLine?.Invoke(line);
        }

        return (parser, reply);
    }

    /// <summary>AI 输出在前；弹幕不足时用模板补齐，保证评论区密度和以前一样。</summary>
    private static AiFeedResult Merge(LineParser parser, CommentFeed templates, EpisodeBrief brief, string key, string source, int replyChars)
    {
        var feed = new CommentFeed { Scene = templates.Scene };
        var texts = new HashSet<string>();
        int heat = Math.Max(1, brief.ViewersWan);

        Take(parser.Accepted, AiLine.Danmaku, MaxDanmaku, feed.Danmaku, texts, 0);
        Take(parser.Accepted, AiLine.Comment, MaxComments, feed.Comments, texts, heat);
        Take(parser.Accepted, AiLine.Trend, MaxTrends, feed.Trends, texts, heat * 10);

        int aiDanmaku = feed.Danmaku.Count;
        foreach (Comment c in templates.Danmaku)
        {
            if (feed.Danmaku.Count >= CommentGenerator.DanmakuCount)
            {
                break;
            }

            if (texts.Add(c.Text))
            {
                feed.Danmaku.Add(c);
            }
        }

        return new AiFeedResult
        {
            Feed = feed,
            UsedAi = true,
            Source = source,
            RequestKey = key,
            Mood = parser.Accepted.Where(l => l.Channel == AiLine.Mood).Select(l => l.Text).ToList(),
            AiLines = parser.Accepted.Count,
            Dropped = parser.Dropped,
            TemplateFilled = feed.Danmaku.Count - aiDanmaku,
            ReplyChars = replyChars,
        };
    }

    private static void Take(List<AiLine> lines, string channel, int max, List<Comment> output, HashSet<string> texts, int heat)
    {
        int n = 0;
        foreach (AiLine line in lines.Where(l => l.Channel == channel))
        {
            if (n >= max || !texts.Add(line.Text))
            {
                continue;
            }

            var comment = new Comment
            {
                TemplateId = "ai",
                Channel = channel == AiLine.Danmaku ? "danmaku" : channel == AiLine.Comment ? "comment" : "trend",
                Text = line.Text,
                Likes = heat * (max - n), // 热度只用于排序：AI 不决定数值
            };
            comment.Facts.AddRange(line.Refs);
            output.Add(comment);
            n++;
        }
    }

    /// <summary>
    /// 增量解析 JSON Lines：收到的文字先进缓冲区，凑满一行就解析校验。
    /// 容错：模型常把整段包进 ```json 代码块，或在行尾多写逗号，这些都先清掉再解析。
    /// </summary>
    public sealed class LineParser
    {
        private readonly HashSet<string> _refs;
        private readonly StringBuilder _buffer = new();
        private readonly HashSet<string> _seen = new();

        public LineParser(HashSet<string> refs)
        {
            _refs = refs;
        }

        public List<AiLine> Accepted { get; } = new();

        public int Dropped { get; private set; }

        /// <summary>每行被丢弃的原因（调试与技术文档用）。</summary>
        public List<string> DropReasons { get; } = new();

        public IEnumerable<AiLine> Feed(string delta)
        {
            _buffer.Append(delta);
            var result = new List<AiLine>();
            string all = _buffer.ToString();
            int newline;
            while ((newline = all.IndexOf('\n')) >= 0)
            {
                string raw = all.Substring(0, newline);
                all = all.Substring(newline + 1);
                if (Parse(raw) is AiLine line)
                {
                    result.Add(line);
                }
            }

            _buffer.Clear().Append(all);
            return result;
        }

        /// <summary>流结束时最后半行解析不了（以「{」开头却不是完整 JSON）= 流被截断。</summary>
        public bool TruncatedTail { get; private set; }

        public IEnumerable<AiLine> Flush()
        {
            string rest = _buffer.ToString();
            _buffer.Clear();
            int before = Dropped;
            AiLine? line = Parse(rest);
            TruncatedTail = line is null && Dropped > before && rest.TrimStart().StartsWith("{", StringComparison.Ordinal);
            return line is not null ? new[] { line } : Array.Empty<AiLine>();
        }

        private AiLine? Parse(string raw)
        {
            string s = raw.Trim().TrimEnd(',');
            if (s.Length == 0 || s.StartsWith("```", StringComparison.Ordinal))
            {
                return null;
            }

            JObject obj;
            try
            {
                obj = JObject.Parse(s);
            }
            catch (JsonException)
            {
                return Drop("不是 JSON：" + Short(s));
            }

            string channel = obj["ch"]?.Value<string>() ?? string.Empty;
            string text = (obj["text"]?.Value<string>() ?? string.Empty).Trim();
            if (text.Length == 0)
            {
                return Drop("空文本");
            }

            int limit = channel switch
            {
                AiLine.Danmaku => DanmakuMaxChars,
                AiLine.Comment => CommentMaxChars,
                AiLine.Trend => TrendMaxChars,
                AiLine.Mood => CommentMaxChars,
                _ => -1,
            };
            if (limit < 0)
            {
                return Drop("未知频道 " + channel);
            }

            if (text.Length > limit)
            {
                return Drop($"超长（{text.Length}/{limit}）：{Short(text)}");
            }

            var refs = new List<string>();
            if (obj["refs"] is JArray array)
            {
                refs.AddRange(array.Select(t => t.Value<string>() ?? string.Empty).Where(r => r.Length > 0));
            }

            if (channel != AiLine.Mood)
            {
                if (refs.Count == 0)
                {
                    return Drop("没有引用事实：" + Short(text));
                }

                string? bad = refs.FirstOrDefault(r => !_refs.Contains(r));
                if (bad is not null)
                {
                    return Drop($"引用了事实单里没有的 {bad}：{Short(text)}");
                }
            }

            if (!_seen.Add(channel + "|" + text))
            {
                return Drop("重复：" + Short(text));
            }

            var line = new AiLine { Channel = channel, Text = text };
            line.Refs.AddRange(refs.Distinct());
            Accepted.Add(line);
            return line;
        }

        private AiLine? Drop(string reason)
        {
            Dropped++;
            DropReasons.Add(reason);
            return null;
        }

        private static string Short(string s) => s.Length <= 24 ? s : s.Substring(0, 24) + "…";
    }
}

/// <summary>准备好的一次生成：从状态读出来的东西都在这里，后台线程只用它。</summary>
public sealed class AiJob
{
    public AiJob(EpisodeBrief brief, CommentFeed templates, ChatRequest request)
    {
        Brief = brief;
        Templates = templates;
        Request = request;
    }

    public EpisodeBrief Brief { get; }

    public CommentFeed Templates { get; }

    public ChatRequest Request { get; }
}

/// <summary>模型输出的一行（已通过校验）。</summary>
public sealed class AiLine
{
    public const string Mood = "mood";
    public const string Danmaku = "d";
    public const string Comment = "c";
    public const string Trend = "t";

    public string Channel { get; set; } = string.Empty;

    public string Text { get; set; } = string.Empty;

    public List<string> Refs { get; } = new();
}

public sealed class AiFeedResult
{
    public CommentFeed Feed { get; set; } = new();

    public bool UsedAi { get; set; }

    /// <summary>"实时" / "回放" / "模板"。</summary>
    public string Source { get; set; } = string.Empty;

    public string RequestKey { get; set; } = string.Empty;

    public string? FallbackReason { get; set; }

    /// <summary>模型先写下的观众情绪判断（思考过程可视化）。</summary>
    public List<string> Mood { get; set; } = new();

    public int AiLines { get; set; }

    public int Dropped { get; set; }

    public int TemplateFilled { get; set; }

    public int ReplyChars { get; set; }

    /// <summary>第一次输出太少（断流 / 截断）后自动重试过一次。</summary>
    public bool Retried { get; set; }

    public static AiFeedResult Fallback(CommentFeed templates, string key, string reason) => new()
    {
        Feed = templates,
        UsedAi = false,
        Source = "模板",
        RequestKey = key,
        FallbackReason = reason,
    };
}
