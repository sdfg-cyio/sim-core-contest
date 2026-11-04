using System;
using System.Collections.Generic;
using AnimeStudio.Core.Data;
using AnimeStudio.Core.Model;
using AnimeStudio.Core.Sim;

namespace AnimeStudio.Core.Rules;

/// <summary>
/// 内置原子条件（v0.11 词汇表）。缺少所需对象（作品 / 话 / 员工 / 角色）时不成立。
///
/// | type | 参数 | 成立条件 |
/// | element | id | 作品题材含 id |
/// | elementCategory | id | 作品有题材属于大类 id（v0.35：life / sports / scifi / fantasy / horror / history / military / adventure / suspense / profession / music / hobby） |
/// | castPersonality | id, role | 作品有定位为 role（Roles，默认 any）且性格为 id 的演员（v0.38 取代 castArchetype） |
/// | featuredPersonality | id | 本话主角色中有性格为 id 的角色 |
/// | characterPersonality | id | 当前角色（ctx.Character）性格为 id |
/// | castRole | role | 作品有定位为 role 的演员（v0.38） |
/// | characterRole | role | 当前角色在本作的定位是 role（v0.38） |
/// | episodeType | id | 本话话型卡为 id |
/// | episodeTag | tag | 本话话型卡带 tag |
/// | episodeFlag | id | 本话标记：forced / unfinished / breakdown（大崩坏）/ minorBreakdown（有小崩坏）/ godAnimation / godSong / insertSong（v0.39）/ recap / aired / delivered / featured / pair / swapped / outsourced / gross / censored / moodShift / first / third / penultimate / last / repaired（精修修掉过崩坏）/ polished（精修加过分）/ polishPriority（玩家指定优先精修） |
/// | workFlag | id | 作品标记（v0.34）：pioneer（先驱题材）/ trendFollow（跟风）/ behindCraft（立项时工艺落后业界）/ qualityAttached（v0.40 质量部挂靠着） |
/// | sellingPoint | id | 作品选了内核 / 技法 id（v0.36） |
/// | sellingPointTag | tag | 作品有技法带标签 tag（v0.36，selling_points.json 的 tag：倒叙、出崎、谜之光……） |
/// | workTag | tag | 作品隐形标签（v0.37）：style-break / solo-style / plagiarism / loop-unbroken，或专属卡 id + -success / -fail |
/// | mechanismResult | id | 本话专属卡判定（v0.37）：success / smallFail / bigFail / running |
/// | employeeTrait | id | 当前员工有特质 id |
/// | employeeJob | id | 当前员工职种为 id |
/// | relation | id | 作品的关系类型（v0.38 立项声明：harem / reverseHarem / yuri / bl / romance / ensemble = 无感情线） |
/// | mood | id | 观众眼中的调性（v0.22：healing / comedy / passion / heavy） |
/// | slot | id | 作品的播出时段（v0.22） |
/// | promoJudgement | id | 宣传定位判定（v0.23）：match / deceivedGood / deceivedBad / none |
/// | castVoice | id, role | 作品里定位为 role 的演员由声优 id 配音（v0.26 委托条款） |
/// | compare | field, op, value | 数值比较（字段见 CompareFields） |
/// v0.43 委托判定（人物全字段、计数器、作品级小原子）见 BuiltInAtoms.Monitors.cs。
/// </summary>
public static partial class BuiltInAtoms
{
    public const string Element = "element";

    public const string CastVoice = "castVoice";

    public static readonly IReadOnlyList<string> EpisodeFlags = new[]
    {
        "forced", "unfinished", "breakdown", "minorBreakdown", "godAnimation", "godSong", "insertSong", "recap", "aired", "delivered", "featured", "pair", "swapped",
        "outsourced", "gross", "censored", "moodShift",
        // v0.24.2：话位（按正片话号；总集篇都不算）
        "first", "third", "penultimate", "last",
        // v0.32：自动精修修掉过崩坏 / 精修加过分 / 玩家指定了优先精修
        "repaired", "polished", "polishPriority",
    };

    /// <summary>v0.32：compare 的动态字段前缀：work.bonus.&lt;维度 id&gt; = 作品该维度的百分比加成‰（软钳后，维度加成层）。</summary>
    public const string WorkBonusPrefix = "work.bonus.";

    /// <summary>v0.24.2：compare 的动态字段前缀：audience.&lt;人群 id&gt; = 本作观众里该人群的占比‰。</summary>
    public const string AudiencePrefix = "audience.";

    /// <summary>条件的 role 参数：8 个叙事定位（CastRoles.Id）+ main（分量 Main 的四个定位）/ core（主角 + main）/ any（v0.38）。</summary>
    public static readonly IReadOnlyList<string> Roles = new[]
    {
        "lead", "partner", "companion", "rival", "villain", "mentor", "mascot", "support", "main", "core", "any",
    };

    public static readonly IReadOnlyList<string> Ops = new[] { ">=", ">", "<=", "<", "==", "!=" };

    /// <summary>compare 可用字段（超出 int 的金额钳制到 int 范围）。</summary>
    public static readonly IReadOnlyList<string> CompareFields = new[]
    {
        "episode.quality", "episode.no", "episode.load", "episode.polish", "episode.swaps",
        "work.evaluation", "work.stability", "work.airedEpisodes", "work.castSize", "work.profit", "work.breakout", "work.promotions",
        "studio.funds", "studio.week",
        // v0.24.2：年份、总话数、本话比上一话正片的质量差、本话观众（万人）
        "studio.year", "work.totalEpisodes", "episode.qualityDelta", "episode.viewers",
        // v0.25：预算档高低（v0.31 整部一档：泡面 0、节约 1、标准 2、精良 3、剧场级 4）、大制作 / 缩水（1 / 0）
        "episode.budget", "work.bigProduction", "work.shrunk",
        // v0.31：这一话的崩坏处数（交片时结算）
        "episode.breakdowns",
        // v0.32：自动精修修掉的崩坏处数；崩坏档（0 几乎没有 / 1 有一些 / 2 不少 / 3 很多，事实档，不看玩家能不能看到）
        "episode.repaired", "episode.breakdownTier",
        // v0.26：首话观众（万人）、是否承包（1 / 0）
        "work.premiereViewers", "work.commissioned",
        // v0.27：工作室评级星数（1★ 十八线 ～ 5★ 顶级；评论 / 弹幕「某某社出品稳了」「十八线居然……」用）
        "studio.stars",
        "employee.fatigue", "employee.morale", "employee.loyalty", "employee.salary", "employee.skill", "employee.stability",
        "character.popularity", "character.attention", "character.affection", "character.featuredEpisodes",
        "character.stars", "character.voiceFame", "character.voiceActing",
        // v0.28 事件：工序质量 / 完成度‰ / 单人最大占比‰ / 外包占比‰；本话距交片周数、口碑变化‰；
        // 作品是否改编（1 / 0）、主角声优名气；月份、团队数、社长在不在（1 / 0）、外单信誉；员工入行年数
        "process.quality", "process.completion", "process.topShare", "process.outsourcedShare",
        "episode.weeksLeft", "episode.viewerChange",
        "work.adaptation", "work.leadVoiceFame",
        "studio.month", "studio.teams", "studio.presidentFree", "studio.standing", "studio.headcount",
        "employee.careerYears",
        // v0.33：员工的研究 / 交际 / 管理、是否专业职种（1 / 0）、当班长能给的加分‰；团队班长的加分‰、班长水平（八项最高）
        "employee.research", "employee.social", "employee.management", "employee.specialist", "employee.leaderBonus",
        "team.leaderBonus", "team.leaderLevel",
        // v0.34：已研究的题材数、五道工序里最低的工艺代、业界当年的工艺代、上周研究点
        "studio.genresKnown", "studio.craftLowest", "studio.craftIndustry", "studio.researchPoints",
        // v0.36：作品的技法数、内核数、搭配合计‰（题材搭配 + 内核 × 题材 + 内核搭配）
        "work.techniqueCount", "work.themeCount", "work.pairingBonus",
        // v0.37：这一季的循环回张数；本话往前连着几张同一张卡（含本话）
        "work.loopCount", "episode.mechanismStreak",
        // v0.40：质量部 / 人力部覆盖率‰、到了第几档（0～5）
        "studio.qualityCoverage", "studio.qualityTier", "studio.hrCoverage", "studio.hrTier",
        // v0.41：市场部覆盖率‰ / 档；在售周边线数、适配记录条数；作品所属 IP 的在售周边线数、周边累计利润（万）
        "studio.marketCoverage", "studio.marketTier", "studio.merchLines", "studio.adaptationRecords",
        "work.merchLines", "work.merchProfit",
        // v0.42：在约版权合作数、挂着的邀约数、商务拓展是否有效；作品所属 IP 的在约合作数、合作累计收入（万）、翻车次数
        "studio.collabDeals", "studio.collabOffers", "studio.bizDev",
        "work.collabDeals", "work.collabRevenue", "work.collabFlops",
        // v0.43 委托判定：完播 / 峰值观众（万人）、赞助（万）、变调次数、有没有烂尾扣分（1 / 0）、开播月、办没办先行上映会（1 / 0）
        "work.finalViewers", "work.peakViewers", "work.sponsorFee", "work.moodShifts", "work.badEnding", "work.airMonth", "work.preview",
        // v0.44：开播期待‰、白名单省工技法项数（另有动态字段 market.trend.<题材>，见 BuiltInAtoms.Chronicle.cs）
        "work.hype", "work.saveTechniques",
    };

    /// <summary>
    /// 作品标记（workFlag 原子）：v0.34 pioneer 先驱题材 / trendFollow 跟风 / behindCraft 立项时工艺落后业界；
    /// v0.40 qualityAttached 质量部挂靠着。
    /// </summary>
    public static readonly IReadOnlyList<string> WorkFlags = new[] { "pioneer", "trendFollow", "behindCraft", "qualityAttached" };

    /// <summary>
    /// v0.28：compare 的团队动态字段（ctx.TeamId 的团队，在岗 = 在队、未休假）：
    /// team.best.&lt;维度&gt; = 在岗成员该维度最高技能；team.free.&lt;职种&gt; = 该职种疲劳 &lt; 70% 的在岗人数；team.trait.&lt;特质&gt; = 带该特质的在岗人数。
    /// </summary>
    public const string TeamBestPrefix = "team.best.";

    public const string TeamFreePrefix = "team.free.";

    public const string TeamTraitPrefix = "team.trait.";

    /// <summary>当前角色在当前作品里的声优（v0.16）。</summary>
    private static VoiceActorDef? VoiceOf(RuleContext ctx, Character? c)
    {
        string? id = c is null ? null : ctx.Work?.Cast.Find(m => m.CharacterId == c.Id)?.VoiceActorId;
        return id is null ? null : ctx.State.GetVoiceActor(id);
    }

    /// <summary>全部原子（v0.43 起 = 基础原子 + 委托判定原子；后者用方法取，不依赖分部类的静态字段初始化顺序）。</summary>
    public static readonly IReadOnlyList<IConditionAtom> All = Concat(Concat(BaseAtoms(), MonitorAtoms()), ChronicleAtoms()); // v0.44 + 大事记计数

    private static IConditionAtom[] Concat(IConditionAtom[] a, IConditionAtom[] b)
    {
        var all = new IConditionAtom[a.Length + b.Length];
        a.CopyTo(all, 0);
        b.CopyTo(all, a.Length);
        return all;
    }

    private static IConditionAtom[] BaseAtoms() => new IConditionAtom[]
    {
        new Atom(Element, true,
            (ctx, d) => ctx.Work is not null && ctx.Work.ElementIds.Contains(d.Id),
            (d, data) => data.GetElement(d.Id) is null ? $"题材元素不存在：{d.Id}" : null),
        new Atom("castPersonality", true,
            (ctx, d) => ctx.Work is not null && ctx.Work.Cast.Exists(m => RoleMatches(m.Role, d.Role) && PersonalityOf(ctx, m.CharacterId) == d.Id),
            (d, data) => PersonalityError(d, data) ?? RoleError(d)),
        new Atom("featuredPersonality", true,
            (ctx, d) => ctx.Episode is not null && ctx.Episode.CharacterIds.Exists(id => PersonalityOf(ctx, id) == d.Id),
            PersonalityError),
        new Atom("characterPersonality", true,
            (ctx, d) => ctx.Character is not null && ctx.Character.Design.PersonalityId == d.Id,
            PersonalityError),
        // v0.38：作品里有定位为 role 的演员 / 当前角色在本作的定位是 role（吉祥物、对手不再是性格，改按定位写）。
        new Atom("castRole", false,
            (ctx, d) => ctx.Work is not null && ctx.Work.Cast.Exists(m => RoleMatches(m.Role, d.Role)),
            (d, _) => d.Role.Length == 0 ? "缺少 role" : RoleError(d)),
        new Atom("characterRole", false,
            (ctx, d) => ctx.Character is not null && RoleOf(ctx, ctx.Character) is { } r && RoleMatches(r, d.Role),
            (d, _) => d.Role.Length == 0 ? "缺少 role" : RoleError(d)),
        new Atom("episodeType", true,
            (ctx, d) => ctx.Episode is not null && ctx.Episode.EpisodeTypeId == d.Id,
            (d, data) => data.GetEpisodeType(d.Id) is null ? $"话型卡不存在：{d.Id}" : null),
        new Atom("episodeTag", false,
            (ctx, d) => ctx.Episode is not null && (ctx.State.Data.GetEpisodeType(ctx.Episode.EpisodeTypeId)?.Tags.Contains(d.Tag) ?? false),
            (d, _) => d.Tag.Length == 0 ? "缺少 tag" : null),
        new Atom("episodeFlag", false,
            (ctx, d) => ctx.Episode is not null && (Flag(ctx.Episode, d.Id) || Position(ctx, d.Id)),
            (d, _) => Contains(EpisodeFlags, d.Id) ? null : $"未知标记 {d.Id}（可用：{string.Join("/", EpisodeFlags)}）"),
        // v0.35：作品任一题材（主副都算）属于大类 id
        new Atom("elementCategory", false,
            (ctx, d) => ctx.Work is not null && ctx.Work.ElementIds.Exists(e => ctx.State.Data.GetElement(e)?.Category == d.Id),
            (d, _) => ElementCategories.IsValid(d.Id) ? null : $"未知题材大类 {d.Id}"),
        new Atom("workFlag", false,
            (ctx, d) => ctx.Work is not null && d.Id switch
            {
                "pioneer" => ctx.Work.Pioneer,
                "trendFollow" => ctx.Work.TrendFollow,
                "behindCraft" => ctx.Work.BehindCraft,
                "qualityAttached" => CoverageSystem.Attached(ctx.State, ctx.Work),
                _ => false,
            },
            (d, _) => Contains(WorkFlags, d.Id) ? null : $"未知作品标记 {d.Id}（可用：{string.Join("/", WorkFlags)}）"),
        // v0.36：作品选了某个内核 / 技法；作品有技法带某个标签（弹幕、评论素材用）
        new Atom("sellingPoint", true,
            (ctx, d) => ctx.Work is not null && SellingPointSystem.Has(ctx.Work, d.Id),
            (d, data) => data.GetSellingPoint(d.Id) is null ? $"看点不存在：{d.Id}" : null),
        new Atom("sellingPointTag", false,
            (ctx, d) => ctx.Work is not null && SellingPointSystem.HasTag(ctx.State, ctx.Work, d.Tag),
            (d, data) => data.SellingPoints.Exists(sp => sp.Tag == d.Tag) ? null : $"没有技法带标签「{d.Tag}」"),
        // v0.37：作品隐形标签（画风断层、个人风格、抄袭、循环没破局、各专属卡 -success / -fail）；本话专属卡判定结果
        new Atom("workTag", false,
            (ctx, d) => ctx.Work is not null && ctx.Work.Tags.Contains(d.Tag),
            (d, data) => WorkTags.IsValid(data, d.Tag) ? null : $"未知作品标签「{d.Tag}」（可用：{string.Join("/", WorkTags.Fixed)}，或专属卡 id + -success / -fail）"),
        new Atom("mechanismResult", false,
            (ctx, d) => ctx.Episode is not null && ctx.Episode.MechanismResult == d.Id,
            (d, _) => Contains(MechanismResults.All, d.Id) ? null : $"未知判定 {d.Id}（可用：{string.Join("/", MechanismResults.All)}）"),
        new Atom("employeeTrait", false,
            (ctx, d) => ctx.Employee is not null && ctx.Employee.Traits.Contains(d.Id),
            (d, _) => d.Id.Length == 0 ? "缺少特质 id" : null),
        new Atom("employeeJob", false,
            (ctx, d) => ctx.Employee is not null && ctx.Employee.JobId == d.Id,
            (d, data) => data.GetJob(d.Id) is null ? $"职种不存在：{d.Id}" : null),
        // v0.22：观众眼中的关系 / 调性（暗中判定，评论 / 热搜靠这两个条件透露）。
        new Atom("relation", false,
            (ctx, d) => ctx.Work is not null && ctx.Work.Relation == d.Id,
            (d, _) => Contains(RelationIds.All, d.Id) ? null : $"未知关系 {d.Id}（可用：{string.Join("/", RelationIds.All)}）"),
        new Atom("mood", false,
            (ctx, d) => ctx.Work is not null && ctx.Work.Mood == d.Id,
            (d, _) => Contains(MoodIds.All, d.Id) ? null : $"未知调性 {d.Id}（可用：{string.Join("/", MoodIds.All)}）"),
        new Atom("slot", false,
            (ctx, d) => ctx.Work is not null && DemographicSystem.SlotOf(ctx.State, ctx.Work)?.Id == d.Id,
            (d, data) => DemographicSystem.GetSlot(data, d.Id) is null ? $"播出时段不存在：{d.Id}" : null),
        // v0.23：宣传定位判定结果（match / deceivedGood / deceivedBad / none）。
        new Atom("promoJudgement", false,
            (ctx, d) => ctx.Work?.Promotion is not null && ctx.Work.Promotion.Judgement == d.Id,
            (d, _) => Contains(PromoJudgements.All, d.Id) ? null : $"未知判定 {d.Id}（可用：{string.Join("/", PromoJudgements.All)}）"),
        // v0.26：作品里定位为 role 的演员由声优 id 配音（委托条款「主角请 XXX 来配」）。
        new Atom(CastVoice, false,
            (ctx, d) => ctx.Work is not null && ctx.Work.Cast.Exists(m => RoleMatches(m.Role, d.Role) && m.VoiceActorId == d.Id),
            (d, data) => data.GetVoiceActor(d.Id) is null ? $"声优不存在：{d.Id}" : RoleError(d)),
        new Atom("compare", false,
            (ctx, d) => Field(ctx, d.Field) is int v && Compare(v, d.Op, d.Value),
            (d, data) => !Contains(CompareFields, d.Field) && !IsAudienceField(d.Field, data) && !IsTeamField(d.Field, data) && !IsWorkBonusField(d.Field)
                         && !IsQualityField(d.Field) && !IsMarketTrendField(d.Field, data)
                    ? $"未知字段 {d.Field}（可用：{string.Join("/", CompareFields)}，或 {AudiencePrefix}<人群 id>、" +
                      $"{TeamBestPrefix}<维度>、{TeamFreePrefix}<职种>、{TeamTraitPrefix}<特质>、{WorkBonusPrefix}<维度>、" +
                      $"{EpisodeQualityPrefix}<维度>、{WorkQualityMinPrefix}<维度>、{WorkQualityAvgPrefix}<维度>、{MarketTrendPrefix}<题材>）"
                : !Contains(Ops, d.Op) ? $"未知比较符 {d.Op}（可用：{string.Join(" ", Ops)}）" : null),
    };

    /// <summary>需要补命名空间的原子条件名（DataLoader 用）。</summary>
    public static bool QualifiesId(string type) => RuleEngine.GetAtom(type)?.QualifiesId ?? false;

    private sealed class Atom : IConditionAtom
    {
        private readonly Func<RuleContext, ConditionDef, bool> _evaluate;
        private readonly Func<ConditionDef, GameData, string?> _validate;

        public Atom(string type, bool qualifiesId, Func<RuleContext, ConditionDef, bool> evaluate, Func<ConditionDef, GameData, string?> validate)
        {
            Type = type;
            QualifiesId = qualifiesId;
            _evaluate = evaluate;
            _validate = validate;
        }

        public string Type { get; }

        public bool QualifiesId { get; }

        public bool Evaluate(RuleContext ctx, ConditionDef def) => _evaluate(ctx, def);

        public string? Validate(ConditionDef def, GameData data) => _validate(def, data);
    }

    private static string? PersonalityError(ConditionDef d, GameData data) =>
        data.GetCharacterTag(d.Id)?.Kind == CharacterTagKinds.Personality ? null : $"性格不存在：{d.Id}";

    private static string? RoleError(ConditionDef d) =>
        d.Role.Length == 0 || Contains(Roles, d.Role) ? null : $"未知定位 {d.Role}（可用：{string.Join("/", Roles)}）";

    private static bool RoleMatches(CastRole role, string wanted) => wanted switch
    {
        "" or "any" => true,
        "main" => CastRoles.Weight(role) == CastWeight.Main,
        "core" => CastRoles.IsCore(role),
        _ => CastRoles.Id(role) == wanted,
    };

    private static string PersonalityOf(RuleContext ctx, int characterId) => ctx.State.GetCharacter(characterId)?.Design.PersonalityId ?? string.Empty;

    /// <summary>这个角色在当前作品里的定位（不在演员表 = null）。</summary>
    private static CastRole? RoleOf(RuleContext ctx, Character c) => ctx.Work?.Cast.Find(m => m.CharacterId == c.Id)?.Role;

    private static bool IsAudienceField(string field, GameData data) =>
        field.StartsWith(AudiencePrefix, StringComparison.Ordinal)
        && data.Balance.Audience.Groups.Exists(g => g.Id == field.Substring(AudiencePrefix.Length));

    private static bool IsWorkBonusField(string field) =>
        field.StartsWith(WorkBonusPrefix, StringComparison.Ordinal) && Dimensions.IsValid(field.Substring(WorkBonusPrefix.Length));

    private static bool IsTeamField(string field, GameData data) =>
        field.StartsWith(TeamBestPrefix, StringComparison.Ordinal) ? Dimensions.IsDepartmentSkill(field.Substring(TeamBestPrefix.Length))
        : field.StartsWith(TeamFreePrefix, StringComparison.Ordinal) ? data.GetJob(field.Substring(TeamFreePrefix.Length)) is not null
        // 特质表在条件校验之后才加载（DataLoader 顺序），这里只查格式，和 employeeTrait 原子一样。
        : field.StartsWith(TeamTraitPrefix, StringComparison.Ordinal) && field.Length > TeamTraitPrefix.Length;

    private static int? TeamLeaderField(RuleContext ctx, Func<Employee, int> read)
    {
        if (ctx.TeamId == Team.NoTeam || ctx.State.GetTeam(ctx.TeamId) is null)
        {
            return null;
        }

        Employee? leader = QualitySystem.LeaderOf(ctx.State, ctx.TeamId);
        return leader is null ? 0 : read(leader);
    }

    /// <summary>v0.28 team.* 字段：ctx.TeamId 团队的在岗成员（在队、未休假）。没有团队 = null（条件不成立）。</summary>
    private static int? TeamField(RuleContext ctx, string field)
    {
        if (ctx.TeamId == Team.NoTeam || ctx.State.GetTeam(ctx.TeamId) is null)
        {
            return null;
        }

        int maxFatigue = ctx.State.Data.Balance.MaxFatigue;
        int result = 0;
        foreach (Employee e in ctx.State.Employees)
        {
            if (e.TeamId != ctx.TeamId || e.LeaveWeeks > 0)
            {
                continue;
            }

            if (field.StartsWith(TeamBestPrefix, StringComparison.Ordinal))
            {
                result = Math.Max(result, e.Skills.Get(field.Substring(TeamBestPrefix.Length)));
            }
            else if (field.StartsWith(TeamFreePrefix, StringComparison.Ordinal))
            {
                result += e.JobId == field.Substring(TeamFreePrefix.Length) && e.Fatigue * 10 < maxFatigue * 7 ? 1 : 0;
            }
            else if (e.Traits.Contains(field.Substring(TeamTraitPrefix.Length)))
            {
                result++;
            }
        }

        return result;
    }

    /// <summary>v0.28 process.* 字段：ctx.Episode 里的 ctx.ProcessId 工序。</summary>
    private static int? ProcessField(RuleContext ctx, string field)
    {
        ProcessState? process = ctx.Episode?.Processes.Find(p => p.ProcessId == ctx.ProcessId);
        if (process is null)
        {
            return null;
        }

        if (field == "process.quality")
        {
            return process.Quality;
        }

        if (field == "process.completion")
        {
            return process.Completion;
        }

        long total = 0, top = 0, outsourced = 0;
        foreach (Contribution c in process.Contributions)
        {
            total += c.Points;
            outsourced += c.IsOutsourced ? c.Points : 0;
            top = c.IsOutsourced ? top : Math.Max(top, c.Points);
        }

        return total <= 0 ? 0 : (int)((field == "process.topShare" ? top : outsourced) * 1000 / total);
    }

    /// <summary>本话距交片周数（交片 = 播出周 − deliveryLeadWeeks；没定档 = null）。</summary>
    private static int? WeeksLeft(RuleContext ctx, Episode? e) =>
        e is null || e.BroadcastWeekIndex <= 0 ? null : e.BroadcastWeekIndex - ctx.State.Data.Balance.DeliveryLeadWeeks - ctx.State.WeekIndex;

    /// <summary>主角声优名气（没有主角 / 没请声优 = 0）。</summary>
    private static int? LeadVoiceFame(RuleContext ctx, AnimeWork? w)
    {
        if (w is null)
        {
            return null;
        }

        CastMember? lead = w.Cast.Find(m => m.Role == CastRole.Lead);
        VoiceActorDef? va = lead?.VoiceActorId is null ? null : ctx.State.GetVoiceActor(lead.VoiceActorId);
        return va is null ? 0 : VoiceSystem.Fame(ctx.State, va);
    }

    /// <summary>社长在岗（有社长、未休假）= 1。</summary>
    private static int PresidentFree(GameState state) =>
        state.Employees.Exists(e => e.JobId == "president" && e.LeaveWeeks == 0) ? 1 : 0;

    /// <summary>总话数 = 最大正片话号（总集篇话号为 0，不算）。</summary>
    private static int TotalEpisodes(AnimeWork w)
    {
        int max = 0;
        foreach (Episode x in w.Episodes)
        {
            max = Math.Max(max, x.EpisodeNo);
        }

        return max;
    }

    /// <summary>话位标记需要作品（总话数）。</summary>
    private static bool Position(RuleContext ctx, string id)
    {
        Episode? e = ctx.Episode;
        if (e is null || e.EpisodeNo <= 0)
        {
            return false;
        }

        int total = ctx.Work is null ? 0 : TotalEpisodes(ctx.Work);
        return id switch
        {
            "first" => e.EpisodeNo == 1,
            "third" => e.EpisodeNo == 3,
            "last" => total > 0 && e.EpisodeNo == total,
            "penultimate" => total > 1 && e.EpisodeNo == total - 1,
            _ => false,
        };
    }

    /// <summary>
    /// 本作观众里某人群的占比‰ = 该人群吸引度 × 人口，在全部人群里归一（按播出年）。
    /// 现实含义：「这番主要是谁在看」，决定弹幕的口吻（儿童番 / 宅向番）。受众没启用时取不到（条件不成立）。
    /// </summary>
    private static int? AudienceShare(RuleContext ctx, string groupId)
    {
        AnimeWork? w = ctx.Work;
        List<AudienceGroupDef> groups = ctx.State.Data.Balance.Audience.Groups;
        if (w is null || groups.Count == 0)
        {
            return null;
        }

        int year = DemographicSystem.AirYear(ctx.State, w);
        long total = 0;
        long mine = 0;
        foreach (AudienceGroupDef g in groups)
        {
            long v = (long)DemographicSystem.BaseAppeal(ctx.State, w, g.Id) * DemographicSystem.Population(g, year);
            total += v;
            if (g.Id == groupId)
            {
                mine = v;
            }
        }

        return total <= 0 ? 0 : (int)(mine * 1000 / total);
    }

    private static bool Flag(Episode e, string id) => id switch
    {
        "forced" => e.ForcedDelivery && !e.Unfinished,
        "unfinished" => e.Unfinished,
        "breakdown" => e.Breakdown, // v0.31 起 = 大崩坏
        "minorBreakdown" => e.BreakdownCount > 0 && !e.MajorBreakdown, // v0.31：有小崩坏（只给弹幕评论当素材）
        "godAnimation" => e.GodAnimation,
        "godSong" => e.GodSong, // v0.39
        "insertSong" => e.InsertSong, // v0.39
        "recap" => e.EpisodeNo == 0,
        "aired" => e.DeliveryStatus == DeliveryStatus.Aired,
        "delivered" => e.DeliveryStatus != DeliveryStatus.InProduction,
        "featured" => e.CharacterIds.Count > 0,
        "pair" => e.CharacterIds.Count == 2,
        "swapped" => e.CardSwaps > 0,
        "outsourced" => e.GrossOutsourcerId is not null || e.Processes.Exists(p => p.Contributions.Exists(c => c.IsOutsourced)),
        "gross" => e.GrossOutsourcerId is not null,
        "censored" => e.Censored,
        "moodShift" => e.MoodShift,
        "repaired" => e.Processes.Exists(p => p.Repaired > 0),
        "polished" => e.Processes.Exists(p => p.PolishScore > 0),
        "polishPriority" => e.PolishPriority,
        _ => false,
    };

    /// <summary>字段取值；缺少对象返回 null（条件不成立）。</summary>
    private static int? Field(RuleContext ctx, string field)
    {
        Episode? e = ctx.Episode;
        AnimeWork? w = ctx.Work;
        Employee? p = ctx.Employee;
        Character? c = ctx.Character;
        return field switch
        {
            "episode.quality" => e?.OverallQuality,
            "episode.no" => e?.EpisodeNo,
            "episode.load" => e is null ? null : ctx.State.Data.GetEpisodeType(e.EpisodeTypeId)?.Load,
            "episode.polish" => e is null ? null : PolishScore(e), // v0.31：自动精修加的分（原余裕打磨点数）
            "episode.breakdowns" => e?.BreakdownCount, // v0.31：崩坏处数
            "episode.repaired" => e is null ? null : Repaired(e),
            "episode.breakdownTier" => e is null ? null : (int)QualitySystem.EpisodeTier(ctx.State.Data.Balance, e),
            "episode.swaps" => e?.CardSwaps,
            "work.evaluation" => w?.Evaluation,
            "work.stability" => w?.AnimationStability,
            "work.airedEpisodes" => w?.Episodes.FindAll(x => x.EpisodeNo > 0 && x.DeliveryStatus == DeliveryStatus.Aired).Count,
            "work.castSize" => w?.Cast.Count,
            "work.profit" => w is null ? null : ClampToInt(EconomySystem.ProjectedProfit(w)),
            "work.breakout" => w?.Promotion?.Breakout ?? 0,
            "work.promotions" => w?.Promotion?.Records.Count ?? 0,
            "episode.budget" => w is null ? null : BudgetSystem.TierOf(ctx.State, w)?.Rank ?? 2, // v0.31：作品档（泡面 0 … 剧场级 4）
            "work.bigProduction" => w is null ? null : BudgetSystem.IsBigProduction(ctx.State, w) ? 1 : 0,
            "work.shrunk" => w is null ? null : w.Shrunk ? 1 : 0,
            "work.premiereViewers" => w is null ? null : ClampToInt(w.PremiereViewers / 10000),
            "work.commissioned" => w is null ? null : w.Commission is null ? 0 : 1,
            "studio.stars" => Sim.StudioRatingSystem.Stars(ctx.State),
            "studio.funds" => ClampToInt(ctx.State.Funds),
            "studio.week" => ctx.State.WeekIndex,
            // 有作品时取播出年（与 years 过滤同口径），否则当前年份
            "studio.year" => w is null ? EraSystem.Year(ctx.State) : Content.CommentGenerator.AirYear(ctx.State, w, e),
            "work.totalEpisodes" => w is null ? null : TotalEpisodes(w),
            "episode.qualityDelta" => e is null || w is null || e.EpisodeNo <= 0
                ? null
                : Content.CommentGenerator.PreviousRegular(w, e) is Episode prev ? e.OverallQuality - prev.OverallQuality : null,
            "episode.viewers" => e is null ? null : ClampToInt(e.Viewers / 10000),
            // v0.33：班长加分‰ / 班长水平（ctx.TeamId 的团队；没班长 = 0，没团队 = null）
            "team.leaderBonus" => TeamLeaderField(ctx, l => QualitySystem.LeaderBonus(ctx.State.Data.Balance, l)),
            "team.leaderLevel" => TeamLeaderField(ctx, QualitySystem.LeaderLevel),
            _ when field.StartsWith(AudiencePrefix, StringComparison.Ordinal) => AudienceShare(ctx, field.Substring(AudiencePrefix.Length)),
            _ when field.StartsWith(WorkBonusPrefix, StringComparison.Ordinal) =>
                w is null ? null : QualitySystem.DimensionPercent(ctx.State.Data.Balance, w, field.Substring(WorkBonusPrefix.Length)),
            _ when IsQualityField(field) => QualityField(ctx, field), // v0.43 单话五维 / 全季最低 / 平均
            _ when field.StartsWith(MarketTrendPrefix, StringComparison.Ordinal) => MarketTrend(ctx, field), // v0.44 题材热度
            _ when field.StartsWith("team.", StringComparison.Ordinal) => TeamField(ctx, field),
            _ when field.StartsWith("process.", StringComparison.Ordinal) => ProcessField(ctx, field),
            "episode.weeksLeft" => WeeksLeft(ctx, e),
            "episode.viewerChange" => e?.ViewerChange,
            "work.adaptation" => w is null ? null : ctx.State.GetIp(w.IpId)?.IsExternal == true ? 1 : 0,
            "work.leadVoiceFame" => LeadVoiceFame(ctx, w),
            "studio.month" => GameClock.GetDate(Math.Max(0, ctx.State.WeekIndex), ctx.State.StartYear).Month,
            "studio.teams" => ctx.State.Teams.Count,
            "studio.presidentFree" => PresidentFree(ctx.State),
            "studio.standing" => ctx.State.ContractStanding,
            "studio.headcount" => ctx.State.Employees.Count,
            "employee.careerYears" => p is null || p.CareerStartYear <= 0 ? null : EraSystem.Year(ctx.State) - p.CareerStartYear,
            "employee.fatigue" => p?.Fatigue,
            "employee.morale" => p?.Morale,
            "employee.loyalty" => p?.Loyalty,
            "employee.salary" => p?.WeeklySalary,
            "employee.skill" => p is null ? null : TopSkill(p),
            "employee.stability" => p?.Stability,
            "employee.research" => p?.Skills.Research,
            "employee.social" => p?.Skills.Social,
            "employee.management" => p?.Skills.Management,
            "employee.specialist" => p is null ? null : TalentSystem.IsSpecialist(ctx.State, p.JobId) ? 1 : 0,
            "employee.leaderBonus" => p is null ? null : QualitySystem.LeaderBonus(ctx.State.Data.Balance, p),
            "studio.genresKnown" => ResearchSystem.GenresKnown(ctx.State),
            "studio.craftLowest" => ResearchSystem.LowestCraft(ctx.State),
            "studio.craftIndustry" => ResearchSystem.IndustryCraft(ctx.State, EraSystem.Year(ctx.State)),
            "studio.researchPoints" => ctx.State.Research?.LastWeekPoints ?? 0,
            "studio.qualityCoverage" => CoverageSystem.Permille(ctx.State, CoverageSystem.Quality),
            "studio.qualityTier" => CoverageSystem.Tier(ctx.State, CoverageSystem.Quality),
            "studio.hrCoverage" => CoverageSystem.Permille(ctx.State, CoverageSystem.Hr),
            "studio.hrTier" => CoverageSystem.Tier(ctx.State, CoverageSystem.Hr),
            "studio.marketCoverage" => CoverageSystem.Permille(ctx.State, CoverageSystem.Market),
            "studio.marketTier" => CoverageSystem.Tier(ctx.State, CoverageSystem.Market),
            "studio.merchLines" => MerchSystem.OpenLines(ctx.State).Count,
            "studio.adaptationRecords" => ctx.State.AdaptationRecords.Count,
            "work.merchLines" => w is null ? null : MerchSystem.LinesOf(ctx.State, w.IpId).FindAll(l => !l.Closed).Count,
            "work.merchProfit" => w is null ? null : (int)Math.Max(int.MinValue, Math.Min(int.MaxValue, MerchSystem.IpProfit(ctx.State, w.IpId))),
            "studio.collabDeals" => CollabSystem.ActiveDeals(ctx.State).Count,
            "studio.collabOffers" => ctx.State.CollabOffers.Count,
            "studio.bizDev" => CollabSystem.BizDevActive(ctx.State) ? 1 : 0,
            "work.collabDeals" => w is null ? null : CollabSystem.ActiveCount(ctx.State, w.IpId),
            "work.collabRevenue" => w is null ? null : (int)Math.Min(int.MaxValue, CollabSystem.IpRevenue(ctx.State, w.IpId)),
            "work.collabFlops" => w is null ? null : CollabSystem.DealsOf(ctx.State, w.IpId).FindAll(d => d.Flopped).Count,
            "work.finalViewers" => w is null ? null : ClampToInt(w.Viewers / 10000),
            "work.peakViewers" => w is null ? null : ClampToInt(w.PeakViewers / 10000),
            "work.sponsorFee" => w?.SponsorFee,
            "work.moodShifts" => w?.MoodShifts,
            "work.badEnding" => w is null ? null : w.ScoreFactors.Exists(f => f.Id == ScoreFactorIds.BadEnding) ? 1 : 0,
            "work.airMonth" => w is null || w.AirStartWeekIndex < 0 ? null : GameClock.GetDate(w.AirStartWeekIndex, ctx.State.StartYear).Month,
            "work.preview" => w is null ? null : w.Promotion?.Records.Exists(r => r.Kind == "preview") == true ? 1 : 0,
            "work.hype" => w?.Hype, // v0.44：开播前期待‰（第 1 话播出时定下）
            "work.saveTechniques" => w is null ? null : ChronicleSystem.SaveTechniques(ctx.State, w),
            "work.techniqueCount" => w?.TechniqueIds.Count,
            "work.themeCount" => w?.ThemeIds.Count,
            "work.pairingBonus" => w is null ? null : SellingPointSystem.PairingBonus(ctx.State, w),
            "work.loopCount" => w is null ? null : MechanismSystem.LoopCount(w),
            "episode.mechanismStreak" => w is null || e is null ? null : MechanismSystem.Streak(w, e),
            "character.stars" => c is null ? null : StarRatings.Character(ctx.State.Data.Balance, c),
            "character.voiceFame" => VoiceOf(ctx, c) is VoiceActorDef v1 ? VoiceSystem.Fame(ctx.State, v1) : null,
            "character.voiceActing" => VoiceOf(ctx, c) is VoiceActorDef v2 ? VoiceSystem.Acting(ctx.State, v2) : null,
            "character.popularity" => c?.Popularity,
            "character.attention" => c?.Attention,
            "character.affection" => c?.Affection,
            "character.featuredEpisodes" => c?.FeaturedEpisodes,
            _ => null,
        };
    }

    private static bool Compare(int left, string op, int right) => op switch
    {
        ">=" => left >= right,
        ">" => left > right,
        "<=" => left <= right,
        "<" => left < right,
        "==" => left == right,
        "!=" => left != right,
        _ => false,
    };

    private static int ClampToInt(long value) => value > int.MaxValue ? int.MaxValue : value < int.MinValue ? int.MinValue : (int)value;

    private static int TopSkill(Employee p)
    {
        int top = 0;
        foreach (string dimension in Dimensions.All)
        {
            top = Math.Max(top, p.Skills.Get(dimension));
        }

        return top;
    }

    private static int PolishScore(Episode episode)
    {
        int sum = 0;
        foreach (ProcessState p in episode.Processes)
        {
            sum += p.PolishScore;
        }

        return sum;
    }

    private static int Repaired(Episode episode)
    {
        int sum = 0;
        foreach (ProcessState p in episode.Processes)
        {
            sum += p.Repaired;
        }

        return sum;
    }

    private static bool Contains(IReadOnlyList<string> list, string value)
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
