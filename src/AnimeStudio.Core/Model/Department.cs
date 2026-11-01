using System.Collections.Generic;

namespace AnimeStudio.Core.Model;

/// <summary>
/// 一张工程包订单（v0.14）：某个部门为某部作品做一件具体的活。
/// 下单时已付清预算、锁定参与成员；WeeksLeft 归零那周结算成功度与效果，随后从进行中列表移除（记录保留在 Completed）。
/// v0.39：外单（OfferId &gt; 0）、工作室 / IP 目标的包（WorkId = 0）、占人到播完的包（Holding）、常驻包（Ongoing）。
/// </summary>
public sealed class DepartmentJob
{
    public int Id { get; set; }

    /// <summary>工程包 id；外单为空（v0.39 起外单记 ExternalJobId）。旧档外单记的是被买走的工程包。</summary>
    public string PackageId { get; set; } = string.Empty;

    /// <summary>执行的部门（Team.Id）。</summary>
    public int TeamId { get; set; }

    /// <summary>作品；外单、工作室目标、IP 目标的包为 0。</summary>
    public int WorkId { get; set; }

    /// <summary>episodes 目标的话（EpisodeId）；work 目标为空。</summary>
    public List<int> EpisodeIds { get; set; } = new();

    /// <summary>参与成员（被占用，不能同时做别的包）。</summary>
    public List<int> StaffIds { get; set; } = new();

    public int StartWeek { get; set; }

    /// <summary>剩余周数；常驻包（Ongoing）= 离下次扣费还有几周。</summary>
    public int WeeksLeft { get; set; }

    /// <summary>实付预算（资产折扣后；常驻包为累计扣费）。</summary>
    public int Cost { get; set; }

    /// <summary>成功度‰（完成时写入；常驻包在下单时写入；进行中为 0）。</summary>
    public int Power { get; set; }

    public bool Completed { get; set; }

    /// <summary>外单（v0.15）：完成时按成功度领取这笔报酬。0 不写进快照。</summary>
    [Newtonsoft.Json.JsonProperty(DefaultValueHandling = Newtonsoft.Json.DefaultValueHandling.Ignore)]
    public int ExternalPayout { get; set; }

    /// <summary>来自哪张外单邀约（v0.15；用于邀约 Id 不复用）。0 不写进快照。</summary>
    [Newtonsoft.Json.JsonProperty(DefaultValueHandling = Newtonsoft.Json.DefaultValueHandling.Ignore)]
    public int OfferId { get; set; }

    /// <summary>v0.39 外单种类（departments.json 的 externalJobs id）。空不写。</summary>
    [Newtonsoft.Json.JsonProperty(DefaultValueHandling = Newtonsoft.Json.DefaultValueHandling.Ignore)]
    public string ExternalJobId { get; set; } = string.Empty;

    /// <summary>v0.39 角色目标的包（角色歌）。0 不写。</summary>
    [Newtonsoft.Json.JsonProperty(DefaultValueHandling = Newtonsoft.Json.DefaultValueHandling.Ignore)]
    public int CharacterId { get; set; }

    /// <summary>v0.39 IP 目标的包（粉丝社群运营）。0 不写。</summary>
    [Newtonsoft.Json.JsonProperty(DefaultValueHandling = Newtonsoft.Json.DefaultValueHandling.Ignore)]
    public int IpId { get; set; }

    /// <summary>v0.39 效果已生效、成员还占着（音响监督：占人到作品完结）。false 不写。</summary>
    [Newtonsoft.Json.JsonProperty(DefaultValueHandling = Newtonsoft.Json.DefaultValueHandling.Ignore)]
    public bool Holding { get; set; }

    /// <summary>v0.39 常驻包（粉丝社群运营）：每 WeeksLeft 归零扣一次费，停掉（StopPackageCommand）或钱不够时结束。false 不写。</summary>
    [Newtonsoft.Json.JsonProperty(DefaultValueHandling = Newtonsoft.Json.DefaultValueHandling.Ignore)]
    public bool Ongoing { get; set; }

    [Newtonsoft.Json.JsonIgnore]
    public bool IsExternal => OfferId > 0;
}

/// <summary>
/// 外单邀约（v0.15；v0.39 改成部门的具名外单）：别家公司找这个部门做一单。玩家接单（AcceptOfferCommand）或放着让它过期。
/// 接单后变成一张 DepartmentJob（OfferId &gt; 0）；预算由委托方出，完成时按成功度领报酬。
/// </summary>
public sealed class ExternalOffer
{
    public int Id { get; set; }

    public int TeamId { get; set; }

    /// <summary>v0.39 外单种类（departments.json 的 externalJobs id）。</summary>
    public string JobId { get; set; } = string.Empty;

    /// <summary>旧档（v36 及以前）的邀约：被买走的工程包。v0.39 起不再写。</summary>
    [Newtonsoft.Json.JsonProperty(DefaultValueHandling = Newtonsoft.Json.DefaultValueHandling.Ignore)]
    public string PackageId { get; set; } = string.Empty;

    /// <summary>工期（周）、占几个人（v0.39）。</summary>
    public int Weeks { get; set; }

    public int Staff { get; set; }

    /// <summary>全额报酬（万日元）。</summary>
    public int Payout { get; set; }

    /// <summary>这一周结束前不接就过期。</summary>
    public int ExpiresWeek { get; set; }

    /// <summary>是否旺季的单（报酬更高）。</summary>
    public bool BusySeason { get; set; }
}

/// <summary>v0.39 外单客户冷却：这个部门这种外单做砸了（被拒收），到 UntilWeek 之前不再来单。</summary>
public sealed class ExternalCooldown
{
    public int TeamId { get; set; }

    public string JobId { get; set; } = string.Empty;

    public int UntilWeek { get; set; }
}

/// <summary>部门资产（v0.14）：「部门 × 工程包 × 题材」的等级。同题材再做这个包时预算打折（续作更省）。</summary>
public sealed class DepartmentAsset
{
    public int TeamId { get; set; }

    public string PackageId { get; set; } = string.Empty;

    public string ElementId { get; set; } = string.Empty;

    public int Level { get; set; }
}
