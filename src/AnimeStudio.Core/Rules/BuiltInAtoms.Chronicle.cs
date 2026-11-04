using System;
using System.Collections.Generic;
using AnimeStudio.Core.Data;
using AnimeStudio.Core.Model;
using AnimeStudio.Core.Sim;

namespace AnimeStudio.Core.Rules;

/// <summary>
/// v0.44 大事记 / 事件计数原子（docs/versions/v0.44-大事记.md 第三节）。炎上的积怨起因、前科，动态搜索、成就都用。
///
/// | type | 参数 | 成立条件 |
/// | chronicleCount | id = 大事记类型, scope = work / studio（默认）/ all, weeks（0 = 整局）, op, value | 大事记里符合的条数 op value |
/// | incidentCount | id = 事件, choice（可选）, scope = work / studio（默认）, weeks, op, value | 事件发生次数（已处理 + 待处理；给了 choice 只数已处理且选了它的）op value |
///
/// scope = work 要当前作品（没有 = 不成立）。weeks 按触发周算（含本周）。
/// compare 新字段：market.trend.&lt;题材&gt;（该题材当前热度 100～1000）、work.hype（开播期待‰）、work.saveTechniques（白名单省工技法项数）。
/// </summary>
public static partial class BuiltInAtoms
{
    public const string ChronicleCount = "chronicleCount";

    public const string IncidentCount = "incidentCount";

    /// <summary>compare 动态字段：market.trend.&lt;题材 id&gt;。</summary>
    public const string MarketTrendPrefix = "market.trend.";

    public static readonly IReadOnlyList<string> Scopes = new[] { "work", "studio", "all" };

    private static IConditionAtom[] ChronicleAtoms() => new IConditionAtom[]
    {
        new Atom(ChronicleCount, false,
            (ctx, d) => ScopeWork(ctx, d, out int workId) && Compare(ChronicleSystem.Count(ctx.State, d.Id, workId, d.Scope != "all", d.Weeks), d.Op, d.Value),
            (d, _) => !ChronicleTypes.IsValid(d.Id) ? $"未知大事记类型 {d.Id}（可用：{string.Join("/", ChronicleTypes.All)}）"
                : CountError(d, allowAll: true)),
        new Atom(IncidentCount, true,
            (ctx, d) => ScopeWork(ctx, d, out int workId) && Compare(Incidents(ctx.State, d, workId), d.Op, d.Value),
            IncidentCountError),
    };

    /// <summary>scope = work 时取当前作品 Id（没有作品 = false）；其他 scope 返回 0（不按作品筛）。</summary>
    private static bool ScopeWork(RuleContext ctx, ConditionDef d, out int workId)
    {
        workId = 0;
        if (d.Scope != "work")
        {
            return true;
        }

        if (ctx.Work is null)
        {
            return false;
        }

        workId = ctx.Work.Id;
        return true;
    }

    private static int Incidents(GameState state, ConditionDef d, int workId)
    {
        int from = d.Weeks > 0 ? state.WeekIndex - d.Weeks + 1 : int.MinValue;
        int n = 0;
        foreach (List<PendingIncident> list in new[] { state.IncidentLog, state.PendingIncidents })
        {
            foreach (PendingIncident p in list)
            {
                if (p.IncidentId == d.Id && p.WeekIndex >= from && (workId <= 0 || p.WorkId == workId)
                    && (d.Choice.Length == 0 || p.ChoiceId == d.Choice))
                {
                    n++;
                }
            }
        }

        return n;
    }

    private static string? CountError(ConditionDef d, bool allowAll) =>
        !Contains(Ops, d.Op) ? $"缺少或未知比较符 {d.Op}（可用：{string.Join(" ", Ops)}）"
        : d.Weeks < 0 ? "weeks 不能为负"
        : d.Scope.Length > 0 && (!Contains(Scopes, d.Scope) || (!allowAll && d.Scope == "all"))
            ? $"未知 scope {d.Scope}（可用：work / studio{(allowAll ? " / all" : string.Empty)}）"
        : null;

    private static string? IncidentCountError(ConditionDef d, GameData data)
    {
        IncidentDef? def = data.GetIncident(d.Id);
        if (def is null)
        {
            return $"事件不存在：{d.Id}";
        }

        if (d.Choice.Length > 0 && !def.Choices.Exists(c => c.Id == d.Choice))
        {
            return $"事件 {d.Id} 没有选项 {d.Choice}";
        }

        return CountError(d, allowAll: false);
    }

    /// <summary>题材 id 不带命名空间视为 core（compare 字段不走加载时的补全）。</summary>
    private static bool IsMarketTrendField(string field, GameData data) =>
        field.StartsWith(MarketTrendPrefix, StringComparison.Ordinal)
        && data.GetElement(ContentIds.Qualify(field.Substring(MarketTrendPrefix.Length))) is not null;

    /// <summary>题材当前热度（业界没初始化 / 没这个题材的记录 = null，条件不成立）。</summary>
    private static int? MarketTrend(RuleContext ctx, string field)
    {
        string id = ContentIds.Qualify(field.Substring(MarketTrendPrefix.Length));
        return ctx.State.Market is RivalMarket m && m.Trends.TryGetValue(id, out int v) ? v : null;
    }
}
