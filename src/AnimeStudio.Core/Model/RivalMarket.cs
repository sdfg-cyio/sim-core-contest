using System.Collections.Generic;

namespace AnimeStudio.Core.Model;

/// <summary>
/// 业界（v0.27，对手工作室模拟的状态，进快照）。只模拟对手自己：这一版玩家的任何数值都不读它。
/// 规则见 Sim.RivalSystem。
/// </summary>
public sealed class RivalMarket
{
    public List<RivalStudio> Studios { get; set; } = new();

    /// <summary>在制、播出中、最近几年完结的对手作品（更早的只留在工作室统计里）。</summary>
    public List<RivalWork> Works { get; set; } = new();

    /// <summary>题材热度 0～1000（题材 ID → 值）。这一版只给对手选题用。</summary>
    public Dictionary<string, int> Trends { get; set; } = new();

    /// <summary>玩家工作室每季末的资金（算玩家市值的近一年利润用，最多 5 个）。</summary>
    public List<long> PlayerFundsHistory { get; set; } = new();

    /// <summary>业界动态（新开、倒闭、出走、爆款……），新的在后。</summary>
    public List<RivalNews> News { get; set; } = new();

    public int NextStudioId { get; set; } = 1;

    public int NextWorkId { get; set; } = 1;

    /// <summary>上次季度结算的季号（WeekIndex ÷ 12）。</summary>
    public int LastSeason { get; set; } = -1;

    /// <summary>本年潮流（v0.27.2，见 FashionSystem）。null = 还没抽（旧存档读档后第一次推进时补抽）。</summary>
    [Newtonsoft.Json.JsonProperty(NullValueHandling = Newtonsoft.Json.NullValueHandling.Ignore)]
    public Fashion? Fashion { get; set; }

    /// <summary>当过潮流的题材（显性 / 隐性 / 霸权重塑），新的在后；只留最近 fashion.historyWeeks 周。</summary>
    public List<FashionRecord> FashionHistory { get; set; } = new();

    /// <summary>历季霸权（v0.27.2），新的在后，最多 40 条。</summary>
    public List<Hegemon> Hegemons { get; set; } = new();

    /// <summary>上次结算霸权的季号（-1 = 没结算过）。</summary>
    public int LastHegemonSeason { get; set; } = -1;

    /// <summary>历季季度榜（v0.27.10，和霸权同时结算），新的在后，最多 8 季。null = 还没结算过（旧存档）。</summary>
    [Newtonsoft.Json.JsonProperty(NullValueHandling = Newtonsoft.Json.NullValueHandling.Ignore)]
    public List<SeasonChart>? SeasonCharts { get; set; }
}

/// <summary>一季的季度榜（v0.27.10）：这一季播完的作品按平均观众排，前十 + 十名开外的本社作品。</summary>
public sealed class SeasonChart
{
    public int Season { get; set; }

    /// <summary>参评作品数。</summary>
    public int Count { get; set; }

    /// <summary>前十名 + 十名开外的本社作品（按名次）。</summary>
    public List<ChartEntry> Entries { get; set; } = new();

    /// <summary>
    /// 结果：hegemon = 第一名成了霸权；weak = 第一名没过门槛（菜鸡互啄）；gap = 第一名的工作室两季内拿过霸权；
    /// few = 参评太少不评。
    /// </summary>
    public string Verdict { get; set; } = string.Empty;

    /// <summary>过了霸权门槛的作品数（第一名之外也过了 = 高手如云）。</summary>
    public int Contenders { get; set; }
}

public sealed class ChartEntry
{
    public int Rank { get; set; }

    public string Title { get; set; } = string.Empty;

    public string StudioName { get; set; } = string.Empty;

    /// <summary>对手工作室 ID（0 = 本社）。</summary>
    public int StudioId { get; set; }

    public int WorkId { get; set; }

    /// <summary>平均观众。</summary>
    public long Viewers { get; set; }

    public int Evaluation { get; set; }

    /// <summary>本社拿到的星级进度点（对手 0）。</summary>
    [Newtonsoft.Json.JsonProperty(DefaultValueHandling = Newtonsoft.Json.DefaultValueHandling.Ignore)]
    public int Points { get; set; }

    [Newtonsoft.Json.JsonIgnore]
    public bool IsPlayer => StudioId == 0;
}

/// <summary>一年的潮流：显性 / 隐性潮流题材、潮流片类型（关系类型）、冷淡题材。</summary>
public sealed class Fashion
{
    public int Year { get; set; }

    /// <summary>显性潮流（业界动态公告，对手会跟风）。霸权重塑会替换它。</summary>
    public string Explicit { get; set; } = string.Empty;

    /// <summary>隐性潮流（不公告，年底揭晓；效果和显性一样）。</summary>
    public string Hidden { get; set; } = string.Empty;

    /// <summary>潮流片类型（RelationIds，不含无感情线）。</summary>
    public string Relation { get; set; } = string.Empty;

    /// <summary>冷淡题材（这一年没人想看）。</summary>
    public string Cold { get; set; } = string.Empty;

    /// <summary>显性潮流是被哪部霸权作品重塑的（空 = 年初抽的）。</summary>
    [Newtonsoft.Json.JsonProperty(DefaultValueHandling = Newtonsoft.Json.DefaultValueHandling.Ignore)]
    public string ReshapedBy { get; set; } = string.Empty;

    /// <summary>v0.27.3：去年的显性 / 隐性潮流（年初余热用；旧存档为空 = 没有余热）。</summary>
    [Newtonsoft.Json.JsonProperty(DefaultValueHandling = Newtonsoft.Json.DefaultValueHandling.Ignore)]
    public string PrevExplicit { get; set; } = string.Empty;

    [Newtonsoft.Json.JsonProperty(DefaultValueHandling = Newtonsoft.Json.DefaultValueHandling.Ignore)]
    public string PrevHidden { get; set; } = string.Empty;
}

public sealed class FashionRecord
{
    public int WeekIndex { get; set; }

    public string ElementId { get; set; } = string.Empty;
}

/// <summary>一季的霸权作品（对手或玩家）。</summary>
public sealed class Hegemon
{
    /// <summary>归属季号（离开播周最近的季初，见 CompetitionSystem.BelongSeason）。</summary>
    public int Season { get; set; }

    public string Title { get; set; } = string.Empty;

    public string StudioName { get; set; } = string.Empty;

    /// <summary>对手工作室 ID（0 = 玩家）。</summary>
    public int StudioId { get; set; }

    /// <summary>作品 ID（对手作品或玩家作品，看 StudioId）。</summary>
    public int WorkId { get; set; }

    public string ElementId { get; set; } = string.Empty;

    public long Viewers { get; set; }

    public int Evaluation { get; set; }

    /// <summary>这次霸权重塑了潮流。</summary>
    [Newtonsoft.Json.JsonProperty(DefaultValueHandling = Newtonsoft.Json.DefaultValueHandling.Ignore)]
    public bool Reshaped { get; set; }

    [Newtonsoft.Json.JsonIgnore]
    public bool IsPlayer => StudioId == 0;
}

/// <summary>一个题材的熟练度点数（玩家和对手都用；档位由点数和是否做过算出，见 GenreMasterySystem）。</summary>
public sealed class GenreMastery
{
    public string ElementId { get; set; } = string.Empty;

    public int Points { get; set; }
}

public sealed class RivalStudio
{
    public int Id { get; set; }

    /// <summary>rivals.json 里的 ID；按年份 / 出走新开的工作室为空。</summary>
    public string DefId { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public int FoundedYear { get; set; }

    public string Personality { get; set; } = string.Empty;

    /// <summary>五维能力（维度 ID → 0～100）。</summary>
    public Dictionary<string, int> Skills { get; set; } = new();

    public int Staff { get; set; }

    public long Funds { get; set; }

    /// <summary>名气 0～100（按作品评价滑动）。</summary>
    public int Reputation { get; set; }

    public Dictionary<string, int> Genres { get; set; } = new();

    public Dictionary<string, int> Slots { get; set; } = new();

    public int LongSeriesPermille { get; set; }

    /// <summary>近 4 季每季利润（新的在后）。</summary>
    public List<long> SeasonProfits { get; set; } = new();

    /// <summary>本季到目前为止的收支（季末记进 SeasonProfits）。</summary>
    public long SeasonIncome { get; set; }

    public int DebtSeasons { get; set; }

    /// <summary>季末算的市值（万）。</summary>
    public long MarketValue { get; set; }

    /// <summary>市值历史（每季一个，最多 48 个 = 12 年）。</summary>
    public List<long> ValueHistory { get; set; } = new();

    public int WorksDone { get; set; }

    public int Hits { get; set; }

    public int BestEvaluation { get; set; }

    public bool Closed { get; set; }

    public int ClosedWeek { get; set; }

    /// <summary>被哪家收购（0 = 没被收购：还在营业或解散了）。</summary>
    [Newtonsoft.Json.JsonProperty(DefaultValueHandling = Newtonsoft.Json.DefaultValueHandling.Ignore)]
    public int AcquiredBy { get; set; }

    /// <summary>题材熟练度（v0.27.2，同玩家）。有条目 = 至少 1 档。</summary>
    public List<GenreMastery> Mastery { get; set; } = new();

    /// <summary>关系类型偏好（v0.27.2，RelationIds → 权重；开新作时按它抽）。</summary>
    public Dictionary<string, int> Relations { get; set; } = new();

    /// <summary>当过几次霸权。</summary>
    [Newtonsoft.Json.JsonProperty(DefaultValueHandling = Newtonsoft.Json.DefaultValueHandling.Ignore)]
    public int Hegemonies { get; set; }
}

public sealed class RivalWork
{
    public int Id { get; set; }

    public int StudioId { get; set; }

    public string Title { get; set; } = string.Empty;

    public List<string> ElementIds { get; set; } = new();

    public string SlotId { get; set; } = string.Empty;

    public int Episodes { get; set; }

    public int GreenlitWeek { get; set; }

    public int AirStartWeek { get; set; }

    /// <summary>续作：上一部的 ID（0 = 原创）；第几季。</summary>
    public int SequelOf { get; set; }

    public int SeasonNo { get; set; } = 1;

    /// <summary>投入档‰（性格投入倍率）。</summary>
    public int BudgetPermille { get; set; }

    public long Cost { get; set; }

    // 下面开播时定下（AirStartWeek 那一周）。
    public int Strength { get; set; }

    public int Evaluation { get; set; }

    public long Viewers { get; set; }

    /// <summary>
    /// v0.27.11 算收入用的观众（= 观众按基准年的盘子折回去；0 = 旧存档，用 Viewers）。
    /// 观众随年代线性涨（和玩家比榜单用），收入已经 × 年代成本，再按人数涨会让对手越晚越肥、几乎不倒闭。
    /// </summary>
    public long RevenueViewers { get; set; }

    /// <summary>已到账收入（播出中每周一话，完结时补 BD / 商品）。</summary>
    public long Revenue { get; set; }

    public bool Aired { get; set; }

    public bool Finished { get; set; }

    /// <summary>关系类型（v0.27.2，RelationIds；空 = 旧存档，按无感情线）。</summary>
    [Newtonsoft.Json.JsonProperty(DefaultValueHandling = Newtonsoft.Json.DefaultValueHandling.Ignore)]
    public string Relation { get; set; } = string.Empty;

    public int AirEndWeek => AirStartWeek + Episodes;
}

public sealed class RivalNews
{
    public int WeekIndex { get; set; }

    public string Text { get; set; } = string.Empty;
}
