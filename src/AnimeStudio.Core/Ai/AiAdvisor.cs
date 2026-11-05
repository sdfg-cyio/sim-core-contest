using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using AnimeStudio.Core.Model;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace AnimeStudio.Core.Ai;

/// <summary>
/// AI 制片顾问：一个最小的「思考 → 调工具 → 看结果 → 回答」智能体。
///
/// 每一轮请求带上系统提示 + 到目前为止的全部记录，模型只回一个 JSON 对象：
///   {"think":"…","tool":"genres"}                          调一个工具
///   {"think":"…","answer":"…","picks":["element:core:x"]} 给出建议（picks 至少 1 个题材）
/// 工具结果来自主线程算好的快照（<see cref="AdvisorTools.Snapshot"/>），智能体本身不碰 GameState。
/// 答案里引用的题材 / 作品必须在工具结果里出现过，否则这一轮作废、要求模型重答。
/// </summary>
public sealed class AiAdvisor
{
    public const int MaxRounds = 6;

    /// <summary>界面输入框的默认问题；演示存档按这句预录了回放。</summary>
    public const string DefaultQuestion = "下一部做什么题材比较好？";

    private static readonly Regex RefPattern = new(@"\[((?:element|work):[^\]\s]+)\]", RegexOptions.CultureInvariant);

    private readonly IChatClient _client;
    private readonly string _model;
    private readonly string _systemPrompt;

    public AiAdvisor(IChatClient client, string model, string systemPrompt)
    {
        _client = client;
        _model = model;
        _systemPrompt = systemPrompt;
    }

    /// <summary>提示词在数据目录 ai/advisor.system.md；{tools} 换成工具清单。</summary>
    public static string LoadSystemPrompt(string dataDir)
    {
        string text = File.ReadAllText(Path.Combine(dataDir, "ai", "advisor.system.md"), Encoding.UTF8);
        string tools = string.Join("\n", AdvisorTools.All.Select(t => $"- `{t.Name}`：{t.Desc}"));
        return text.Replace("{tools}", tools);
    }

    /// <summary>onStep：每一步（思考 / 调用 / 结果 / 回答 / 作废）回调一次，界面据此显示推理过程。</summary>
    public async Task<AdvisorResult> AskAsync(
        string question, IReadOnlyDictionary<string, string> snapshot, Action<AdvisorStep>? onStep = null, CancellationToken ct = default)
    {
        var allowed = new HashSet<string>();
        var transcript = new StringBuilder();
        transcript.AppendLine("玩家的问题：" + question);
        var result = new AdvisorResult();

        for (int round = 1; round <= MaxRounds; round++)
        {
            var request = new ChatRequest { Model = _model, System = _systemPrompt, User = transcript.ToString(), TemperaturePermille = 400 };
            result.RequestKeys.Add(request.Key);
            string reply;
            try
            {
                reply = await _client.CompleteAsync(request, null, ct).ConfigureAwait(false);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                result.Error = e.Message;
                return result;
            }

            JObject? obj = ParseObject(reply);
            if (obj is null)
            {
                Emit(result, onStep, AdvisorStep.Invalid, "回复不是 JSON 对象，要求重答");
                transcript.AppendLine("（系统：上一条回复不是一个 JSON 对象。请严格按格式只输出一个 JSON 对象。）");
                continue;
            }

            string think = obj["think"]?.Value<string>() ?? string.Empty;
            if (think.Length > 0)
            {
                Emit(result, onStep, AdvisorStep.Think, think);
            }

            string? tool = obj["tool"]?.Value<string>();
            string? answer = obj["answer"]?.Value<string>();
            if (tool is not null)
            {
                Emit(result, onStep, AdvisorStep.Call, tool);
                transcript.AppendLine(JsonConvert.SerializeObject(new { think, tool }));
                if (!snapshot.TryGetValue(tool, out string? observation))
                {
                    observation = $"没有这个工具。可用：{string.Join("、", AdvisorTools.All.Select(t => t.Name))}";
                }
                else
                {
                    foreach (Match m in RefPattern.Matches(observation))
                    {
                        allowed.Add(m.Groups[1].Value);
                    }
                }

                Emit(result, onStep, AdvisorStep.Observe, observation);
                transcript.AppendLine($"工具 {tool} 的结果：\n{observation}");
                continue;
            }

            if (answer is not null)
            {
                List<string> picks = (obj["picks"] as JArray)?.Select(t => t.Value<string>() ?? string.Empty).Where(p => p.Length > 0).ToList()
                    ?? new List<string>();
                string? bad = picks.FirstOrDefault(p => !allowed.Contains(p));
                if (picks.Count == 0 || bad is not null || !picks.Any(p => p.StartsWith("element:", StringComparison.Ordinal)))
                {
                    string why = picks.Count == 0 ? "picks 为空" : bad is not null ? $"{bad} 没在任何工具结果里出现过" : "picks 里没有题材";
                    Emit(result, onStep, AdvisorStep.Invalid, $"回答作废：{why}，要求重答");
                    transcript.AppendLine(JsonConvert.SerializeObject(new { think, answer }));
                    transcript.AppendLine($"（系统：回答作废，{why}。picks 只能用工具结果里方括号中的 ref，且至少一个 element。需要的话先调工具。）");
                    continue;
                }

                result.Answer = answer;
                result.Picks.AddRange(picks);
                Emit(result, onStep, AdvisorStep.Answer, answer);
                return result;
            }

            Emit(result, onStep, AdvisorStep.Invalid, "既没有 tool 也没有 answer，要求重答");
            transcript.AppendLine("（系统：每次必须有 tool 或 answer 之一。）");
        }

        result.Error = $"{MaxRounds} 轮内没有给出合格的回答";
        return result;
    }

    /// <summary>容错：去掉代码块，取第一个 { 到最后一个 }。</summary>
    public static JObject? ParseObject(string reply)
    {
        int start = reply.IndexOf('{');
        int end = reply.LastIndexOf('}');
        if (start < 0 || end <= start)
        {
            return null;
        }

        try
        {
            return JObject.Parse(reply.Substring(start, end - start + 1));
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static void Emit(AdvisorResult result, Action<AdvisorStep>? onStep, string kind, string text)
    {
        var step = new AdvisorStep { Kind = kind, Text = text };
        result.Steps.Add(step);
        onStep?.Invoke(step);
    }
}

public sealed class AdvisorStep
{
    public const string Think = "think";
    public const string Call = "call";
    public const string Observe = "observe";
    public const string Answer = "answer";
    public const string Invalid = "invalid";

    public string Kind { get; set; } = string.Empty;

    public string Text { get; set; } = string.Empty;
}

public sealed class AdvisorResult
{
    public List<AdvisorStep> Steps { get; } = new();

    public string? Answer { get; set; }

    /// <summary>推荐的题材 / 参考作品 ref（都在工具结果里出现过）。</summary>
    public List<string> Picks { get; } = new();

    public string? Error { get; set; }

    public List<string> RequestKeys { get; } = new();

    public bool Ok => Answer is not null;
}
