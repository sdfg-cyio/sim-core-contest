using System.Collections.Generic;
using Newtonsoft.Json;

namespace AnimeStudio.Core.Model;

/// <summary>
/// 人才市场上的一名候选人（v0.24，见 TalentSystem）。Employee 是招进来以后的样子（含隐藏的真实技能与天赋上限）；
/// 界面只能看 Shown* / Impression / Hint，知名候选人的技能准确显示。
/// </summary>
public sealed class TalentCandidate
{
    public int Id { get; set; }

    /// <summary>档位（balance.talent.tiers 的 id）。</summary>
    public string TierId { get; set; } = string.Empty;

    public Employee Employee { get; set; } = new();

    /// <summary>要价（周薪，万）。</summary>
    public int AskSalary { get; set; }

    /// <summary>挂牌到这一周（不含）：过了就被别家签走。</summary>
    public int ExpiresWeek { get; set; }

    /// <summary>要求工作室名气（0～4）。</summary>
    public int MinReputation { get; set; }

    /// <summary>显示给玩家的主维度技能区间（知名候选人 Min = Max = 真实值）。</summary>
    public int ShownMin { get; set; }

    public int ShownMax { get; set; }

    /// <summary>面试印象（S A B C D）。</summary>
    public string Impression { get; set; } = string.Empty;

    /// <summary>天赋暗示（「学东西很快」…；空 = 没看出什么）。</summary>
    [JsonProperty(DefaultValueHandling = DefaultValueHandling.Ignore)]
    public string Hint { get; set; } = string.Empty;

    /// <summary>猎头找来的（v0.40）：只给本工作室，刷新人才市场时不清掉，到 ExpiresWeek 才走。</summary>
    [JsonProperty(DefaultValueHandling = DefaultValueHandling.Ignore)]
    public bool Exclusive { get; set; }
}

/// <summary>别家工作室发来的整话外包单（グロス請け，v0.24）：派 Staff 人做 Weeks 周，按完成质量结算。</summary>
public sealed class ContractOffer
{
    public int Id { get; set; }

    public string Client { get; set; } = string.Empty;

    public int Staff { get; set; }

    public int Weeks { get; set; }

    /// <summary>满额报酬（万）。</summary>
    public int Pay { get; set; }

    public int ExpiresWeek { get; set; }
}

/// <summary>正在做的外单：派出去的成员这几周不参加本社排班。</summary>
public sealed class ContractJob
{
    public int Id { get; set; }

    public string Client { get; set; } = string.Empty;

    public int TeamId { get; set; }

    public List<int> StaffIds { get; set; } = new();

    public int WeeksLeft { get; set; }

    public int Pay { get; set; }
}
