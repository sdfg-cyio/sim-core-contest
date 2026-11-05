using System;
using System.IO;

namespace AnimeStudio.Core.Ai;

/// <summary>
/// AI 层配置，全部来自环境变量（或 .env），代码与数据里不放任何密钥和服务商地址。
///   STUDIO_AI_MODE      off（默认）/ live / record / replay
///   STUDIO_AI_BASE_URL  OpenAI 兼容接口地址，例如 https://example.com/v1
///   STUDIO_AI_KEY       密钥
///   STUDIO_AI_MODEL     模型名
///   STUDIO_AI_CACHE     回放缓存目录，默认 &lt;数据目录&gt;/ai/replay
/// </summary>
public sealed class AiConfig
{
    public string Mode { get; set; } = "off";

    public string BaseUrl { get; set; } = string.Empty;

    public string ApiKey { get; set; } = string.Empty;

    public string Model { get; set; } = string.Empty;

    public string CacheDir { get; set; } = string.Empty;

    public bool Enabled => Mode is "live" or "record" or "replay";

    /// <param name="dotEnvCandidates">按顺序找第一个存在的 .env；不传则找数据目录的上一级（仓库根）。</param>
    public static AiConfig FromEnvironment(string dataDir, params string[] dotEnvCandidates)
    {
        if (dotEnvCandidates.Length == 0)
        {
            string? root = Path.GetDirectoryName(Path.GetFullPath(dataDir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
            dotEnvCandidates = new[] { Path.Combine(root ?? ".", ".env") };
        }

        foreach (string candidate in dotEnvCandidates)
        {
            if (File.Exists(candidate))
            {
                LoadDotEnv(candidate);
                break;
            }
        }

        var config = new AiConfig
        {
            Mode = (Env("STUDIO_AI_MODE") ?? "off").Trim().ToLowerInvariant(),
            BaseUrl = Env("STUDIO_AI_BASE_URL") ?? string.Empty,
            ApiKey = Env("STUDIO_AI_KEY") ?? string.Empty,
            Model = Env("STUDIO_AI_MODEL") ?? "replay",
            CacheDir = Env("STUDIO_AI_CACHE") ?? Path.Combine(dataDir, "ai", "replay"),
        };
        return config;
    }

    /// <summary>按模式建客户端；缺配置时返回 null（调用方走模板）。</summary>
    public IChatClient? CreateClient(out string? problem)
    {
        problem = null;
        switch (Mode)
        {
            case "replay":
                return ReplayCache.Replay(CacheDir);
            case "live":
            case "record":
                if (BaseUrl.Length == 0 || ApiKey.Length == 0)
                {
                    problem = "没有配置 STUDIO_AI_BASE_URL / STUDIO_AI_KEY";
                    return null;
                }

                var live = new OpenAiCompatibleClient(BaseUrl, ApiKey);
                return Mode == "record" ? ReplayCache.Record(CacheDir, live) : live;
            default:
                problem = "AI 已关闭（STUDIO_AI_MODE=off）";
                return null;
        }
    }

    private static string? Env(string name)
    {
        string? v = Environment.GetEnvironmentVariable(name);
        return string.IsNullOrWhiteSpace(v) ? null : v;
    }

    /// <summary>读 .env；已设置的环境变量优先。</summary>
    private static void LoadDotEnv(string path)
    {
        foreach (string raw in File.ReadAllLines(path))
        {
            string line = raw.Trim();
            int eq = line.IndexOf('=');
            if (line.StartsWith("#", StringComparison.Ordinal) || eq <= 0)
            {
                continue;
            }

            string key = line.Substring(0, eq).Trim();
            string value = line.Substring(eq + 1).Trim().Trim('"');
            if (Environment.GetEnvironmentVariable(key) is null)
            {
                Environment.SetEnvironmentVariable(key, value);
            }
        }
    }
}
