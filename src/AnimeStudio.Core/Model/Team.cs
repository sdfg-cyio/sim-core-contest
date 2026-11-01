using System.Collections.Generic;

namespace AnimeStudio.Core.Model;

/// <summary>
/// 团队（设计 §4）：一间办公室里的一群人。v0.5 起一个团队 = 一间房，房间容量即团队人数上限。
/// 作品直接交给团队（AnimeWork.TeamId），团队只用本队成员（Employee.TeamId）排班，团队之间互不干涉。
/// 成员关系存在员工身上（Employee.TeamId），这里不重复存成员列表，避免两处不一致。
/// 默契系统暂缓（v0.5 决定不做）。班长效果见 QualitySystem（v0.33：只往上拉 + 超门槛加分）。
/// </summary>
public sealed class Team
{
    /// <summary>开局自带的一号团队 ID。新员工、新作品默认归属它。</summary>
    public const int StartingTeamId = 1;

    /// <summary>未分配团队（待命）：不参与任何排班。</summary>
    public const int NoTeam = 0;

    /// <summary>开局团队名（也用于 v2→v3 迁移补建的默认团队）。</summary>
    public const string StartingTeamName = "一号团队";

    public int Id { get; set; }

    public string Name { get; set; } = string.Empty;

    /// <summary>房间容量：团队人数上限（含班长）。</summary>
    public int RoomCapacity { get; set; }

    /// <summary>班长员工 ID，0 = 未设。必须是本队成员。</summary>
    public int LeaderId { get; set; }

    /// <summary>
    /// 专业部门类型（v0.14，departments.json 的 id）。null = 制作班（接作品、参与排班）；
    /// 非 null = 专业部门（不接作品、不进流水线人员池，只执行工程包）。null 不写进快照。
    /// </summary>
    [Newtonsoft.Json.JsonProperty(NullValueHandling = Newtonsoft.Json.NullValueHandling.Ignore)]
    public string? DepartmentTypeId { get; set; }

    /// <summary>升级（v0.39，departments.json 的 upgrades id，例：音响部的自建录音棚）。空不写进快照。</summary>
    public List<string> Upgrades { get; set; } = new();

    public bool ShouldSerializeUpgrades() => Upgrades.Count > 0;

    [Newtonsoft.Json.JsonIgnore]
    public bool IsDepartment => DepartmentTypeId is not null;

    /// <summary>培养室的课程方向（v0.24.1，技能维度；"refresher" = 进修）。null 不写进快照。</summary>
    [Newtonsoft.Json.JsonProperty(NullValueHandling = Newtonsoft.Json.NullValueHandling.Ignore)]
    public string? Course { get; set; }

    /// <summary>培养室的档次（v0.27.4，talent.trainingTiers 的 id；null = 第一档）。null 不写进快照。</summary>
    [Newtonsoft.Json.JsonProperty(NullValueHandling = Newtonsoft.Json.NullValueHandling.Ignore)]
    public string? CourseTier { get; set; }

    /// <summary>质量部挂靠的作品（v0.40，0 = 没挂；作品评价后自动解除）。0 不写进快照。</summary>
    [Newtonsoft.Json.JsonProperty(DefaultValueHandling = Newtonsoft.Json.DefaultValueHandling.Ignore)]
    public int AttachedWorkId { get; set; }

    /// <summary>质量部挂靠修崩坏攒下的修复点零头（v0.40）。0 不写进快照。</summary>
    [Newtonsoft.Json.JsonProperty(DefaultValueHandling = Newtonsoft.Json.DefaultValueHandling.Ignore)]
    public int RepairPoints { get; set; }

    /// <summary>人力部进行中的猎头单（v0.40）：要的职种、人才档次 id。null = 没有。</summary>
    [Newtonsoft.Json.JsonProperty(NullValueHandling = Newtonsoft.Json.NullValueHandling.Ignore)]
    public string? HeadhuntJob { get; set; }

    [Newtonsoft.Json.JsonProperty(NullValueHandling = Newtonsoft.Json.NullValueHandling.Ignore)]
    public string? HeadhuntTier { get; set; }

    /// <summary>猎头单已经找了几周（v0.40）。0 不写进快照。</summary>
    [Newtonsoft.Json.JsonProperty(DefaultValueHandling = Newtonsoft.Json.DefaultValueHandling.Ignore)]
    public int HeadhuntWeeks { get; set; }
}
