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

    /// <summary>已到账收入（播出中每周一话，完结时补 BD / 商品）。</summary>
    public long Revenue { get; set; }

    public bool Aired { get; set; }

    public bool Finished { get; set; }

    public int AirEndWeek => AirStartWeek + Episodes;
}

public sealed class RivalNews
{
    public int WeekIndex { get; set; }

    public string Text { get; set; } = string.Empty;
}
