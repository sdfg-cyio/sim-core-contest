using System;
using System.Collections.Generic;
using AnimeStudio.Core.Data;
using AnimeStudio.Core.Model;

namespace AnimeStudio.Core.Rules;

/// <summary>
/// 原子条件接口（v0.11）。原子条件是代码提供的「词汇表」：数据 / Mod 只能按 Type 名引用和组合，不能新增
/// （IL2CPP 不能加载外部代码）。Type 名一旦发布就不改语义；要改就新增一个名字，旧的标记废弃。
/// 求值必须是纯函数：不改状态、不抽随机数、全程整数。
/// </summary>
public interface IConditionAtom
{
    string Type { get; }

    /// <summary>Id 参数是否是内容 ID（加载时补命名空间）。</summary>
    bool QualifiesId { get; }

    bool Evaluate(RuleContext ctx, ConditionDef def);

    /// <summary>参数校验，通过返回 null。</summary>
    string? Validate(ConditionDef def, GameData data);
}

/// <summary>
/// 规则引擎（v0.11，设计 §十七点五）：all / any / not 组合 + 原子条件注册表。
/// 评论模板、事件、观众印象共用。空条件列表恒成立（不改变旧内容的行为）。
/// </summary>
public static class RuleEngine
{
    private static readonly Dictionary<string, IConditionAtom> Atoms = new();

    /// <summary>已注册的原子条件名，按注册顺序（文档 / 校验提示用）。</summary>
    public static IReadOnlyList<string> AtomTypes => AtomOrder;

    private static readonly List<string> AtomOrder = new();

    static RuleEngine()
    {
        foreach (IConditionAtom atom in BuiltInAtoms.All)
        {
            Register(atom);
        }
    }

    private static void Register(IConditionAtom atom)
    {
        Atoms[atom.Type] = atom;
        AtomOrder.Add(atom.Type);
    }

    public static IConditionAtom? GetAtom(string type) => Atoms.TryGetValue(type, out IConditionAtom? atom) ? atom : null;

    /// <summary>列表 = 全部成立；null 或空列表恒成立。</summary>
    public static bool Evaluate(RuleContext ctx, IReadOnlyList<ConditionDef>? conditions)
    {
        if (conditions is null)
        {
            return true;
        }

        foreach (ConditionDef c in conditions)
        {
            if (!Evaluate(ctx, c))
            {
                return false;
            }
        }

        return true;
    }

    public static bool Evaluate(RuleContext ctx, ConditionDef def)
    {
        if (def.All is not null)
        {
            return Evaluate(ctx, def.All);
        }

        if (def.Any is not null)
        {
            foreach (ConditionDef c in def.Any)
            {
                if (Evaluate(ctx, c))
                {
                    return true;
                }
            }

            return false;
        }

        if (def.Not is not null)
        {
            return !Evaluate(ctx, def.Not);
        }

        IConditionAtom? atom = GetAtom(def.Type);
        return atom is not null && atom.Evaluate(ctx, def);
    }

    /// <summary>具体度 = 原子条件个数（not 里的也算）。「越具体越优先」用它加权。</summary>
    public static int Specificity(IReadOnlyList<ConditionDef>? conditions)
    {
        int count = 0;
        if (conditions is null)
        {
            return 0;
        }

        foreach (ConditionDef c in conditions)
        {
            count += Specificity(c);
        }

        return count;
    }

    private static int Specificity(ConditionDef def)
    {
        if (def.All is not null)
        {
            return Specificity(def.All);
        }

        if (def.Any is not null)
        {
            // any 只要一个成立：按最不具体的分支算。
            int min = int.MaxValue;
            foreach (ConditionDef c in def.Any)
            {
                min = Math.Min(min, Specificity(c));
            }

            return min == int.MaxValue ? 0 : min;
        }

        // v0.43：带 where 的原子 = 1 + 子条件的具体度。
        return def.Not is not null ? Specificity(def.Not) : 1 + Specificity(def.Where);
    }

    /// <summary>必须满足的题材（顶层 all 链上的 element 原子条件），用于按题材建索引。</summary>
    public static List<string> RequiredElements(IReadOnlyList<ConditionDef>? conditions)
    {
        var result = new List<string>();
        if (conditions is null)
        {
            return result;
        }

        foreach (ConditionDef c in conditions)
        {
            if (c.All is not null)
            {
                result.AddRange(RequiredElements(c.All));
            }
            else if (c.Any is null && c.Not is null && c.Type == BuiltInAtoms.Element && !result.Contains(c.Id))
            {
                result.Add(c.Id);
            }
        }

        return result;
    }

    /// <summary>调试：逐个原子条件列出是否成立（「这条为什么触发 / 没触发」）。</summary>
    public static List<string> Explain(RuleContext ctx, IReadOnlyList<ConditionDef>? conditions)
    {
        var lines = new List<string>();
        if (conditions is not null)
        {
            foreach (ConditionDef c in conditions)
            {
                Explain(ctx, c, 0, lines);
            }
        }

        return lines;
    }

    private static void Explain(RuleContext ctx, ConditionDef def, int depth, List<string> lines)
    {
        string indent = new string(' ', depth * 2);
        string mark = Evaluate(ctx, def) ? "✓" : "✗";
        if (def.All is not null || def.Any is not null)
        {
            lines.Add($"{indent}{mark} {(def.All is not null ? "all" : "any")}");
            foreach (ConditionDef c in def.All ?? def.Any!)
            {
                Explain(ctx, c, depth + 1, lines);
            }

            return;
        }

        if (def.Not is not null)
        {
            lines.Add($"{indent}{mark} not");
            Explain(ctx, def.Not, depth + 1, lines);
            return;
        }

        lines.Add($"{indent}{mark} {Describe(def)}");

        // v0.43：计数器 / topCp 逐个对象列出 where 成不成立。
        if (def.Where is not null)
        {
            foreach ((string label, RuleContext sub) in BuiltInAtoms.WhereScopes(ctx, def))
            {
                lines.Add($"{indent}  {(Evaluate(sub, def.Where) ? "✓" : "✗")} {label}");
                foreach (ConditionDef c in def.Where)
                {
                    Explain(sub, c, depth + 2, lines);
                }
            }
        }
    }

    public static string Describe(ConditionDef def)
    {
        var parts = new List<string> { def.Type };
        if (def.Id.Length > 0)
        {
            parts.Add($"id={def.Id}");
        }

        if (def.Role.Length > 0)
        {
            parts.Add($"role={def.Role}");
        }

        if (def.Tag.Length > 0)
        {
            parts.Add($"tag={def.Tag}");
        }

        if (def.Field.Length > 0)
        {
            parts.Add($"{def.Field} {def.Op} {def.Value}");
        }
        else if (def.Op.Length > 0)
        {
            parts.Add($"{def.Op} {def.Value}"); // v0.43 计数器：个数 op value
        }

        if (def.Where is not null)
        {
            parts.Add($"where[{string.Join("; ", def.Where.ConvertAll(Describe))}]");
        }

        // v0.44 大事记 / 事件计数
        if (def.Choice.Length > 0)
        {
            parts.Add($"choice={def.Choice}");
        }

        if (def.Scope.Length > 0)
        {
            parts.Add($"scope={def.Scope}");
        }

        if (def.Weeks > 0)
        {
            parts.Add($"weeks={def.Weeks}");
        }

        return string.Join(" ", parts);
    }

    /// <summary>校验一组条件（递归），错误追加到 errors。</summary>
    public static void Validate(IReadOnlyList<ConditionDef>? conditions, GameData data, string where, List<string> errors)
    {
        if (conditions is null)
        {
            return;
        }

        foreach (ConditionDef c in conditions)
        {
            Validate(c, data, where, errors);
        }
    }

    private static void Validate(ConditionDef def, GameData data, string where, List<string> errors)
    {
        int kinds = (def.All is not null ? 1 : 0) + (def.Any is not null ? 1 : 0) + (def.Not is not null ? 1 : 0)
            + (def.Type.Length > 0 ? 1 : 0);
        if (kinds != 1)
        {
            errors.Add($"{where} 条件必须恰好是 all / any / not / type 之一：{Describe(def)}");
            return;
        }

        if (def.All is not null || def.Any is not null)
        {
            Validate(def.All ?? def.Any, data, where, errors);
            return;
        }

        if (def.Not is not null)
        {
            Validate(def.Not, data, where, errors);
            return;
        }

        IConditionAtom? atom = GetAtom(def.Type);
        if (atom is null)
        {
            errors.Add($"{where} 未知条件类型 \"{def.Type}\"（可用：{string.Join("/", AtomOrder)}）。");
            return;
        }

        string? error = atom.Validate(def, data);
        if (error is not null)
        {
            errors.Add($"{where} 条件 {Describe(def)}：{error}");
        }

        // v0.43：where 只给计数器 / topCp 用，其他原子写了是笔误。
        if (def.Where is not null && !BuiltInAtoms.UsesWhere(def.Type))
        {
            errors.Add($"{where} 条件 {Describe(def)}：{def.Type} 不读 where（只有 {string.Join(" / ", BuiltInAtoms.WhereAtoms)} 读）。");
        }

        Validate(def.Where, data, where, errors);
    }
}
