using Newtonsoft.Json;

namespace AnimeStudio.Core.Model;

/// <summary>
/// 版权合作（v0.42，见 Sim/CollabSystem）：一份邀约 / 合约。邀约在 GameState.CollabOffers，签下后移到 CollabDeals（到期保留记录）。
/// 显示的数字：合作方、档次、授权金、分成、合约期、是否独占。
/// 不显示的：翻车率、分成口径、合作方表现、翻车周——v0.42 由类和档次决定；v0.43 协议文案的句子改这些字段，结算代码不动。
/// </summary>
public sealed class CollabDeal
{
    public int Id { get; set; }

    public int IpId { get; set; }

    /// <summary>类（balance.collab.kinds 的 id）。</summary>
    public string Kind { get; set; } = string.Empty;

    public string Partner { get; set; } = string.Empty;

    /// <summary>合作方档次（balance.collab.tiers 的 id）。</summary>
    public string Tier { get; set; } = string.Empty;

    /// <summary>授权金（万，签约时到账）。</summary>
    public long Fee { get; set; }

    /// <summary>分成比例‰（显示的数）。</summary>
    public int SharePermille { get; set; }

    [JsonProperty(DefaultValueHandling = DefaultValueHandling.Ignore)]
    public bool Exclusive { get; set; }

    public int TermWeeks { get; set; }

    /// <summary>邀约到这一周（不含）作废。</summary>
    public int ExpiresWeek { get; set; }

    // ---- 不显示（v0.43 协议文案改这些）----

    /// <summary>翻车率‰（类 × 档次）。</summary>
    public int FlopChance { get; set; }

    /// <summary>分成口径‰：1000 = 按销售额；「按净利润计算」之类的句子会压低它。</summary>
    public int ShareBasisPermille { get; set; } = 1000;

    /// <summary>翻车时掉粉‰（类定；「乙方可自行调整角色设定」之类的句子会加重）。</summary>
    public int FlopFanPermille { get; set; }

    // ---- 签约后 ----

    /// <summary>签约周（0 = 还是邀约）。</summary>
    [JsonProperty(DefaultValueHandling = DefaultValueHandling.Ignore)]
    public int SignedWeek { get; set; }

    /// <summary>合作方表现‰（签约时掷，玩家看不到）。</summary>
    [JsonProperty(DefaultValueHandling = DefaultValueHandling.Ignore)]
    public int Performance { get; set; }

    /// <summary>签约时的热度‰（之后每期分成按 当前热度 ÷ 它 缩放）。</summary>
    [JsonProperty(DefaultValueHandling = DefaultValueHandling.Ignore)]
    public int SignHeat { get; set; }

    /// <summary>翻车周（0 = 不翻车；签约时掷，到这一周才公开）。</summary>
    [JsonProperty(DefaultValueHandling = DefaultValueHandling.Ignore)]
    public int FlopWeek { get; set; }

    [JsonProperty(DefaultValueHandling = DefaultValueHandling.Ignore)]
    public bool Flopped { get; set; }

    /// <summary>累计分成（万，不含授权金）。</summary>
    [JsonProperty(DefaultValueHandling = DefaultValueHandling.Ignore)]
    public long ShareRevenue { get; set; }

    /// <summary>累计掉粉 / 涨粉（人）。</summary>
    [JsonProperty(DefaultValueHandling = DefaultValueHandling.Ignore)]
    public long FansLost { get; set; }

    [JsonProperty(DefaultValueHandling = DefaultValueHandling.Ignore)]
    public long FansGained { get; set; }

    [JsonProperty(DefaultValueHandling = DefaultValueHandling.Ignore)]
    public bool Ended { get; set; }

    [JsonIgnore]
    public int EndWeek => SignedWeek + TermWeeks;

    [JsonIgnore]
    public bool Active => SignedWeek > 0 && !Ended;
}
