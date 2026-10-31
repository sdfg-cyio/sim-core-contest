using System.Collections.Generic;
using Newtonsoft.Json.Linq;

namespace AnimeStudio.Core.Data;

/// <summary>
/// 文本表（v0.10）：文本键 → 字符串列表。来自各数据包的 lang/&lt;语言&gt;.json，按叠加顺序后者覆盖前者。
/// 语言文件是嵌套对象，加载时展开为点分键：
///   elements.dinosaur.noun   → element.core:dinosaur.noun（分类下的第一层键是内容 ID，补命名空间）
///   personalities.airhead.action → personality.core:airhead.action
///   templates.god_sakuga      → template.core:god_sakuga
///   common.scene              → common.scene（原样）
/// 字符串值视为只有一项的列表。只做查询，不遍历（模拟层不依赖文本）。
/// </summary>
public sealed class TextTable
{
    private readonly Dictionary<string, List<string>> _entries = new();

    /// <summary>已加载的语言（v0.10 固定 zh-CN）。</summary>
    public string Language { get; internal set; } = "zh-CN";

    public int Count => _entries.Count;

    public IReadOnlyList<string> GetList(string key) =>
        _entries.TryGetValue(key, out List<string>? list) ? list : System.Array.Empty<string>();

    /// <summary>取第一项；没有则返回 fallback（默认返回键本身，方便发现缺文本）。</summary>
    public string Get(string key, string? fallback = null)
    {
        IReadOnlyList<string> list = GetList(key);
        return list.Count > 0 ? list[0] : fallback ?? key;
    }

    public bool Has(string key) => GetList(key).Count > 0;

    /// <summary>元素 / 性格的显示名：语言文件优先，否则用定义里的默认名。</summary>
    public string Name(string category, string id, string fallback) => Get($"{category}.{id}.name", fallback);

    /// <summary>并入一个语言文件（ns = 数据包命名空间）。</summary>
    internal void Merge(JObject root, string ns)
    {
        foreach (JProperty category in root.Properties())
        {
            string prefix = category.Name switch
            {
                "elements" => "element",
                "personalities" => "personality",
                "templates" => "template",
                _ => category.Name,
            };
            bool qualify = prefix is "element" or "personality" or "template";
            if (category.Value is not JObject entries)
            {
                continue;
            }

            foreach (JProperty entry in entries.Properties())
            {
                string id = qualify ? ContentIds.Qualify(entry.Name, ns) : entry.Name;
                Flatten($"{prefix}.{id}", entry.Value);
            }
        }
    }

    private void Flatten(string key, JToken value)
    {
        switch (value)
        {
            case JObject obj:
                foreach (JProperty child in obj.Properties())
                {
                    Flatten($"{key}.{child.Name}", child.Value);
                }

                break;
            case JArray array:
                var list = new List<string>();
                foreach (JToken item in array)
                {
                    if (item.Type == JTokenType.String)
                    {
                        list.Add((string?)item ?? string.Empty);
                    }
                }

                _entries[key] = list;
                break;
            case JValue scalar when scalar.Type == JTokenType.String:
                _entries[key] = new List<string> { (string?)scalar ?? string.Empty };
                break;
        }
    }
}
