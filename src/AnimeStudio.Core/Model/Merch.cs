using System.Collections.Generic;
using Newtonsoft.Json;

namespace AnimeStudio.Core.Model;

/// <summary>
/// 周边商品线（v0.41，见 Sim/MerchSystem）：一个 IP 的一类周边印一个对象。不模拟生产和售卖流程，只算盈利。
/// 关线后保留记录（Closed），IP 的周边收入按它汇总。
/// </summary>
public sealed class MerchLine
{
    public int Id { get; set; }

    public int IpId { get; set; }

    /// <summary>类（balance.merch.kinds 的 id）。</summary>
    public string Kind { get; set; } = string.Empty;

    /// <summary>印什么（MerchTargets）。</summary>
    public string Target { get; set; } = string.Empty;

    /// <summary>印的角色（印人物 1 个、人物 × 人物 2 个、人物 + 题材 1 个）。</summary>
    public List<int> CharacterIds { get; set; } = new();

    /// <summary>印的题材（印题材、人物 + 题材）。</summary>
    [JsonProperty(DefaultValueHandling = DefaultValueHandling.Ignore)]
    public string ElementId { get; set; } = string.Empty;

    /// <summary>底本作品（唱片 / 出版读它的维度质量；0 = 不要底本）。</summary>
    [JsonProperty(DefaultValueHandling = DefaultValueHandling.Ignore)]
    public int BaseWorkId { get; set; }

    /// <summary>售价（日元）。</summary>
    public int Price { get; set; }

    /// <summary>累计做了多少件 / 卖了多少件。</summary>
    public int Produced { get; set; }

    public int Sold { get; set; }

    public int OpenedWeek { get; set; }

    /// <summary>到这一周（含）之前数量和价格不能改。</summary>
    public int LockedUntilWeek { get; set; }

    /// <summary>累计收入 / 成本（万日元）。</summary>
    public long Revenue { get; set; }

    public long Cost { get; set; }

    /// <summary>收入不足 1 万日元的零头（日元，下周接着累计）。</summary>
    [JsonProperty(DefaultValueHandling = DefaultValueHandling.Ignore)]
    public long YenCarry { get; set; }

    [JsonProperty(DefaultValueHandling = DefaultValueHandling.Ignore)]
    public bool Closed { get; set; }

    [JsonIgnore]
    public int Stock => Produced - Sold;
}

/// <summary>适配记录的种类（v0.41 市场部）。</summary>
public static class AdaptationKinds
{
    /// <summary>主题材 × 副题材。</summary>
    public const string GenreGenre = "genre-genre";

    /// <summary>题材 × 人群。</summary>
    public const string GenreGroup = "genre-group";

    /// <summary>题材 × 时段。</summary>
    public const string GenreSlot = "genre-slot";

    /// <summary>关系类型 × 调性。</summary>
    public const string RelationMood = "relation-mood";

    public static readonly IReadOnlyList<string> All = new[] { GenreGenre, GenreGroup, GenreSlot, RelationMood };
}

/// <summary>
/// 适配记录（v0.41 市场部覆盖率 20% 起，作品完结时记）：本工作室做过的组合实际怎么样。永久保留，覆盖率掉了也不丢，只是不再新增。
/// 同一组合做过多次只留评价最好的那次（Times 记次数）。
/// </summary>
public sealed class AdaptationRecord
{
    public string Kind { get; set; } = string.Empty;

    public string A { get; set; } = string.Empty;

    public string B { get; set; } = string.Empty;

    /// <summary>实际匹配档：题材 × 题材 = 搭配表半档；题材 × 人群 = 这群人的吸引度‰；其余 0。</summary>
    [JsonProperty(DefaultValueHandling = DefaultValueHandling.Ignore)]
    public int Tier { get; set; }

    public int WorkId { get; set; }

    public string WorkTitle { get; set; } = string.Empty;

    public int Evaluation { get; set; }

    /// <summary>观众反应：最终观众（题材 × 人群 = 这群人在最终观众里的人数）。</summary>
    public long Viewers { get; set; }

    public int Times { get; set; } = 1;

    public int Week { get; set; }
}
