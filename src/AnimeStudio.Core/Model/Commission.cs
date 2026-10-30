using System.Collections.Generic;
using AnimeStudio.Core.Common;
using AnimeStudio.Core.Rules;
using Newtonsoft.Json;

namespace AnimeStudio.Core.Model;

/// <summary>
/// 委托（v0.26）：挂在公告板上时是一张委托书（GameState.Commissions）；接下后整张挂到作品上（AnimeWork.Commission），
/// 同一个对象继续记录付款和条款结果。作品有 Commission = 承包；没有 = 自主出资。见 CommissionSystem。
/// </summary>
public sealed class Commission
{
    public int Id { get; set; }

    public string ClientId { get; set; } = string.Empty;

    /// <summary>委托方公司名（装饰；新闻、看板显示）。</summary>
    public string ClientName { get; set; } = string.Empty;

    /// <summary>档次（balance.commission.grades 的下标）。</summary>
    public int Grade { get; set; }

    /// <summary>委托方要的企划名（原创 = 暂定名，可以改；改编 = 原作名）。</summary>
    public string Title { get; set; } = string.Empty;

    /// <summary>正片话数（12 / 24）。</summary>
    public int Episodes { get; set; }

    /// <summary>指定时段（空 = 不指定）。</summary>
    [JsonProperty(DefaultValueHandling = DefaultValueHandling.Ignore)]
    public string SlotId { get; set; } = string.Empty;

    /// <summary>改编：委托方已办好授权的原作（立项时变成委托方持有的 IP，不收版权费）。null = 原创企划。</summary>
    [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
    public RightsOffer? Source { get; set; }

    /// <summary>原创企划：指定主题材。</summary>
    [JsonProperty(DefaultValueHandling = DefaultValueHandling.Ignore)]
    public string ElementId { get; set; } = string.Empty;

    /// <summary>作品预算档至少多高（rank，v0.31：泡面 0、节约 1、标准 2、精良 3、剧场级 4；普通委托 1，精良委托 3）。</summary>
    public int MinTierRank { get; set; } = 1;

    /// <summary>最晚开播周（含）。</summary>
    public int AirByWeek { get; set; }

    public int MinReputation { get; set; }

    /// <summary>制作费总额（万）。</summary>
    public long Fee { get; set; }

    /// <summary>v0.27 按实绩报价的‰（已乘进 Fee，显示用；0 = 没按实绩报价，旧存档 / 合成委托）。</summary>
    [JsonProperty(DefaultValueHandling = DefaultValueHandling.Ignore)]
    public int TrackPermille { get; set; }

    /// <summary>v0.27 参股分成‰（授权、配信、完结收益按这个比例分给工作室；0 = 纯承包，旧存档）。</summary>
    [JsonProperty(DefaultValueHandling = DefaultValueHandling.Ignore)]
    public int SharePermille { get; set; }

    /// <summary>委托书挂到这一周还没人接就撤掉。</summary>
    public int ExpiresWeek { get; set; }

    public List<CommissionClause> Clauses { get; } = new();

    // ---- 接下之后 ----

    /// <summary>已付制作费（预付 + 按话）。</summary>
    [JsonProperty(DefaultValueHandling = DefaultValueHandling.Ignore)]
    public long Paid { get; set; }

    /// <summary>已经付过的正片话数。</summary>
    [JsonProperty(DefaultValueHandling = DefaultValueHandling.Ignore)]
    public int PaidEpisodes { get; set; }

    /// <summary>条款奖金合计（正）与扣款合计（负）。</summary>
    [JsonProperty(DefaultValueHandling = DefaultValueHandling.Ignore)]
    public long ClauseNet { get; set; }

    /// <summary>完结结算过了。</summary>
    [JsonProperty(DefaultValueHandling = DefaultValueHandling.Ignore)]
    public bool Settled { get; set; }
}

/// <summary>委托书上的一条条款（生成时就把阈值、声优、题材定死，判定统一走规则引擎）。</summary>
public sealed class CommissionClause
{
    public string TemplateId { get; set; } = string.Empty;

    /// <summary>bonus / kpi。</summary>
    public string Kind { get; set; } = string.Empty;

    /// <summary>premiere / evaluation。</summary>
    public string Timing { get; set; } = string.Empty;

    /// <summary>委托书上的那句话（生成时填好）。</summary>
    public string Text { get; set; } = string.Empty;

    /// <summary>成立条件（作品上下文）。</summary>
    public List<ConditionDef> Conditions { get; } = new();

    /// <summary>达成拿多少（万）。</summary>
    public long Reward { get; set; }

    /// <summary>对赌没达成扣多少（万，正数）。</summary>
    [JsonProperty(DefaultValueHandling = DefaultValueHandling.Ignore)]
    public long Penalty { get; set; }

    /// <summary>0 = 还没判；1 = 达成；-1 = 没达成。</summary>
    [JsonProperty(DefaultValueHandling = DefaultValueHandling.Ignore)]
    public int Result { get; set; }
}

public static class CommissionKinds
{
    public const string Bonus = "bonus";
    public const string Kpi = "kpi";

    /// <summary>v0.27 交付底线（每张委托书隐含一条）：达到不加钱，没达到扣钱、算没守约，但不算对赌。</summary>
    public const string Floor = "floor";

    public const string Premiere = "premiere";
    public const string Evaluation = "evaluation";
}

/// <summary>委托事件：签约（预付）、一条条款判定、完结结算。</summary>
public sealed class CommissionEvent : GameEvent
{
    public string WorkTitle { get; }

    public string ClientName { get; }

    /// <summary>signed / clause / settled。</summary>
    public string Stage { get; }

    /// <summary>这一下到账（负 = 扣钱）。</summary>
    public long Amount { get; }

    /// <summary>clause：条款原文；settled：空。</summary>
    public string Text { get; }

    /// <summary>clause：是否达成；settled：对赌全部达成且没有落下。</summary>
    public bool Met { get; }

    public CommissionEvent(int weekIndex, string workTitle, string clientName, string stage, long amount, string text, bool met) : base(weekIndex)
    {
        WorkTitle = workTitle;
        ClientName = clientName;
        Stage = stage;
        Amount = amount;
        Text = text;
        Met = met;
    }
}
