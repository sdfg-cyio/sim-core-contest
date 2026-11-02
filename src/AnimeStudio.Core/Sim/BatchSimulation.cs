using System;
using System.Collections.Generic;
using AnimeStudio.Core.Data;
using AnimeStudio.Core.Model;

namespace AnimeStudio.Core.Sim;

/// <summary>一种「玩家做法」：团队配置 + 定档前置 + 加班。批量模拟与优势策略检查用。</summary>
public sealed class BatchStrategy
{
    public BatchStrategy(
        string id, string name, int preweeks, Action<GameState> team, bool overtime = false,
        Action<GameState, AnimeWork>? setup = null, string[]? season = null)
    {
        Id = id;
        Name = name;
        Preweeks = preweeks;
        Team = team;
        Overtime = overtime;
        Setup = setup;
        Season = season;
    }

    /// <summary>立项后的额外设置（v0.13：外包）。</summary>
    public Action<GameState, AnimeWork>? Setup { get; }

    /// <summary>v0.15：每周自动接能接的外单。</summary>
    public bool AcceptOffers { get; set; }

    /// <summary>季构成；null = 默认 12 话。</summary>
    public string[]? Season { get; }

    /// <summary>v0.23：每周推进前的操作（自动下宣传包）。</summary>
    public Action<GameState, Simulation, AnimeWork>? Weekly { get; set; }

    /// <summary>v0.31：落下时怎么选（默认延期；赶工测试用「播出未完成版」「总集篇」对照）。</summary>
    public DropOption Drop { get; set; } = DropOption.Delay;

    /// <summary>v0.22：开局年份（人群人数随年份变化）。</summary>
    public int StartYear { get; set; } = 2003;

    /// <summary>开局资金（万，v0.24 资金开局用）；null = balance.startingFunds。利润按这个起点算。</summary>
    public long? StartFunds { get; set; }

    /// <summary>连做几部（v0.24.1）：上一部完结立刻立下一部。利润按全程算。</summary>
    public int Works { get; set; } = 1;

    /// <summary>两部之间（第 index 部立项前）调用：招人、送培养室。</summary>
    public Action<GameState, Simulation, int>? BetweenWorks { get; set; }

    /// <summary>v0.19.1：按种子生成季构成（随机企划用；优先于 Season）。</summary>
    public Func<ulong, string[]>? SeasonFor { get; set; }

    public string Id { get; }

    public string Name { get; }

    public int Preweeks { get; }

    public Action<GameState> Team { get; }

    public bool Overtime { get; }
}

/// <summary>一局（一个种子 × 一种做法）的结果。</summary>
public sealed class BatchRun
{
    public string StrategyId { get; set; } = string.Empty;

    public ulong Seed { get; set; }

    public int Headcount { get; set; }

    public int Evaluation { get; set; }

    public long Cost { get; set; }

    public long Profit { get; set; }

    public int Forced { get; set; }

    public int Unfinished { get; set; }

    public int Drops { get; set; }

    /// <summary>大崩坏的话数。</summary>
    public int Breakdowns { get; set; }

    /// <summary>v0.31 全部正片的崩坏处数之和（÷ RegularEpisodes = 每话平均处数）。</summary>
    public int BreakdownSpots { get; set; }

    public int RegularEpisodes { get; set; }

    public int Weeks { get; set; }

    public int Incidents { get; set; }

    public bool Completed { get; set; }

    /// <summary>首话观众 / 最终观众（人，v0.20）。</summary>
    public long PremiereViewers { get; set; }

    public long FinalViewers { get; set; }

    /// <summary>分渠道收入（万，v0.20）：授权 / 配信 / 完结。</summary>
    public long License { get; set; }

    public long Streaming { get; set; }

    public long Aftermarket { get; set; }

    /// <summary>外单收入（v0.15）。</summary>
    public long ExternalIncome { get; set; }

    /// <summary>每部作品的评价（v0.24.1 连做；单部 = 1 项）。</summary>
    public List<int> Evaluations { get; set; } = new();

    /// <summary>结束时全社最高技能、超过天赋上限的员工数（必须为 0）。</summary>
    public int TopSkill { get; set; }

    public int OverPotential { get; set; }

    /// <summary>这一局的作品（v0.19 评分拆解用；不进汇总）。</summary>
    [Newtonsoft.Json.JsonIgnore]
    public AnimeWork? Work { get; set; }
}

/// <summary>
/// 批量模拟（v0.12，W8）。原型期小样本：默认 20 个种子。
/// 每局：建团队 → 默认季（JK × 恐龙、默认演员表）→ 推进到作品评价；落下一律延期，事件一律默认选项。
/// 同一种子下所有做法的初始随机流相同，差异只来自做法本身。
/// </summary>
public static class BatchSimulation
{
    public const int MaxWeeks = 150;

    /// <summary>
    /// 八种做法：覆盖「人多 / 人少」「定档早 / 晚」「加班 / 不加班」「普通 / 全明星」。
    /// 目的不是找最优解，而是确认没有一种做法在所有维度上压倒其他做法。
    /// </summary>
    public static IReadOnlyList<BatchStrategy> Strategies { get; } = new[]
    {
        new BatchStrategy("std", "标准团队 19 人，前置 10 周", ScenarioSetup.StandardPreweeks, ScenarioSetup.AddStandardTeam),
        new BatchStrategy("std-rush", "标准团队，前置 6 周（抢档期）", 6, ScenarioSetup.AddStandardTeam),
        // v0.31 赶工梯度：前置越短越赶；落下分别选延期 / 播未完成版 / 总集篇，再叠加班。
        new BatchStrategy("rush8", "标准团队，前置 8 周", 8, ScenarioSetup.AddStandardTeam),
        new BatchStrategy("rush4", "标准团队，前置 4 周", 4, ScenarioSetup.AddStandardTeam),
        new BatchStrategy("rush2", "标准团队，前置 2 周", 2, ScenarioSetup.AddStandardTeam),
        new BatchStrategy("rush6-unf", "前置 6 周，落下就播未完成版", 6, ScenarioSetup.AddStandardTeam) { Drop = DropOption.Unfinished },
        new BatchStrategy("rush4-unf", "前置 4 周，落下就播未完成版", 4, ScenarioSetup.AddStandardTeam) { Drop = DropOption.Unfinished },
        new BatchStrategy("rush2-unf", "前置 2 周，落下就播未完成版", 2, ScenarioSetup.AddStandardTeam) { Drop = DropOption.Unfinished },
        new BatchStrategy("rush4-recap", "前置 4 周，落下就插总集篇", 4, ScenarioSetup.AddStandardTeam) { Drop = DropOption.Recap },
        new BatchStrategy("rush6-ot", "前置 6 周 + 全程加班", 6, ScenarioSetup.AddStandardTeam, overtime: true),
        new BatchStrategy("rush4-ot-unf", "前置 4 周 + 全程加班，落下播未完成版", 4, ScenarioSetup.AddStandardTeam, overtime: true) { Drop = DropOption.Unfinished },
        // v0.27.5：懂行企划里两张日常 / 事件换成泳装回（一季三张），看福利多了评分和观众怎么变。
        new BatchStrategy("std-service", "标准团队 + 懂行企划，但一季三张泳装回", ScenarioSetup.StandardPreweeks, ScenarioSetup.AddStandardTeam,
            season: new[]
            {
                EpisodeTypeIds.Intro, EpisodeTypeIds.Daily, EpisodeTypeIds.Event, EpisodeTypeIds.Character,
                EpisodeTypeIds.Swimsuit, EpisodeTypeIds.Relationship, EpisodeTypeIds.Swimsuit, EpisodeTypeIds.Turning,
                EpisodeTypeIds.Swimsuit, EpisodeTypeIds.Climax, EpisodeTypeIds.Character, EpisodeTypeIds.Finale,
            }), // 对照：已有的 std-thoughtful
        new BatchStrategy("std-safe", "标准团队，前置 16 周（保守）", 16, ScenarioSetup.AddStandardTeam),
        new BatchStrategy("std-ot", "标准团队 + 全程加班", ScenarioSetup.StandardPreweeks, ScenarioSetup.AddStandardTeam, overtime: true),
        new BatchStrategy("min", "最小团队 8 人，前置 12 周", 12, ScenarioSetup.AddMinimumTeam),
        new BatchStrategy("min-safe", "最小团队，前置 30 周（慢工）", 30, ScenarioSetup.AddMinimumTeam),
        new BatchStrategy("big", "大团队 25 人（多 6 名原画），前置 10 周", ScenarioSetup.StandardPreweeks, AddBigTeam),
        new BatchStrategy("allstar", "全明星 19 人（技能 85），前置 10 周", ScenarioSetup.StandardPreweeks, AddAllStarTeam),

        // v0.13 外包与小作坊
        new BatchStrategy("tiny", "小作坊 6 人 + 海外外包（作画 80%、画面 70%）", ScenarioSetup.TinyPreweeks,
            ScenarioSetup.AddTinyStudio, setup: ScenarioSetup.ApplyTinyStudioOutsourcing),
        new BatchStrategy("tiny-solo", "小作坊 6 人，不外包", ScenarioSetup.TinyPreweeks, ScenarioSetup.AddTinyStudio),
        new BatchStrategy("tiny-short", "小作坊 6 人做 3 话短片 + 海外外包", 10, ScenarioSetup.AddTinyStudio,
            setup: ScenarioSetup.ApplyTinyStudioOutsourcing, season: ScenarioSetup.ShortFilm),
        new BatchStrategy("std-vet", "标准团队 + 作画 30% 交老牌工作室", ScenarioSetup.StandardPreweeks, ScenarioSetup.AddStandardTeam,
            setup: (s, w) => new SetOutsourcingCommand { WorkId = w.Id, ProcessId = "animation", OutsourcerId = "core:veteran", SharePermille = 300 }.Apply(s)),

        // v0.14 专业部门：标准团队 + 三个部门（7 人），开工时下单美术设定集、原创配乐、名场面冲刺。
        new BatchStrategy("std-dept", "标准团队 + 作画 / 画面 / 音响部（7 人）+ 三个工程包", ScenarioSetup.StandardPreweeks, ScenarioSetup.AddStandardTeam,
            setup: (s, w) => ScenarioSetup.ApplyStandardPackages(s, w, ScenarioSetup.AddStandardDepartments(s))),

        // v0.16 声优：标准团队，开工时给 4 名演员谈声优。
        new BatchStrategy("std-va-rookie", "标准团队 + 全新人声优（按要价）", ScenarioSetup.StandardPreweeks, ScenarioSetup.AddStandardTeam,
            setup: (s, w) => ScenarioSetup.CastVoices(s, w, "rookie", 1000)),
        new BatchStrategy("std-va-mid", "标准团队 + 中坚声优（按要价）", ScenarioSetup.StandardPreweeks, ScenarioSetup.AddStandardTeam,
            setup: (s, w) => ScenarioSetup.CastVoices(s, w, "mid", 1000)),
        new BatchStrategy("std-va-top", "标准团队 + 一线声优（要价 130%）", ScenarioSetup.StandardPreweeks, ScenarioSetup.AddStandardTeam,
            setup: (s, w) => ScenarioSetup.CastVoices(s, w, "top", 1300)),
        new BatchStrategy("std-va-lead", "标准团队 + 主角一线（要价 130%）、其余中坚", ScenarioSetup.StandardPreweeks, ScenarioSetup.AddStandardTeam,
            setup: (s, w) => ScenarioSetup.CastLeadStar(s, w)),

        // v0.19 企划：同一支标准团队，随手企划（异世界 × 机甲 × JK、日常扎堆）vs 懂行企划（恐龙 × 乐队、节奏完整）。
        new BatchStrategy("std-careless", "标准团队 + 随手企划", ScenarioSetup.StandardPreweeks, ScenarioSetup.AddStandardTeam,
            setup: (s, w) => SetElements(w, "core:isekai", "core:mecha", "core:jk"), season: ScenarioSetup.CarelessSeason),
        // v0.22：懂行企划也要懂时段——恐龙是儿童题材，放全日档（批量绕过门槛）。
        new BatchStrategy("std-thoughtful", "标准团队 + 懂行企划（同负担的构成、恐龙 × 乐队、全日档），不签声优", ScenarioSetup.StandardPreweeks, ScenarioSetup.AddStandardTeam,
            setup: (s, w) => { SetElements(w, "core:dinosaur", "core:band"); w.SlotId = "daytime"; }, season: ScenarioSetup.ThoughtfulSeason),
        new BatchStrategy("std-thoughtful-va", "懂行企划 + 中坚声优", ScenarioSetup.StandardPreweeks, ScenarioSetup.AddStandardTeam,
            setup: (s, w) => { SetElements(w, "core:dinosaur", "core:band"); w.SlotId = "daytime"; ScenarioSetup.CastVoices(s, w, "mid", 1000); }, season: ScenarioSetup.ThoughtfulSeason),
        new BatchStrategy("std-thoughtful-night", "懂行企划放深夜档（儿童题材放错时段）", ScenarioSetup.StandardPreweeks, ScenarioSetup.AddStandardTeam,
            setup: (s, w) => SetElements(w, "core:dinosaur", "core:band"), season: ScenarioSetup.ThoughtfulSeason),

        // v0.21 改编：买下版权池里读者最多、版权费 ≤ 1500 万的原作（原作题材 + 原作角色），其余同标准。
        new BatchStrategy("std-adapt", "标准团队 + 改编（买得起的最大原作）", ScenarioSetup.StandardPreweeks, ScenarioSetup.AddStandardTeam,
            setup: (s, w) => ScenarioSetup.AdaptBestAffordable(s, w, 1500)),
        new BatchStrategy("allstar-adapt", "全明星 + 改编（买得起的最大原作）", ScenarioSetup.StandardPreweeks, AddAllStarTeam,
            setup: (s, w) => ScenarioSetup.AdaptBestAffordable(s, w, 1500)),

        // v0.19.1「普通玩家」的企划：每个种子随机抽 12 张话型卡（第 1 话与最终话也随机）+ 随机 1～3 个题材，不签声优。
        // 不是某个人写的「好 / 坏」构成，而是看懂行、随手这两个手写场景落在普通企划分布的哪里。
        new BatchStrategy("std-random", "标准团队 + 随机企划（话型卡、题材都随机）", ScenarioSetup.StandardPreweeks, ScenarioSetup.AddStandardTeam,
            setup: RandomElements) { SeasonFor = RandomSeason },

        // v0.22 播出时段与年份：同一支标准团队、同一个企划，只换时段 / 开局年份（批量绕过全日档门槛）。
        new BatchStrategy("std-day", "标准企划放全日档", ScenarioSetup.StandardPreweeks, ScenarioSetup.AddStandardTeam,
            setup: (s, w) => w.SlotId = "daytime"),
        new BatchStrategy("std-web", "标准企划放网络配信", ScenarioSetup.StandardPreweeks, ScenarioSetup.AddStandardTeam,
            setup: (s, w) => w.SlotId = "web"),
        new BatchStrategy("mecha-night", "机甲 × 恐龙放深夜档", ScenarioSetup.StandardPreweeks, ScenarioSetup.AddStandardTeam,
            setup: (s, w) => SetElements(w, "core:mecha", "core:dinosaur")),
        new BatchStrategy("mecha-day", "机甲 × 恐龙放全日档", ScenarioSetup.StandardPreweeks, ScenarioSetup.AddStandardTeam,
            setup: (s, w) => { SetElements(w, "core:mecha", "core:dinosaur"); w.SlotId = "daytime"; }),
        // v0.27 新题材抽查：宅向冷门、全年龄大盘子、文戏题材。
        new BatchStrategy("idol-xianxia", "偶像 × 仙侠放深夜档（新题材）", ScenarioSetup.StandardPreweeks, ScenarioSetup.AddStandardTeam,
            setup: (s, w) => SetElements(w, "core:idol", "core:xianxia")),
        new BatchStrategy("monster-pet-day", "怪兽养成 × 萌宠放全日档（新题材，大盘子）", ScenarioSetup.StandardPreweeks, ScenarioSetup.AddStandardTeam,
            setup: (s, w) => { SetElements(w, "core:monster_taming", "core:pet_animal"); w.SlotId = "daytime"; }),
        new BatchStrategy("mystery-court", "侦探推理 × 宫廷治国放深夜档（新题材，文戏）", ScenarioSetup.StandardPreweeks, ScenarioSetup.AddStandardTeam,
            setup: (s, w) => SetElements(w, "core:mystery", "core:court_intrigue")),
        new BatchStrategy("std-2020", "标准企划，2020 年开局（深夜档）", ScenarioSetup.StandardPreweeks, ScenarioSetup.AddStandardTeam) { StartYear = 2020 },
        new BatchStrategy("std-web-2020", "标准企划，2020 年开局，网络配信", ScenarioSetup.StandardPreweeks, ScenarioSetup.AddStandardTeam,
            setup: (s, w) => w.SlotId = "web") { StartYear = 2020 },

        // v0.23 宣传：同一支标准团队 + 2 人宣传部，按档次自动下宣传包（PV / 海报外包，没有作画部 / 画面部）。
        Promo("std-promo-none", "标准 + 宣传部，不宣传", ScenarioSetup.AddStandardTeam, PromoTier.None),
        Promo("std-promo-low", "标准 + 低档宣传（公告、杂志）", ScenarioSetup.AddStandardTeam, PromoTier.Low),
        Promo("std-promo-mid", "标准 + 中档宣传（+ 海报、PV、先行上映会）", ScenarioSetup.AddStandardTeam, PromoTier.Mid),
        Promo("std-promo-top", "标准 + 顶格宣传（+ 电视广告、联名）", ScenarioSetup.AddStandardTeam, PromoTier.Top),
        Promo("allstar-promo-mid", "全明星 + 中档宣传", AddAllStarTeam, PromoTier.Mid),
        Promo("allstar-promo-top", "全明星 + 顶格宣传", AddAllStarTeam, PromoTier.Top),
        Promo("allstar-day-top", "全明星（恐龙 × 乐队，全日档）+ 顶格宣传（破圈配方）", AddAllStarTeam, PromoTier.Top,
            (s, w) => { SetElements(w, "core:dinosaur", "core:band"); w.SlotId = "daytime"; }, ScenarioSetup.ThoughtfulSeason),
        // 诊断（v0.23 之后）：强团队能不能救烂企划 / 放错时段的题材。
        new BatchStrategy("allstar-careless", "全明星 + 随手企划", ScenarioSetup.StandardPreweeks, AddAllStarTeam,
            setup: (s, w) => SetElements(w, "core:isekai", "core:mecha", "core:jk"), season: ScenarioSetup.CarelessSeason),
        new BatchStrategy("allstar-dino-night", "全明星 + 恐龙 × 乐队放深夜档（放错时段）", ScenarioSetup.StandardPreweeks, AddAllStarTeam,
            setup: (s, w) => SetElements(w, "core:dinosaur", "core:band"), season: ScenarioSetup.ThoughtfulSeason),
        Promo("careless-promo-top", "随手企划 + 顶格宣传", ScenarioSetup.AddStandardTeam, PromoTier.Top,
            (s, w) => SetElements(w, "core:isekai", "core:mecha", "core:jk"), ScenarioSetup.CarelessSeason),
        Promo("thoughtful-day-top", "懂行（全日档）+ 中坚声优 + 顶格宣传", ScenarioSetup.AddStandardTeam, PromoTier.Top,
            (s, w) => { SetElements(w, "core:dinosaur", "core:band"); w.SlotId = "daytime"; ScenarioSetup.CastVoices(s, w, "mid", 1000); },
            ScenarioSetup.ThoughtfulSeason),
        Promo("std-promo-tv-night", "标准（深夜档）+ 中档 + 电视广告", ScenarioSetup.AddStandardTeam, PromoTier.MidTv),
        Promo("thoughtful-day-mid", "懂行（全日档）+ 中坚声优 + 中档宣传（不打电视广告，对照）", ScenarioSetup.AddStandardTeam, PromoTier.Mid,
            (s, w) => { SetElements(w, "core:dinosaur", "core:band"); w.SlotId = "daytime"; ScenarioSetup.CastVoices(s, w, "mid", 1000); },
            ScenarioSetup.ThoughtfulSeason),
        Promo("thoughtful-day-tv", "懂行（全日档）+ 中坚声优 + 中档 + 电视广告", ScenarioSetup.AddStandardTeam, PromoTier.MidTv,
            (s, w) => { SetElements(w, "core:dinosaur", "core:band"); w.SlotId = "daytime"; ScenarioSetup.CastVoices(s, w, "mid", 1000); },
            ScenarioSetup.ThoughtfulSeason),
        Promo("std-claim-match", "标准 + 中档宣传，定位「搞笑·百合」（对得上）", ScenarioSetup.AddStandardTeam, PromoTier.Mid,
            (s, w) => Claim(s, w, RelationIds.Yuri, MoodIds.Comedy)),
        Promo("std-claim-under", "标准 + 中档宣传，定位「治愈·无感情线」（骗，但声明的百合更吸引宅男）", ScenarioSetup.AddStandardTeam, PromoTier.Mid,
            (s, w) => Claim(s, w, RelationIds.Ensemble, MoodIds.Healing)),
        Promo("std-claim-lie", "标准 + 中档宣传，定位「沉重·后宫」（骗，而且宅男宅女都不吃这套）", ScenarioSetup.AddStandardTeam, PromoTier.Mid,
            (s, w) => Claim(s, w, RelationIds.Harem, MoodIds.Heavy)),

        // v0.15 外单：同上，空闲时自动接外单。
        new BatchStrategy("dept-ext", "std-dept + 空闲时自动接外单", ScenarioSetup.StandardPreweeks, ScenarioSetup.AddStandardTeam,
            setup: (s, w) => ScenarioSetup.ApplyStandardPackages(s, w, ScenarioSetup.AddStandardDepartments(s))) { AcceptOffers = true },

        // v0.40 质量部：标准团队 + 2 名中坚检查（读数 60），挂靠本作（修崩坏；覆盖率约 2～3 档，外包崩坏少判）。
        new BatchStrategy("std-quality", "标准团队 + 质量部 2 名检查（读数 60）挂靠本作", ScenarioSetup.StandardPreweeks, ScenarioSetup.AddStandardTeam,
            setup: (s, w) => ScenarioSetup.AddQualityDepartment(s, 2, 60, w.Id)),

        // v0.41 市场部 + 周边：标准团队 + 2 名中坚市场（读数 60），播到一半给人气第一的角色开一条谷子（参考价，量 = 锁定期预计销量）。
        new BatchStrategy("std-market", "标准团队 + 市场部 2 名市场（读数 60），播到一半开谷子线", ScenarioSetup.StandardPreweeks, ScenarioSetup.AddStandardTeam,
            setup: (s, w) => ScenarioSetup.AddMarketDepartment(s, 2, 60)) { Weekly = OpenGoodsOnAir },

        // v0.42 版权合作：标准团队，来什么签什么 / 只签大厂。利润只算到本作完结（之后的分成不计）。
        new BatchStrategy("std-collab", "标准团队，版权合作来什么签什么", ScenarioSetup.StandardPreweeks, ScenarioSetup.AddStandardTeam)
            { Weekly = (s, sim, w) => SignCollabs(s, sim, majorOnly: false) },
        new BatchStrategy("std-collab-major", "标准团队，版权合作只签大厂", ScenarioSetup.StandardPreweeks, ScenarioSetup.AddStandardTeam)
            { Weekly = (s, sim, w) => SignCollabs(s, sim, majorOnly: true) },

        // v0.24 人才市场与开局：中等工作室（8 人 + 2 人宣传部）、资金开局（1 亿，从市场招）。
        new BatchStrategy("mid-careful", "中等工作室 + 海外外包（作画 60%、画面 50%），懂行企划", ScenarioSetup.MidPreweeks, MidTeam,
            setup: ScenarioSetup.ApplyMidStudioOutsourcing, season: ScenarioSetup.ThoughtfulSeason),
        new BatchStrategy("mid-careless", "中等工作室 + 同样外包，随手企划", ScenarioSetup.MidPreweeks, MidTeam,
            setup: ScenarioSetup.ApplyMidStudioOutsourcing, season: ScenarioSetup.CarelessSeason),
        new BatchStrategy("mid-solo", "中等工作室，不外包（硬做）", ScenarioSetup.MidPreweeks, MidTeam, season: ScenarioSetup.ThoughtfulSeason),
        new BatchStrategy("rich-hire", "资金开局：从人才市场招满（名气 0，招不到大佬）+ 作画 40% 外包", ScenarioSetup.StandardPreweeks, RichTeam,
            setup: RichSetup, season: ScenarioSetup.ThoughtfulSeason) { Weekly = (s, sim, w) => AutoHire(s, sim, RichTarget, 3000), StartFunds = ScenarioSetup.RichFunds },

        // v0.25 制作规格：预算档（节约 / 精良 / 剧场级）、关键话加预算、24 话、大制作与缩水。
        new BatchStrategy("mid-frugal", "中等工作室 + 外包，懂行企划，全节约", ScenarioSetup.MidPreweeks, MidTeam,
            setup: (s, w) => { ScenarioSetup.ApplyMidStudioOutsourcing(s, w); Budget(s, w, "frugal"); }, season: ScenarioSetup.ThoughtfulSeason),
        new BatchStrategy("mid-premium-all", "中等工作室 + 外包，懂行企划，全精良（人手不变）", ScenarioSetup.MidPreweeks, MidTeam,
            setup: (s, w) => { ScenarioSetup.ApplyMidStudioOutsourcing(s, w); Budget(s, w, "premium"); }, season: ScenarioSetup.ThoughtfulSeason),
        new BatchStrategy("mid-budget-smart", "中等工作室 + 外包，懂行企划，全精良，前置多 2 周", ScenarioSetup.MidPreweeks + 2, MidTeam,
            setup: (s, w) => { ScenarioSetup.ApplyMidStudioOutsourcing(s, w); Budget(s, w, "premium"); }, season: ScenarioSetup.ThoughtfulSeason),
        new BatchStrategy("std-premium", "标准团队 19 人，全精良，前置 16 周", 16, ScenarioSetup.AddStandardTeam,
            setup: (s, w) => Budget(s, w, "premium")),
        new BatchStrategy("std-premium-key", "标准团队，全剧场级，前置 16 周", 16, ScenarioSetup.AddStandardTeam,
            setup: (s, w) => Budget(s, w, "theater")),
        new BatchStrategy("std-frugal", "标准团队，全节约", ScenarioSetup.StandardPreweeks, ScenarioSetup.AddStandardTeam,
            setup: (s, w) => Budget(s, w, "frugal")),
        new BatchStrategy("std-instant", "标准团队，泡面番（各工序三成）", ScenarioSetup.StandardPreweeks, ScenarioSetup.AddStandardTeam,
            setup: (s, w) => Budget(s, w, "instant")),
        // v0.31：低档该配小团队——小作坊 6 人不外包，做泡面 / 节约
        new BatchStrategy("tiny-instant", "小作坊 6 人不外包，泡面番", ScenarioSetup.TinyPreweeks, ScenarioSetup.AddTinyStudio,
            setup: (s, w) => Budget(s, w, "instant")),
        new BatchStrategy("tiny-frugal", "小作坊 6 人不外包，全节约", ScenarioSetup.TinyPreweeks, ScenarioSetup.AddTinyStudio,
            setup: (s, w) => Budget(s, w, "frugal")),
        new BatchStrategy("allstar-theater", "全明星 19 人，全剧场级，前置 16 周", 16, AddAllStarTeam,
            setup: (s, w) => Budget(s, w, "theater")),
        new BatchStrategy("std-24", "标准团队，24 话（两季度）通用模板", ScenarioSetup.StandardPreweeks, ScenarioSetup.AddStandardTeam,
            season: ScenarioSetup.LongSeason),
        new BatchStrategy("std-24-safe", "标准团队，24 话，前置 16 周", 16, ScenarioSetup.AddStandardTeam,
            season: ScenarioSetup.LongSeason),
        BigProduction("std-premium-promo", "标准 + 宣传部 + 低档宣传，全精良，前置 16 周（花的宣传费不够，不是大制作）", PromoTier.Low),
        BigProduction("std-big", "同上 + 中档宣传（挂上大制作）", PromoTier.Mid),
        BigProduction("std-big-rush", "大制作，前置 10 周（硬撑精良，强行交片会缩水）", PromoTier.Mid, preweeks: 10),

        // v0.26 出资方式：同一支团队、同一个企划，改成承包（制作费按市场价，授权 / 配信 / BD 周边归委员会）。
        Commissioned("std-cm", "标准团队承包（档次 0，无对赌），对照 std", ScenarioSetup.StandardPreweeks, ScenarioSetup.AddStandardTeam, 0),
        Commissioned("std-cm-kpi", "标准团队承包 + 对赌完结评价 ≥ 45（±10%）", ScenarioSetup.StandardPreweeks, ScenarioSetup.AddStandardTeam, 0, kpi: 45),
        Commissioned("std-safe-cm", "标准团队承包，前置 16 周，对照 std-safe", 16, ScenarioSetup.AddStandardTeam, 0),
        Commissioned("std-rush-cm", "标准团队承包，前置 6 周（赶不上就只拿一半），对照 std-rush", 6, ScenarioSetup.AddStandardTeam, 0),
        Commissioned("mid-cm", "中等工作室 + 外包承包（档次 0），对照 mid-careful", ScenarioSetup.MidPreweeks, MidTeam, 0,
            setup: ScenarioSetup.ApplyMidStudioOutsourcing, season: ScenarioSetup.ThoughtfulSeason),
        Commissioned("min-cm", "最小团队承包，前置 12 周，对照 min", 12, ScenarioSetup.AddMinimumTeam, 0),
        Commissioned("tiny-cm", "小作坊 + 海外外包承包，对照 tiny", ScenarioSetup.TinyPreweeks, ScenarioSetup.AddTinyStudio, 0,
            setup: ScenarioSetup.ApplyTinyStudioOutsourcing),
        Commissioned("allstar-cm", "全明星承包（档次 2），对照 allstar", ScenarioSetup.StandardPreweeks, AddAllStarTeam, 2),
    };

    /// <summary>v0.26：立项后（外包等 setup 之后）按公式签一张委托；kpi &gt; 0 = 加一条「完结评价 ≥ kpi」的对赌（±10%）。</summary>
    private static BatchStrategy Commissioned(string id, string name, int preweeks, Action<GameState> team, int grade,
        Action<GameState, AnimeWork>? setup = null, string[]? season = null, int kpi = 0)
    {
        return new BatchStrategy(id, name, preweeks, team, setup: (s, w) =>
        {
            setup?.Invoke(s, w);
            CommissionSystem.AttachSynthetic(s, w, grade, kpi > 0
                ? new[] { CommissionSystem.Kpi("work.evaluation", kpi, 100, 100) }
                : new CommissionClause[0]);
        }, season: season);
    }

    /// <summary>v0.31：整部作品定一个预算档（立项时，开工前）。</summary>
    private static void Budget(GameState state, AnimeWork work, string tier) => BudgetSystem.SetTier(state, work, tier);

    /// <summary>
    /// v0.25 大制作：标准团队 + 宣传部，全精良。v0.31 缩水改由「播出的话大崩坏或强行交片」触发，前置 10 周那档就是硬撑会缩水的对照。
    /// </summary>
    private static BatchStrategy BigProduction(string id, string name, PromoTier promo, int preweeks = 16)
    {
        return new BatchStrategy(id, name, preweeks, s => { ScenarioSetup.AddStandardTeam(s); ScenarioSetup.AddPromotionDepartment(s); },
            setup: (s, w) => Budget(s, w, "premium"))
        {
            Weekly = (s, sim, w) => AutoPromote(s, sim, w, TierPackages[promo]),
        };
    }

    /// <summary>中等工作室 + 2 人宣传部（与 NewGame 的中等开局相同）。</summary>
    private static void MidTeam(GameState state)
    {
        ScenarioSetup.AddMidStudio(state);
        ScenarioSetup.AddPromotionDepartment(state);
        TalentSystem.Refresh(state);
    }

    /// <summary>资金开局：开局就按目标编制从市场招人（第 0 周的那一批）。</summary>
    private static void RichTeam(GameState state)
    {
        ScenarioSetup.SetupRichStart(state);
        TalentSystem.Refresh(state);
    }

    private static void RichSetup(GameState state, AnimeWork work)
    {
        AutoHire(state, null, RichTarget, 3000);
        new SetOutsourcingCommand { WorkId = work.Id, ProcessId = "animation", OutsourcerId = "core:overseas", SharePermille = 400 }.Apply(state);
    }

    // ---- v0.24.1 连做 6 部：成长与培养室（中等工作室起步，懂行企划 + 外包） ----

    public static IReadOnlyList<BatchStrategy> GrowthStrategies { get; } = new[]
    {
        new BatchStrategy("grow-ojt", "中等工作室连做 6 部，只靠边干边学（不招人）", ScenarioSetup.MidPreweeks, MidTeam,
            setup: ScenarioSetup.ApplyMidStudioOutsourcing, season: ScenarioSetup.ThoughtfulSeason) { Works = 6 },
        // v0.27.4：培养室没有讲师了，按档次花钱买时间（学费 + 周数），一直练到天赋上限。
        new BatchStrategy("grow-room", "同上 + 培养室进阶班（建 300 万；招 4 名看着有灵气的新人动画师进去练；人手够了少外包）", ScenarioSetup.MidPreweeks, MidTeam,
            setup: OutsourceByHeadcount, season: ScenarioSetup.ThoughtfulSeason)
        {
            Works = 6, Weekly = (s, sim, w) => RoomWeekly(s, sim, w, "advanced"), BetweenWorks = (s, sim, i) => FillTrainingRoom(s, sim),
        },
        new BatchStrategy("grow-room-basic", "同上，但培养室只开基础班（学费最低、练得最慢）", ScenarioSetup.MidPreweeks, MidTeam,
            setup: OutsourceByHeadcount, season: ScenarioSetup.ThoughtfulSeason)
        {
            Works = 6, Weekly = (s, sim, w) => RoomWeekly(s, sim, w, "basic"), BetweenWorks = (s, sim, i) => FillTrainingRoom(s, sim),
        },
        new BatchStrategy("grow-room-master", "同上，但培养室开名师班（学费最贵、一期 16 周、练得最快）", ScenarioSetup.MidPreweeks, MidTeam,
            setup: OutsourceByHeadcount, season: ScenarioSetup.ThoughtfulSeason)
        {
            Works = 6, Weekly = (s, sim, w) => RoomWeekly(s, sim, w, "master"), BetweenWorks = (s, sim, i) => FillTrainingRoom(s, sim),
        },
        new BatchStrategy("grow-mix", "买人 + 基础班培养室（新卒进去练，现成的人直接上线）", ScenarioSetup.MidPreweeks, MidTeam,
            setup: OutsourceByHeadcount, season: ScenarioSetup.ThoughtfulSeason)
        {
            Works = 6, Weekly = (s, sim, w) => RoomWeekly(s, sim, w, "basic"),
            BetweenWorks = (s, sim, i) => { AutoHire(s, sim, BuyTarget(s), 1500); FillTrainingRoom(s, sim); },
        },
        new BatchStrategy("grow-buy", "同上，但每部之间用赚的钱买现成的骨干 / 中坚（原画 2、动画 1；人手够了少外包）", ScenarioSetup.MidPreweeks, MidTeam,
            setup: OutsourceByHeadcount, season: ScenarioSetup.ThoughtfulSeason)
        {
            Works = 6, BetweenWorks = (s, sim, i) => AutoHire(s, sim, BuyTarget(s), 1500),
        },
    };

    /// <summary>按一号团队的作画人数决定作画外包比例：中等工作室 4 人 = 60%，每多 1 人 −8%，最低 20%（画面外包照旧 50%）。</summary>
    private static void OutsourceByHeadcount(GameState state, AnimeWork work)
    {
        int animators = state.Employees.FindAll(e => e.TeamId == Team.StartingTeamId && (e.JobId == "key-animator" || e.JobId == "inbetweener")).Count;
        int share = Math.Max(200, 600 - Math.Max(0, animators - 4) * 60);
        new SetOutsourcingCommand { WorkId = work.Id, ProcessId = "animation", OutsourcerId = "core:overseas", SharePermille = share }.Apply(state);
        new SetOutsourcingCommand { WorkId = work.Id, ProcessId = "visual", OutsourcerId = "core:overseas", SharePermille = 500 }.Apply(state);
    }

    /// <summary>grow-buy：在现有编制上原画 +2、动画 +1。</summary>
    private static Dictionary<string, int> BuyTarget(GameState state)
    {
        int Count(string job) => state.Employees.FindAll(e => e.JobId == job && e.TeamId == Team.StartingTeamId).Count;
        return new Dictionary<string, int> { ["key-animator"] = Count("key-animator") + 2, ["inbetweener"] = Count("inbetweener") + 1 };
    }

    private const string TrainingRoomName = "培养室";

    /// <summary>grow-room*：第 0 周建培养室、定档次并招人；新卒季再招一批。</summary>
    private static void RoomWeekly(GameState state, Simulation sim, AnimeWork work, string tier)
    {
        Team? room = state.Teams.Find(t => GrowthSystem.IsTrainingRoom(state, t));
        if (room is null && state.WeekIndex == 0)
        {
            sim.ApplyCommand(new CreateDepartmentCommand { DepartmentTypeId = "training-room", TeamName = TrainingRoomName, RoomCapacity = 5 });
            room = state.Teams.Find(t => GrowthSystem.IsTrainingRoom(state, t));
            sim.ApplyCommand(new SetCourseTierCommand { TeamId = room!.Id, Tier = tier });
            FillTrainingRoom(state, sim);
            return;
        }

        // 新卒季（4 月第一周刷新后）再招一批。
        if (room is not null && GameClock.GetDate(state.WeekIndex, state.StartYear) is { Month: 4, WeekOfMonth: 1 })
        {
            FillTrainingRoom(state, sim);
        }
    }

    /// <summary>招新人动画师进培养室（看暗示和印象挑，不看隐藏的天赋上限）。</summary>
    private static void FillTrainingRoom(GameState state, Simulation sim)
    {
        Team? room = state.Teams.Find(t => GrowthSystem.IsTrainingRoom(state, t));
        if (room is null)
        {
            return;
        }

        int Promise(TalentCandidate c) => (c.Hint == "这孩子手感不一样" ? 300 : c.Hint == "学东西很快" ? 200 : c.Hint.Length == 0 ? 100 : 0) + c.ShownMax;
        var rookies = state.Candidates.FindAll(c => c.TierId == "rookie" && c.Employee.JobId == "inbetweener");
        rookies.Sort((a, b) => Promise(b) != Promise(a) ? Promise(b).CompareTo(Promise(a)) : a.Id.CompareTo(b.Id));
        foreach (TalentCandidate c in rookies)
        {
            if (state.CountMembers(room.Id) >= room.RoomCapacity - 1 || state.Funds < 2000 // 留一个座位（和旧口径人数一致，方便对比）
                || state.CountMembers(Team.StartingTeamId) + state.CountMembers(room.Id) >= state.GetTeam(Team.StartingTeamId)!.RoomCapacity
                || TalentSystem.ValidateHire(state, c.Id, room.Id, false) is not null)
            {
                continue;
            }

            sim.ApplyCommand(new HireCommand { CandidateId = c.Id, TeamId = room.Id });
        }

    }

    /// <summary>资金开局的目标编制（与老牌工作室 19 人同构）。</summary>
    private static Dictionary<string, int> RichTarget => new()
    {
        ["screenwriter"] = 1, ["director"] = 1, ["key-animator"] = 9, ["inbetweener"] = 4,
        ["artist"] = 1, ["compositor"] = 3,
    };

    /// <summary>
    /// 自动招聘（批量用）：按目标编制，每个缺口在市场上挑主技能最高、名气够（不加价）的候选人，资金不低于 reserve 万才招。
    /// </summary>
    public static void AutoHire(GameState state, Simulation? sim, Dictionary<string, int> target, long reserve)
    {
        foreach (KeyValuePair<string, int> slot in target)
        {
            int have = state.Employees.FindAll(e => e.JobId == slot.Key && e.TeamId == Team.StartingTeamId).Count;
            while (have < slot.Value)
            {
                TalentCandidate? best = null;
                bool bestPremium = false;
                string dim = TalentSystem.MainDimension(state, slot.Key);
                foreach (TalentCandidate c in state.Candidates)
                {
                    if (c.Employee.JobId != slot.Key)
                    {
                        continue;
                    }

                    // 名气差一档：钱多（premiumReserve 以上）就开 2 倍价钱破例。
                    bool premium = TalentSystem.ReputationGap(state, c) == 1;
                    if ((premium && state.Funds < reserve * 2) || TalentSystem.ValidateHire(state, c.Id, Team.StartingTeamId, premium) is not null)
                    {
                        continue;
                    }

                    if (best is null || c.Employee.Skills.Get(dim) > best.Employee.Skills.Get(dim))
                    {
                        best = c;
                        bestPremium = premium;
                    }
                }

                if (best is null || state.Funds - TalentSystem.SigningFee(state, best, bestPremium) < reserve)
                {
                    break;
                }

                var command = new HireCommand { CandidateId = best.Id, TeamId = Team.StartingTeamId, Premium = bestPremium };
                if (sim is null)
                {
                    command.Apply(state);
                }
                else
                {
                    sim.ApplyCommand(command);
                }

                have++;
            }
        }
    }

    // ---- v0.23 宣传做法 ----

    public enum PromoTier { None, Low, Mid, MidTv, Top }

    /// <summary>每档自动下的宣传包（按顺序尝试；做过的、正在做的跳过）。PV / 海报用外包（批量团队没有作画部 / 画面部）。</summary>
    private static readonly Dictionary<PromoTier, string[]> TierPackages = new()
    {
        [PromoTier.None] = new string[0],
        // v0.39：社交运营并入宣传战役（原来带 SNS 的中、顶档换成宣传战役；低档用不起，只剩杂志）；联名删掉（移到市场部）。
        [PromoTier.Low] = new[] { "promo-magazine" },
        [PromoTier.Mid] = new[] { "promo-magazine", "promo-campaign", "promo-kv-out", "promo-pv-out", "promo-preview" },
        [PromoTier.MidTv] = new[] { "promo-magazine", "promo-campaign", "promo-kv-out", "promo-pv-out", "promo-preview", "promo-tv-ad" },
        [PromoTier.Top] = new[] { "promo-magazine", "promo-campaign", "promo-kv-out", "promo-pv-out", "promo-preview", "promo-tv-ad", "promo-voice" },
    };

    private static BatchStrategy Promo(string id, string name, Action<GameState> team, PromoTier tier,
        Action<GameState, AnimeWork>? setup = null, string[]? season = null)
    {
        return new BatchStrategy(id, name, ScenarioSetup.StandardPreweeks, s => { team(s); ScenarioSetup.AddPromotionDepartment(s); }, setup: setup, season: season)
        {
            Weekly = (s, sim, w) => AutoPromote(s, sim, w, TierPackages[tier]),
        };
    }

    private static void Claim(GameState state, AnimeWork work, string relation, string mood) =>
        new SetPromotionPlanCommand { WorkId = work.Id, ClaimRelation = relation, ClaimMood = mood }.Apply(state);

    /// <summary>
    /// 批量用的宣传排期：公告马上发；宣传战役立项就开（v0.39）；其余开播前 ≤ 6 周才做（衰减少）。
    /// 能下就下（人手、时机、前置不满足就等下周）。
    /// </summary>
    /// <summary>生涯模拟也用（v0.27.5）：按档自动宣传。</summary>
    /// v0.29：新开局不送宣传部，生涯 bot 先自己建、招人（CareerManager.EnsurePromotionDepartment）。
    internal static void AutoPromote(GameState state, Simulation sim, AnimeWork work, PromoTier tier)
    {
        if (tier != PromoTier.None)
        {
            CareerManager.EnsurePromotionDepartment(state, sim);
        }

        AutoPromote(state, sim, work, TierPackages[tier]);
    }

    private static void AutoPromote(GameState state, Simulation sim, AnimeWork work, string[] packages)
    {
        Team? dept = state.Teams.Find(t => t.DepartmentTypeId == "core:promo-dept" || t.DepartmentTypeId == "promo-dept");
        if (dept is null || work.Evaluated)
        {
            return;
        }

        int weeksToAir = work.AirStartWeekIndex - state.WeekIndex;
        foreach (string id in packages)
        {
            PackageDef? p = state.Data.GetPackage(id);
            if (p is null || work.Promotion?.Records.Exists(r => r.PackageId == p.Id) == true
                || state.DepartmentJobs.Exists(j => j.WorkId == work.Id && j.PackageId == p.Id))
            {
                continue;
            }

            // v0.39 宣传战役做 8 周（1 人）、做完后 16 周持续：立项就开工（前置 10 周），另一个人做海报 / PV / 上映会。
            bool campaign = p.Promo == "campaign";
            if (!campaign && weeksToAir > 6)
            {
                continue;
            }

            if (DepartmentSystem.Validate(state, dept.Id, p.Id, work.Id, new int[0]) is null)
            {
                sim.ApplyCommand(new StartPackageCommand { TeamId = dept.Id, PackageId = p.Id, WorkId = work.Id });
            }
        }
    }

    private static void SetElements(AnimeWork work, params string[] ids)
    {
        work.ElementIds.Clear();
        work.ElementIds.AddRange(ids);
    }

    /// <summary>随机企划用的话型卡池（不含总集篇）。</summary>
    private static readonly string[] CardPool =
    {
        EpisodeTypeIds.Intro, EpisodeTypeIds.Daily, EpisodeTypeIds.Event, EpisodeTypeIds.Character, EpisodeTypeIds.Relationship,
        EpisodeTypeIds.Turning, EpisodeTypeIds.Climax, EpisodeTypeIds.Finale, EpisodeTypeIds.Swimsuit, EpisodeTypeIds.Concert,
    };

    /// <summary>按种子抽 12 张话型卡（独立的工具随机流，不碰模拟的三条流）。</summary>
    private static string[] RandomSeason(ulong seed)
    {
        var rng = new Common.Rng(seed, 9001);
        var season = new string[ScenarioSetup.DefaultSeason.Length];
        for (int i = 0; i < season.Length; i++)
        {
            season[i] = CardPool[rng.Next(CardPool.Length)];
        }

        return season;
    }

    /// <summary>按存档种子随机选 1～3 个不重复题材（第一个为主题材）。</summary>
    private static void RandomElements(GameState state, AnimeWork work)
    {
        var rng = new Common.Rng(state.WorldSeed, 9002);
        var pool = new List<string>();
        foreach (ElementDef e in state.Data.Elements)
        {
            pool.Add(e.Id);
        }

        int count = 1 + rng.Next(3);
        work.ElementIds.Clear();
        for (int i = 0; i < count && pool.Count > 0; i++)
        {
            int k = rng.Next(pool.Count);
            work.ElementIds.Add(pool[k]);
            pool.RemoveAt(k);
        }
    }

    /// <summary>std-market：本作播到一半（角色人气起来了）给人气第一的角色开一条谷子线，按参考价、量 = 锁定期预计销量。</summary>
    private static void OpenGoodsOnAir(GameState state, Simulation sim, AnimeWork work)
    {
        MerchKindDef? goods = state.Data.GetMerchKind("goods");
        int regular = work.Episodes.FindAll(e => e.EpisodeNo > 0).Count;
        int aired = work.Episodes.FindAll(e => e.EpisodeNo > 0 && e.DeliveryStatus == DeliveryStatus.Aired).Count;
        if (goods is null || aired * 2 < regular || state.MerchLines.Exists(l => l.IpId == work.IpId))
        {
            return;
        }

        List<Character> ranked = PopularitySystem.RankCast(state, work);
        if (ranked.Count == 0)
        {
            return;
        }

        var cmd = new OpenMerchLineCommand { IpId = work.IpId, Kind = goods.Id, Target = MerchTargets.Character, CharacterIds = new[] { ranked[0].Id }, Price = MerchSystem.ReferencePrice(state, goods) };
        int quantity = Math.Max(1, MerchSystem.ForecastUnits(state, cmd.Draft(), state.Data.Balance.Merch.MaxQuantity));
        cmd.Quantity = quantity;
        if (MerchSystem.ValidateOpen(state, cmd.Draft(), quantity) is null)
        {
            sim.ApplyCommand(cmd);
        }
    }

    /// <summary>std-collab：挂着的邀约能签就签（majorOnly = 只签大厂）。</summary>
    private static void SignCollabs(GameState state, Simulation sim, bool majorOnly)
    {
        foreach (CollabDeal offer in new List<CollabDeal>(state.CollabOffers))
        {
            if ((!majorOnly || offer.Tier == "major") && CollabSystem.ValidateAccept(state, offer.Id) is null)
            {
                sim.ApplyCommand(new AcceptCollabOfferCommand { OfferId = offer.Id });
            }
        }
    }

    public static BatchRun Run(GameData data, BatchStrategy strategy, ulong seed)
    {
        var state = new GameState(strategy.StartYear, seed, data);
        if (strategy.StartFunds is long funds)
        {
            state.Funds = funds;
        }

        long startFunds = state.Funds;
        strategy.Team(state);
        AnimeWork work = ScenarioSetup.CreateSeason(state, "批量", ScenarioSetup.EraPreweeks(state, strategy.Preweeks), strategy.SeasonFor?.Invoke(seed) ?? strategy.Season);
        strategy.Setup?.Invoke(state, work);
        if (strategy.Overtime)
        {
            foreach (Employee e in state.Employees)
            {
                e.IsOvertime = true;
            }
        }

        var sim = new Simulation(state);
        int drops = 0;
        long external = 0;
        var evaluations = new List<int>();
        for (int index = 0; index < Math.Max(1, strategy.Works); index++)
        {
        if (index > 0)
        {
            // v0.24.1 连做：上一部完结后立刻立下一部（同样的前置、同样的构成），中间调用 BetweenWorks（招人、培养）。
            strategy.BetweenWorks?.Invoke(state, sim, index);
            work = ScenarioSetup.CreateSeason(state, $"批量{index + 1}", state.WeekIndex + ScenarioSetup.EraPreweeks(state, strategy.Preweeks), strategy.SeasonFor?.Invoke(seed) ?? strategy.Season);
            strategy.Setup?.Invoke(state, work);
        }

        for (int i = 0; i < MaxWeeks && !work.Evaluated && !state.Bankrupt; i++) // v0.29：破产就停
        {
            strategy.Weekly?.Invoke(state, sim, work);
            sim.AdvanceWeek();
            foreach (Common.GameEvent e in state.PendingEvents)
            {
                if (e is ExternalContractCompletedEvent done)
                {
                    external += done.Paid;
                }
                else if (e is ContractCompletedEvent contract)
                {
                    external += contract.Pay; // v0.24 制作班外单
                }
            }

            state.PendingEvents.Clear();
            if (strategy.AcceptOffers)
            {
                // 自动接单策略：人手够就接（按邀约 Id 顺序）。
                foreach (ExternalOffer offer in new List<ExternalOffer>(state.ExternalOffers))
                {
                    if (DepartmentSystem.Validate(state, offer) is null)
                    {
                        sim.ApplyCommand(new AcceptOfferCommand { OfferId = offer.Id });
                    }
                }
            }
            while (state.PendingDecisions.Count > 0)
            {
                drops++;
                sim.ApplyCommand(new ResolveDeadlineCommand { DecisionId = state.PendingDecisions[0].Id, Option = strategy.Drop });
            }
        }

        evaluations.Add(work.Evaluation);
        }

        var run = new BatchRun
        {
            StrategyId = strategy.Id,
            Seed = seed,
            Headcount = state.Employees.Count,
            Evaluation = work.Evaluation,
            Cost = work.Cost,
            // v0.15：利润按工作室算——资金变化 + 尚未到账的完结收益。包括签约金、部门工资、外单收入这些不属于作品的收支。
            // v0.24.1 连做：加上所有作品还没到账的完结收益（不能只算最后一部，前作的分期可能还没收完）。
            Profit = state.Funds - startFunds + UnpaidCompletion(state),
            ExternalIncome = external,
            Evaluations = evaluations,
            TopSkill = TopSkillOf(state),
            OverPotential = state.Employees.FindAll(OverPotential).Count,
            Drops = drops,
            Weeks = state.WeekIndex,
            Incidents = state.IncidentLog.Count + state.PendingIncidents.Count,
            Completed = work.Evaluated,
            PremiereViewers = work.PremiereViewers,
            FinalViewers = work.Viewers,
            License = work.LicenseRevenue,
            Streaming = work.StreamingRevenue,
            Aftermarket = work.AftermarketRevenue,
            Work = work,
        };
        foreach (Episode e in work.Episodes)
        {
            if (e.EpisodeNo <= 0)
            {
                continue;
            }

            run.Forced += e.ForcedDelivery && !e.Unfinished ? 1 : 0;
            run.Unfinished += e.Unfinished ? 1 : 0;
            run.Breakdowns += e.MajorBreakdown ? 1 : 0;
            run.BreakdownSpots += e.BreakdownCount;
            run.RegularEpisodes++;
        }

        return run;
    }

    internal static long UnpaidCompletion(GameState state)
    {
        long sum = 0;
        foreach (AnimeWork w in state.Works)
        {
            sum += w.CompletionRevenueTotal - w.CompletionRevenuePaid;
        }

        return sum;
    }

    private static int TopSkillOf(GameState state)
    {
        int top = 0;
        foreach (Employee e in state.Employees)
        {
            top = Math.Max(top, e.Skills.Top());
        }

        return top;
    }

    /// <summary>有没有哪一维技能超过天赋上限（成长的硬约束，任何时候都必须为 false）。</summary>
    public static bool OverPotential(Employee e)
    {
        foreach (string dim in Dimensions.AllEight)
        {
            if (e.Skills.Get(dim) > e.Potential.Get(dim))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>种子 1..count。</summary>
    public static List<BatchRun> RunAll(GameData data, int seeds, IReadOnlyList<BatchStrategy>? strategies = null)
    {
        var runs = new List<BatchRun>();
        foreach (BatchStrategy strategy in strategies ?? Strategies)
        {
            for (ulong seed = 1; seed <= (ulong)seeds; seed++)
            {
                runs.Add(Run(data, strategy, seed));
            }
        }

        return runs;
    }

    /// <summary>
    /// 优势关系：a 在同一种子下「评价不低于 b 且利润不低于 b，且至少一项严格更高」的种子比例（千分比）。
    /// ≥ 900‰ 视为 a 压倒 b。
    /// </summary>
    public static int DominancePermille(List<BatchRun> runs, string a, string b)
    {
        int total = 0;
        int wins = 0;
        foreach (BatchRun ra in runs)
        {
            if (ra.StrategyId != a)
            {
                continue;
            }

            BatchRun? rb = runs.Find(r => r.StrategyId == b && r.Seed == ra.Seed);
            if (rb is null)
            {
                continue;
            }

            total++;
            bool notWorse = ra.Evaluation >= rb.Evaluation && ra.Profit >= rb.Profit;
            bool better = ra.Evaluation > rb.Evaluation || ra.Profit > rb.Profit;
            wins += notWorse && better ? 1 : 0;
        }

        return total == 0 ? 0 : wins * 1000 / total;
    }

    /// <summary>大团队：标准团队 + 6 名原画（房间扩到 30，房租随之增加）。</summary>
    /// <summary>真实技法 8 栏：倒叙、ED 卡点、Q 版、水彩（定分）+ 单元剧、出崎、全篇黑白、古典乐（修正）。要声明在 SellingPointStrategies 之前（静态字段按顺序初始化）。</summary>
    public static readonly string[] EightTechniques =
        { "flashback-open", "ed-drop", "chibi-switch", "watercolor-bg", "episodic-arc", "dezaki", "monochrome", "classical-contrast" };

    /// <summary>
    /// v0.36 看点对照（`batch --selling`，不进主批量）：弱队 / 标准队 / 全明星（前置 16 周）× 五维中档定分 / 五维中档修正 / 真实技法 8 栏。
    /// 用来看交叉点：定分利好弱作品、修正利好强作品（看点设计.md §三），交叉点应在标准队附近。
    /// </summary>
    public static IReadOnlyList<BatchStrategy> SellingPointStrategies { get; } = new[]
    {
        new BatchStrategy("sp-weak", "弱队（标准编制、技能 −15）", ScenarioSetup.StandardPreweeks, AddWeakTeam),
        new BatchStrategy("sp-weak-flat", "弱队 + 五维中档定分", ScenarioSetup.StandardPreweeks, AddWeakTeam, setup: (s, w) => MediumBonuses(s, w, flat: true)),
        new BatchStrategy("sp-weak-pct", "弱队 + 五维中档修正", ScenarioSetup.StandardPreweeks, AddWeakTeam, setup: (s, w) => MediumBonuses(s, w, flat: false)),
        new BatchStrategy("sp-std", "标准队", ScenarioSetup.StandardPreweeks, ScenarioSetup.AddStandardTeam),
        new BatchStrategy("sp-std-flat", "标准队 + 五维中档定分", ScenarioSetup.StandardPreweeks, ScenarioSetup.AddStandardTeam, setup: (s, w) => MediumBonuses(s, w, flat: true)),
        new BatchStrategy("sp-std-pct", "标准队 + 五维中档修正", ScenarioSetup.StandardPreweeks, ScenarioSetup.AddStandardTeam, setup: (s, w) => MediumBonuses(s, w, flat: false)),
        new BatchStrategy("sp-std-8", "标准队 + 真实技法 8 栏（定分 4 + 修正 4）", ScenarioSetup.StandardPreweeks, ScenarioSetup.AddStandardTeam,
            setup: (s, w) => SellingPointSystem.Apply(s, w, Array.Empty<string>(), EightTechniques)),
        new BatchStrategy("sp-all", "全明星，前置 16 周", 16, AddAllStarTeam),
        new BatchStrategy("sp-all-flat", "全明星 + 五维中档定分", 16, AddAllStarTeam, setup: (s, w) => MediumBonuses(s, w, flat: true)),
        new BatchStrategy("sp-all-pct", "全明星 + 五维中档修正", 16, AddAllStarTeam, setup: (s, w) => MediumBonuses(s, w, flat: false)),
    };

    /// <summary>
    /// v0.37 机制组对照（`batch --mechanism`，不进主批量）：标准队 × 每个机制技法（摆得对的季 / 摆错的季）。
    /// 用来看有没有稳赚不赔的机制：摆对了该赚、摆错了该亏。季构成在默认季上改几话。
    /// </summary>
    public static IReadOnlyList<BatchStrategy> MechanismStrategies { get; } = new[]
    {
        new BatchStrategy("mech-std", "标准队（基线）", ScenarioSetup.StandardPreweeks, ScenarioSetup.AddStandardTeam),
        Mechanism("mech-twist", "第三集反转（前两话平静）", MechanismSeason((3, EpisodeTypeIds.Twist)), "episode3-twist"),
        Mechanism("mech-twist-bad", "第三集反转（第 1 话就是高潮）", MechanismSeason((1, EpisodeTypeIds.Climax), (3, EpisodeTypeIds.Twist)), "episode3-twist"),
        Mechanism("mech-stream", "意识流结局（前面有高潮）", MechanismSeason((12, EpisodeTypeIds.StreamFinale)), "stream-ending"),
        Mechanism("mech-stream-bad", "意识流结局（全片没高潮）", MechanismSeason((10, EpisodeTypeIds.Event), (12, EpisodeTypeIds.StreamFinale)), "stream-ending"),
        Mechanism("mech-op", "OP 回收", MechanismSeason((12, EpisodeTypeIds.OpFinale)), "op-callback"),
        // 换掉的都是日常 / 事件 / 泳装回（不动角色回、转折回，免得撞软规则把差距算到机制头上）。
        Mechanism("mech-loop", "时间循环（第 2、5 话循环 + 第 7 话破局）", MechanismSeason((2, EpisodeTypeIds.Loop), (5, EpisodeTypeIds.Loop), (7, EpisodeTypeIds.LoopBreak)), "time-loop"),
        Mechanism("mech-loop-unbroken", "时间循环（不破局 = 烂尾）", MechanismSeason((2, EpisodeTypeIds.Loop), (5, EpisodeTypeIds.Loop)), "time-loop"),
        Mechanism("mech-reveal", "不可靠叙述者（第 9 话揭穿）", MechanismSeason((9, EpisodeTypeIds.Reveal)), "unreliable-narrator"),
        Mechanism("mech-payoff", "伏笔回收（第 2 话事件 + 第 9 话回收）", MechanismSeason((2, EpisodeTypeIds.Event), (9, EpisodeTypeIds.Payoff)), "foreshadow-payoff"),
        Mechanism("mech-repeat", "恶意重复（第 5、6 话）", MechanismSeason((5, EpisodeTypeIds.Repeat), (6, EpisodeTypeIds.Repeat)), "malicious-repeat"),
        Mechanism("mech-homage", "戏仿致敬（挨着高潮）", MechanismSeason((9, EpisodeTypeIds.Homage)), "parody"),
        Mechanism("mech-meta", "打破第四面墙（挨着日常）", MechanismSeason((3, EpisodeTypeIds.Meta)), "fourth-wall"),
        Mechanism("mech-solo", "一人原画", MechanismSeason(), "solo-key-animator"),
        Mechanism("mech-sponsor", "赞助商植入", MechanismSeason(), "sponsor-placement"),
        Mechanism("mech-trace", "抄袭描摹", MechanismSeason(), "trace-plagiarism"),
        Mechanism("mech-ed", "ED 舞蹈", MechanismSeason(), "ed-dance"),
        // 终话的卡负担高（OP 回收 4、意识流 3）：前置放宽到 16 周再比一次，看排期够时机制本身赚不赚。
        new BatchStrategy("mech-std16", "标准队，前置 16 周（基线 2）", 16, ScenarioSetup.AddStandardTeam),
        Mechanism("mech-op16", "OP 回收，前置 16 周", MechanismSeason((12, EpisodeTypeIds.OpFinale)), "op-callback", 16),
        Mechanism("mech-stream16", "意识流结局，前置 16 周", MechanismSeason((12, EpisodeTypeIds.StreamFinale)), "stream-ending", 16),
    };

    private static BatchStrategy Mechanism(string id, string name, string[] season, string technique, int preweeks = ScenarioSetup.StandardPreweeks) =>
        new(id, name, preweeks, ScenarioSetup.AddStandardTeam,
            setup: (s, w) =>
            {
                SellingPointSystem.Apply(s, w, Array.Empty<string>(), new[] { technique });
                MechanismSystem.Apply(s, w);
            },
            season: season);

    private static string[] MechanismSeason(params (int No, string Type)[] at)
    {
        string[] types = (string[])ScenarioSetup.DefaultSeason.Clone();
        foreach ((int no, string type) in at)
        {
            types[no - 1] = type;
        }

        return types;
    }

    /// <summary>五维各加一条中档定分（或中档修正），不经技法、不付钱：只看形态本身。</summary>
    private static void MediumBonuses(GameState state, AnimeWork work, bool flat)
    {
        SellingPointBalanceDef b = state.Data.Balance.SellingPoints;
        foreach (string d in Dimensions.All)
        {
            work.DimensionBonuses.Add(flat
                ? new DimensionBonus { Source = "batch:flat", Dimension = d, Tenths = b.FlatTenths[d] }
                : new DimensionBonus { Source = "batch:pct", Dimension = d, Permille = b.PercentPermille[d] });
        }
    }

    /// <summary>弱队：标准团队编制，每项技能 −15（最低 1）。</summary>
    public static void AddWeakTeam(GameState state)
    {
        ScenarioSetup.AddStandardTeam(state);
        foreach (Employee e in state.Employees)
        {
            foreach (string dimension in Dimensions.All)
            {
                if (e.Skills.Get(dimension) > 0)
                {
                    e.Skills.Set(dimension, Math.Max(1, e.Skills.Get(dimension) - 15));
                }
            }
        }
    }

    public static void AddBigTeam(GameState state)
    {
        state.Teams[0].RoomCapacity = 30;
        ScenarioSetup.AddStandardTeam(state);
        for (int i = 0; i < 6; i++)
        {
            state.AddEmployee(ScenarioSetup.CreateEmployee(state, 100 + i, $"原画{i + 1}", "key-animator"));
        }
    }

    /// <summary>全明星：标准团队编制，所有技能 85（工资按技能溢价约 2 倍）。</summary>
    public static void AddAllStarTeam(GameState state)
    {
        var shadow = new GameState(2003, 1UL, state.Data);
        ScenarioSetup.AddStandardTeam(shadow);
        foreach (Employee template in shadow.Employees)
        {
            Employee e = ScenarioSetup.CreateEmployee(state, template.Id, template.Name, template.JobId);
            foreach (string dimension in Dimensions.All)
            {
                if (e.Skills.Get(dimension) > 0)
                {
                    e.Skills.Set(dimension, 85);
                }
            }

            state.AddEmployee(e);
        }
    }
}
