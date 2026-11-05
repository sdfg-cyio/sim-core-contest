using System.Collections.Generic;
using System.Linq;
using AnimeStudio.Core.Content;
using AnimeStudio.Core.Model;
using AnimeStudio.Core.Sim;
using Newtonsoft.Json;

namespace AnimeStudio.Core.Ai;

/// <summary>
/// 事实单：一话播出后喂给 AI 观众的全部输入。只读状态，不推进任何随机流。
/// 每个事实都带引用（ref），格式与 <see cref="Comment.Facts"/> 相同（"character:3"、"element:core:mecha"……）。
/// AI 生成的每一条弹幕都必须引用事实单里的某个 ref，否则丢弃——这是防止模型编造剧情的唯一闸门。
/// </summary>
public sealed class EpisodeBrief
{
    [JsonProperty("title")]
    public string Title { get; set; } = string.Empty;

    [JsonProperty("year")]
    public int Year { get; set; }

    [JsonProperty("episodeNo")]
    public int EpisodeNo { get; set; }

    [JsonProperty("totalEpisodes")]
    public int TotalEpisodes { get; set; }

    [JsonProperty("episodeType")]
    public string EpisodeType { get; set; } = string.Empty;

    /// <summary>本话名场面（规则引擎生成的一句话剧情）。</summary>
    [JsonProperty("scene")]
    public string Scene { get; set; } = string.Empty;

    /// <summary>本话质量 0～100。</summary>
    [JsonProperty("quality")]
    public int Quality { get; set; }

    /// <summary>与上一话相比的质量变化；第一话为 0。</summary>
    [JsonProperty("qualityDelta")]
    public int QualityDelta { get; set; }

    /// <summary>本话观众（万人）。</summary>
    [JsonProperty("viewersWan")]
    public int ViewersWan { get; set; }

    /// <summary>观众相比上一话的变化（‰）。</summary>
    [JsonProperty("viewerChangePermille")]
    public int ViewerChangePermille { get; set; }

    [JsonProperty("facts")]
    public List<BriefFact> Facts { get; } = new();

    /// <summary>所有可被引用的 ref（校验 AI 输出用）。</summary>
    [JsonIgnore]
    public HashSet<string> Refs => new(Facts.Select(f => f.Ref));

    public static EpisodeBrief Build(GameState state, AnimeWork work, Episode episode)
    {
        var brief = new EpisodeBrief
        {
            Title = work.Title,
            Year = CommentGenerator.AirYear(state, work, episode),
            EpisodeNo = episode.EpisodeNo,
            TotalEpisodes = work.Episodes.Count(e => e.EpisodeNo > 0),
            EpisodeType = state.Data.GetEpisodeType(episode.EpisodeTypeId)?.Name ?? episode.EpisodeTypeId,
            Scene = CommentGenerator.SceneFor(state, work, episode),
            Quality = episode.OverallQuality,
            ViewersWan = (int)(episode.Viewers / 10000),
            ViewerChangePermille = episode.ViewerChange,
        };

        Episode? prev = CommentGenerator.PreviousRegular(work, episode);
        brief.QualityDelta = prev is null ? 0 : episode.OverallQuality - prev.OverallQuality;

        brief.Add("work", work.Id.ToString(), "作品", work.Title);
        brief.Add("episode", episode.EpisodeId.ToString(), "本话", $"第 {episode.EpisodeNo} 话（{brief.EpisodeType}）");
        if (brief.Scene.Length > 0)
        {
            brief.Add("episode", episode.EpisodeId.ToString(), "名场面", brief.Scene);
        }

        foreach (string elementId in work.ElementIds)
        {
            string name = state.Data.Text.Name("element", elementId, state.Data.GetElement(elementId)?.Name ?? elementId);
            brief.Add("element", elementId, "题材", name);
        }

        AddCast(state, work, episode, brief);
        AddProductionFlags(episode, brief);
        AddChronicle(state, work, episode, brief);
        return brief;
    }

    private static void AddCast(GameState state, AnimeWork work, Episode episode, EpisodeBrief brief)
    {
        List<Character> ranked = PopularitySystem.RankCast(state, work);
        foreach (CastMember member in work.Cast)
        {
            Character? character = state.GetCharacter(member.CharacterId);
            if (character is null)
            {
                continue;
            }

            int rank = ranked.FindIndex(c => c.Id == character.Id) + 1;
            string featured = episode.CharacterIds.Contains(character.Id) ? "，本话主角" : string.Empty;
            string role = member.Role == CastRole.Lead ? "主角" : "配角";
            brief.Add("character", character.Id.ToString(), "角色", $"{character.Name}（{role}，人气第 {rank}{featured}）");

            if (member.VoiceActorId is string voiceId && state.GetVoiceActor(voiceId) is { } voice)
            {
                brief.Add("voice", voiceId, "声优", $"{voice.Name} 饰 {character.Name}（演技 {voice.Acting}，知名度 {voice.Fame}）");
            }
        }
    }

    private static void AddProductionFlags(Episode episode, EpisodeBrief brief)
    {
        string ep = episode.EpisodeId.ToString();
        if (episode.GodAnimation)
        {
            brief.Add("episode", ep, "制作", "神作画：动作戏远超平时");
        }

        if (episode.MajorBreakdown)
        {
            brief.Add("episode", ep, "制作", "作画大崩坏：人物走形，观众截图群嘲");
        }
        else if (episode.Breakdown || episode.BreakdownCount > 0)
        {
            brief.Add("episode", ep, "制作", "作画小崩：有几帧明显走形");
        }

        if (episode.ForcedDelivery)
        {
            brief.Add("episode", ep, "制作", "赶工交片：看得出时间不够");
        }

        if (episode.Unfinished)
        {
            brief.Add("episode", ep, "制作", "有未完成的画面直接播出");
        }

        if (episode.GodSong)
        {
            brief.Add("episode", ep, "音乐", "插入曲是神曲");
        }
        else if (episode.InsertSong)
        {
            brief.Add("episode", ep, "音乐", "本话有插入曲");
        }

        if (episode.Censored)
        {
            brief.Add("episode", ep, "播出", "电视版有打码 / 谜之光");
        }
    }

    /// <summary>大事记：本作在这话播出前后发生的事（延期、炎上、合作……），最多 5 条。</summary>
    private static void AddChronicle(GameState state, AnimeWork work, Episode episode, EpisodeBrief brief)
    {
        // 本话自己的情况已在制作标记里，这里只要之前几周的；同一句只留一次
        var texts = new HashSet<string>();
        IEnumerable<ChronicleEntry> recent = state.Chronicle
            .Where(c => c.WorkId == work.Id && c.Week < episode.BroadcastWeekIndex && c.Week > episode.BroadcastWeekIndex - 8)
            .OrderByDescending(c => c.Week);
        foreach (ChronicleEntry entry in recent)
        {
            if (ChronicleText(entry) is string text && texts.Add(text))
            {
                brief.Add("work", work.Id.ToString(), "动态", text);
                if (texts.Count >= 5)
                {
                    break;
                }
            }
        }
    }

    /// <summary>大事记 → 观众视角的一句话。Value 多为话号；没列出的类型（对手、市场）对本作观众不可见，跳过。</summary>
    private static string? ChronicleText(ChronicleEntry e) => e.Type switch
    {
        ChronicleTypes.Premiere => "本作刚开播",
        ChronicleTypes.PremiereLetdown => "首话低于预期，开播口碑一般",
        ChronicleTypes.GodAnimation => $"第 {e.Value} 话被称为神作画回",
        ChronicleTypes.GodSong => $"第 {e.Value} 话的插入曲出圈了",
        ChronicleTypes.Censored => $"第 {e.Value} 话电视版打码被吐槽",
        ChronicleTypes.ViewerDrop => $"第 {e.Value} 话之后观众明显流失",
        ChronicleTypes.Breakdown => $"第 {e.Arg} 话作画崩了", // 崩坏的 Value 是质量档，话号在 Arg
        ChronicleTypes.MajorBreakdown => $"第 {e.Arg} 话作画大崩坏，被做成表情包",
        ChronicleTypes.Delay => "本作延期过播出",
        ChronicleTypes.Recap => "本作插过总集篇",
        ChronicleTypes.ExpectationGap => "实际内容和宣传期待落差大",
        ChronicleTypes.Deceived => "观众觉得被宣传骗了",
        ChronicleTypes.Shrunk => "制作规模中途缩水",
        ChronicleTypes.VoiceRecast => "中途换了声优",
        ChronicleTypes.PlagiarismExposed => "被扒出抄袭构图",
        ChronicleTypes.SeasonChart => "上了季度榜",
        _ => null,
    };

    private void Add(string kind, string key, string label, string text) =>
        Facts.Add(new BriefFact { Ref = $"{kind}:{key}", Label = label, Text = text });
}

public sealed class BriefFact
{
    [JsonProperty("ref")]
    public string Ref { get; set; } = string.Empty;

    [JsonProperty("label")]
    public string Label { get; set; } = string.Empty;

    [JsonProperty("text")]
    public string Text { get; set; } = string.Empty;
}
