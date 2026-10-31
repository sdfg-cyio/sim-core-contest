using System;
using System.Collections.Generic;
using System.IO;
using AnimeStudio.Core.Sim;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace AnimeStudio.Core.Data;

/// <summary>
/// 数据包叠加与命名空间（v0.8）。
///   pack.json：{ "namespace": "mymod" }。基础包（第一个目录）缺省为 core；叠加包必须声明，且不能与已加载的包重名。
///   ID 补全：内容类（话型卡、事件、原型、观众印象）中不带冒号的 id 补为「本包命名空间:id」，
///     包括事件效果 episode.swap:&lt;话型卡&gt; 与观众印象条件 episodeTypeId；引用其他包的内容需写完整 ID。
///   合并：列表文件按 id 合并——与更早的包同 id 则整条替换，否则追加；同一个包内的重复 id 保留，交给校验器报错。
///     balance.json 按字段深度合并，数组整体替换（曲线必须整条给出）。
///   基础包必须提供 episode_types / processes / jobs / balance；叠加包的所有文件都可选。
/// </summary>
public static partial class DataLoader
{
    private sealed class Pack
    {
        public string Path { get; set; } = string.Empty;

        public string Namespace { get; set; } = string.Empty;

        public bool IsBase { get; set; }
    }

    private static List<Pack> ReadPacks(string[] dataPaths, List<string> errors)
    {
        var packs = new List<Pack>();
        var seen = new HashSet<string>();
        for (int i = 0; i < dataPaths.Length; i++)
        {
            string dir = dataPaths[i];
            bool isBase = i == 0;
            string ns = isBase ? ContentIds.CoreNamespace : string.Empty;
            string packPath = Path.Combine(dir, "pack.json");
            if (File.Exists(packPath))
            {
                JToken? root = ReadJson(packPath, "pack", errors);
                if (root is JObject obj && obj["namespace"] is JValue value && value.Type == JTokenType.String)
                {
                    ns = (string?)value ?? string.Empty;
                }
            }
            else if (!isBase)
            {
                errors.Add($"[pack] 叠加目录缺少 pack.json（必须声明 namespace）：{dir}");
            }

            if (!ContentIds.IsValidPart(ns))
            {
                errors.Add($"[pack] 命名空间不合法（小写字母 / 数字 / - / _）：\"{ns}\"（{dir}）");
            }
            else if (!seen.Add(ns))
            {
                errors.Add($"[pack] 命名空间重复：{ns}（{dir}）");
            }

            packs.Add(new Pack { Path = dir, Namespace = ns, IsBase = isBase });
        }

        return packs;
    }

    /// <summary>读取所有包里的同名文件并合并后反序列化。listKey 为 null 表示对象文件（深度合并）。</summary>
    private static T? LoadMerged<T>(
        List<Pack> packs, string fileName, string? listKey, bool required, Action<JObject, string>? qualify, List<string> errors)
        where T : class
    {
        JToken? merged = null;
        foreach (Pack pack in packs)
        {
            string path = Path.Combine(pack.Path, fileName + ".json");
            string display = pack.IsBase ? fileName : $"{pack.Namespace}/{fileName}";
            if (!File.Exists(path))
            {
                if (pack.IsBase && required)
                {
                    errors.Add($"[{fileName}] 文件不存在：{path}");
                }

                continue;
            }

            JToken? root = ReadJson(path, display, errors);
            if (root is null)
            {
                continue;
            }

            if (listKey is null)
            {
                merged = merged is JObject target && root is JObject incoming ? MergeObject(target, incoming) : root;
                continue;
            }

            if (root is not JObject obj)
            {
                errors.Add($"[{display}] 根必须是 JSON 对象。");
                continue;
            }

            JToken? items = obj[listKey];
            if (items is null || items.Type == JTokenType.Null)
            {
                continue;
            }

            if (items is not JArray array)
            {
                errors.Add($"[{display}] {listKey} 必须是数组。");
                continue;
            }

            if (qualify is not null)
            {
                foreach (JToken item in array)
                {
                    if (item is JObject itemObj)
                    {
                        qualify(itemObj, pack.Namespace);
                    }
                }
            }

            merged ??= new JObject { [listKey] = new JArray() };
            MergeList((JArray)merged[listKey]!, array);
        }

        if (merged is null)
        {
            return null;
        }

        try
        {
            T? result = merged.ToObject<T>();
            if (result is null)
            {
                errors.Add($"[{fileName}] 反序列化结果为 null（JSON 根不是对象/数组？）");
            }

            return result;
        }
        catch (JsonException ex)
        {
            errors.Add($"[{fileName}] JSON 解析失败：{ex.Message}");
            return null;
        }
    }

    /// <summary>解析 JSON 并拒绝任何小数（配置数值一律为千分比整数，不依赖 Newtonsoft 对 float→int 的隐式处理）。</summary>
    private static JToken? ReadJson(string path, string display, List<string> errors)
    {
        try
        {
            JToken root = JToken.Parse(File.ReadAllText(path));
            bool hasFloat = false;
            foreach (JToken token in root.SelectTokens("$..*"))
            {
                if (token.Type == JTokenType.Float)
                {
                    errors.Add($"[{display}] 不允许小数（请用千分比整数）：{token.Path} = {token}");
                    hasFloat = true;
                }
            }

            return hasFloat ? null : root;
        }
        catch (JsonException ex)
        {
            errors.Add($"[{display}] JSON 解析失败：{ex.Message}");
            return null;
        }
        catch (IOException ex)
        {
            errors.Add($"[{display}] 读取失败：{ex.Message}");
            return null;
        }
    }

    private static JObject MergeObject(JObject target, JObject incoming)
    {
        target.Merge(incoming, new JsonMergeSettings
        {
            MergeArrayHandling = MergeArrayHandling.Replace,
            MergeNullValueHandling = MergeNullValueHandling.Ignore,
        });
        return target;
    }

    /// <summary>与更早的包同 id 则替换，否则追加（只和更早的包比较：同包重复交给校验器）。</summary>
    private static void MergeList(JArray target, JArray incoming)
    {
        int earlier = target.Count;
        foreach (JToken item in incoming)
        {
            string? id = IdOf(item);
            int index = -1;
            if (!string.IsNullOrEmpty(id))
            {
                for (int i = 0; i < earlier; i++)
                {
                    if (IdOf(target[i]) == id)
                    {
                        index = i;
                        break;
                    }
                }
            }

            if (index >= 0)
            {
                target[index] = item.DeepClone();
            }
            else
            {
                target.Add(item.DeepClone());
            }
        }
    }

    private static string? IdOf(JToken item) =>
        item is JObject obj && obj["id"] is JValue value && value.Type == JTokenType.String ? (string?)value : null;

    private static void QualifyField(JObject obj, string field, string ns)
    {
        if (obj[field] is JValue value && value.Type == JTokenType.String)
        {
            obj[field] = ContentIds.Qualify((string?)value ?? string.Empty, ns);
        }
    }

    private static void QualifyIdOnly(JObject item, string ns) => QualifyField(item, "id", ns);

    /// <summary>v0.37：话型卡的 id 和专属卡的所属技法补命名空间。</summary>
    private static void QualifyEpisodeType(JObject item, string ns)
    {
        QualifyField(item, "id", ns);
        QualifyField(item, "technique", ns);
    }

    private static void QualifyIncident(JObject item, string ns)
    {
        QualifyField(item, "id", ns);
        QualifyConditions(item["conditions"], ns);
        if (item["choices"] is not JArray choices)
        {
            return;
        }

        foreach (JToken c in choices)
        {
            if (c is JObject withRequires)
            {
                QualifyConditions(withRequires["requires"], ns); // v0.28 选项条件
            }

            if (c is not JObject choice || choice["effects"] is not JArray effects)
            {
                continue;
            }

            for (int i = 0; i < effects.Count; i++)
            {
                if (effects[i].Type == JTokenType.String)
                {
                    effects[i] = QualifyEffect((string?)effects[i] ?? string.Empty, ns);
                }
            }
        }
    }

    /// <summary>episode.swap:&lt;话型卡&gt; 的参数是内容 ID，需要补全命名空间。</summary>
    private static string QualifyEffect(string effect, string ns)
    {
        const string prefix = "episode.swap:";
        return effect.StartsWith(prefix, StringComparison.Ordinal)
            ? prefix + ContentIds.Qualify(effect.Substring(prefix.Length), ns)
            : effect;
    }

    private static void QualifyAudienceNote(JObject item, string ns)
    {
        QualifyField(item, "id", ns);
        if (item["condition"] is JObject condition)
        {
            QualifyField(condition, "episodeTypeId", ns);
        }

        QualifyConditions(item["conditions"], ns);
    }

    /// <summary>规则引擎条件（v0.11）：原子条件的 id 若是内容 ID（题材、原型、话型卡）则补命名空间，递归处理 all / any / not。</summary>
    internal static void QualifyConditions(JToken? token, string ns)
    {
        if (token is JArray array)
        {
            foreach (JToken item in array)
            {
                QualifyConditions(item, ns);
            }

            return;
        }

        if (token is not JObject obj)
        {
            return;
        }

        QualifyConditions(obj["all"], ns);
        QualifyConditions(obj["any"], ns);
        QualifyConditions(obj["not"], ns);
        if (obj["type"] is JValue type && type.Type == JTokenType.String && Rules.BuiltInAtoms.QualifiesId((string?)type ?? string.Empty))
        {
            QualifyField(obj, "id", ns);
        }
    }

    private static void CheckContentId(string id, string where, string kind, HashSet<string> seen, List<string> errors)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            errors.Add($"{where} 缺少 id。");
        }
        else if (!seen.Add(id))
        {
            errors.Add($"{where} {kind} id 重复：{id}");
        }
        else if (!ContentIds.IsValidQualified(id))
        {
            errors.Add($"{where} id 格式不合法（应为 namespace:key，小写字母 / 数字 / - / _）。");
        }
    }

    private static void ValidateArchetypes(List<ArchetypeDef> defs, List<string> errors)
    {
        var seen = new HashSet<string>();
        for (int i = 0; i < defs.Count; i++)
        {
            ArchetypeDef def = defs[i];
            string where = $"[archetypes[{i}]]({def.Id})";
            CheckContentId(def.Id, where, "原型", seen, errors);
            if (string.IsNullOrWhiteSpace(def.Name))
            {
                errors.Add($"{where} 缺少 name。");
            }

            if (def.Appeal is < 1 or > 5000)
            {
                errors.Add($"{where} appeal 必须在 [1, 5000]（千分比），当前 {def.Appeal}。");
            }
        }
    }

    private static void ValidateAudienceNotes(List<AudienceNoteDef> defs, List<EpisodeTypeDef> episodeTypes, List<string> errors)
    {
        var seen = new HashSet<string>();
        for (int i = 0; i < defs.Count; i++)
        {
            AudienceNoteDef def = defs[i];
            string where = $"[audience_notes[{i}]]({def.Id})";
            CheckContentId(def.Id, where, "观众印象", seen, errors);

            if (!ContainsText(AudienceNoteKinds.All, def.Kind))
            {
                errors.Add($"{where} kind \"{def.Kind}\" 不合法（合法：{string.Join("/", AudienceNoteKinds.All)}）。");
            }

            if (!ContainsText(AudienceNoteKinds.Tones, def.Tone))
            {
                errors.Add($"{where} tone \"{def.Tone}\" 不合法（合法：{string.Join("/", AudienceNoteKinds.Tones)}）。");
            }

            if (string.IsNullOrWhiteSpace(def.Text))
            {
                errors.Add($"{where} 缺少 text。");
            }

            AudienceConditionDef condition = def.Condition;
            if (!ContainsText(AudienceConditions.All, condition.Type))
            {
                errors.Add($"{where} condition.type \"{condition.Type}\" 不合法（合法：{string.Join("/", AudienceConditions.All)}）。");
            }

            if (condition.Threshold < 0)
            {
                errors.Add($"{where} condition.threshold 不能为负。");
            }

            if (condition.Type == AudienceConditions.EpisodeTypeQuality
                && !episodeTypes.Exists(t => t.Id == condition.EpisodeTypeId))
            {
                errors.Add($"{where} condition.episodeTypeId 引用了不存在的话型卡：\"{condition.EpisodeTypeId}\"。");
            }

            if (condition.Type == AudienceConditions.SoftRule
                && !ContainsText(WorkEvaluationSystem.AllSoftRules, condition.SoftRuleId))
            {
                errors.Add($"{where} condition.softRuleId \"{condition.SoftRuleId}\" 不是已知软规则（{string.Join("/", WorkEvaluationSystem.AllSoftRules)}）。");
            }
        }
    }

    private static bool ContainsText(IReadOnlyList<string> list, string value)
    {
        foreach (string item in list)
        {
            if (item == value)
            {
                return true;
            }
        }

        return false;
    }
}
