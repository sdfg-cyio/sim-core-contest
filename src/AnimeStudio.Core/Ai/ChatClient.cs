using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace AnimeStudio.Core.Ai;

/// <summary>一次对话请求：系统提示 + 用户内容。Key 由三者哈希得出，回放缓存按它存取。</summary>
public sealed class ChatRequest
{
    public string Model { get; set; } = string.Empty;

    public string System { get; set; } = string.Empty;

    public string User { get; set; } = string.Empty;

    /// <summary>采样温度（‰）。Core 禁用浮点（GuardTests），发请求时才换成小数字符串。</summary>
    public int TemperaturePermille { get; set; } = 900;

    /// <summary>只由提示词和事实单决定（不含模型名）：换服务商不影响回放命中，回放文件里也不留服务商痕迹。</summary>
    public string Key
    {
        get
        {
            using var sha = SHA256.Create();
            byte[] hash = sha.ComputeHash(Encoding.UTF8.GetBytes(System + "\n\u0001" + User));
            var sb = new StringBuilder();
            for (int i = 0; i < 8; i++)
            {
                sb.Append(hash[i].ToString("x2"));
            }

            return sb.ToString();
        }
    }
}

/// <summary>
/// 大模型客户端。onDelta 每收到一段文字回调一次（流式），返回完整回复。
/// 失败一律抛异常，由调用方决定退回模板。
/// </summary>
public interface IChatClient
{
    /// <summary>界面上显示的来源名（"实时 · 模型名" / "回放"）。</summary>
    string Source { get; }

    Task<string> CompleteAsync(ChatRequest request, Action<string>? onDelta, CancellationToken ct);
}

/// <summary>
/// OpenAI 兼容接口（/v1/chat/completions，stream=true）。地址、密钥、模型都从配置来，代码里不写死任何服务商。
/// </summary>
public sealed class OpenAiCompatibleClient : IChatClient
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(90) };

    private readonly string _baseUrl;
    private readonly string _apiKey;

    public OpenAiCompatibleClient(string baseUrl, string apiKey)
    {
        _baseUrl = baseUrl.TrimEnd('/');
        _apiKey = apiKey;
    }

    public string Source => "实时";

    public async Task<string> CompleteAsync(ChatRequest request, Action<string>? onDelta, CancellationToken ct)
    {
        var body = new JObject
        {
            ["model"] = request.Model,
            ["stream"] = true,
            ["temperature"] = new JRaw($"{request.TemperaturePermille / 1000}.{request.TemperaturePermille % 1000:000}"),
            ["messages"] = new JArray
            {
                new JObject { ["role"] = "system", ["content"] = request.System },
                new JObject { ["role"] = "user", ["content"] = request.User },
            },
        };

        using var message = new HttpRequestMessage(HttpMethod.Post, _baseUrl + "/chat/completions")
        {
            Content = new StringContent(body.ToString(Formatting.None), Encoding.UTF8, "application/json"),
        };
        message.Headers.TryAddWithoutValidation("Authorization", "Bearer " + _apiKey);

        using HttpResponseMessage response = await Http.SendAsync(message, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            string error = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
            throw new InvalidOperationException($"模型接口返回 {(int)response.StatusCode}：{Trim(error, 200)}");
        }

        var full = new StringBuilder();
        bool finished = false;
        using Stream stream = await response.Content.ReadAsStreamAsync().ConfigureAwait(false);
        using var reader = new StreamReader(stream, Encoding.UTF8);
        while (!reader.EndOfStream)
        {
            ct.ThrowIfCancellationRequested();
            string? line = await reader.ReadLineAsync().ConfigureAwait(false);
            if (line is null || !line.StartsWith("data:", StringComparison.Ordinal))
            {
                continue;
            }

            string data = line.Substring(5).Trim();
            if (data == "[DONE]")
            {
                finished = true;
                break;
            }

            finished |= data.Contains("\"finish_reason\":\"");
            string? delta = ParseDelta(data);
            if (!string.IsNullOrEmpty(delta))
            {
                full.Append(delta);
                onDelta?.Invoke(delta!);
            }
        }

        // 实测服务商偶尔在中途断开连接：既没有 [DONE] 也没有 finish_reason。当成失败，交给调用方重试。
        if (!finished)
        {
            throw new IncompleteStreamException(full.Length);
        }

        return full.ToString();
    }

    /// <summary>SSE 一帧 → 增量文字。服务商偶尔在流里插非 JSON 行（心跳），一律跳过。</summary>
    public static string? ParseDelta(string data)
    {
        try
        {
            // 有的服务商最后一帧是 {"choices":[],"usage":{…}}，空数组不能直接取 [0]
            JObject frame = JObject.Parse(data);
            return frame["choices"] is JArray { Count: > 0 } choices
                ? choices[0]?["delta"]?["content"]?.Value<string>()
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string Trim(string s, int max) => s.Length <= max ? s : s.Substring(0, max) + "…";
}

/// <summary>流在结束标记之前断开。</summary>
public sealed class IncompleteStreamException : IOException
{
    public IncompleteStreamException(int receivedChars)
        : base($"模型输出在 {receivedChars} 字处中断（没有收到结束标记）")
    {
        ReceivedChars = receivedChars;
    }

    public int ReceivedChars { get; }
}

/// <summary>
/// 回放缓存：按请求 Key 把模型回复存成文件。
/// 录制（Record）：包一层实时客户端，回复同时写盘；回放（Replay）：只读盘，命中就按原节奏分段吐字，没命中抛异常。
/// 评委机器没有网络 / 密钥时，回放模式保证演示和复现结果一字不差。
/// </summary>
public sealed class ReplayCache : IChatClient
{
    private readonly string _dir;
    private readonly IChatClient? _live;

    private ReplayCache(string dir, IChatClient? live)
    {
        _dir = dir;
        _live = live;
    }

    public static ReplayCache Replay(string dir) => new(dir, null);

    public static ReplayCache Record(string dir, IChatClient live) => new(dir, live);

    /// <summary>回放时每块（≤24 字）之间停多久。录屏演示调慢，让流式过程看得清。</summary>
    public static int ChunkDelayMs { get; set; } = 15;

    public string Source => _live is null ? "回放" : _live.Source + " · 录制中";

    public string PathFor(ChatRequest request) => Path.Combine(_dir, request.Key + ".json");

    public bool Has(ChatRequest request) => File.Exists(PathFor(request));

    public async Task<string> CompleteAsync(ChatRequest request, Action<string>? onDelta, CancellationToken ct)
    {
        if (_live is null)
        {
            string path = PathFor(request);
            if (!File.Exists(path))
            {
                throw new FileNotFoundException("回放缓存里没有这次请求", path);
            }

            string reply = JObject.Parse(File.ReadAllText(path, Encoding.UTF8))["reply"]?.Value<string>() ?? string.Empty;
            foreach (string chunk in Chunks(reply))
            {
                ct.ThrowIfCancellationRequested();
                onDelta?.Invoke(chunk);
                await Task.Delay(ChunkDelayMs, ct).ConfigureAwait(false); // 回放也保留流式观感
            }

            return reply;
        }

        string live = await _live.CompleteAsync(request, onDelta, ct).ConfigureAwait(false);
        Directory.CreateDirectory(_dir);
        var record = new JObject
        {
            ["request"] = request.Key,
            ["recordedAt"] = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ"),
            ["user"] = request.User,
            ["reply"] = live,
        };
        File.WriteAllText(PathFor(request), record.ToString(Formatting.Indented), new UTF8Encoding(false));
        return live;
    }

    /// <summary>按行切，长行再按 24 字切，模拟模型逐段输出。</summary>
    private static IEnumerable<string> Chunks(string text)
    {
        foreach (string line in text.Split('\n'))
        {
            for (int i = 0; i < line.Length; i += 24)
            {
                yield return line.Substring(i, Math.Min(24, line.Length - i));
            }

            yield return "\n";
        }
    }
}
