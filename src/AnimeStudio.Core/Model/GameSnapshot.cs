using System.Collections.Generic;
using AnimeStudio.Core.Common;

namespace AnimeStudio.Core.Model;

/// <summary>
/// GameState 的可序列化快照（存档权威数据）。
/// 序列化使用 Newtonsoft.Json；快照内只有有序 List 与整数（员工、作品、话、工序、待决事项），没有字典和浮点，
/// 序列化文本即规范化形式——双运行对比文本即可验证确定性（不用 GetHashCode）。
/// 兼容性由 SchemaVersion + 迁移链保证：读档时 GameState.Restore 调用 SnapshotMigrations 逐级迁移到当前版本；
/// 字段只增不改语义；每次提升版本时在 tests/fixtures/saves/ 新增对应版本快照（旧的永不删除）。
/// </summary>
public sealed class GameSnapshot
{
    /// <summary>快照结构版本（SnapshotMigrations.CurrentVersion）。v0.4 及以前的快照无此字段（读入为 0）。</summary>
    public int SchemaVersion { get; set; }

    public int WeekIndex { get; set; }

    public int StartYear { get; set; }

    public RngState PipelineRng { get; set; }

    public RngState EventRng { get; set; }

    public RngState ContentRng { get; set; }

    /// <summary>团队（v3 起）。按 Id 升序。</summary>
    public List<Team> Teams { get; set; } = new();

    public List<Employee> Employees { get; set; } = new();

    public List<AnimeWork> Works { get; set; } = new();

    public List<PendingDecision> PendingDecisions { get; set; } = new();

    public List<string> OvertimeProcessIds { get; set; } = new();

    /// <summary>待处理事件（v5 起）。</summary>
    public List<PendingIncident> PendingIncidents { get; set; } = new();

    /// <summary>已处理事件记录（v5 起）。</summary>
    public List<PendingIncident> IncidentLog { get; set; } = new();

    /// <summary>事件冷却（v5 起）。</summary>
    public List<IncidentCooldown> IncidentCooldowns { get; set; } = new();

    /// <summary>资金（万日元，v7 起；可以为负）。</summary>
    public long Funds { get; set; }

    /// <summary>工程包订单（v10 起，含已完成的记录）。空列表不写进快照。</summary>
    public List<DepartmentJob> DepartmentJobs { get; set; } = new();

    public bool ShouldSerializeDepartmentJobs() => DepartmentJobs.Count > 0;

    /// <summary>部门资产（v10 起）。空列表不写进快照。</summary>
    public List<DepartmentAsset> DepartmentAssets { get; set; } = new();

    public bool ShouldSerializeDepartmentAssets() => DepartmentAssets.Count > 0;

    /// <summary>存档种子（v12 起）：派生不消耗随机数的世界状态（别家占用的声优档期）。</summary>
    public ulong WorldSeed { get; set; }

    /// <summary>声优状态（v12 起，第一次接触时才建立）。空列表不写进快照。</summary>
    public List<VoiceActorState> VoiceActors { get; set; } = new();

    public bool ShouldSerializeVoiceActors() => VoiceActors.Count > 0;

    /// <summary>待接的外单（v11 起）。空列表不写进快照。</summary>
    public List<ExternalOffer> ExternalOffers { get; set; } = new();

    public bool ShouldSerializeExternalOffers() => ExternalOffers.Count > 0;

    /// <summary>角色（v6 起），按 Id 升序。</summary>
    public List<Character> Characters { get; set; } = new();

    /// <summary>角色关系热度（v6 起）。</summary>
    public List<Relationship> Relationships { get; set; } = new();

    /// <summary>IP（v15 起），按 Id 升序。</summary>
    public List<IpRecord> Ips { get; set; } = new();

    /// <summary>版权池（v15 起）。</summary>
    public List<RightsOffer> RightsOffers { get; set; } = new();

    /// <summary>版权池上次刷新的季（v15 起；-1 = 还没生成过）。</summary>
    public int RightsSeason { get; set; } = -1;

    /// <summary>下一个版权条目 Id（v15 起，下架后不复用）。</summary>
    public int NextRightsOfferId { get; set; } = 1;

    /// <summary>v0.26 委托公告板。空列表 / 默认值不写进快照。</summary>
    public List<Commission> Commissions { get; set; } = new();

    public bool ShouldSerializeCommissions() => Commissions.Count > 0;

    public int CommissionSeason { get; set; } = -1;

    public bool ShouldSerializeCommissionSeason() => CommissionSeason != -1;

    public int NextCommissionId { get; set; } = 1;

    public bool ShouldSerializeNextCommissionId() => NextCommissionId != 1;

    /// <summary>v0.24 人才市场 / 外单 / 名气。空列表不写进快照（旧档、未启用时结构不变）。</summary>
    public List<TalentCandidate> Candidates { get; set; } = new();

    public bool ShouldSerializeCandidates() => Candidates.Count > 0;

    public int TalentPeriod { get; set; } = -1;

    public int NextCandidateId { get; set; } = 1;

    public List<ContractOffer> ContractOffers { get; set; } = new();

    public bool ShouldSerializeContractOffers() => ContractOffers.Count > 0;

    public List<ContractJob> Contracts { get; set; } = new();

    public bool ShouldSerializeContracts() => Contracts.Count > 0;

    public int NextContractId { get; set; } = 1;

    public int ContractStanding { get; set; }

    public bool ShouldSerializeContractStanding() => ContractStanding != 0;

    public int ReputationBonus { get; set; }

    public bool ShouldSerializeReputationBonus() => ReputationBonus != 0;

    /// <summary>工作室评级（v0.27）。0 = 旧存档没有，读档时换算。</summary>
    public int StudioStars { get; set; }

    public bool ShouldSerializeStudioStars() => StudioStars != 0;

    public int StarProgress { get; set; }

    public bool ShouldSerializeStarProgress() => StarProgress != 0;

    public int StarSinceWeek { get; set; }

    public bool ShouldSerializeStarSinceWeek() => StarSinceWeek != 0;

    public List<StarGain> StarLog { get; set; } = new();

    public bool ShouldSerializeStarLog() => StarLog.Count > 0;

    /// <summary>业界（v0.27 对手工作室模拟）。旧存档没有，读档后第一次推进时按当时年份开局。</summary>
    public RivalMarket? Market { get; set; }

    public bool ShouldSerializeMarket() => Market is not null;

    /// <summary>已建的特殊房间（v0.27～v0.38，只读旧档）：v0.39 读档时录音棚换成音响部升级或退费（DepartmentSystem.MigrateLegacy）。不再写。</summary>
    public List<string> Rooms { get; set; } = new();

    public bool ShouldSerializeRooms() => false;

    /// <summary>v0.39 外单客户冷却、工作室品牌、音效素材库。旧存档没有 = 都没有。</summary>
    public List<ExternalCooldown> ExternalCooldowns { get; set; } = new();

    public bool ShouldSerializeExternalCooldowns() => ExternalCooldowns.Count > 0;

    public int StudioBrand { get; set; }

    public bool ShouldSerializeStudioBrand() => StudioBrand != 0;

    public int StudioBrandWeek { get; set; }

    public bool ShouldSerializeStudioBrandWeek() => StudioBrandWeek != 0;

    public int SfxLibraryTenths { get; set; }

    public bool ShouldSerializeSfxLibraryTenths() => SfxLibraryTenths != 0;

    public int SfxLibraryCraft { get; set; }

    public bool ShouldSerializeSfxLibraryCraft() => SfxLibraryCraft != 0;

    /// <summary>v0.41 周边商品线、适配记录。旧存档没有 = 都没有。</summary>
    public List<MerchLine> MerchLines { get; set; } = new();

    public bool ShouldSerializeMerchLines() => MerchLines.Count > 0;

    public int NextMerchLineId { get; set; } = 1;

    public bool ShouldSerializeNextMerchLineId() => NextMerchLineId != 1;

    public List<AdaptationRecord> AdaptationRecords { get; set; } = new();

    public bool ShouldSerializeAdaptationRecords() => AdaptationRecords.Count > 0;

    /// <summary>v0.44 大事记。旧存档没有 = 空。</summary>
    public List<ChronicleEntry> Chronicle { get; set; } = new();

    public bool ShouldSerializeChronicle() => Chronicle.Count > 0;

    /// <summary>v0.42 版权合作邀约、合约、商务拓展。旧存档没有 = 都没有。</summary>
    public List<CollabDeal> CollabOffers { get; set; } = new();

    public bool ShouldSerializeCollabOffers() => CollabOffers.Count > 0;

    public List<CollabDeal> CollabDeals { get; set; } = new();

    public bool ShouldSerializeCollabDeals() => CollabDeals.Count > 0;

    public int NextCollabId { get; set; } = 1;

    public bool ShouldSerializeNextCollabId() => NextCollabId != 1;

    public int CollabSeason { get; set; }

    public bool ShouldSerializeCollabSeason() => CollabSeason != 0;

    public int BizDevUntilWeek { get; set; }

    public bool ShouldSerializeBizDevUntilWeek() => BizDevUntilWeek != 0;

    /// <summary>v0.29 银行：这一局开了银行、连续超额周数、破产。旧存档没有 = 没开银行（资金为负没有后果）。</summary>
    public bool BankEnabled { get; set; }

    public bool ShouldSerializeBankEnabled() => BankEnabled;

    public int OverLimitWeeks { get; set; }

    public bool ShouldSerializeOverLimitWeeks() => OverLimitWeeks != 0;

    /// <summary>v0.29 银行：最近几周周末资产（额度取最高值）。没有 = 只看当前资产（v29 早期存档、旧档）。</summary>
    public List<long> RecentAssets { get; set; } = new();

    public bool ShouldSerializeRecentAssets() => RecentAssets.Count > 0;

    public bool Bankrupt { get; set; }

    public bool ShouldSerializeBankrupt() => Bankrupt;

    /// <summary>v0.29 声优池：出道的新声优、上次年度更新的年份。旧存档没有 = 读档后第一次推进时初始化。</summary>
    public List<Data.VoiceActorDef> DebutVoiceActors { get; set; } = new();

    public bool ShouldSerializeDebutVoiceActors() => DebutVoiceActors.Count > 0;

    public int VoicePoolYear { get; set; }

    public bool ShouldSerializeVoicePoolYear() => VoicePoolYear != 0;

    /// <summary>题材熟练度（v0.27.2）。v27 及以前由迁移按已有作品回算。</summary>
    public List<GenreMastery> GenreMastery { get; set; } = new();

    public bool ShouldSerializeGenreMastery() => GenreMastery.Count > 0;

    /// <summary>开局选的擅长题材（v0.27.2）。空不写。</summary>
    [Newtonsoft.Json.JsonProperty(DefaultValueHandling = Newtonsoft.Json.DefaultValueHandling.Ignore)]
    public string SpecialtyGenre { get; set; } = string.Empty;

    /// <summary>研究（v0.34）。null 不写 = 不开研究。</summary>
    [Newtonsoft.Json.JsonProperty(NullValueHandling = Newtonsoft.Json.NullValueHandling.Ignore)]
    public ResearchState? Research { get; set; }
}
