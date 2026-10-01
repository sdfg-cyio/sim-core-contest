using System;
using System.Collections.Generic;
using System.Text;
using AnimeStudio.Core.Common;
using AnimeStudio.Core.Data;
using AnimeStudio.Core.Model;
using AnimeStudio.Core.Sim;

namespace AnimeStudio.Core.Content;

/// <summary>
/// 评论生成器（v0.10，设计 §14 假互联网）。内容层：只读模拟状态，绝不改状态，也不推进任何随机流。
///
/// 随机数：每次生成从 ContentRng 的状态派生一条独立的流（混入作品、话、刷新序号），所以
///   - 同一话、同一 salt 永远得到同一个评论区（可复现、可截图对照）；
///   - 换 salt 就是「刷新」；
///   - 生成评论不影响模拟（ContentRng 本身不前进）。
///
/// 流程（每话播出后 / 完结后）：
///   1 事实：本话主角色、质量、神作画 / 崩坏 / 赶工、话型标签、人气第一、区间内的事件（commentTags）、名场面；
///   2 触发：每个模板的 trigger 对照事实，成立即得到一组「绑定」（角色、员工、数值、事件）；
///   3 填词：模板文字的占位符从绑定和题材素材里取，填不上的变体跳过（例如只有一个题材却用了 {elemB.*}）；
///   4 选取：按频道加权抽取（弹幕可重复模板、不重复文字），热度 = 模板 heat × 抖动 × 作品人气；
///   5 追溯：每条评论记录依据的事实（episode / character / element / incident / note）。
/// 碰撞模板：同一句里取两个来源（两个题材，或题材 × 角色），任何组合都有专属评论（设计 §14.3 第 2 层）。
/// </summary>
public static class CommentGenerator
{
    public const int DanmakuCount = 8;
    public const int CommentCount = 5;
    public const int TrendCount = 3;

    private const string EpisodeScope = "episode";
    private const string WorkScope = "work";

    public static CommentFeed ForEpisode(GameState state, AnimeWork work, Episode episode, int salt = 0)
    {
        var ctx = new Context(state, work, episode, Derive(state, work.Id, episode.EpisodeId, salt));
        ctx.Scene = SceneFor(state, work, episode);
        return Build(ctx, EpisodeScope);
    }

    /// <summary>完结总评（作品评价之后）。</summary>
    public static CommentFeed ForWork(GameState state, AnimeWork work, int salt = 0)
    {
        var ctx = new Context(state, work, null, Derive(state, work.Id, 0, salt));
        return Build(ctx, WorkScope);
    }

    /// <summary>
    /// 本话名场面：{character}（本话主角色，否则主角）在 {题材场景} {原型动作}。
    /// 与刷新无关：同一话永远是同一个名场面。总集篇、没有题材或角色时为空。
    /// </summary>
    public static string SceneFor(GameState state, AnimeWork work, Episode episode)
    {
        if (episode.EpisodeNo <= 0 || work.ElementIds.Count == 0)
        {
            return string.Empty;
        }

        int characterId = episode.CharacterIds.Count > 0 ? episode.CharacterIds[0] : LeadId(work);
        Character? character = state.GetCharacter(characterId);
        if (character is null)
        {
            return string.Empty;
        }

        Rng rng = Derive(state, work.Id, episode.EpisodeId, -1);
        IReadOnlyList<string> scenes = state.Data.Text.GetList($"element.{work.ElementIds[rng.Next(work.ElementIds.Count)]}.scene");
        IReadOnlyList<string> actions = state.Data.Text.GetList($"archetype.{character.ArchetypeId}.action");
        IReadOnlyList<string> patterns = state.Data.Text.GetList("common.scene_pattern");
        if (scenes.Count == 0 || actions.Count == 0 || patterns.Count == 0)
        {
            return string.Empty;
        }

        return rng.Pick(patterns)
            .Replace("{character}", character.Name)
            .Replace("{elemA.scene}", rng.Pick(scenes))
            .Replace("{action}", rng.Pick(actions));
    }

    /// <summary>事实引用能否在当前状态中找到（追溯守护测试用）。</summary>
    public static bool IsResolvable(GameState state, string fact)
    {
        int colon = fact.IndexOf(':');
        if (colon <= 0)
        {
            return false;
        }

        string kind = fact.Substring(0, colon);
        string key = fact.Substring(colon + 1);
        int.TryParse(key, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int id);
        return kind switch
        {
            "work" => state.Works.Exists(w => w.Id == id),
            "episode" => CardSystem.TryFind(state, id, out _, out _),
            "character" => state.GetCharacter(id) is not null,
            "employee" => state.Employees.Exists(e => e.Id == id),
            "element" => state.Data.GetElement(key) is not null,
            "incident" => state.IncidentLog.Exists(i => i.Id == id) || state.PendingIncidents.Exists(i => i.Id == id),
            "note" => state.Data.AudienceNotes.Exists(n => n.Id == key),
            "voice" => state.Data.GetVoiceActor(key) is not null,
            _ => false,
        };
    }

    // ---- 生成 ----

    private sealed class Context
    {
        public Context(GameState state, AnimeWork work, Episode? episode, Rng rng)
        {
            State = state;
            Work = work;
            Episode = episode;
            Rng = rng;

            // 题材顺序每次生成时打乱：elemA / elemB 轮换，碰撞模板两边都能出现。
            var elements = new List<string>(work.ElementIds);
            for (int i = elements.Count - 1; i > 0; i--)
            {
                int j = rng.Next(i + 1);
                (elements[i], elements[j]) = (elements[j], elements[i]);
            }

            Elements = elements;
            List<Character> ranked = PopularitySystem.RankCast(state, work);
            TopPopularity = ranked.Count > 0 ? ranked[0].Popularity : 0;
            TopCharacter = ranked.Count > 0 ? ranked[0].Id : 0;
        }

        public GameState State { get; }

        public AnimeWork Work { get; }

        public Episode? Episode { get; }

        public Rng Rng { get; }

        public List<string> Elements { get; }

        public int TopPopularity { get; }

        public int TopCharacter { get; }

        public string Scene { get; set; } = string.Empty;
    }

    /// <summary>一次触发得到的绑定：填占位符与记录事实都用它。</summary>
    private sealed class Binding
    {
        public int Character { get; set; }

        public int Other { get; set; }

        public string Staff { get; set; } = string.Empty;

        public int StaffId { get; set; }

        public string Value { get; set; } = string.Empty;

        public int IncidentId { get; set; }

        public string NoteId { get; set; } = string.Empty;
    }

    private sealed class Candidate
    {
        public Candidate(CommentTemplateDef def, Binding binding, List<string> variants)
        {
            Def = def;
            Binding = binding;
            Variants = variants;
        }

        public CommentTemplateDef Def { get; }

        public Binding Binding { get; }

        public List<string> Variants { get; }
    }

    private static CommentFeed Build(Context ctx, string scope)
    {
        var feed = new CommentFeed { Scene = ctx.Scene };
        var byChannel = new List<Candidate>[CommentChannels.All.Count];
        for (int i = 0; i < byChannel.Length; i++)
        {
            byChannel[i] = new List<Candidate>();
        }

        List<CommentTemplateDef> templates = ctx.State.Data.CommentTemplates;
        foreach (int templateIndex in ctx.State.Data.CommentTemplateCandidates(ctx.Work.ElementIds))
        {
            CommentTemplateDef def = templates[templateIndex];
            if (def.Scope != scope)
            {
                continue;
            }

            Binding? binding = Match(ctx, def);
            if (binding is null || !ConditionsHold(ctx, def, binding))
            {
                continue;
            }

            var usable = new List<string>();
            foreach (string variant in ctx.State.Data.Text.GetList($"template.{def.Id}"))
            {
                if (CanFill(ctx, variant, binding))
                {
                    usable.Add(variant);
                }
            }

            int channel = IndexOf(CommentChannels.All, def.Channel);
            if (usable.Count > 0 && channel >= 0)
            {
                byChannel[channel].Add(new Candidate(def, binding, usable));
            }
        }

        Pick(ctx, byChannel[IndexOf(CommentChannels.All, CommentChannels.Danmaku)], DanmakuCount, allowRepeat: true, feed.Danmaku);
        Pick(ctx, byChannel[IndexOf(CommentChannels.All, CommentChannels.Comment)], CommentCount, allowRepeat: false, feed.Comments);
        Pick(ctx, byChannel[IndexOf(CommentChannels.All, CommentChannels.Trend)], TrendCount, allowRepeat: false, feed.Trends);
        return feed;
    }

    /// <summary>加权抽取；弹幕允许同一模板多次（文字不重复），其余频道每个模板最多一次。结果按热度降序（稳定）。</summary>
    private static void Pick(Context ctx, List<Candidate> pool, int count, bool allowRepeat, List<Comment> output)
    {
        var remaining = new List<Candidate>(pool);
        var texts = new HashSet<string>();
        for (int attempt = 0; attempt < count * 4 && output.Count < count && remaining.Count > 0; attempt++)
        {
            long total = 0;
            foreach (Candidate c in remaining)
            {
                total += EffectiveWeight(c.Def);
            }

            long roll = ctx.Rng.Next((int)Math.Min(total, int.MaxValue));
            int index = 0;
            for (; index < remaining.Count - 1; index++)
            {
                roll -= EffectiveWeight(remaining[index].Def);
                if (roll < 0)
                {
                    break;
                }
            }

            Candidate chosen = remaining[index];
            if (!allowRepeat)
            {
                remaining.RemoveAt(index);
            }

            Comment comment = Fill(ctx, chosen);
            if (texts.Add(comment.Text))
            {
                output.Add(comment);
            }
        }

        var order = new List<(Comment Comment, int Index)>();
        for (int i = 0; i < output.Count; i++)
        {
            order.Add((output[i], i));
        }

        order.Sort((a, b) => a.Comment.Likes != b.Comment.Likes ? b.Comment.Likes.CompareTo(a.Comment.Likes) : a.Index.CompareTo(b.Index));
        output.Clear();
        foreach ((Comment c, int _) in order)
        {
            output.Add(c);
        }
    }

    private static Binding? Match(Context ctx, CommentTemplateDef def)
    {
        CommentTriggerDef t = def.Trigger;
        AnimeWork work = ctx.Work;
        Episode? ep = ctx.Episode;

        if (ep is null)
        {
            switch (t.Type)
            {
                case CommentTriggers.Always:
                    return new Binding { Value = work.Evaluation.ToString(System.Globalization.CultureInfo.InvariantCulture) };
                case CommentTriggers.Evaluation:
                    return work.Evaluated && Passes(t, work.Evaluation)
                        ? new Binding { Value = work.Evaluation.ToString(System.Globalization.CultureInfo.InvariantCulture) }
                        : null;
                case CommentTriggers.TopCharacter:
                    return ctx.TopCharacter > 0 ? new Binding { Character = ctx.TopCharacter } : null;
                case CommentTriggers.AudienceNote:
                    AudienceNote? note = work.Impressions.Find(n => n.NoteId == t.NoteId) ?? work.Expectations.Find(n => n.NoteId == t.NoteId);
                    return note is null
                        ? null
                        : new Binding
                        {
                            Character = note.CharacterId,
                            Other = note.OtherCharacterId,
                            NoteId = note.NoteId,
                            Value = note.Value.ToString(System.Globalization.CultureInfo.InvariantCulture),
                        };
                default:
                    return null;
            }
        }

        bool regular = ep.EpisodeNo > 0 && ep.Quality.Count > 0;
        switch (t.Type)
        {
            case CommentTriggers.Always:
                return new Binding();
            case CommentTriggers.Featured:
                return ep.CharacterIds.Count > 0 ? new Binding { Character = ep.CharacterIds[ctx.Rng.Next(ep.CharacterIds.Count)] } : null;
            case CommentTriggers.Pair:
                return ep.CharacterIds.Count == 2 ? new Binding { Character = ep.CharacterIds[0], Other = ep.CharacterIds[1] } : null;
            case CommentTriggers.Quality:
                return regular && Passes(t, ep.OverallQuality)
                    ? new Binding { Value = ep.OverallQuality.ToString(System.Globalization.CultureInfo.InvariantCulture) }
                    : null;
            case CommentTriggers.GodAnimation:
                return regular && ep.GodAnimation ? StaffBinding(ctx) : null;
            case CommentTriggers.Breakdown:
                return regular && ep.Breakdown ? StaffBinding(ctx) : null;
            case CommentTriggers.Forced:
                return regular && (ep.ForcedDelivery || ep.Unfinished) ? new Binding() : null;
            case CommentTriggers.Recap:
                return ep.EpisodeNo == 0 ? new Binding() : null;
            case CommentTriggers.EpisodeTag:
                // threshold > 0 时同时要求质量达标（below 时低于）：「高潮燃了」和「高潮翻车」用同一个标签分开。
                EpisodeTypeDef? type = ctx.State.Data.GetEpisodeType(ep.EpisodeTypeId);
                bool qualityOk = t.Threshold <= 0 || (regular && Passes(t, ep.OverallQuality));
                return type is not null && type.Tags.Contains(t.Tag) && qualityOk
                    ? new Binding { Character = ep.CharacterIds.Count > 0 ? ep.CharacterIds[0] : 0 }
                    : null;
            case CommentTriggers.TopCharacter:
                return ctx.TopCharacter > 0 ? new Binding { Character = ctx.TopCharacter } : null;
            case CommentTriggers.IncidentTag:
                return IncidentBinding(ctx, ep, t.Tag);
            case CommentTriggers.Scene:
                return ctx.Scene.Length > 0 ? new Binding { Character = ep.CharacterIds.Count > 0 ? ep.CharacterIds[0] : LeadId(work) } : null;
            default:
                return null;
        }
    }

    private static bool Passes(CommentTriggerDef t, int value) => t.Below ? value < t.Threshold : value >= t.Threshold;

    /// <summary>规则引擎条件（v0.11）。上下文：作品、本话、{staff} 员工、{character} 角色。</summary>
    private static bool ConditionsHold(Context ctx, CommentTemplateDef def, Binding binding)
    {
        if (def.Conditions.Count == 0)
        {
            return true;
        }

        var rule = new Rules.RuleContext(ctx.State)
        {
            Work = ctx.Work,
            Episode = ctx.Episode,
            Employee = binding.StaffId > 0 ? ctx.State.Employees.Find(e => e.Id == binding.StaffId) : null,
            Character = ctx.State.GetCharacter(binding.Character),
        };
        return Rules.RuleEngine.Evaluate(rule, def.Conditions);
    }

    /// <summary>越具体越优先：权重 × (1 + 原子条件个数)。没有条件的模板权重不变。</summary>
    private static int EffectiveWeight(CommentTemplateDef def) =>
        def.Weight * (1 + Rules.RuleEngine.Specificity(def.Conditions));

    /// <summary>作画贡献最多的员工（同分 Id 小）→ {staff}。</summary>
    private static Binding StaffBinding(Context ctx)
    {
        var binding = new Binding();
        foreach (ProcessDef def in ctx.State.Data.Processes)
        {
            if (def.SkillDimension != Dimensions.Animation)
            {
                continue;
            }

            ProcessState? process = ctx.Episode!.Processes.Find(p => p.ProcessId == def.Id);
            Contribution? top = null;
            foreach (Contribution c in process?.Contributions ?? new List<Contribution>())
            {
                if (c.IsOutsourced)
                {
                    continue; // {staff} 只点名本社员工
                }

                if (top is null || c.Points > top.Points || (c.Points == top.Points && c.EmployeeId < top.EmployeeId))
                {
                    top = c;
                }
            }

            Employee? employee = top is null ? null : ctx.State.Employees.Find(e => e.Id == top.EmployeeId);
            if (employee is not null)
            {
                binding.Staff = employee.Name;
                binding.StaffId = employee.Id;
            }

            break;
        }

        return binding;
    }

    /// <summary>上一话播出后到本话播出之间，本作（或本队的非作品事件）里 commentTags 含 tag 的最近一次事件。</summary>
    private static Binding? IncidentBinding(Context ctx, Episode ep, string tag)
    {
        int previous = 0;
        foreach (Episode other in ctx.Work.Episodes)
        {
            if (other.DeliveryStatus == DeliveryStatus.Aired && other.BroadcastWeekIndex < ep.BroadcastWeekIndex)
            {
                previous = Math.Max(previous, other.BroadcastWeekIndex);
            }
        }

        PendingIncident? found = null;
        foreach (List<PendingIncident> list in new[] { ctx.State.IncidentLog, ctx.State.PendingIncidents })
        {
            foreach (PendingIncident incident in list)
            {
                bool ours = incident.WorkId == ctx.Work.Id || (incident.WorkId == 0 && incident.TeamId == ctx.Work.TeamId);
                bool inWindow = incident.WeekIndex > previous && incident.WeekIndex <= ep.BroadcastWeekIndex;
                IncidentDef? def = ctx.State.Data.GetIncident(incident.IncidentId);
                if (ours && inWindow && def is not null && def.CommentTags.Contains(tag) && (found is null || incident.Id > found.Id))
                {
                    found = incident;
                }
            }
        }

        if (found is null)
        {
            return null;
        }

        Employee? employee = ctx.State.Employees.Find(e => e.Id == found.EmployeeId);
        return new Binding
        {
            IncidentId = found.Id,
            Staff = employee?.Name ?? string.Empty,
            StaffId = employee?.Id ?? 0,
            Character = found.CharacterId,
        };
    }

    private static bool CanFill(Context ctx, string variant, Binding b)
    {
        foreach (string placeholder in DataLoader.Placeholders(variant))
        {
            if (Resolve(ctx, placeholder, b, null) is null)
            {
                return false;
            }
        }

        return true;
    }

    private static Comment Fill(Context ctx, Candidate candidate)
    {
        string variant = ctx.Rng.Pick(candidate.Variants);
        var comment = new Comment { TemplateId = candidate.Def.Id, Channel = candidate.Def.Channel };
        var facts = new List<string> { $"work:{ctx.Work.Id}" };
        if (ctx.Episode is not null)
        {
            facts.Add($"episode:{ctx.Episode.EpisodeId}");
        }

        // 同一条评论里同名占位符取同一个值（「{elemA.noun}！是{elemA.noun}！」）。
        var filled = new Dictionary<string, string>();
        var text = new StringBuilder();
        int cursor = 0;
        while (cursor < variant.Length)
        {
            int open = variant.IndexOf('{', cursor);
            int close = open < 0 ? -1 : variant.IndexOf('}', open + 1);
            if (open < 0 || close < 0)
            {
                text.Append(variant, cursor, variant.Length - cursor);
                break;
            }

            text.Append(variant, cursor, open - cursor);
            string placeholder = variant.Substring(open + 1, close - open - 1);
            if (!filled.TryGetValue(placeholder, out string? value))
            {
                value = Resolve(ctx, placeholder, candidate.Binding, ctx.Rng) ?? string.Empty;
                filled[placeholder] = value;
                AddFact(ctx, placeholder, candidate.Binding, facts);
            }

            text.Append(value);
            cursor = close + 1;
        }

        Binding b = candidate.Binding;
        if (b.IncidentId > 0)
        {
            facts.Add($"incident:{b.IncidentId}");
        }

        if (b.NoteId.Length > 0)
        {
            facts.Add($"note:{b.NoteId}");
        }

        foreach (string fact in facts)
        {
            if (!comment.Facts.Contains(fact))
            {
                comment.Facts.Add(fact);
            }
        }

        comment.Text = text.ToString();
        long popularity = Math.Min(ctx.TopPopularity, 500);
        comment.Likes = (int)((long)candidate.Def.Heat * (800 + ctx.Rng.Next(400)) / 1000 * (1000 + popularity * 2) / 1000);
        return comment;
    }

    /// <summary>占位符取值；rng 为 null 时只检查能否取到（素材列表非空）。取不到返回 null。</summary>
    private static string? Resolve(Context ctx, string placeholder, Binding b, Rng? rng)
    {
        GameState state = ctx.State;
        switch (placeholder)
        {
            case "title":
                return ctx.Work.Title;
            case "lead":
                return state.GetCharacter(LeadId(ctx.Work))?.Name;
            case "va":
                // v0.16：{character}（没有则主角）的声优；没签声优时取不到，该变体跳过。
                int voiced = b.Character > 0 ? b.Character : LeadId(ctx.Work);
                string? vaId = ctx.Work.Cast.Find(m => m.CharacterId == voiced)?.VoiceActorId;
                return vaId is null ? null : state.Data.GetVoiceActor(vaId)?.Name;
            case "episode":
                return ctx.Episode is null || ctx.Episode.EpisodeNo <= 0 ? null : $"第{ctx.Episode.EpisodeNo}话";
            case "character":
                return state.GetCharacter(b.Character)?.Name;
            case "other":
                return state.GetCharacter(b.Other)?.Name;
            case "staff":
                return b.Staff.Length > 0 ? b.Staff : null;
            case "scene":
                return ctx.Scene.Length > 0 ? ctx.Scene : null;
            case "value":
                return b.Value.Length > 0 ? b.Value : null;
            case "action":
                Character? actor = state.GetCharacter(b.Character > 0 ? b.Character : LeadId(ctx.Work));
                return actor is null ? null : Material(state, $"archetype.{actor.ArchetypeId}.action", rng);
        }

        // {elem:<题材>.<字段>}（v0.11）：指定题材的素材，作品没有这个题材时取不到。
        if (placeholder.StartsWith("elem:", StringComparison.Ordinal))
        {
            int last = placeholder.LastIndexOf('.');
            string fixedId = ContentIds.Qualify(placeholder.Substring(5, Math.Max(0, last - 5)));
            string fixedField = placeholder.Substring(last + 1);
            if (!ctx.Work.ElementIds.Contains(fixedId))
            {
                return null;
            }

            return fixedField == "name"
                ? state.Data.Text.Name("element", fixedId, state.Data.GetElement(fixedId)?.Name ?? fixedId)
                : Material(state, $"element.{fixedId}.{fixedField}", rng);
        }

        int dot = placeholder.IndexOf('.');
        if (dot < 0)
        {
            return null;
        }

        string slot = placeholder.Substring(0, dot);
        string field = placeholder.Substring(dot + 1);
        int index = slot == "elemA" ? 0 : slot == "elemB" ? 1 : -1;
        if (index < 0 || index >= ctx.Elements.Count)
        {
            return null;
        }

        string elementId = ctx.Elements[index];
        if (field == "name")
        {
            ElementDef? def = state.Data.GetElement(elementId);
            return def is null ? null : state.Data.Text.Name("element", elementId, def.Name);
        }

        return Material(state, $"element.{elementId}.{field}", rng);
    }

    private static string? Material(GameState state, string key, Rng? rng)
    {
        IReadOnlyList<string> list = state.Data.Text.GetList(key);
        if (list.Count == 0)
        {
            return null;
        }

        return rng is null ? list[0] : rng.Pick(list);
    }

    private static void AddFact(Context ctx, string placeholder, Binding b, List<string> facts)
    {
        if (placeholder.StartsWith("elem:", StringComparison.Ordinal))
        {
            int last = placeholder.LastIndexOf('.');
            facts.Add($"element:{ContentIds.Qualify(placeholder.Substring(5, Math.Max(0, last - 5)))}");
            return;
        }

        switch (placeholder)
        {
            case "va":
                int voicedId = b.Character > 0 ? b.Character : LeadId(ctx.Work);
                string? va = ctx.Work.Cast.Find(m => m.CharacterId == voicedId)?.VoiceActorId;
                if (va is not null)
                {
                    facts.Add($"voice:{va}");
                    facts.Add($"character:{voicedId}");
                }

                return;
            case "lead":
                int lead = LeadId(ctx.Work);
                if (lead > 0)
                {
                    facts.Add($"character:{lead}");
                }

                return;
            case "character":
            case "action":
                int id = b.Character > 0 ? b.Character : LeadId(ctx.Work);
                if (id > 0)
                {
                    facts.Add($"character:{id}");
                }

                return;
            case "other":
                facts.Add($"character:{b.Other}");
                return;
            case "staff":
                if (b.StaffId > 0)
                {
                    facts.Add($"employee:{b.StaffId}");
                }

                return;
        }

        if (placeholder.StartsWith("elemA.", StringComparison.Ordinal) && ctx.Elements.Count > 0)
        {
            facts.Add($"element:{ctx.Elements[0]}");
        }
        else if (placeholder.StartsWith("elemB.", StringComparison.Ordinal) && ctx.Elements.Count > 1)
        {
            facts.Add($"element:{ctx.Elements[1]}");
        }
    }

    private static int LeadId(AnimeWork work)
    {
        foreach (CastMember member in work.Cast)
        {
            if (member.Role == CastRole.Lead)
            {
                return member.CharacterId;
            }
        }

        return work.Cast.Count > 0 ? work.Cast[0].CharacterId : 0;
    }

    private static int IndexOf(IReadOnlyList<string> list, string value)
    {
        for (int i = 0; i < list.Count; i++)
        {
            if (list[i] == value)
            {
                return i;
            }
        }

        return -1;
    }

    /// <summary>从 ContentRng 状态派生一条流（splitmix64 混合），不推进 ContentRng。</summary>
    private static Rng Derive(GameState state, int workId, int episodeId, int salt)
    {
        RngState s = state.ContentRng.Capture();
        ulong x = s.State ^ ((ulong)(uint)workId << 40) ^ ((ulong)(uint)episodeId << 16) ^ (ulong)(uint)salt;
        x += 0x9E3779B97F4A7C15UL;
        x = (x ^ (x >> 30)) * 0xBF58476D1CE4E5B9UL;
        x = (x ^ (x >> 27)) * 0x94D049BB133111EBUL;
        x ^= x >> 31;
        return new Rng(x, s.Increment >> 1);
    }
}
