using System;
using System.Collections.Generic;
using System.Linq;
using AnimeStudio.Core.Data;
using AnimeStudio.Core.Model;
using AnimeStudio.Core.Rules;

namespace AnimeStudio.Core.Sim;

/// <summary>生涯模拟里每一部怎么出资（v0.27 大测试）。</summary>
public enum FundingPolicy
{
    /// <summary>只自主出资（对照组）。</summary>
    Self,

    /// <summary>只从公告板接单；等不到能接的单子（MaxWaitWeeks 周）才自己出资。</summary>
    Board,

    /// <summary>手头紧（资金 &lt; CashFloor）就从公告板接单，宽裕了就自主出资。</summary>
    Mixed,
}

/// <summary>生涯模拟的一种「玩家」：团队 + 出资策略 + 挑单口味。</summary>
public sealed class CareerStrategy
{
    public CareerStrategy(string id, string name, Action<GameState> team, FundingPolicy policy)
    {
        Id = id;
        Name = name;
        Team = team;
        Policy = policy;
    }

    public string Id { get; }

    public string Name { get; }

    public Action<GameState> Team { get; }

    public FundingPolicy Policy { get; }

    /// <summary>连做几部。</summary>
    /// <summary>开局记下起始资金之后执行的一次性投资（v0.27：建录音棚），花的钱算进全程利润。</summary>
    public Action<GameState>? Opening { get; set; }

    public int Works { get; set; } = 6;

    public int StartYear { get; set; } = 2003;

    /// <summary>定档前置（周）；承包时取它和委托书「最晚开播」中更早的一个。</summary>
    public int Preweeks { get; set; } = ScenarioSetup.StandardPreweeks;

    /// <summary>承包时前置少于这么多周就不接（来不及做）。</summary>
    public int MinPreweeks { get; set; } = 8;

    /// <summary>Board / Mixed：最多等几周公告板换单，等不到就自主出资。</summary>
    public int MaxWaitWeeks { get; set; } = 13;

    /// <summary>不接带对赌的单子。</summary>
    public bool AvoidKpi { get; set; }

    /// <summary>不接要求精良档以上的单子。</summary>
    public bool AvoidPremium { get; set; }

    /// <summary>Mixed：资金低于这个数（万）才接单。</summary>
    public long CashFloor { get; set; } = 3000;

    /// <summary>立项后的额外设置（外包等），两种出资方式都调用。</summary>
    public Action<GameState, AnimeWork>? Setup { get; set; }

    /// <summary>会带人：事件不按默认，选「士气 + 忠诚」效果合计最高的选项（平手取默认）。看士气能不能靠玩家维持。</summary>
    public bool CareStaff { get; set; }

    /// <summary>&gt; 0：自主出资时做上一部自制的续作，一个 IP 最多做这么多季，满了换新企划（0 = 每部都是新原创）。</summary>
    public int SequelLimit { get; set; }

    /// <summary>有部门时：空闲就接外单（v0.27 试玩反馈 F4，测部门长期能否回本）。</summary>
    public bool AcceptOffers { get; set; }

    /// <summary>设了就按玩家真实开局建档（NewGame.Create：开局星数、宣传部、第 0 周人才市场 / 公告板），Team 不再调用。</summary>
    public StartType? Start { get; set; }

    /// <summary>v0.27.2：开局擅长题材（Start 设了才用）。</summary>
    public string? Specialty { get; set; }

    /// <summary>v0.27.2：自制原创的主题材按这个列表轮换（副题材仍是恐龙）；为空 = 一直 JK × 恐龙。</summary>
    public string[]? RotateGenres { get; set; }

    /// <summary>v0.27.2：自制原创的主题材追本年显性潮流（副题材恐龙）。</summary>
    public bool ChaseFashion { get; set; }

    // ---- v0.27.5 自然经济的测试做法 ----

    /// <summary>自制原创的企划（题材、演员、季构成、时段、预算档），设了就不用默认的 JK × 恐龙。index = 第几部。</summary>
    public Func<GameState, int, CreateWorkCommand>? Plan { get; set; }

    /// <summary>每周推进前调用（自动宣传等）。</summary>
    public Action<GameState, Simulation, AnimeWork>? Weekly { get; set; }

    /// <summary>声优档次与出价‰（默认中坚 × 1000）。</summary>
    public string VoiceTier { get; set; } = "mid";

    public int VoiceOffer { get; set; } = 1000;

    /// <summary>&gt; 0：多班并行——招第二个制作班（编制同开局），两个班各自连着做，前置改成这么多周（贪心排期）。</summary>
    public int ParallelPreweeks { get; set; }

    // ---- v0.27.6 接力排期与会经营 ----

    /// <summary>接力排期：上一部正片全部做完（交片 / 工序完工）就立下一部，不等它播完、评完（只做自主出资）。</summary>
    public bool Relay { get; set; }

    /// <summary>每周推进前调用一次（招人、换人、培养室、扩建，见 CareerManager）。</summary>
    public Action<GameState, Simulation>? Manage { get; set; }
}

/// <summary>生涯里的一部作品。</summary>
public sealed class CareerWork
{
    public string Title { get; set; } = string.Empty;

    /// <summary>是不是承包。</summary>
    public bool Commissioned { get; set; }

    public string ClientId { get; set; } = string.Empty;

    public int Grade { get; set; }

    public long Fee { get; set; }

    /// <summary>委托方带原作（改编）。</summary>
    public bool Adaptation { get; set; }

    /// <summary>委托书要求精良档以上。</summary>
    public bool Premium { get; set; }

    public int Episodes { get; set; }

    public int Evaluation { get; set; }

    /// <summary>这一部从立项到完结（含等单的周）的资金变化 + 未到账完结收益变化。</summary>
    public long Profit { get; set; }

    /// <summary>这部作品记账的成本 / 收入（含待回款）——拆账用：利润是收入不够还是成本太高。</summary>
    public long WorkCost { get; set; }

    public long WorkRevenue { get; set; }

    public int AirYear { get; set; }

    public int KpiMet { get; set; }

    public int KpiFailed { get; set; }

    public int BonusMet { get; set; }

    public int BonusFailed { get; set; }

    /// <summary>没达到交付底线（v0.27）。</summary>
    public bool FloorFailed { get; set; }

    /// <summary>条款净额（万）。</summary>
    public long ClauseNet { get; set; }

    public int Forced { get; set; }

    public int Unfinished { get; set; }

    /// <summary>立项前等单的周数。</summary>
    public int WaitWeeks { get; set; }

    /// <summary>完结时的外单信誉 / 名气。</summary>
    public int Standing { get; set; }

    public int Reputation { get; set; }

    /// <summary>这一部前后外单信誉的变化。</summary>
    public int StandingDelta { get; set; }

    // ---- 诊断（长期曲线用）：完结时的团队与这一部的市场表现 ----

    public long PremiereViewers { get; set; }

    public long PeakViewers { get; set; }

    /// <summary>开播期待‰与各因子（诊断用：「novelty-40 rival-12 fashion+80」）。</summary>
    public int Hype { get; set; }

    public string HypeNote { get; set; } = string.Empty;

    /// <summary>完结时的饱和放大‰（v0.27.2）。</summary>
    public int Spread { get; set; }

    /// <summary>v0.27.5 收入拆账（万）：授权 / 配信（含长尾）/ BD 周边（不含角色）/ 角色（人气 + 周边）；福利度‰；星级进度点。</summary>
    public long LicenseRevenue { get; set; }

    public long StreamingRevenue { get; set; }

    public long DiscRevenue { get; set; }

    /// <summary>v0.41 周边收入（底本是这部 / 开线时这部是 IP 最新作的商品线，万）。生涯 bot 不开研究，一般为 0。</summary>
    public long MerchRevenue { get; set; }

    public int Service { get; set; }

    public string SlotId { get; set; } = string.Empty;

    /// <summary>第几季（1 = 原创 / 第一季）；作品整体修正层的因子（诊断续作：「expectation-gap-40 sequel-letdown-30」）。</summary>
    public int SeasonNo { get; set; }

    public string WorkNote { get; set; } = string.Empty;

    /// <summary>首话的口碑因子（诊断续作首话落差）。</summary>
    public string PremiereWomNote { get; set; } = string.Empty;

    /// <summary>主题材、立项周、开播周、开播时的显性潮流（诊断：追潮流有没有追上）。</summary>
    public string MainElement { get; set; } = string.Empty;

    public int GreenlitWeek { get; set; }

    public int AirWeek { get; set; }

    public string FashionAtAir { get; set; } = string.Empty;

    public string FashionAtGreenlight { get; set; } = string.Empty;

    /// <summary>诊断：作品 Id；同季首话观众名次（1 = 第一）、同季对手最高评价、同季对手首话最多的人数。</summary>
    public int WorkId { get; set; }

    public int SeasonRank { get; set; }

    public int SeasonRivalBest { get; set; }

    public long SeasonRivalTopViewers { get; set; }

    /// <summary>v0.27.11 口径诊断：同题材 / 时段 / 评价 / 播出季的对手作品按 RivalSystem.Viewers 会有多少观众（和本社平均观众比）。</summary>
    public long TwinViewers { get; set; }

    /// <summary>本社这部的平均每话观众（季度榜口径）。</summary>
    public long AverageViewers { get; set; }

    /// <summary>v0.27.6 接力 / 并行：正片全部做完的周（0 = 没记）。制作周数 = 这个 − 立项周。</summary>
    public int ProducedWeek { get; set; }

    public long Cost { get; set; }

    public int Headcount { get; set; }

    /// <summary>员工最高单项技能的平均值。</summary>
    public int AvgTopSkill { get; set; }

    /// <summary>完结时全员周薪合计（万）。</summary>
    public long WeeklyWages { get; set; }

    public int AvgMorale { get; set; }

    public int Year { get; set; }
}

/// <summary>一局生涯（一个种子 × 一种策略）。</summary>
public sealed class CareerRun
{
    public string StrategyId { get; set; } = string.Empty;

    public ulong Seed { get; set; }

    public List<CareerWork> Works { get; set; } = new();

    public long Profit { get; set; }

    /// <summary>全程最低资金（万）——承包的意义之一是现金流。</summary>
    public long MinFunds { get; set; }

    public int Weeks { get; set; }

    public int FinalReputation { get; set; }

    public int FinalStanding { get; set; }

    /// <summary>看过的委托书张数、接不了的原因（每张只记第一次看到时的原因）。</summary>
    public int OffersSeen { get; set; }

    public Dictionary<string, int> Rejections { get; set; } = new();

    /// <summary>v0.27 工作室评级：最终星数、升到第 n 星的周（下标 = 星数；没升到 = 0）。</summary>
    public int FinalStars { get; set; }

    public int[] StarWeeks { get; set; } = new int[7];

    /// <summary>Board 策略等不到单、退回自主出资的次数。</summary>
    public int Fallbacks { get; set; }

    /// <summary>诊断：全程结算出的霸权（本社 / 对手），以及本社霸权作品的作品 Id。</summary>
    public int PlayerHegemons { get; set; }

    public int RivalHegemons { get; set; }

    public List<int> HegemonWorkIds { get; set; } = new();

    /// <summary>本社第一次霸权评出的周（0 = 没有）。</summary>
    public int FirstHegemonWeek { get; set; }

    /// <summary>v0.29：破产的周（0 = 没破产）。</summary>
    public int BankruptWeek { get; set; }

    [Newtonsoft.Json.JsonIgnore]
    public int LastHegemonSeason { get; set; } = -1;

    /// <summary>
    /// v0.27.10 季度榜诊断：结算了几季、各结果几季（hegemon / weak = 第一没过门槛 / gap = 被隔季挡住 / few），
    /// 高手如云 = 过门槛的有 2 部以上；每年霸权数（第 n 年）；本社上榜次数和拿到的点数。
    /// </summary>
    public Dictionary<string, int> ChartVerdicts { get; set; } = new();

    public int CrowdedSeasons { get; set; }

    public List<int> HegemonsByYear { get; set; } = new();

    public int PlayerTopTen { get; set; }

    public int ChartPoints { get; set; }

    [Newtonsoft.Json.JsonIgnore]
    public int LastChartSeason { get; set; } = -1;

    /// <summary>v0.27.14 诊断：星级进度点按来源累计（评价 / 榜单 / 霸权 / 承包 / IP / 外单），看升星靠什么。</summary>
    public Dictionary<string, int> StarSources { get; set; } = new();

    /// <summary>v0.28 事件诊断：每 13 周的事件数、各事件次数、风味事件数、最后全员平均士气。</summary>
    public List<int> IncidentsPerSeason { get; set; } = new();

    public Dictionary<string, int> IncidentCounts { get; set; } = new();

    public int FlavorIncidents { get; set; }

    public int FinalMorale { get; set; }

    [Newtonsoft.Json.JsonIgnore]
    public StarGain? LastStarGain { get; set; }

    public bool Completed { get; set; }
}

/// <summary>
/// 生涯模拟（v0.27 大测试，先做承包部分）：连做多部，每部按策略在「自主出资」与「真公告板上的委托书」之间选，
/// 全部走 CreateWorkCommand（和玩家同一条路：CheckPlan 硬性要求、签约预付、IP 归委托方）。
/// 和 BatchSimulation 的区别：批量里的承包是公式造的合成委托；这里是公告板按名气、年份、种子真抽出来的单子，
/// 名气 / 外单信誉会随对赌结果变化、反过来决定下一季能看到哪档的单子。
/// 自动玩家：两部之间不重叠（上一部完结才立下一部）；落下一律延期、事件一律默认；所有演员请中坚声优，
/// 委托指定主角声优时先去谈那一位（片酬不超过加分奖金才谈）。
/// </summary>
public static class CareerSimulation
{
    public const int MaxWeeksPerWork = 150;

    /// <summary>
    /// v0.28.1 收支测试（测试工具专用，只读）：每周推进后、清掉本周事件之前调一次，可以看到这段时间里的全部事件和状态。
    /// 不改任何结算；为 null 时与原来完全一样。
    /// </summary>
    [ThreadStatic]
    public static Action<GameState>? WeekObserver;

    /// <summary>v0.28.1 收支测试：&gt; 0 时推进到这一周就停（不再立新作、不等在做的作品）。0 = 原来的行为。</summary>
    [ThreadStatic]
    public static int StopWeek;

    /// <summary>到 StopWeek，或者 v0.29 破产了（破产后 AdvanceWeek 会拒绝推进）。</summary>
    private static bool Stopped(GameState state) => state.Bankrupt || (StopWeek > 0 && state.WeekIndex >= StopWeek);

    public static IReadOnlyList<CareerStrategy> Strategies { get; } = new[]
    {
        new CareerStrategy("self-std", "标准团队连做 6 部，全部自主出资", ScenarioSetup.AddStandardTeam, FundingPolicy.Self),
        new CareerStrategy("board-std", "标准团队连做 6 部，只接公告板（挑每话制作费最高的）", ScenarioSetup.AddStandardTeam, FundingPolicy.Board),
        new CareerStrategy("board-std-safe", "同上，但不接对赌、不接精良档的单子", ScenarioSetup.AddStandardTeam, FundingPolicy.Board)
        {
            AvoidKpi = true, AvoidPremium = true,
        },
        // v0.27 试玩反馈 F4：带三部门（7 人）连做，每部下三个工程包、空闲接外单，看资产折扣与部门名声长期能否回本。
        // v0.27 录音棚：开局就建（标准团队、三部门两种），对照 self-std / self-std-dept。
        new CareerStrategy("self-std-studio", "标准团队 + 开局建空音响部和录音棚，自主出资",
            ScenarioSetup.AddStandardTeam, FundingPolicy.Self) { Opening = BuildStudio },
        new CareerStrategy("self-std-dept-studio", "标准团队 + 三部门 + 开局建录音棚，自主出资，每部三个工程包、空闲接外单",
            s => { ScenarioSetup.AddStandardTeam(s); ScenarioSetup.AddStandardDepartments(s); }, FundingPolicy.Self)
        {
            AcceptOffers = true,
            Setup = StandardPackagesIfFree,
            Opening = BuildStudio,
        },
        new CareerStrategy("self-std-dept", "标准团队 + 三部门，自主出资，每部三个工程包、空闲接外单",
            s => { ScenarioSetup.AddStandardTeam(s); ScenarioSetup.AddStandardDepartments(s); }, FundingPolicy.Self)
        {
            AcceptOffers = true,
            Setup = StandardPackagesIfFree,
        },
        new CareerStrategy("mixed-std", "标准团队，资金低于开局资金就接单、宽裕了自主出资", ScenarioSetup.AddStandardTeam, FundingPolicy.Mixed),
        new CareerStrategy("self-mid", "中等工作室 + 外包连做 6 部，全部自主出资", MidTeam, FundingPolicy.Self)
        {
            Preweeks = ScenarioSetup.MidPreweeks, Setup = ScenarioSetup.ApplyMidStudioOutsourcing,
        },
        new CareerStrategy("board-mid", "中等工作室 + 外包，只接公告板", MidTeam, FundingPolicy.Board)
        {
            Preweeks = ScenarioSetup.MidPreweeks, Setup = ScenarioSetup.ApplyMidStudioOutsourcing,
        },
        new CareerStrategy("self-std-care", "标准团队自主出资，事件都选对人最好的", ScenarioSetup.AddStandardTeam, FundingPolicy.Self) { CareStaff = true },
        new CareerStrategy("board-std-care", "标准团队只接公告板，事件都选对人最好的", ScenarioSetup.AddStandardTeam, FundingPolicy.Board) { CareStaff = true },
        // 真实开局（NewGame.Create）+ 会带人：老牌 3★ 开局、中等、小作坊，各看自制和接单。
        new CareerStrategy("new-vet-self", "老牌工作室开局（3★），自主出资", NoTeam, FundingPolicy.Self) { Start = StartType.Standard, CareStaff = true },
        new CareerStrategy("new-vet-board", "老牌工作室开局（3★），只接公告板", NoTeam, FundingPolicy.Board) { Start = StartType.Standard, CareStaff = true },
        new CareerStrategy("new-mid-self", "中等工作室开局 + 外包，自主出资", NoTeam, FundingPolicy.Self)
        {
            Start = StartType.Mid, CareStaff = true, Preweeks = ScenarioSetup.MidPreweeks, Setup = ScenarioSetup.ApplyMidStudioOutsourcing,
        },
        new CareerStrategy("new-mid-board", "中等工作室开局 + 外包，只接公告板", NoTeam, FundingPolicy.Board)
        {
            Start = StartType.Mid, CareStaff = true, Preweeks = ScenarioSetup.MidPreweeks, Setup = ScenarioSetup.ApplyMidStudioOutsourcing,
        },
        new CareerStrategy("new-mid-seq3", "中等工作室开局，自主出资，每个 IP 做到第 3 季再换", NoTeam, FundingPolicy.Self)
        {
            Start = StartType.Mid, CareStaff = true, SequelLimit = 3, Preweeks = ScenarioSetup.MidPreweeks, Setup = ScenarioSetup.ApplyMidStudioOutsourcing,
        },
        new CareerStrategy("new-mid-seqall", "中等工作室开局，自主出资，一直做同一个 IP 的续作", NoTeam, FundingPolicy.Self)
        {
            Start = StartType.Mid, CareStaff = true, SequelLimit = 99, Preweeks = ScenarioSetup.MidPreweeks, Setup = ScenarioSetup.ApplyMidStudioOutsourcing,
        },
        // v0.27.2 熟练度 × 潮流：一直做擅长的 JK、轮换主题材、追显性潮流（都是原创，副题材恐龙）。
        new CareerStrategy("new-mid-focus", "中等工作室开局，擅长 JK，一直做 JK × 恐龙", NoTeam, FundingPolicy.Self)
        {
            Start = StartType.Mid, CareStaff = true, Preweeks = ScenarioSetup.MidPreweeks, Setup = ScenarioSetup.ApplyMidStudioOutsourcing,
            Specialty = "jk",
        },
        new CareerStrategy("new-mid-rotate", "中等工作室开局，擅长 JK，主题材轮换（JK / 乐队 / 偶像 / 异世界 / 料理 / 机甲）", NoTeam, FundingPolicy.Self)
        {
            Start = StartType.Mid, CareStaff = true, Preweeks = ScenarioSetup.MidPreweeks, Setup = ScenarioSetup.ApplyMidStudioOutsourcing,
            Specialty = "jk", RotateGenres = new[] { "jk", "band", "idol", "isekai", "cooking", "mecha" },
        },
        new CareerStrategy("new-mid-chase", "中等工作室开局，擅长 JK，主题材追本年显性潮流", NoTeam, FundingPolicy.Self)
        {
            Start = StartType.Mid, CareStaff = true, Preweeks = ScenarioSetup.MidPreweeks, Setup = ScenarioSetup.ApplyMidStudioOutsourcing,
            Specialty = "jk", ChaseFashion = true,
        },
        // v0.27.5 自然经济的测试做法（都是中等开局、自主出资、原创；不贴标签，只是企划不同）。
        new CareerStrategy("new-mid-cheap", "中等开局：异世界 × JK、全节约档、四张泳装回、卖相好的原型、网络配信（恰烂钱的做法）", NoTeam, FundingPolicy.Self)
        {
            Start = StartType.Mid, CareStaff = true, Preweeks = ScenarioSetup.MidPreweeks, Setup = ScenarioSetup.ApplyMidStudioOutsourcing,
            Plan = (s, i) => Plan(s, i, new[] { "isekai", "jk" }, CheapSeason, "web", "frugal", CheapCast),
        },
        new CareerStrategy("new-mid-cheap-smart", "同上，但福利回 / 高潮 / 最终话用标准档（省在日常回，卖点不省）", NoTeam, FundingPolicy.Self)
        {
            Start = StartType.Mid, CareStaff = true, Preweeks = ScenarioSetup.MidPreweeks, Setup = ScenarioSetup.ApplyMidStudioOutsourcing,
            Plan = (s, i) => Plan(s, i, new[] { "isekai", "jk" }, CheapSeason, "web", "frugal", CheapCast, keepSellingPoints: true),
        },
        new CareerStrategy("new-mid-cheap-fast", "同 cheap-smart，但前置只有 10 周（省出来的张数换成多出几部）", NoTeam, FundingPolicy.Self)
        {
            Start = StartType.Mid, CareStaff = true, Preweeks = 10, Setup = ScenarioSetup.ApplyMidStudioOutsourcing,
            Plan = (s, i) => Plan(s, i, new[] { "isekai", "jk" }, CheapSeason, "web", "frugal", CheapCast, keepSellingPoints: true),
        },
        new CareerStrategy("new-mid-cheap-2020", "同 cheap-smart，但 2020 年开局（海外观众 450 万，配信平台买断多）", NoTeam, FundingPolicy.Self)
        {
            Start = StartType.Mid, CareStaff = true, Preweeks = ScenarioSetup.MidPreweeks, Setup = ScenarioSetup.ApplyMidStudioOutsourcing, StartYear = 2020,
            Plan = (s, i) => Plan(s, i, new[] { "isekai", "jk" }, CheapSeason, "web", "frugal", CheapCast, keepSellingPoints: true),
        },
        new CareerStrategy("new-mid-self-2020", "中等开局自制（对照 cheap-2020），2020 年开局", NoTeam, FundingPolicy.Self)
        {
            Start = StartType.Mid, CareStaff = true, Preweeks = ScenarioSetup.MidPreweeks, Setup = ScenarioSetup.ApplyMidStudioOutsourcing, StartYear = 2020,
        },
        // v0.27.13 对照：同样的异世界 × JK、网络配信，但懂行企划、标准档（看同题材同时段下认真做和省钱做谁排得高）。
        new CareerStrategy("new-mid-isekai-2020", "中等开局，2020 年：异世界 × JK、网络配信、懂行企划、标准档（对照 cheap-2020）", NoTeam, FundingPolicy.Self)
        {
            Start = StartType.Mid, CareStaff = true, Preweeks = ScenarioSetup.MidPreweeks, Setup = ScenarioSetup.ApplyMidStudioOutsourcing, StartYear = 2020,
            Plan = (s, i) => Plan(s, i, new[] { "isekai", "jk" }, ScenarioSetup.ThoughtfulSeason, "web", null, null),
        },
        new CareerStrategy("new-mid-isekai-2015", "同 isekai-2020，但 2015 年开局（对照 cheap-2015）", NoTeam, FundingPolicy.Self)
        {
            Start = StartType.Mid, CareStaff = true, Preweeks = ScenarioSetup.MidPreweeks, Setup = ScenarioSetup.ApplyMidStudioOutsourcing, StartYear = 2015,
            Plan = (s, i) => Plan(s, i, new[] { "isekai", "jk" }, ScenarioSetup.ThoughtfulSeason, "web", null, null),
        },
        new CareerStrategy("new-mid-cheap-2015", "同 cheap-smart，但 2015 年开局（开局年份滑条的上限）", NoTeam, FundingPolicy.Self)
        {
            Start = StartType.Mid, CareStaff = true, Preweeks = ScenarioSetup.MidPreweeks, Setup = ScenarioSetup.ApplyMidStudioOutsourcing, StartYear = 2015,
            Plan = (s, i) => Plan(s, i, new[] { "isekai", "jk" }, CheapSeason, "web", "frugal", CheapCast, keepSellingPoints: true),
        },
        new CareerStrategy("new-mid-self-2015", "中等开局自制，2015 年开局", NoTeam, FundingPolicy.Self)
        {
            Start = StartType.Mid, CareStaff = true, Preweeks = ScenarioSetup.MidPreweeks, Setup = ScenarioSetup.ApplyMidStudioOutsourcing, StartYear = 2015,
        },
        new CareerStrategy("new-mid-cheap-parallel", "同 cheap-smart，但两班并行（省下的张数换成多一个班的产量），一共 12 部", NoTeam, FundingPolicy.Self)
        {
            Start = StartType.Mid, CareStaff = true, Preweeks = ScenarioSetup.MidPreweeks, Setup = ScenarioSetup.ApplyMidStudioOutsourcing,
            ParallelPreweeks = 16, Works = 12,
            Plan = (s, i) => Plan(s, i, new[] { "isekai", "jk" }, CheapSeason, "web", "frugal", CheapCast, keepSellingPoints: true),
        },
        new CareerStrategy("new-mid-service","中等开局：JK × 恐龙、标准档、四张泳装回、卖相好的原型、深夜档（只多塞福利）", NoTeam, FundingPolicy.Self)
        {
            Start = StartType.Mid, CareStaff = true, Preweeks = ScenarioSetup.MidPreweeks, Setup = ScenarioSetup.ApplyMidStudioOutsourcing,
            Plan = (s, i) => Plan(s, i, new[] { "jk", "dinosaur" }, CheapSeason, null, null, CheapCast),
        },
        new CareerStrategy("new-mid-cheap-night", "同上，但放深夜档（泳装回不打码，平台不买断）", NoTeam, FundingPolicy.Self)
        {
            Start = StartType.Mid, CareStaff = true, Preweeks = ScenarioSetup.MidPreweeks, Setup = ScenarioSetup.ApplyMidStudioOutsourcing,
            Plan = (s, i) => Plan(s, i, new[] { "isekai", "jk" }, CheapSeason, "late-night", "frugal", CheapCast),
        },
        new CareerStrategy("new-mid-art", "中等开局：悬疑 × 宇宙、懂行企划、没有福利回、深夜档（叫好不叫座的做法）", NoTeam, FundingPolicy.Self)
        {
            Start = StartType.Mid, CareStaff = true, Preweeks = ScenarioSetup.MidPreweeks, Setup = ScenarioSetup.ApplyMidStudioOutsourcing,
            Plan = (s, i) => Plan(s, i, new[] { "mystery", "space" }, ArtSeason, "late-night", null, null),
        },
        new CareerStrategy("new-mid-gamble", "中等开局：JK × 恐龙、全精良档、顶格宣传、一线声优（赌爆款）", NoTeam, FundingPolicy.Self)
        {
            Start = StartType.Mid, CareStaff = true, Preweeks = ScenarioSetup.MidPreweeks, Setup = ScenarioSetup.ApplyMidStudioOutsourcing,
            Plan = (s, i) => Plan(s, i, new[] { "jk", "dinosaur" }, ScenarioSetup.ThoughtfulSeason, null, "premium", null),
            Weekly = (s, sim, w) => BatchSimulation.AutoPromote(s, sim, w, BatchSimulation.PromoTier.Top),
            VoiceTier = "top", VoiceOffer = 1100,
        },
        new CareerStrategy("new-mid-parallel", "中等开局：再招一个制作班，两班并行连做（前置 12 周，贪心排期），一共 12 部", NoTeam, FundingPolicy.Self)
        {
            Start = StartType.Mid, CareStaff = true, Preweeks = ScenarioSetup.MidPreweeks, Setup = ScenarioSetup.ApplyMidStudioOutsourcing,
            ParallelPreweeks = 12, Works = 12,
        },
        // v0.27.6 接力排期：上一部做完（不等播完）就立下一部；看节约档做得快能不能变成钱。
        new CareerStrategy("new-mid-relay", "同 new-mid-self，但接力排期（上一部做完就立下一部，不等播完）", NoTeam, FundingPolicy.Self)
        {
            Start = StartType.Mid, CareStaff = true, Preweeks = ScenarioSetup.MidPreweeks, Setup = ScenarioSetup.ApplyMidStudioOutsourcing,
            Relay = true,
        },
        new CareerStrategy("new-mid-cheap-relay", "同 cheap-smart，但接力排期（省下的张数换成更早开下一部）", NoTeam, FundingPolicy.Self)
        {
            Start = StartType.Mid, CareStaff = true, Preweeks = ScenarioSetup.MidPreweeks, Setup = ScenarioSetup.ApplyMidStudioOutsourcing,
            Relay = true,
            Plan = (s, i) => Plan(s, i, new[] { "isekai", "jk" }, CheapSeason, "web", "frugal", CheapCast, keepSellingPoints: true),
        },
        // v0.27.6 会经营：招满、换人、培养室、扩建、外包随人数减、宣传 / 预算随钱涨；接力排期，连做 20 部。
        new CareerStrategy("new-mid-manager", "中等开局，会经营（招满换人、培养室、扩建、外包随人数减、宣传预算随钱涨），接力排期，连做 20 部", NoTeam, FundingPolicy.Self)
        {
            Start = StartType.Mid, CareStaff = true, Preweeks = ScenarioSetup.MidPreweeks, Setup = CareerManager.Outsource,
            Relay = true, Works = 20, Manage = CareerManager.Weekly,
            Plan = ManagerPlan,
            Weekly = (s, sim, w) => BatchSimulation.AutoPromote(s, sim, w, CareerManager.PromoTier(s)),
        },
        new CareerStrategy("new-tiny-self","小作坊开局 + 海外外包，自主出资", NoTeam, FundingPolicy.Self)
        {
            Start = StartType.Tiny, CareStaff = true, Preweeks = ScenarioSetup.TinyPreweeks, Setup = ScenarioSetup.ApplyTinyStudioOutsourcing,
        },
        new CareerStrategy("new-tiny-board", "小作坊开局 + 海外外包，只接公告板", NoTeam, FundingPolicy.Board)
        {
            Start = StartType.Tiny, CareStaff = true, Preweeks = ScenarioSetup.TinyPreweeks, Setup = ScenarioSetup.ApplyTinyStudioOutsourcing,
        },
        new CareerStrategy("self-tiny", "小作坊 + 海外外包连做 6 部，全部自主出资", ScenarioSetup.AddTinyStudio, FundingPolicy.Self)
        {
            Preweeks = ScenarioSetup.TinyPreweeks, Setup = ScenarioSetup.ApplyTinyStudioOutsourcing,
        },
        new CareerStrategy("board-tiny", "小作坊 + 海外外包，只接公告板", ScenarioSetup.AddTinyStudio, FundingPolicy.Board)
        {
            Preweeks = ScenarioSetup.TinyPreweeks, Setup = ScenarioSetup.ApplyTinyStudioOutsourcing,
        },
    };

    private static void NoTeam(GameState state)
    {
    }

    private static void MidTeam(GameState state)
    {
        ScenarioSetup.AddMidStudio(state);
        TalentSystem.Refresh(state);
    }

    /// <summary>种子 1..count。</summary>
    public static List<CareerRun> RunAll(GameData data, int seeds, IReadOnlyList<CareerStrategy>? strategies = null, int works = 0)
    {
        var runs = new List<CareerRun>();
        foreach (CareerStrategy strategy in strategies ?? Strategies)
        {
            for (ulong seed = 1; seed <= (ulong)seeds; seed++)
            {
                runs.Add(Run(data, strategy, seed, works));
            }
        }

        return runs;
    }

    /// <summary>works &gt; 0 覆盖策略的连做部数（看长期节奏用）。</summary>
    public static CareerRun Run(GameData data, CareerStrategy strategy, ulong seed, int works = 0)
    {
        GameState state;
        if (strategy.Start is StartType start)
        {
            // 已含第 0 周人才市场 / 公告板。v0.34：bot 还不会研究，不开研究（题材全部可用）。
            state = NewGame.Create(data, seed, strategy.StartYear, start, strategy.Specialty, research: false);
        }
        else
        {
            state = new GameState(strategy.StartYear, seed, data);
            strategy.Team(state);
            CommissionSystem.Refresh(state); // 开局第 0 周公告板就挂出第一季的单子（RunWeek 要到第 1 周才跑）
        }

        state.IgnorePackageUnlocks = false; // v0.39：生涯照真实解锁走（送的部门也一样要星级 / 研究）

        WeekObserver?.Invoke(state); // 收支测试：开局基线（第 0 周，只记资金 / 房间 / 团队，不记账）
        long startFunds = state.Funds;
        strategy.Opening?.Invoke(state); // 开局投资算进利润
        var sim = new Simulation(state);
        var run = new CareerRun { StrategyId = strategy.Id, Seed = seed, MinFunds = state.Funds, Completed = true };
        var seen = new HashSet<int>();
        if (strategy.ParallelPreweeks > 0 || strategy.Relay)
        {
            RunChained(state, sim, run, strategy, Math.Max(1, works > 0 ? works : strategy.Works));
            run.Profit = state.Funds - startFunds + BatchSimulation.UnpaidCompletion(state);
            run.Weeks = state.WeekIndex;
            run.FinalReputation = TalentSystem.Reputation(state);
            run.FinalStanding = state.ContractStanding;
            run.FinalStars = StudioRatingSystem.Stars(state);
            CountIncidents(state, run);
            return run;
        }

        for (int index = 0; index < Math.Max(1, works > 0 ? works : strategy.Works) && !Stopped(state); index++)
        {
            long before = state.Funds + BatchSimulation.UnpaidCompletion(state);
            int standingBefore = state.ContractStanding;
            int waited = 0;
            CreateWorkCommand? plan = null;
            Commission? signed = null;
            bool wantBoard = strategy.Policy == FundingPolicy.Board
                || (strategy.Policy == FundingPolicy.Mixed && state.Funds < strategy.CashFloor);
            while (wantBoard)
            {
                signed = Choose(state, strategy, index, seen, run, out plan);
                if (signed is not null || waited >= strategy.MaxWaitWeeks || Stopped(state))
                {
                    break;
                }

                Advance(state, sim, run, strategy); // 等一周公告板换单（工资照发）
                waited++;
            }

            if (Stopped(state))
            {
                break;
            }

            if (signed is null)
            {
                run.Fallbacks += wantBoard ? 1 : 0;
                plan = SelfPlan(state, strategy, index);
            }

            // v0.29：欠款超出银行额度时立不了项——等回款（工资照发，等太久会破产）。
            for (int w = 0; w < MaxWeeksPerWork && BankSystem.OverLimit(state) && !Stopped(state); w++)
            {
                Advance(state, sim, run, strategy);
                plan!.AirStartWeekIndex++;
            }

            if (Stopped(state))
            {
                break;
            }

            sim.ApplyCommand(plan!);
            AnimeWork work = state.Works[state.Works.Count - 1];
            int greenlit = state.WeekIndex;
            string fashionAtGreenlight = state.Market?.Fashion?.Explicit ?? string.Empty;
            strategy.Setup?.Invoke(state, work);
            if (signed is not null)
            {
                CastClauseVoice(state, work);
            }

            ScenarioSetup.CastVoices(state, work, strategy.VoiceTier, strategy.VoiceOffer);
            for (int i = 0; i < MaxWeeksPerWork && !work.Evaluated && !Stopped(state); i++)
            {
                strategy.Weekly?.Invoke(state, sim, work);
                Advance(state, sim, run, strategy);
            }

            run.Completed &= work.Evaluated;
            CareerWork record = Record(state, work, before, standingBefore, waited);
            record.GreenlitWeek = greenlit;
            record.FashionAtGreenlight = fashionAtGreenlight;
            run.Works.Add(record);
        }

        run.Profit = state.Funds - startFunds + BatchSimulation.UnpaidCompletion(state);
        run.Weeks = state.WeekIndex;
        run.FinalReputation = TalentSystem.Reputation(state);
        run.FinalStanding = state.ContractStanding;
        run.FinalStars = StudioRatingSystem.Stars(state);
        CountIncidents(state, run);
        return run;
    }

    /// <summary>v0.28 诊断：每季（13 周）事件数、各事件次数、风味事件数、最后的全员平均士气。</summary>
    private static void CountIncidents(GameState state, CareerRun run)
    {
        var all = new List<PendingIncident>(state.IncidentLog);
        all.AddRange(state.PendingIncidents);
        run.IncidentsPerSeason = new List<int>(new int[Math.Max(1, (state.WeekIndex + 12) / 13)]);
        foreach (PendingIncident p in all)
        {
            int season = Math.Min(run.IncidentsPerSeason.Count - 1, Math.Max(0, p.WeekIndex - 1) / 13);
            run.IncidentsPerSeason[season]++;
            run.IncidentCounts[p.IncidentId] = run.IncidentCounts.TryGetValue(p.IncidentId, out int n) ? n + 1 : 1;
            run.FlavorIncidents += state.Data.GetIncident(p.IncidentId)?.OncePerGame == true ? 1 : 0;
        }

        run.FinalMorale = state.Employees.Count == 0 ? 0 : (int)state.Employees.Average(e => e.Morale);
    }

    /// <summary>
    /// 连着做、作品之间可以重叠（只做自主出资），直到总共做满 total 部：
    /// - v0.27.5 多班并行（parallelPreweeks &gt; 0）：开局再建一个制作班（编制同开局一号班，从人才市场招，招不满先开工、靠外包），
    ///   两个班各自「上一部完结就立下一部」，前置 parallelPreweeks 周（贪心排期）。
    /// - v0.27.6 接力（relay）：上一部正片全部做完就立下一部（不等播完），前置照常 preweeks 周；同一个班，两部可以一边播一边做。
    ///   两者可以叠加（两个班各自接力）。
    /// 每部的利润按作品自己的收入 − 成本算（重叠时资金变化分不开）；全程利润照常按资金算（含工作室公摊）。
    /// </summary>
    private static void RunChained(GameState state, Simulation sim, CareerRun run, CareerStrategy strategy, int total)
    {
        bool parallel = strategy.ParallelPreweeks > 0;
        int preweeks = parallel ? strategy.ParallelPreweeks : strategy.Preweeks;
        Team first = state.GetTeam(Team.StartingTeamId)!;
        Team? second = parallel ? state.AddTeam("二号制作班", first.RoomCapacity) : null;
        Team[] teams = second is null ? new[] { first } : new[] { first, second };
        var target = new Dictionary<string, int>();
        foreach (Employee e in state.Employees.Where(e => e.TeamId == Team.StartingTeamId))
        {
            target[e.JobId] = target.TryGetValue(e.JobId, out int n) ? n + 1 : 1;
        }

        var keys = target.Keys.ToList(); // 允许遍历：下面按 key 排序
        keys.Sort(string.CompareOrdinal);
        void Staff()
        {
            if (second is null)
            {
                return;
            }

            foreach (string job in keys)
            {
                while (state.Employees.Count(e => e.TeamId == second.Id && e.JobId == job) < target[job])
                {
                    TalentCandidate? best = state.Candidates.Where(c => c.Employee.JobId == job
                            && TalentSystem.ValidateHire(state, c.Id, second.Id, false) is null)
                        .OrderByDescending(c => c.Employee.Skills.Top()).ThenBy(c => c.Id).FirstOrDefault();
                    if (best is null || state.Funds - TalentSystem.SigningFee(state, best, false) < 1500)
                    {
                        break;
                    }

                    sim.ApplyCommand(new HireCommand { CandidateId = best.Id, TeamId = second.Id });
                }
            }
        }

        // 在做（还没评完）的作品，按立项顺序；busy[团队] = 这个班手上占着它的那一部（接力：做完就放手）。
        var inFlight = new List<(AnimeWork Work, int Greenlit, string Fashion)>();
        var produced = new Dictionary<int, int>(); // 作品 Id → 正片全部做完的周
        var busy = new Dictionary<int, AnimeWork>();
        int started = 0;
        int done = 0;
        for (int week = 0; week < MaxWeeksPerWork * total && done < total && !Stopped(state); week++)
        {
            Staff();
            foreach (Team team in teams)
            {
                if (started >= total || busy.ContainsKey(team.Id)
                    || !state.Employees.Exists(e => e.TeamId == team.Id && e.JobId == "director")
                    || !state.Employees.Exists(e => e.TeamId == team.Id && e.JobId == "screenwriter"))
                {
                    continue;
                }

                CreateWorkCommand plan = SelfPlan(state, strategy, started);
                plan.TeamId = team.Id;
                plan.Title = second is null ? plan.Title : $"{plan.Title}（{team.Name}）";
                plan.AirStartWeekIndex = state.WeekIndex + ScenarioSetup.EraPreweeks(state, preweeks) + 1;
                if (CreateWorkCommand.Validate(state, plan) is not null)
                {
                    continue;
                }

                string fashion = state.Market?.Fashion?.Explicit ?? string.Empty;
                sim.ApplyCommand(plan);
                AnimeWork work = state.Works[state.Works.Count - 1];
                strategy.Setup?.Invoke(state, work);
                ScenarioSetup.CastVoices(state, work, strategy.VoiceTier, strategy.VoiceOffer);
                busy[team.Id] = work;
                inFlight.Add((work, state.WeekIndex, fashion));
                started++;
            }

            foreach ((AnimeWork work, _, _) in inFlight)
            {
                strategy.Weekly?.Invoke(state, sim, work);
            }

            Advance(state, sim, run, strategy);
            foreach ((AnimeWork work, _, _) in inFlight)
            {
                if (!produced.ContainsKey(work.Id) && Produced(work))
                {
                    produced[work.Id] = state.WeekIndex;
                }
            }

            foreach (Team team in teams)
            {
                if (busy.TryGetValue(team.Id, out AnimeWork? held) && (held.Evaluated || (strategy.Relay && produced.ContainsKey(held.Id))))
                {
                    busy.Remove(team.Id);
                }
            }

            for (int i = 0; i < inFlight.Count; i++)
            {
                (AnimeWork work, int greenlit, string fashion) = inFlight[i];
                if (!work.Evaluated)
                {
                    continue;
                }

                CareerWork record = Record(state, work, 0, state.ContractStanding, 0);
                record.Profit = record.WorkRevenue - record.WorkCost;
                record.GreenlitWeek = greenlit;
                record.FashionAtGreenlight = fashion;
                record.ProducedWeek = produced.TryGetValue(work.Id, out int w) ? w : state.WeekIndex;
                run.Works.Add(record);
                inFlight.RemoveAt(i--);
                done++;
            }
        }

        run.Completed = done >= total;
    }

    /// <summary>正片全部做完：每一话都交了片（或已播），或者所有工序都完工了（只差等交片周）。</summary>
    private static bool Produced(AnimeWork work) =>
        work.Episodes.TrueForAll(e => e.DeliveryStatus != DeliveryStatus.InProduction || e.Processes.TrueForAll(p => p.IsCompleted));

    /// <summary>开局建录音棚（v0.27 5.5；v0.39 录音棚是音响部的升级：没有音响部先建一个空的）。</summary>
    private static void BuildStudio(GameState state)
    {
        Team? sound = state.Teams.Find(t => t.IsDepartment && state.Data.GetDepartment(t.DepartmentTypeId!)?.SkillDimension == Dimensions.Sound);
        if (sound is null)
        {
            new CreateDepartmentCommand { DepartmentTypeId = "sound-dept", TeamName = "音响部", RoomCapacity = 2 }.Apply(state);
            sound = state.Teams[state.Teams.Count - 1];
        }

        new BuildUpgradeCommand { TeamId = sound.Id, UpgradeId = "recording-studio" }.Apply(state);
    }

    /// <summary>每部下三个标准工程包（同 ScenarioSetup.ApplyStandardPackages）；部门被外单占着人手的那个包就不下。</summary>
    private static void StandardPackagesIfFree(GameState state, AnimeWork work)
    {
        (int animation, int visual, int sound) = Departments(state);
        void Try(int team, string package, int[] episodes)
        {
            if (DepartmentSystem.Validate(state, team, package, work.Id, episodes) is null)
            {
                new StartPackageCommand { TeamId = team, PackageId = package, WorkId = work.Id, EpisodeIds = episodes }.Apply(state);
            }
        }

        Try(visual, "art-settings", new int[0]);
        Try(sound, "original-soundtrack", new int[0]);
        Episode? climax = work.Episodes.Find(e => e.EpisodeTypeId == EpisodeTypeIds.Climax);
        if (climax is not null)
        {
            Try(animation, "sakuga-push", new[] { climax.EpisodeId });
        }
    }

    /// <summary>三个标准部门的团队 Id（AddStandardDepartments 建的那三个）。</summary>
    private static (int Animation, int Visual, int Sound) Departments(GameState state)
    {
        int Of(string type) => state.Teams.Find(t => t.DepartmentTypeId == type || t.DepartmentTypeId == "core:" + type)?.Id ?? 0;
        return (Of("animation-dept"), Of("visual-dept"), Of("sound-dept"));
    }

    /// <summary>星级日志里上次记到之后的新条目，按来源归类累计（日志只留最近几条，所以每周扫）。</summary>
    private static void CountStarSources(GameState state, CareerRun run)
    {
        int start = run.LastStarGain is null ? 0 : state.StarLog.IndexOf(run.LastStarGain) + 1;
        for (int i = start; i < state.StarLog.Count; i++)
        {
            StarGain g = state.StarLog[i];
            string key = g.Source.Contains("季霸权") ? "霸权" : g.Source.Contains("季度榜") ? "榜单" : g.Source.Contains("完结") ? "评价"
                : g.Source.Contains("守约") ? "承包" : g.Source.Contains("IP") ? "IP" : "外单";
            run.StarSources[key] = run.StarSources.TryGetValue(key, out int n) ? n + g.Points : g.Points;
        }

        run.LastStarGain = state.StarLog.Count > 0 ? state.StarLog[state.StarLog.Count - 1] : null;
    }

    private static void Advance(GameState state, Simulation sim, CareerRun run, CareerStrategy strategy)
    {
        strategy.Manage?.Invoke(state, sim);
        if (strategy.CareStaff)
        {
            CareForStaff(state, sim);
        }

        sim.AdvanceWeek();
        WeekObserver?.Invoke(state);
        CountStarSources(state, run);
        foreach (Common.GameEvent e in state.PendingEvents)
        {
            if (e is StudioStarEvent star && star.Stars < run.StarWeeks.Length)
            {
                run.StarWeeks[star.Stars] = state.WeekIndex;
            }
        }

        state.PendingEvents.Clear();
        if (state.Bankrupt && run.BankruptWeek == 0)
        {
            run.BankruptWeek = state.WeekIndex;
        }

        if (state.Market is not null && state.Market.Hegemons.Count > 0 && state.Market.Hegemons[state.Market.Hegemons.Count - 1] is { } h
            && h.Season > run.LastHegemonSeason)
        {
            run.LastHegemonSeason = h.Season;
            run.PlayerHegemons += h.IsPlayer ? 1 : 0;
            run.RivalHegemons += h.IsPlayer ? 0 : 1;
            if (h.IsPlayer)
            {
                run.HegemonWorkIds.Add(h.WorkId);
                run.FirstHegemonWeek = run.FirstHegemonWeek > 0 ? run.FirstHegemonWeek : state.WeekIndex;
            }
        }

        if (state.Market?.SeasonCharts is { Count: > 0 } charts && charts[charts.Count - 1] is { } chart && chart.Season > run.LastChartSeason)
        {
            run.LastChartSeason = chart.Season;
            run.ChartVerdicts[chart.Verdict] = run.ChartVerdicts.TryGetValue(chart.Verdict, out int n) ? n + 1 : 1;
            run.CrowdedSeasons += chart.Contenders >= 2 ? 1 : 0;
            int year = chart.Season / 4;
            while (run.HegemonsByYear.Count <= year)
            {
                run.HegemonsByYear.Add(0);
            }

            run.HegemonsByYear[year] += chart.Verdict == "hegemon" ? 1 : 0;
            foreach (ChartEntry e in chart.Entries)
            {
                run.PlayerTopTen += e.IsPlayer && e.Rank <= FashionSystem.ChartSize ? 1 : 0;
                run.ChartPoints += e.Points;
            }
        }

        if (strategy.AcceptOffers)
        {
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
            sim.ApplyCommand(new ResolveDeadlineCommand { DecisionId = state.PendingDecisions[0].Id, Option = DropOption.Delay });
        }

        run.MinFunds = Math.Min(run.MinFunds, state.Funds);
    }

    /// <summary>CareStaff：推进前把待处理事件按「士气 + 忠诚」效果合计最高的选项处理（平手取默认）。</summary>
    private static void CareForStaff(GameState state, Simulation sim)
    {
        foreach (PendingIncident incident in state.PendingIncidents.ToList())
        {
            IncidentDef? def = state.Data.GetIncident(incident.IncidentId);
            if (def is null || def.Choices.Count == 0)
            {
                continue;
            }

            IncidentChoiceDef best = def.Choices.Find(c => c.Id == def.Default) ?? def.Choices[0];
            int bestValue = PeopleValue(best);
            foreach (IncidentChoiceDef choice in def.Choices)
            {
                if (IncidentSystem.Unavailable(state, incident, choice) is null && PeopleValue(choice) > bestValue)
                {
                    best = choice;
                    bestValue = PeopleValue(choice);
                }
            }

            sim.ApplyCommand(new ResolveIncidentCommand { IncidentId = incident.Id, ChoiceId = best.Id });
        }
    }

    private static int PeopleValue(IncidentChoiceDef choice)
    {
        int value = 0;
        foreach (string effect in choice.Effects)
        {
            int colon = effect.LastIndexOf(':');
            if (colon > 0 && (effect.Contains(".morale:") || effect.Contains(".loyalty:")) && int.TryParse(effect.Substring(colon + 1), out int n))
            {
                value += n;
            }
        }

        return value;
    }

    // ---- 挑单 ----

    /// <summary>
    /// 看一遍公告板：按策略口味和硬性要求筛，能接的里挑「(制作费 + 加分奖金) / 话数」最高的（对赌按风险中性不计）。
    /// 每张委托书只在第一次看到时记一次接不了的原因。
    /// </summary>
    private static Commission? Choose(GameState state, CareerStrategy strategy, int index, HashSet<int> seen, CareerRun run, out CreateWorkCommand? plan)
    {
        plan = null;
        Commission? best = null;
        long bestValue = long.MinValue;
        foreach (Commission c in state.Commissions)
        {
            bool first = seen.Add(c.Id);
            run.OffersSeen += first ? 1 : 0;
            CreateWorkCommand cmd = CommissionPlan(state, strategy, c, index);
            string? reason = null;
            if (strategy.AvoidKpi && c.Clauses.Exists(k => k.Kind == CommissionKinds.Kpi))
            {
                reason = "不接对赌";
            }
            else if (strategy.AvoidPremium && c.MinTierRank > 1)
            {
                reason = "不接精良档";
            }
            else if (cmd.AirStartWeekIndex - state.WeekIndex < strategy.MinPreweeks)
            {
                reason = "档期太近";
            }
            else if (CreateWorkCommand.Validate(state, cmd) is string error)
            {
                reason = Classify(error);
            }

            if (reason is not null)
            {
                if (first)
                {
                    run.Rejections[reason] = run.Rejections.TryGetValue(reason, out int n) ? n + 1 : 1;
                }

                continue;
            }

            long value = c.Fee;
            foreach (CommissionClause clause in c.Clauses)
            {
                value += clause.Kind == CommissionKinds.Bonus ? clause.Reward : 0;
            }

            value /= Math.Max(1, c.Episodes);
            if (value > bestValue)
            {
                best = c;
                bestValue = value;
                plan = cmd;
            }
        }

        return best;
    }

    private static string Classify(string error) =>
        error.Contains("名气") ? "名气不够" : error.Contains("撤") ? "已撤" : error.Contains("开播") ? "开播期限" : $"其他（{error}）";

    /// <summary>按委托书填企划：话数、时段、主题材（原创）、预算档下限；加题材的加分条款顺手满足。</summary>
    private static CreateWorkCommand CommissionPlan(GameState state, CareerStrategy strategy, Commission c, int index)
    {
        var elements = new List<string>();
        if (c.Source is null)
        {
            elements.Add(c.ElementId);
            foreach (string id in ScenarioSetup.DefaultElements)
            {
                if (elements.Count < 2 && !elements.Contains(id) && state.Data.GetElement(id) is not null)
                {
                    elements.Add(id);
                }
            }

            foreach (CommissionClause clause in c.Clauses)
            {
                foreach (ConditionDef cond in clause.Conditions)
                {
                    if (cond.Type == BuiltInAtoms.Element && !elements.Contains(cond.Id) && elements.Count < 1 + CreateWorkCommand.MaxSubElements)
                    {
                        elements.Add(cond.Id);
                    }
                }
            }
        }

        string[] episodes = c.Episodes > 12 ? ScenarioSetup.LongSeason : ScenarioSetup.DefaultSeason;
        // v0.31：普通委托按标准档做，精良委托按委托书的档。
        string? tier = c.MinTierRank > CommissionSystem.PlainMinTierRank ? state.Data.Balance.Budget.Tiers.Find(t => t.Rank == c.MinTierRank)?.Id : null;
        return new CreateWorkCommand
        {
            Title = c.Source?.Name ?? $"{c.ClientName}委托{index + 1}",
            ElementIds = elements.ToArray(),
            Cast = c.Source is null ? DefaultCast() : new CastSpec[0], // 原作角色自动出场
            Relation = c.Source is null ? ScenarioSetup.DefaultRelation : string.Empty, // 改编按原作自带的
            EpisodeTypeIds = episodes,
            AirStartWeekIndex = Math.Min(state.WeekIndex + ScenarioSetup.EraPreweeks(state, strategy.Preweeks) + 1, c.AirByWeek),
            SlotId = c.SlotId,
            BudgetTier = tier ?? string.Empty,
            CommissionId = c.Id,
        };
    }

    /// <summary>
    /// 自主出资：默认企划（JK × 恐龙、默认演员表、12 话、深夜档）。
    /// Sequels：有上一部自制作品就做它的续作（同一 IP、原班角色），连续 SequelLimit 季后换新企划。
    /// </summary>
    private static CreateWorkCommand SelfPlan(GameState state, CareerStrategy strategy, int index)
    {
        if (strategy.Plan is not null && strategy.SequelLimit <= 0)
        {
            CreateWorkCommand custom = strategy.Plan(state, index);
            custom.AirStartWeekIndex = state.WeekIndex + ScenarioSetup.EraPreweeks(state, strategy.Preweeks) + 1;
            return custom;
        }

        AnimeWork? prequel = strategy.SequelLimit > 0 ? state.Works.LastOrDefault(w => w.Commission is null && w.Evaluated) : null;
        IpRecord? ip = prequel is null ? null : state.GetIp(prequel.IpId);
        if (prequel is not null && ip is not null && !ip.ClientOwned && IpSystem.WorksOf(state, ip.Id).Count < strategy.SequelLimit)
        {
            return new CreateWorkCommand
            {
                Title = $"{ip.Name} 第{IpSystem.WorksOf(state, ip.Id).Count + 1}季",
                SourceIpId = ip.Id,
                Cast = prequel.Cast.Select(m => new CastSpec { CharacterId = m.CharacterId, Role = m.Role }).ToArray(),
                EpisodeTypeIds = ScenarioSetup.DefaultSeason,
                AirStartWeekIndex = state.WeekIndex + ScenarioSetup.EraPreweeks(state, strategy.Preweeks) + 1,
                SlotId = prequel.SlotId,
            };
        }

        string[] elements = ScenarioSetup.DefaultElements.Where(id => state.Data.GetElement(id) is not null).ToArray();
        string? main = strategy.ChaseFashion ? state.Market?.Fashion?.Explicit
            : strategy.RotateGenres is { Length: > 0 } rotate ? ContentIds.Qualify(rotate[index % rotate.Length]) : null;
        if (main is not null && state.Data.GetElement(main) is not null)
        {
            string sub = ContentIds.Qualify("dinosaur");
            elements = main == sub ? new[] { main } : new[] { main, sub };
        }

        return new CreateWorkCommand
        {
            Title = $"自制{index + 1}",
            ElementIds = elements,
            Cast = DefaultCast(),
            Relation = ScenarioSetup.DefaultRelation,
            EpisodeTypeIds = ScenarioSetup.DefaultSeason,
            AirStartWeekIndex = state.WeekIndex + ScenarioSetup.EraPreweeks(state, strategy.Preweeks) + 1,
        };
    }

    /// <summary>v0.27.5：四张泳装回、没有转折（爽就完了）。第 3 话是事件回，免得「第 3 话就是日常」。</summary>
    // 写成属性：Strategies 是更早初始化的静态字段，lambda 里读这些表时它们必须已经可用。
    private static string[] CheapSeason => new[]
    {
        EpisodeTypeIds.Intro, EpisodeTypeIds.Daily, EpisodeTypeIds.Event, EpisodeTypeIds.Swimsuit,
        EpisodeTypeIds.Character, EpisodeTypeIds.Swimsuit, EpisodeTypeIds.Event, EpisodeTypeIds.Swimsuit,
        EpisodeTypeIds.Character, EpisodeTypeIds.Swimsuit, EpisodeTypeIds.Climax, EpisodeTypeIds.Finale,
    };

    /// <summary>v0.27.5：懂行企划去掉泳装回（换成转折）。</summary>
    private static string[] ArtSeason => new[]
    {
        EpisodeTypeIds.Intro, EpisodeTypeIds.Daily, EpisodeTypeIds.Event, EpisodeTypeIds.Character,
        EpisodeTypeIds.Turning, EpisodeTypeIds.Relationship, EpisodeTypeIds.Event, EpisodeTypeIds.Turning,
        EpisodeTypeIds.Daily, EpisodeTypeIds.Climax, EpisodeTypeIds.Character, EpisodeTypeIds.Finale,
    };

    /// <summary>v0.27.5 卖相好的阵容；v0.38 换成多命中适配的人设（傲娇 × 双马尾 · 金发、三无 × 银白发、兽耳吉祥物）。</summary>
    private static CastSpec[] CheapCast() => new[]
    {
        new CastSpec { Name = "莉莉丝", Role = CastRole.Lead, Design = ScenarioSetup.Design("core:tsundere", Gender.Female, looks: new[] { "core:twintails", "core:blonde", "core:tsurime" }) },
        new CastSpec { Name = "零", Role = CastRole.Partner, Design = ScenarioSetup.Design("core:kuudere", Gender.Female, looks: new[] { "core:short-hair", "core:silver-hair" }) },
        new CastSpec { Name = "咕噜", Role = CastRole.Mascot, Design = ScenarioSetup.Design("core:airhead", Gender.Unknown, race: "core:kemonomimi", looks: new[] { "core:short-hair", "core:pink-hair" }) },
        new CastSpec { Name = "米娅", Role = CastRole.Support, Design = ScenarioSetup.Design("core:tsundere", Gender.Female, looks: new[] { "core:side-ponytail", "core:red-hair" }) },
    };

    /// <summary>v0.27.5 测试做法的企划：题材（不带命名空间）、季构成、时段（null = 默认）、全季预算档（null = 默认）、演员（null = 默认）。</summary>
    private static CreateWorkCommand Plan(GameState state, int index, string[] elements, string[] season, string? slot, string? budget,
        Func<CastSpec[]>? cast, bool keepSellingPoints = false)
    {
        return new CreateWorkCommand
        {
            Title = $"自制{index + 1}",
            ElementIds = elements.Select(e => ContentIds.Qualify(e)).Where(id => state.Data.GetElement(id) is not null).ToArray(),
            Cast = cast is null ? ScenarioSetup.DefaultCastSpecs() : cast(),
            Relation = ScenarioSetup.DefaultRelation,
            EpisodeTypeIds = season,
            SlotId = slot ?? string.Empty,
            // v0.31：整部一档（keepSellingPoints 原来是「卖点话保留标准档」，整部一档后不再区分，省钱就是整部节约）。
            BudgetTier = budget ?? string.Empty,
        };
    }

    /// <summary>v0.27.6 会经营的企划：JK × 恐龙、懂行企划；v0.31 资金 6000 万日元以上时整部用精良档。</summary>
    private static CreateWorkCommand ManagerPlan(GameState state, int index)
    {
        CreateWorkCommand plan = Plan(state, index, new[] { "jk", "dinosaur" }, ScenarioSetup.ThoughtfulSeason, null, null, null);
        if (state.Funds >= 6000)
        {
            plan.BudgetTier = "premium";
        }

        return plan;
    }

    private static CastSpec[] DefaultCast()
    {
        return ScenarioSetup.DefaultCastSpecs();
    }

    /// <summary>委托指定主角声优：总片酬不超过加分奖金 2 倍（好声优本身也加分）就按要价去谈，谈不成算了。</summary>
    private static void CastClauseVoice(GameState state, AnimeWork work)
    {
        Commission c = work.Commission!;
        CastMember? lead = work.Cast.Find(m => m.Role == CastRole.Lead);
        foreach (CommissionClause clause in c.Clauses)
        {
            ConditionDef? cond = clause.Conditions.Find(x => x.Type == BuiltInAtoms.CastVoice);
            VoiceActorDef? def = cond is null ? null : state.GetVoiceActor(cond.Id);
            if (lead is null || def is null)
            {
                continue;
            }

            int offer = Math.Max(1, VoiceSystem.Ask(state, def));
            if ((long)offer * c.Episodes <= clause.Reward * 2 && VoiceSystem.Validate(state, work.Id, lead.CharacterId, def.Id, offer) is null)
            {
                VoiceSystem.Negotiate(state, work.Id, lead.CharacterId, def.Id, offer);
            }
        }
    }

    private static CareerWork Record(GameState state, AnimeWork work, long before, int standingBefore, int waited)
    {
        Commission? c = work.Commission;
        var record = new CareerWork
        {
            Title = work.Title,
            Commissioned = c is not null,
            ClientId = c?.ClientId ?? string.Empty,
            Grade = c?.Grade ?? 0,
            Fee = c?.Fee ?? 0,
            Adaptation = c?.Source is not null,
            Premium = c is not null && c.MinTierRank > 1,
            Evaluation = work.Evaluation,
            Profit = state.Funds + BatchSimulation.UnpaidCompletion(state) - before,
            WorkCost = work.Cost,
            WorkRevenue = work.Revenue + (work.CompletionRevenueTotal - work.CompletionRevenuePaid),
            AirYear = work.AirStartWeekIndex > 0 ? GameClock.GetDate(work.AirStartWeekIndex, state.StartYear).Year : 0,
            ClauseNet = c?.ClauseNet ?? 0,
            WaitWeeks = waited,
            Standing = state.ContractStanding,
            StandingDelta = state.ContractStanding - standingBefore,
            Reputation = TalentSystem.Reputation(state),
        };
        foreach (CommissionClause clause in c?.Clauses ?? new List<CommissionClause>())
        {
            bool kpi = clause.Kind == CommissionKinds.Kpi;
            bool bonus = clause.Kind == CommissionKinds.Bonus;
            record.KpiMet += kpi && clause.Result > 0 ? 1 : 0;
            record.KpiFailed += kpi && clause.Result < 0 ? 1 : 0;
            record.BonusMet += bonus && clause.Result > 0 ? 1 : 0;
            record.BonusFailed += bonus && clause.Result < 0 ? 1 : 0;
            record.FloorFailed |= clause.Kind == CommissionKinds.Floor && clause.Result < 0;
        }

        foreach (Episode e in work.Episodes)
        {
            if (e.EpisodeNo > 0)
            {
                record.Episodes++;
                record.Forced += e.ForcedDelivery && !e.Unfinished ? 1 : 0;
                record.Unfinished += e.Unfinished ? 1 : 0;
            }
        }

        record.PremiereViewers = work.PremiereViewers;
        record.PeakViewers = work.PeakViewers;
        record.Hype = work.Hype;
        record.HypeNote = string.Join(" ", work.HypeFactors.Select(f => $"{f.Id}{(f.Value >= 0 ? "+" : "")}{f.Value}"));
        record.Spread = work.SpreadPermille;
        record.SeasonNo = Math.Max(1, work.SeasonNo);
        record.LicenseRevenue = work.LicenseRevenue;
        record.StreamingRevenue = work.StreamingRevenue;
        record.DiscRevenue = work.AftermarketRevenue;
        record.MerchRevenue = MerchSystem.WorkRevenue(state, work);
        record.Service = DemographicSystem.ServiceLevel(state, work);
        record.SlotId = work.SlotId ?? string.Empty;
        record.WorkNote = string.Join(" ", work.ScoreFactors.Where(f => f.Layer == ScoreLayers.WorkAdjust).Select(f => $"{f.Id}{(f.Value >= 0 ? "+" : "")}{f.Value}"));
        Episode? first = work.Episodes.Where(e => e.EpisodeNo > 0).OrderBy(e => e.AirSlot).FirstOrDefault();
        record.PremiereWomNote = first is null ? string.Empty : string.Join(" ", first.WomFactors.Select(f => $"{f.Id}{(f.Value >= 0 ? "+" : "")}{f.Value}"));
        record.MainElement = work.ElementIds.Count > 0 ? work.ElementIds[0] : string.Empty;
        record.AirWeek = work.AirStartWeekIndex;
        record.FashionAtAir = work.HypeFactors.Exists(f => (f.Id == ScoreFactorIds.Fashion || f.Id == ScoreFactorIds.FashionLinger) && f.Value > 0) ? record.MainElement : string.Empty;
        record.Cost = work.Cost;
        record.Headcount = state.Employees.Count;
        record.AvgTopSkill = state.Employees.Count == 0 ? 0 : (int)state.Employees.Average(x => x.Skills.Top());
        record.WeeklyWages = state.Employees.Sum(x => (long)x.WeeklySalary);
        record.AvgMorale = state.Employees.Count == 0 ? 0 : (int)state.Employees.Average(x => x.Morale);
        record.Year = EraSystem.Year(state);
        record.WorkId = work.Id;
        if (state.Market is not null && work.AirStartWeekIndex > 0)
        {
            // 和霸权同一口径：这部播完的那一季里播完的作品，比平均观众。
            int lastWeek = work.Episodes.Where(e => e.EpisodeNo > 0).Select(e => e.BroadcastWeekIndex).DefaultIfEmpty(work.AirStartWeekIndex).Max();
            List<FashionSystem.Entry> entries = FashionSystem.Finished(state, lastWeek / RivalSystem.WeeksPerSeason);
            record.SeasonRank = entries.FindIndex(e => e.StudioId == 0 && e.WorkId == work.Id) + 1;
            List<FashionSystem.Entry> rivals = entries.FindAll(e => e.StudioId != 0);
            record.SeasonRivalBest = rivals.Count == 0 ? 0 : rivals.Max(e => e.Evaluation);
            record.SeasonRivalTopViewers = rivals.Count == 0 ? 0 : rivals.Max(e => e.Viewers);
            record.AverageViewers = record.SeasonRank > 0 ? entries[record.SeasonRank - 1].Viewers : 0;
            // 同条件的对手作品（不进市场，只拿来算观众）：看两边观众公式是不是一个口径。
            var twin = new RivalWork
            {
                Id = -1,
                ElementIds = new List<string>(work.ElementIds),
                SlotId = string.IsNullOrEmpty(work.SlotId) ? state.Data.Balance.Audience.DefaultSlot : work.SlotId!,
                Episodes = record.Episodes,
                AirStartWeek = work.AirStartWeekIndex,
                Evaluation = work.Evaluation,
            };
            record.TwinViewers = RivalSystem.Viewers(state, twin);
        }

        return record;
    }
}
