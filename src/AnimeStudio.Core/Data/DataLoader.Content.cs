using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json.Linq;

namespace AnimeStudio.Core.Data;

/// <summary>
/// 内容层数据（v0.10）：题材元素、评论模板、语言文件。
/// 语言文件在每个包的 lang/zh-CN.json，按包顺序叠加（同键后者覆盖）。
/// 校验：模板 ID / 频道 / 作用域 / 触发类型合法；每个模板在语言文件里有至少一条文字；
/// 文字里的占位符都是已知占位符；每个元素至少有名词和场景素材。
/// </summary>
public static partial class DataLoader
{
    public const string DefaultLanguage = "zh-CN";

    private static void QualifyCommentTemplate(JObject item, string ns)
    {
        QualifyField(item, "id", ns);
        if (item["trigger"] is JObject trigger)
        {
            QualifyField(trigger, "noteId", ns);
        }

        QualifyConditions(item["conditions"], ns);
    }

    private static void LoadText(List<Pack> packs, TextTable text, List<string> errors)
    {
        text.Language = DefaultLanguage;
        foreach (Pack pack in packs)
        {
            string path = Path.Combine(pack.Path, "lang", DefaultLanguage + ".json");
            if (!File.Exists(path))
            {
                continue;
            }

            string display = pack.IsBase ? $"lang/{DefaultLanguage}" : $"{pack.Namespace}/lang/{DefaultLanguage}";
            JToken? root = ReadJson(path, display, errors);
            if (root is JObject obj)
            {
                text.Merge(obj, pack.Namespace);
            }
            else if (root is not null)
            {
                errors.Add($"[{display}] 根必须是 JSON 对象。");
            }
        }
    }

    /// <summary>v0.22 受众：人群、时段、题材吸引度 / 调性、话型卡推力 / 尺度。键必须是已知人群 / 调性 / 关系。</summary>
    private static void ValidateAudience(GameData data, List<string> errors)
    {
        AudienceBalanceDef audience = data.Balance.Audience;
        var groupIds = new HashSet<string>();
        foreach (AudienceGroupDef g in audience.Groups)
        {
            string where = $"[balance] audience.groups({g.Id})";
            if (string.IsNullOrWhiteSpace(g.Id) || !groupIds.Add(g.Id))
            {
                errors.Add($"{where} id 为空或重复。");
            }

            if (g.Spend is < 0 or > 10000)
            {
                errors.Add($"{where} spend ∉ [0, 10000]。");
            }

            if (g.Population.Count < 1 || g.Population.Exists(p => p.Y < 0))
            {
                errors.Add($"{where} population 至少 1 个点，人数不能为负。");
            }

            for (int i = 1; i < g.Population.Count; i++)
            {
                if (g.Population[i].X <= g.Population[i - 1].X)
                {
                    errors.Add($"{where} population 的年份必须严格递增。");
                }
            }

            CheckKeys(g.Mood.Keys, MoodIds.All, where + " mood", errors);
            CheckKeys(g.Relation.Keys, RelationIds.All, where + " relation", errors);
        }

        var slotIds = new HashSet<string>();
        foreach (BroadcastSlotDef s in audience.Slots)
        {
            string where = $"[balance] audience.slots({s.Id})";
            if (string.IsNullOrWhiteSpace(s.Id) || !slotIds.Add(s.Id))
            {
                errors.Add($"{where} id 为空或重复。");
            }

            CheckKeys(s.Coverage.Keys, groupIds, where + " coverage", errors);
            foreach (int v in s.Coverage.Values)
            {
                if (v is < 0 or > 1000)
                {
                    errors.Add($"{where} coverage ∉ [0, 1000]。");
                }
            }

            if (s.IntensityLimit is < 0 or > 3 || s.MinEvaluation is < 0 or > 100 || s.LicenseMultiplier < 0 || s.StreamingMultiplier < 0)
            {
                errors.Add($"{where} intensityLimit ∉ [0,3]、minEvaluation ∉ [0,100] 或倍率为负。");
            }
        }

        if (audience.Enabled && !slotIds.Contains(audience.DefaultSlot))
        {
            errors.Add($"[balance] audience.defaultSlot 不存在：{audience.DefaultSlot}");
        }

        if (audience.SubElementWeight is < 0 or > 1000 || audience.ModifierMax is < 0 or > 900 || audience.FitWomMax < 0)
        {
            errors.Add("[balance] audience：subElementWeight ∈ [0, 1000]、modifierMax ∈ [0, 900]、fitWomMax ≥ 0。");
        }

        foreach (ElementDef e in data.Elements)
        {
            CheckKeys(e.Audience.Keys, groupIds, $"[elements]({e.Id}) audience", errors);
            CheckKeys(e.Mood.Keys, MoodIds.All, $"[elements]({e.Id}) mood", errors);
            foreach (int v in e.Audience.Values)
            {
                if (v is < 0 or > 1000)
                {
                    errors.Add($"[elements]({e.Id}) audience ∉ [0, 1000]。");
                }
            }
        }

        foreach (EpisodeTypeDef t in data.EpisodeTypes)
        {
            CheckKeys(t.MoodPush.Keys, MoodIds.All, $"[episode_types]({t.Id}) moodPush", errors);
            if (t.Intensity is < 0 or > 3)
            {
                errors.Add($"[episode_types]({t.Id}) intensity ∉ [0, 3]。");
            }
        }
    }

    private static void CheckKeys(IEnumerable<string> keys, IEnumerable<string> allowed, string where, List<string> errors)
    {
        var set = new HashSet<string>(allowed);
        foreach (string key in keys)
        {
            if (!set.Contains(key))
            {
                errors.Add($"{where} 含未知键：{key}（可用：{string.Join("/", set)}）");
            }
        }
    }

    private static void ValidateContent(GameData data, List<string> errors)
    {
        var seen = new HashSet<string>();
        for (int i = 0; i < data.Elements.Count; i++)
        {
            ElementDef def = data.Elements[i];
            string where = $"[elements[{i}]]({def.Id})";
            CheckContentId(def.Id, where, "题材元素", seen, errors);
            if (string.IsNullOrWhiteSpace(def.Name))
            {
                errors.Add($"{where} 缺少 name。");
            }

            // v0.35：大类可空（Mod 题材不分类），写了就必须是 12 类之一
            if (def.Category.Length > 0 && !ElementCategories.IsValid(def.Category))
            {
                errors.Add($"{where} category \"{def.Category}\" 不合法（可用：life / sports / scifi / fantasy / horror / history / military / adventure / suspense / profession / music / hobby）。");
            }

            foreach (string field in new[] { "noun", "scene" })
            {
                if (!data.Text.Has($"element.{def.Id}.{field}"))
                {
                    errors.Add($"{where} 语言文件缺少素材 element.{def.Id}.{field}。");
                }
            }
        }

        ValidateAudience(data, errors);

        var noteIds = new HashSet<string>();
        foreach (AudienceNoteDef note in data.AudienceNotes)
        {
            noteIds.Add(note.Id);
        }

        seen.Clear();
        for (int i = 0; i < data.CommentTemplates.Count; i++)
        {
            CommentTemplateDef def = data.CommentTemplates[i];
            string where = $"[comment_templates[{i}]]({def.Id})";
            CheckContentId(def.Id, where, "评论模板", seen, errors);

            if (!ContainsText(CommentChannels.All, def.Channel))
            {
                errors.Add($"{where} channel \"{def.Channel}\" 不合法（合法：{string.Join("/", CommentChannels.All)}）。");
            }

            IReadOnlyList<string> triggers = def.Scope switch
            {
                "episode" => CommentTriggers.EpisodeScope,
                "work" => CommentTriggers.WorkScope,
                _ => System.Array.Empty<string>(),
            };
            if (triggers.Count == 0)
            {
                errors.Add($"{where} scope \"{def.Scope}\" 不合法（合法：episode/work）。");
            }
            else if (!ContainsText(triggers, def.Trigger.Type))
            {
                errors.Add($"{where} trigger.type \"{def.Trigger.Type}\" 在 {def.Scope} 作用域下不合法（合法：{string.Join("/", triggers)}）。");
            }

            if (def.Weight < 1 || def.Heat < 0)
            {
                errors.Add($"{where} weight 必须 ≥ 1、heat 不能为负。");
            }

            if (def.Years.Count != 0 && (def.Years.Count != 2 || def.Years[0] > def.Years[1]))
            {
                errors.Add($"{where} years 必须是 [起, 止] 两个年份且起 ≤ 止。");
            }

            if (def.Trigger.Type is CommentTriggers.EpisodeTag or CommentTriggers.IncidentTag && string.IsNullOrWhiteSpace(def.Trigger.Tag))
            {
                errors.Add($"{where} trigger.tag 不能为空。");
            }

            if (def.Trigger.Type == CommentTriggers.AudienceNote && !noteIds.Contains(def.Trigger.NoteId))
            {
                errors.Add($"{where} trigger.noteId 引用了不存在的观众印象：\"{def.Trigger.NoteId}\"。");
            }

            IReadOnlyList<string> variants = data.Text.GetList($"template.{def.Id}");
            if (variants.Count == 0)
            {
                errors.Add($"{where} 语言文件缺少文字 template.{def.Id}。");
            }

            foreach (string variant in variants)
            {
                foreach (string placeholder in Placeholders(variant))
                {
                    string? error = PlaceholderError(data, placeholder);
                    if (error is not null)
                    {
                        errors.Add($"{where} 文字「{variant}」{error}");
                    }
                }
            }

            Rules.RuleEngine.Validate(def.Conditions, data, where, errors);
        }

        // v0.11：事件与观众印象的附加条件（元素、原型等要等全部数据加载后才能校验引用）。
        for (int i = 0; i < data.Incidents.Count; i++)
        {
            Rules.RuleEngine.Validate(data.Incidents[i].Conditions, data, $"[incidents[{i}]]({data.Incidents[i].Id})", errors);
            foreach (IncidentChoiceDef choice in data.Incidents[i].Choices)
            {
                Rules.RuleEngine.Validate(choice.Requires, data, $"[incidents[{i}]]({data.Incidents[i].Id}) 选项 {choice.Id} requires", errors);
            }
        }

        for (int i = 0; i < data.AudienceNotes.Count; i++)
        {
            Rules.RuleEngine.Validate(data.AudienceNotes[i].Conditions, data, $"[audience_notes[{i}]]({data.AudienceNotes[i].Id})", errors);
        }

        // v0.43：委托条款模板直接写的条件。
        foreach (CommissionClauseDef clause in data.Balance.Commission.Clauses)
        {
            Rules.RuleEngine.Validate(clause.Conditions, data, $"[balance] commission.clauses({clause.Id})", errors);
        }
    }

    private static readonly string[] ElementFields = { "name", "noun", "scene", "trivia", "fans" };

    /// <summary>占位符校验：固定名，或 {elem:&lt;题材&gt;.&lt;字段&gt;}（题材存在、字段合法）。通过返回 null。</summary>
    private static string? PlaceholderError(GameData data, string placeholder)
    {
        const string prefix = "elem:";
        if (!placeholder.StartsWith(prefix, System.StringComparison.Ordinal))
        {
            return ContainsText(CommentPlaceholders.All, placeholder) ? null : $"含未知占位符 {{{placeholder}}}。";
        }

        int dot = placeholder.LastIndexOf('.');
        string id = dot > prefix.Length ? placeholder.Substring(prefix.Length, dot - prefix.Length) : string.Empty;
        string field = dot > 0 ? placeholder.Substring(dot + 1) : string.Empty;
        if (data.GetElement(id) is null)
        {
            return $"的 {{{placeholder}}} 引用了不存在的题材 {ContentIds.Qualify(id)}。";
        }

        return System.Array.IndexOf(ElementFields, field) >= 0 ? null : $"的 {{{placeholder}}} 字段不合法（可用：{string.Join("/", ElementFields)}）。";
    }

    /// <summary>取出文字里所有 {xxx} 占位符名。</summary>
    internal static List<string> Placeholders(string text)
    {
        var result = new List<string>();
        int start = text.IndexOf('{');
        while (start >= 0)
        {
            int end = text.IndexOf('}', start + 1);
            if (end < 0)
            {
                break;
            }

            result.Add(text.Substring(start + 1, end - start - 1));
            start = text.IndexOf('{', end + 1);
        }

        return result;
    }
}
