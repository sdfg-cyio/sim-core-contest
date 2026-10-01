using System.Collections.Generic;

namespace AnimeStudio.Core.Model;

/// <summary>
/// 一张工程包订单（v0.14）：某个部门为某部作品做一件具体的活。
/// 下单时已付清预算、锁定参与成员；WeeksLeft 归零那周结算成功度与效果，随后从进行中列表移除（记录保留在 Completed）。
/// </summary>
public sealed class DepartmentJob
{
    public int Id { get; set; }

    public string PackageId { get; set; } = string.Empty;

    /// <summary>执行的部门（Team.Id）。</summary>
    public int TeamId { get; set; }

    public int WorkId { get; set; }

    /// <summary>episodes 目标的话（EpisodeId）；work 目标为空。</summary>
    public List<int> EpisodeIds { get; set; } = new();

    /// <summary>参与成员（被占用，不能同时做别的包）。</summary>
    public List<int> StaffIds { get; set; } = new();

    public int StartWeek { get; set; }

    public int WeeksLeft { get; set; }

    /// <summary>实付预算（资产折扣后）。</summary>
    public int Cost { get; set; }

    /// <summary>成功度‰（完成时写入；进行中为 0）。</summary>
    public int Power { get; set; }

    public bool Completed { get; set; }

    /// <summary>外单（v0.15）：WorkId = 0，完成时按成功度领取这笔报酬。0 不写进快照。</summary>
    [Newtonsoft.Json.JsonProperty(DefaultValueHandling = Newtonsoft.Json.DefaultValueHandling.Ignore)]
    public int ExternalPayout { get; set; }

    /// <summary>来自哪张外单邀约（v0.15；用于邀约 Id 不复用）。0 不写进快照。</summary>
    [Newtonsoft.Json.JsonProperty(DefaultValueHandling = Newtonsoft.Json.DefaultValueHandling.Ignore)]
    public int OfferId { get; set; }

    [Newtonsoft.Json.JsonIgnore]
    public bool IsExternal => WorkId == 0;
}

/// <summary>
/// 外单邀约（v0.15）：别家工作室想买某个部门的工程包。玩家接单（AcceptOfferCommand）或放着让它过期。
/// 接单后变成一张 WorkId = 0 的 DepartmentJob；预算由委托方出，完成时按成功度领报酬。
/// </summary>
public sealed class ExternalOffer
{
    public int Id { get; set; }

    public int TeamId { get; set; }

    public string PackageId { get; set; } = string.Empty;

    /// <summary>份数（episodes 目标的包：几话；work 目标为 1）。</summary>
    public int Units { get; set; } = 1;

    /// <summary>全额报酬（万日元）。</summary>
    public int Payout { get; set; }

    /// <summary>这一周结束前不接就过期。</summary>
    public int ExpiresWeek { get; set; }

    /// <summary>是否旺季的单（报酬更高）。</summary>
    public bool BusySeason { get; set; }
}

/// <summary>部门资产（v0.14）：「部门 × 工程包 × 题材」的等级。同题材再做这个包时预算打折（续作更省）。</summary>
public sealed class DepartmentAsset
{
    public int TeamId { get; set; }

    public string PackageId { get; set; } = string.Empty;

    public string ElementId { get; set; } = string.Empty;

    public int Level { get; set; }
}
