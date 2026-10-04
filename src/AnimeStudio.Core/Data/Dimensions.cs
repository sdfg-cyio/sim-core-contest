using System.Collections.Generic;

namespace AnimeStudio.Core.Data;

/// <summary>
/// 5 个质量维度（剧本/演出/作画/画面/音响）的规范键名。
/// JSON 配置、SkillSet、话型卡权重、工序技能维度全部使用这套键。
/// 遍历必须用本列表（有序），禁止遍历 Dictionary/HashSet。
/// </summary>
public static class Dimensions
{
    public const string Script = "script";
    public const string Direction = "direction";
    public const string Animation = "animation";
    public const string Visual = "visual";
    public const string Sound = "sound";

    /// <summary>唯一的有序维度键列表。</summary>
    public static readonly IReadOnlyList<string> All = new[] { Script, Direction, Animation, Visual, Sound };

    public static bool IsValid(string key) => ((IList<string>)All).Contains(key);

    /// <summary>宣传技能（v0.23）：只给宣传部用，不是作品质量维度（不在 All 里）。</summary>
    public const string Promotion = "promotion";

    /// <summary>部门可以用的技能维度 = 五维 + 宣传。</summary>
    public static bool IsDepartmentSkill(string key) => IsValid(key) || key == Promotion;
}
