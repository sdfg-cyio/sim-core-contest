namespace AnimeStudio.Core.Data;

/// <summary>
/// 内容 ID 命名空间（v0.8）：内容类 ID 统一为 "namespace:key"（如 core:intro）。
/// 适用：话型卡、事件、角色原型、观众印象——Mod 可以新增或覆盖的内容。
/// 机制类 ID（工序、职种、维度、软规则）与代码耦合，保持裸 ID。
/// 规则：不带冒号的 ID 属于所在数据包的命名空间（DataLoader 加载时补全）；代码里查询时不带冒号视为 core。
/// </summary>
public static class ContentIds
{
    public const string CoreNamespace = "core";

    /// <summary>补全命名空间：已带冒号或为空则原样返回。</summary>
    public static string Qualify(string id, string ns = CoreNamespace) =>
        string.IsNullOrEmpty(id) || id.IndexOf(':') >= 0 ? id : ns + ":" + id;

    /// <summary>命名空间 / 键的合法字符：小写字母、数字、- 与 _，非空。</summary>
    public static bool IsValidPart(string part)
    {
        if (string.IsNullOrEmpty(part))
        {
            return false;
        }

        foreach (char c in part)
        {
            bool ok = (c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || c == '-' || c == '_';
            if (!ok)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>完整 ID 必须恰好是 "namespace:key" 两段且各段合法。</summary>
    public static bool IsValidQualified(string id)
    {
        if (string.IsNullOrEmpty(id))
        {
            return false;
        }

        int colon = id.IndexOf(':');
        return colon > 0
            && id.IndexOf(':', colon + 1) < 0
            && IsValidPart(id.Substring(0, colon))
            && IsValidPart(id.Substring(colon + 1));
    }
}

/// <summary>代码直接引用的 core 话型卡（软规则、总集篇、默认季构成）。</summary>
public static class EpisodeTypeIds
{
    public const string Intro = "core:intro";
    public const string Daily = "core:daily";
    public const string Event = "core:event";
    public const string Character = "core:character";
    public const string Relationship = "core:relationship";
    public const string Turning = "core:turning";
    public const string Climax = "core:climax";
    public const string Finale = "core:finale";
    public const string Swimsuit = "core:swimsuit";
    public const string Concert = "core:concert";
    public const string Recap = "core:recap";

    // v0.37 技法专属卡（MechanismSystem）
    public const string Twist = "core:twist";
    public const string StreamFinale = "core:stream-finale";
    public const string OpFinale = "core:op-finale";
    public const string Loop = "core:loop";
    public const string LoopBreak = "core:loop-break";
    public const string Reveal = "core:reveal";
    public const string Payoff = "core:payoff";
    public const string Repeat = "core:repeat";
    public const string Homage = "core:homage";
    public const string Meta = "core:meta";
}
