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

    // ---- v0.33 三项非制作属性（职种重修.md §三）：不是作品质量维度（不在 All 里）。 ----
    // 只在两处起作用：当班长（QualitySystem.LeaderBonus）、在新部门 / 宣传部干活（部门主属性 70% + 副属性 30%）。
    // v0.23～v0.32 的「宣传」（promotion）并入交际。

    public const string Research = "research";
    public const string Social = "social";
    public const string Management = "management";

    /// <summary>三项非制作属性（有序）。</summary>
    public static readonly IReadOnlyList<string> Attributes = new[] { Research, Social, Management };

    /// <summary>八项属性（五项制作技能 + 研究、交际、管理，有序）：班长、天赋上限、衰退、人才市场都按这张表遍历。</summary>
    public static readonly IReadOnlyList<string> AllEight = new[] { Script, Direction, Animation, Visual, Sound, Research, Social, Management };

    public static bool IsAttribute(string key) => ((IList<string>)Attributes).Contains(key);

    /// <summary>部门可以用的技能维度 = 八项属性。</summary>
    public static bool IsDepartmentSkill(string key) => IsValid(key) || IsAttribute(key);

    /// <summary>v0.32 及以前的宣传技能键（旧档、旧配置迁移用：并入交际）。</summary>
    public const string LegacyPromotion = "promotion";
}
