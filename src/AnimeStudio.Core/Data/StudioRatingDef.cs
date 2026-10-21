using System.Collections.Generic;

namespace AnimeStudio.Core.Data;

/// <summary>
/// 工作室评级（v0.27，balance.json 的 studioRating 段；names 为空 = 不启用，名气照旧按 v0.24 公式）。
/// 阶梯式、只升不降：每一档有一根进度条（bars[星-1] 点），各来源往条里加点，满了就升一星。
/// 防止短时间连升：
///   一次加点超出这根条的部分，只有 carryPermille‰ 带进下一根条（一部爆款最多连升一星）；
///   每一档至少待 minWeeksPerStar 周才能升（条满了也要等，等够了下周自动升）。
/// 星数上限 = bars.Count + 1；names 比这多的档（6★ 全球瞩目）只显示、暂时到不了（等海外市场）。
/// </summary>
public sealed class StudioRatingDef
{
    /// <summary>各星的名字（1★ 起）。</summary>
    public List<string> Names { get; set; } = new();

    /// <summary>从 n★ 升到 (n+1)★ 要的点数（下标 0 = 1★→2★）。越往上越长。</summary>
    public List<int> Bars { get; set; } = new();

    public int CarryPermille { get; set; } = 300;

    public int MinWeeksPerStar { get; set; }

    /// <summary>作品完结：评价 → 点数（分段线性）。不到最低点的 = 0，烂作品不扣分（只升不降）。</summary>
    public List<CurvePoint> EvaluationPoints { get; set; } = new();

    /// <summary>承包作品的评价点数只算这么多‰（作品挂的是委员会的名，业内知道是你做的）。</summary>
    public int CommissionedPermille { get; set; } = 1000;

    /// <summary>承包守约 / 每条达成的对赌各加多少点（业界信誉）。</summary>
    public int KeptPoints { get; set; }

    public int KpiPoints { get; set; }

    /// <summary>自家 IP（非委托方持有）完结时按 IP 评级（0～5）加点：ipRatingPoints[评级]。</summary>
    public List<int> IpRatingPoints { get; set; } = new();

    /// <summary>制作班外单做得好（v0.24）加多少点。</summary>
    public int ContractPoints { get; set; }

    /// <summary>本社作品拿下季霸权（v0.27.9）加多少点；承包作品 × commissionedPermille。对手拿霸权是名气 +hegemonReputation。</summary>
    public int HegemonPoints { get; set; }

    /// <summary>
    /// v0.27.10 季度榜：本社作品第 n 名加 chartPoints[n−1] 点（列表外 = 0）；成了霸权的那部只拿 hegemonPoints、不再叠加。
    /// 承包作品 × commissionedPermille。
    /// </summary>
    public List<int> ChartPoints { get; set; } = new();

    /// <summary>
    /// v0.27.11 季度榜拿点数的评价下限（0 = 不限）：观众多但评价低的作品照样上榜，但不算业界认可、不加星级进度
    /// （配信档的低成本异世界在晚开局时观众盘子最大，否则烂片也能靠榜单点数升星）。
    /// </summary>
    public int ChartMinEvaluation { get; set; }

    /// <summary>
    /// v0.27.13 季度榜点数按评价打折‰（x = 评价，y = 拿几成；空 = 不打折）：榜单只排人气，名气看质量。
    /// 在 chartMinEvaluation 之后再乘（低于下限仍然是 0）。
    /// </summary>
    public List<CurvePoint> ChartEvaluationCurve { get; set; } = new();

    /// <summary>开局星数：按开局类型（standard / mid / tiny / minimum / rich）；没写的 = 1。</summary>
    public Dictionary<string, int> StartStars { get; set; } = new();

    /// <summary>看板「最近的评级进度」保留几条。</summary>
    public int LogSize { get; set; } = 8;

    public bool Enabled => Names.Count > 0 && Bars.Count > 0;

    /// <summary>现在能到的最高星（names 里更高的档还没有获取途径）。</summary>
    public int MaxStars => Bars.Count + 1;
}
