using System.Collections.Generic;
using Newtonsoft.Json;

namespace AnimeStudio.Core.Model;

/// <summary>
/// v0.44 大事记的一条（见 Sim/ChronicleSystem、docs/versions/v0.44-大事记.md）：某一周发生了什么。
/// 炎上、动态搜索、以后的成就按类型和周数去数。名字存快照：对手旧作品几年后会从业界清掉。
/// </summary>
public sealed class ChronicleEntry
{
    public int Week { get; set; }

    public string Type { get; set; } = string.Empty;

    /// <summary>自家作品（0 = 无）。</summary>
    [JsonProperty(DefaultValueHandling = DefaultValueHandling.Ignore)]
    public int WorkId { get; set; }

    /// <summary>对手作品（0 = 无）。</summary>
    [JsonProperty(DefaultValueHandling = DefaultValueHandling.Ignore)]
    public int RivalWorkId { get; set; }

    /// <summary>0 = 本社，否则是对手工作室 Id。</summary>
    [JsonProperty(DefaultValueHandling = DefaultValueHandling.Ignore)]
    public int StudioId { get; set; }

    /// <summary>当事员工（崩坏、抄袭：那道工序出力最多的人；0 = 无或外包）。</summary>
    [JsonProperty(DefaultValueHandling = DefaultValueHandling.Ignore)]
    public int EmployeeId { get; set; }

    public string Title { get; set; } = string.Empty;

    public string StudioName { get; set; } = string.Empty;

    [JsonProperty(DefaultValueHandling = DefaultValueHandling.Ignore)]
    public int Value { get; set; }

    public string Arg { get; set; } = string.Empty;

    // 空字符串不写进存档（条目多，省体积）。
    public bool ShouldSerializeTitle() => Title.Length > 0;

    public bool ShouldSerializeStudioName() => StudioName.Length > 0;

    public bool ShouldSerializeArg() => Arg.Length > 0;
}

/// <summary>大事记类型（v0.44）。含义、Value、Arg 见 docs/versions/v0.44-大事记.md 第二节。</summary>
public static class ChronicleTypes
{
    public const string Premiere = "work.premiere";
    public const string Finale = "work.finale";
    public const string Greenlit = "work.greenlit";
    public const string Hegemon = "work.hegemon";
    public const string SeasonChart = "work.seasonChart";
    public const string GodAnimation = "episode.godAnimation";
    public const string GodSong = "episode.godSong";
    public const string Censored = "episode.censored";
    public const string ViewerDrop = "episode.viewerDrop";
    public const string Breakdown = "episode.breakdown";
    public const string MajorBreakdown = "episode.majorBreakdown";
    public const string PlagiarismExposed = "work.plagiarismExposed";
    public const string Delay = "work.delay";
    public const string Recap = "work.recap";
    public const string ExpectationGap = "work.expectationGap";
    public const string SequelLetdown = "work.sequelLetdown";
    public const string PremiereLetdown = "work.premiereLetdown";
    public const string Deceived = "work.deceived";
    public const string Shrunk = "work.shrunk";
    public const string VoiceRecast = "work.voiceRecast";
    public const string SequelCastDrop = "work.sequelCastDrop";
    public const string SequelLeadSwap = "work.sequelLeadSwap";
    public const string CpSplit = "work.cpSplit";
    public const string StarUp = "studio.starUp";
    public const string RivalFounded = "rival.founded";
    public const string RivalSpinoff = "rival.spinoff";
    public const string RivalClosed = "rival.closed";
    public const string RivalAcquired = "rival.acquired";
    public const string TrendRise = "market.trendRise";
    public const string TrendFall = "market.trendFall";

    // 炎上（下一步）：只占名字，本版不写。
    public const string FlameIgnite = "flame.ignite";
    public const string FlameTierChange = "flame.tierChange";
    public const string FlameEnd = "flame.end";

    public static readonly IReadOnlyList<string> All = new[]
    {
        Premiere, Finale, Greenlit, Hegemon, SeasonChart, GodAnimation, GodSong, Censored, ViewerDrop, Breakdown, MajorBreakdown,
        PlagiarismExposed, Delay, Recap, ExpectationGap, SequelLetdown, PremiereLetdown, Deceived, Shrunk, VoiceRecast,
        SequelCastDrop, SequelLeadSwap, CpSplit, StarUp, RivalFounded, RivalSpinoff, RivalClosed, RivalAcquired, TrendRise, TrendFall,
        FlameIgnite, FlameTierChange, FlameEnd,
    };

    public static bool IsValid(string type)
    {
        foreach (string t in All)
        {
            if (t == type)
            {
                return true;
            }
        }

        return false;
    }
}
