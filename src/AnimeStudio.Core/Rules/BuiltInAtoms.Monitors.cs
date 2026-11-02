using System;
using System.Collections.Generic;
using AnimeStudio.Core.Data;
using AnimeStudio.Core.Model;
using AnimeStudio.Core.Sim;

namespace AnimeStudio.Core.Rules;

/// <summary>
/// v0.43 委托判定原子（docs/versions/v0.43-委托判定.md）。委托完播后只给 Work，人物 / 单话的条件放进计数器的 where。
///
/// | type | 参数 | 成立条件 |
/// | castCount | where, op, value | 演员表里满足 where 的角色数 op value（where 在该角色上求值） |
/// | episodeCount | where, op, value | 正片（话号 &gt; 0）里满足 where 的话数 op value（where 在该话上求值） |
/// | characterName | id | 当前角色名字 = id（忽略大小写、首尾空格） |
/// | characterGender | id | 当前角色性别：female / male / none / unknown |
/// | characterRace / characterTrait / characterLook | id | 当前角色种族是 id / 有设定萌点 id / 有外貌萌点 id |
/// | characterVoice | id | 当前角色在本作由声优 id 配音 |
/// | characterFromSource | — | 当前角色是原作角色 |
/// | characterSourceRole | — | 当前角色本作定位 = 委托书原作里的定位（非委托改编不成立） |
/// | topCp | where | 当前角色的头号 CP 对象（热度占比第一；同占比取 Id 小的）满足 where |
/// | mainElement | id | 作品主题材（第一个题材）是 id |
/// | themeDirection / themeTone | id | 作品有内核的方向 / 基调（positive / neutral / critical）是 id |
/// | techniqueDimension | id | 作品有技法的主维度是 id |
/// | techniqueFitsGenre | — | 作品有技法的适配题材和作品题材有交集 |
/// | relationSameAsSource / elementsSameAsSource | — | 关系类型 = 委托书原作的 / 作品题材都在原作题材里（非委托改编不成立） |
/// | promoTarget / promoClaimRelation / promoClaimMood | id | 宣传主打人群含 id / 宣传口径的关系 / 调性是 id |
/// </summary>
public static partial class BuiltInAtoms
{
    public const string CastCount = "castCount";

    public const string EpisodeCount = "episodeCount";

    public const string TopCp = "topCp";

    /// <summary>读 where 的原子。</summary>
    public static readonly IReadOnlyList<string> WhereAtoms = new[] { CastCount, EpisodeCount, TopCp };

    public static bool UsesWhere(string type) => Contains(WhereAtoms, type);

    /// <summary>compare 动态字段：episode.q.&lt;维度&gt; = 这一话该维度质量（0～100）。</summary>
    public const string EpisodeQualityPrefix = "episode.q.";

    /// <summary>compare 动态字段：work.qualityMin.&lt;维度&gt; / work.qualityAvg.&lt;维度&gt; = 正片各话该维度质量的最低 / 平均。</summary>
    public const string WorkQualityMinPrefix = "work.qualityMin.";

    public const string WorkQualityAvgPrefix = "work.qualityAvg.";

    public static readonly IReadOnlyList<string> Genders = new[] { "female", "male", "none", "unknown" };

    public static readonly IReadOnlyList<string> ThemeTones = new[] { "positive", "neutral", "critical" };

    private static IConditionAtom[] MonitorAtoms() => new IConditionAtom[]
    {
        new Atom(CastCount, false,
            (ctx, d) => ctx.Work is not null && Compare(CountWhere(ctx, d), d.Op, d.Value),
            CounterError),
        new Atom(EpisodeCount, false,
            (ctx, d) => ctx.Work is not null && Compare(CountWhere(ctx, d), d.Op, d.Value),
            CounterError),
        new Atom("characterName", false,
            (ctx, d) => ctx.Character is not null && string.Equals(ctx.Character.Name.Trim(), d.Id.Trim(), StringComparison.OrdinalIgnoreCase),
            (d, _) => d.Id.Trim().Length == 0 ? "缺少名字（id）" : null),
        new Atom("characterGender", false,
            (ctx, d) => ctx.Character is not null && GenderId(ctx.Character.Design.Gender) == d.Id,
            (d, _) => Contains(Genders, d.Id) ? null : $"未知性别 {d.Id}（可用：{string.Join("/", Genders)}）"),
        new Atom("characterRace", true,
            (ctx, d) => ctx.Character is not null && ContentIds.Qualify(ctx.Character.Design.RaceId) == d.Id,
            (d, data) => TagError(d, data, CharacterTagKinds.Race, "种族")),
        new Atom("characterTrait", true,
            (ctx, d) => ctx.Character is not null && ctx.Character.Design.TraitIds.Exists(t => ContentIds.Qualify(t) == d.Id),
            (d, data) => TagError(d, data, CharacterTagKinds.Trait, "设定萌点")),
        new Atom("characterLook", true,
            (ctx, d) => ctx.Character is not null && ctx.Character.Design.LookIds.Exists(t => ContentIds.Qualify(t) == d.Id),
            (d, data) => TagError(d, data, CharacterTagKinds.Look, "外貌萌点")),
        new Atom("characterVoice", false,
            (ctx, d) => ctx.Character is not null && ctx.Work?.Cast.Find(m => m.CharacterId == ctx.Character.Id)?.VoiceActorId == d.Id,
            (d, data) => data.GetVoiceActor(d.Id) is null ? $"声优不存在：{d.Id}" : null),
        new Atom("characterFromSource", false,
            (ctx, _) => ctx.Character is not null && ctx.Character.FromSource,
            (_, _) => null),
        new Atom("characterSourceRole", false,
            (ctx, _) => SourceRoleKept(ctx),
            (_, _) => null),
        new Atom(TopCp, false,
            (ctx, d) => TopCpScope(ctx) is RuleContext sub && RuleEngine.Evaluate(sub, d.Where),
            (d, _) => d.Where is null || d.Where.Count == 0 ? "缺少 where（头号 CP 对象要满足的条件）" : null),
        new Atom("mainElement", true,
            (ctx, d) => ctx.Work is not null && ctx.Work.ElementIds.Count > 0 && ctx.Work.ElementIds[0] == d.Id,
            (d, data) => data.GetElement(d.Id) is null ? $"题材元素不存在：{d.Id}" : null),
        new Atom("themeDirection", false,
            (ctx, d) => ctx.Work is not null && ctx.Work.ThemeIds.Exists(id => ctx.State.Data.GetSellingPoint(id)?.Direction == d.Id),
            (d, data) => data.SellingPoints.Exists(sp => sp.Kind == SellingPointKinds.Theme && sp.Direction == d.Id) ? null : $"没有内核的方向是「{d.Id}」"),
        new Atom("themeTone", false,
            (ctx, d) => ctx.Work is not null && ctx.Work.ThemeIds.Exists(id => ctx.State.Data.GetSellingPoint(id)?.Tone == d.Id),
            (d, _) => Contains(ThemeTones, d.Id) ? null : $"未知基调 {d.Id}（可用：{string.Join("/", ThemeTones)}）"),
        new Atom("techniqueDimension", false,
            (ctx, d) => ctx.Work is not null && ctx.Work.TechniqueIds.Exists(id => ctx.State.Data.GetSellingPoint(id)?.Dimension == d.Id),
            (d, _) => Dimensions.IsValid(d.Id) ? null : $"未知维度 {d.Id}（可用：{string.Join("/", Dimensions.All)}）"),
        new Atom("techniqueFitsGenre", false,
            (ctx, _) => ctx.Work is not null && ctx.Work.TechniqueIds.Exists(id =>
                ctx.State.Data.GetSellingPoint(id) is SellingPointDef sp && ctx.Work.ElementIds.Exists(sp.Genres.Contains)),
            (_, _) => null),
        new Atom("relationSameAsSource", false,
            (ctx, _) => ctx.Work is not null && SourceOf(ctx.Work) is RightsOffer src && src.Relation.Length > 0 && ctx.Work.Relation == src.Relation,
            (_, _) => null),
        new Atom("elementsSameAsSource", false,
            (ctx, _) => ctx.Work is not null && SourceOf(ctx.Work) is RightsOffer src
                        && ctx.Work.ElementIds.TrueForAll(e => src.ElementIds.Exists(s => ContentIds.Qualify(s) == e)),
            (_, _) => null),
        new Atom("promoTarget", false,
            (ctx, d) => ctx.Work?.Promotion is not null && ctx.Work.Promotion.TargetGroups.Contains(d.Id),
            (d, data) => data.Balance.Audience.Groups.Exists(g => g.Id == d.Id) ? null : $"人群不存在：{d.Id}"),
        new Atom("promoClaimRelation", false,
            (ctx, d) => ctx.Work?.Promotion is not null && ctx.Work.Promotion.ClaimRelation == d.Id,
            (d, _) => Contains(RelationIds.All, d.Id) ? null : $"未知关系 {d.Id}（可用：{string.Join("/", RelationIds.All)}）"),
        new Atom("promoClaimMood", false,
            (ctx, d) => ctx.Work?.Promotion is not null && ctx.Work.Promotion.ClaimMood == d.Id,
            (d, _) => Contains(MoodIds.All, d.Id) ? null : $"未知调性 {d.Id}（可用：{string.Join("/", MoodIds.All)}）"),
    };

    /// <summary>
    /// 计数器 / topCp 的子上下文（解释、计数共用）：castCount = 演员表每个角色；episodeCount = 每个正片话；topCp = 头号 CP 对象。
    /// 子上下文保留作品，换掉角色 / 话（员工、团队、工序不带过去）。
    /// </summary>
    public static List<(string Label, RuleContext Ctx)> WhereScopes(RuleContext ctx, ConditionDef def)
    {
        var scopes = new List<(string, RuleContext)>();
        AnimeWork? w = ctx.Work;
        switch (def.Type)
        {
            case CastCount when w is not null:
                foreach (CastMember m in w.Cast)
                {
                    if (ctx.State.GetCharacter(m.CharacterId) is Character c)
                    {
                        scopes.Add(($"{c.Name}（{CastRoles.Name(m.Role)}）", new RuleContext(ctx.State) { Work = w, Character = c }));
                    }
                }

                break;

            case EpisodeCount when w is not null:
                foreach (Episode e in w.Episodes)
                {
                    if (e.EpisodeNo > 0)
                    {
                        scopes.Add(($"第 {e.EpisodeNo} 话", new RuleContext(ctx.State) { Work = w, Episode = e }));
                    }
                }

                break;

            case TopCp:
                if (TopCpScope(ctx) is RuleContext sub)
                {
                    scopes.Add(($"头号 CP：{sub.Character!.Name}", sub));
                }

                break;
        }

        return scopes;
    }

    private static int CountWhere(RuleContext ctx, ConditionDef def)
    {
        int count = 0;
        foreach ((_, RuleContext sub) in WhereScopes(ctx, def))
        {
            count += RuleEngine.Evaluate(sub, def.Where) ? 1 : 0;
        }

        return count;
    }

    private static string? CounterError(ConditionDef d, GameData _) =>
        !Contains(Ops, d.Op) ? $"缺少或未知比较符 {d.Op}（可用：{string.Join(" ", Ops)}）" : null;

    private static string? TagError(ConditionDef d, GameData data, string kind, string name) =>
        data.GetCharacterTag(d.Id)?.Kind == kind ? null : $"{name}不存在：{d.Id}";

    private static string GenderId(Gender g) => g switch
    {
        Gender.Female => "female",
        Gender.Male => "male",
        Gender.None => "none",
        _ => "unknown",
    };

    /// <summary>头号 CP 对象的子上下文：当前角色热度 &gt; 0 的各对里占比第一（CpSystem.SharesOf 已按占比降序、同占比 Id 升序）。没有 = null。</summary>
    private static RuleContext? TopCpScope(RuleContext ctx)
    {
        if (ctx.Character is null)
        {
            return null;
        }

        List<(int Other, int Heat, int Share)> shares = CpSystem.SharesOf(ctx.State, ctx.Character.Id);
        Character? partner = shares.Count == 0 ? null : ctx.State.GetCharacter(shares[0].Other);
        return partner is null ? null : new RuleContext(ctx.State) { Work = ctx.Work, Character = partner };
    }

    /// <summary>委托书上的原作（委托方带来的改编）。自购版权的改编、原创 = null（v0.43 只认委托改编）。</summary>
    private static RightsOffer? SourceOf(AnimeWork w) => w.Commission?.Source;

    /// <summary>当前角色是原作角色，且本作定位 = 原作模板里同名角色的定位。</summary>
    private static bool SourceRoleKept(RuleContext ctx)
    {
        Character? c = ctx.Character;
        if (c is null || !c.FromSource || ctx.Work is null || SourceOf(ctx.Work) is not RightsOffer src)
        {
            return false;
        }

        RightsCharacter? template = src.Characters.Find(t => t.Name == c.Name);
        CastMember? member = ctx.Work.Cast.Find(m => m.CharacterId == c.Id);
        return template is not null && member is not null && member.Role == template.Role;
    }

    // ---- 五维质量字段 ----

    private static bool IsQualityField(string field) =>
        (field.StartsWith(EpisodeQualityPrefix, StringComparison.Ordinal) && Dimensions.IsValid(field.Substring(EpisodeQualityPrefix.Length)))
        || (field.StartsWith(WorkQualityMinPrefix, StringComparison.Ordinal) && Dimensions.IsValid(field.Substring(WorkQualityMinPrefix.Length)))
        || (field.StartsWith(WorkQualityAvgPrefix, StringComparison.Ordinal) && Dimensions.IsValid(field.Substring(WorkQualityAvgPrefix.Length)));

    /// <summary>episode.q.* 取这一话；work.qualityMin / Avg.* 取正片里结算过的各话（没有 = null，条件不成立）。</summary>
    private static int? QualityField(RuleContext ctx, string field)
    {
        if (field.StartsWith(EpisodeQualityPrefix, StringComparison.Ordinal))
        {
            return ctx.Episode is null ? null : EpisodeQuality(ctx.Episode, DimensionIndex(field.Substring(EpisodeQualityPrefix.Length)));
        }

        if (ctx.Work is null)
        {
            return null;
        }

        bool min = field.StartsWith(WorkQualityMinPrefix, StringComparison.Ordinal);
        int index = DimensionIndex(field.Substring((min ? WorkQualityMinPrefix : WorkQualityAvgPrefix).Length));
        int count = 0, lowest = int.MaxValue;
        long sum = 0;
        foreach (Episode e in ctx.Work.Episodes)
        {
            if (e.EpisodeNo > 0 && EpisodeQuality(e, index) is int q)
            {
                count++;
                sum += q;
                lowest = Math.Min(lowest, q);
            }
        }

        return count == 0 ? null : min ? lowest : (int)(sum / count);
    }

    private static int DimensionIndex(string dimension)
    {
        for (int i = 0; i < Dimensions.All.Count; i++)
        {
            if (Dimensions.All[i] == dimension)
            {
                return i;
            }
        }

        return -1;
    }

    /// <summary>单话某维质量（交片时结算；没结算 = null）。</summary>
    private static int? EpisodeQuality(Episode e, int index) => index >= 0 && index < e.Quality.Count ? e.Quality[index] : null;
}
