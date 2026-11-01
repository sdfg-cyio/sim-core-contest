using System.Collections.Generic;
using Newtonsoft.Json;

namespace AnimeStudio.Core.Model;

/// <summary>
/// 单集的生产状态。模拟粒度 = 第几话 × 哪道工序（见 ProcessState）。
/// 话型卡、角色等配置只存 ID 引用，不持对象引用，序列化和快照都简单。
/// 三个编号各司其职：
///   EpisodeId —— 全局唯一身份（含总集篇），Command / 事件 / 待决事项一律用它引用；
///   EpisodeNo —— 制作编号（第几话），给玩家看，总集篇为 0；
///   AirSlot   —— 播出顺序（第几个播出）。
/// </summary>
public sealed class Episode
{
    /// <summary>全局唯一 ID（跨作品，1 起），创建时由 ProductionSetup 分配，永不复用、永不改变。</summary>
    public int EpisodeId { get; set; }

    /// <summary>制作编号（第几话），1 起（12 话季番为 1～12）。
    /// 总集篇等「播出占位但不占制作编号」的插入话为 0；插入总集篇不重编号正片。仅用于展示，不作引用键。</summary>
    public int EpisodeNo { get; set; }

    /// <summary>schema v1 字段名兼容：v1 快照里的 "Index" 直接平移到 EpisodeNo（只写不读，v2 起不再输出）。</summary>
    [JsonProperty("Index")]
    private int LegacyIndex
    {
        set => EpisodeNo = value;
    }

    /// <summary>播出槽位（第几个播出），1 起。总集篇占槽并使后续槽位 +1；延期不改槽位（特番填时间坑，不占槽）。
    /// 与 EpisodeNo 分离：总集篇插入后正片编号不变，播出顺序由本字段描述。</summary>
    public int AirSlot { get; set; }

    /// <summary>话型卡 ID（episode_types.json）。</summary>
    public string EpisodeTypeId { get; set; } = string.Empty;

    /// <summary>本话主角色 ID：角色回 1 人、关系回 2 人，其余为空（v0.8 起引用 GameState.Characters）。</summary>
    public List<int> CharacterIds { get; } = new();

    /// <summary>换卡次数（v0.8，CardSystem.Swap）。</summary>
    public int CardSwaps { get; set; }

    /// <summary>本话已计入的收支（万日元，v0.9）：授权费 / 外包费在播出时结算一次。</summary>
    public bool EconomySettled { get; set; }

    /// <summary>
    /// 整话外包（グロス请け，v0.13）：外包公司 ID。设了之后，该公司能承接的工序全部由它做（本社团队不参与），
    /// 每话单独一份产能。null = 没有整话外包（不写进快照）。
    /// </summary>
    [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
    public string? GrossOutsourcerId { get; set; }

    /// <summary>v0.32 指定精修：闲着的人优先来修这一话（SetPolishPriorityCommand）。false 不写。</summary>
    [JsonProperty(DefaultValueHandling = DefaultValueHandling.Ignore)]
    public bool PolishPriority { get; set; }

    /// <summary>v0.32 指定精修到工序：只对能做这道工序的人生效，其他人照常按自己技能最高的那道修。null = 不指定工序。</summary>
    [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
    public string? PolishProcessId { get; set; }

    /// <summary>各工序状态，按工序 order 有序排列。遍历必须用本列表，不用字典。</summary>
    public List<ProcessState> Processes { get; } = new();

    /// <summary>播出周（全局周序号）。0 = 未定档。</summary>
    public int BroadcastWeekIndex { get; set; }

    /// <summary>交片/播出状态（持久化）。</summary>
    public DeliveryStatus DeliveryStatus { get; set; } = DeliveryStatus.InProduction;

    /// <summary>交片周完成度 70～99% 时强行交片的标记（v0.31：只是标签，代价 = 少攒的分 + 缺工作量折算的崩坏）。</summary>
    public bool ForcedDelivery { get; set; }

    /// <summary>玩家选择「播出未完成版」的标记（同上，只是标签）。</summary>
    public bool Unfinished { get; set; }

    /// <summary>五维质量（0～100），按 Dimensions.All 顺序：剧本/演出/作画/美术/声音。交片时结算；未结算或总集篇为空。</summary>
    public List<int> Quality { get; } = new();

    /// <summary>总质量（0～100）= Rating(Score)：相对市场基准的质量。</summary>
    public int OverallQuality { get; set; }

    /// <summary>五维分（v0.31 累加制：原始大数字，前期几百、后期上万），顺序同 Quality。交片时结算；未结算或总集篇为空。</summary>
    public List<int> DimensionScores { get; } = new();

    /// <summary>五维基准分（v0.31，交片时写入，顺序同 Quality）：维度质量 = Rating(维度分 ÷ 它)。旧档迁移时按旧基准回填。</summary>
    public List<int> DimensionBenchmarks { get; } = new();

    public bool ShouldSerializeDimensionBenchmarks() => DimensionBenchmarks.Count > 0;

    /// <summary>单话比值‰（v0.31：1000 = 刚好达到市场基准）= 制作比值 × Π(1 + 各层因子)。</summary>
    public int Score { get; set; }

    /// <summary>制作比值‰（v0.31）= 五维「分 ÷ 基准」按话型权重平均，因子作用之前。</summary>
    public int CraftScore { get; set; }

    /// <summary>单话评分因子（v0.19，见 ScoreFactor）。</summary>
    public List<ScoreFactor> ScoreFactors { get; } = new();

    /// <summary>这一话播出时的观众（人，v0.20；没开启热度或未播出为 0）。</summary>
    public long Viewers { get; set; }

    /// <summary>这一话口碑带来的下一话观众变化‰（v0.20，播出后写入）。</summary>
    public int ViewerChange { get; set; }

    /// <summary>口碑因子（v0.23.2，layer = wom）：ViewerChange 的逐条来源，各条之和 = ViewerChange。v17 及以前的旧档为空。</summary>
    public List<ScoreFactor> WomFactors { get; } = new();

    /// <summary>尺度超过播出时段上限，这一话打码播出（v0.22）。false 不写进快照。</summary>
    [JsonProperty(DefaultValueHandling = DefaultValueHandling.Ignore)]
    public bool Censored { get; set; }

    /// <summary>这一话让作品调性突变（v0.22）。false 不写进快照。</summary>
    [JsonProperty(DefaultValueHandling = DefaultValueHandling.Ignore)]
    public bool MoodShift { get; set; }

    /// <summary>v29 及以前的每话预算档（v0.31 改成整部作品一档，见 AnimeWork.BudgetTier）：只在读旧档迁移时用，不写进快照。</summary>
    [JsonIgnore]
    internal string? LegacyBudgetTier { get; private set; }

    [JsonProperty("BudgetTier")]
    private string? LegacyBudgetTierJson
    {
        set => LegacyBudgetTier = value;
    }

    /// <summary>v0.37 专属卡判定（播出时一次，MechanismResults）：空 = 不是专属卡 / 不判定（循环回）/ 还没播。</summary>
    [JsonProperty(DefaultValueHandling = DefaultValueHandling.Ignore)]
    public string MechanismResult { get; set; } = string.Empty;

    /// <summary>判定值‰（≥ 0 成）。0 不写。</summary>
    [JsonProperty(DefaultValueHandling = DefaultValueHandling.Ignore)]
    public int MechanismValue { get; set; }

    /// <summary>判定的原因（「铺垫 2 张、后面接住了」，界面显示）。</summary>
    [JsonProperty(DefaultValueHandling = DefaultValueHandling.Ignore)]
    public string MechanismNote { get; set; } = string.Empty;

    /// <summary>崩坏标签：这一话至少有 1 处崩坏（v0.31，= BreakdownCount &gt; 0）。</summary>
    public bool Breakdown { get; set; }

    /// <summary>v0.31 这一话的崩坏处数（各工序之和，交片时写入）。0 不写。</summary>
    [JsonProperty(DefaultValueHandling = DefaultValueHandling.Ignore)]
    public int BreakdownCount { get; set; }

    /// <summary>v0.31 大崩坏标签：崩坏 ≥ max(majorBreakdownMin, 判定次数 × majorBreakdownPermille‰)。只是标签。false 不写。</summary>
    [JsonProperty(DefaultValueHandling = DefaultValueHandling.Ignore)]
    public bool MajorBreakdown { get; set; }

    /// <summary>神作画标记：作画 ≥ GodAnimationThreshold 且 0 处崩坏、档位允许。</summary>
    public bool GodAnimation { get; set; }

    /// <summary>v0.39 这一话做了插入曲（音响部单话包）。false 不写。</summary>
    [JsonProperty(DefaultValueHandling = DefaultValueHandling.Ignore)]
    public bool InsertSong { get; set; }

    /// <summary>v0.39 神曲：做了插入曲、配音质量 ≥ godSongThreshold（交片时判定）。效果同神作画（人气呈现、口碑），另加原声碟收入。false 不写。</summary>
    [JsonProperty(DefaultValueHandling = DefaultValueHandling.Ignore)]
    public bool GodSong { get; set; }

    /// <summary>v0.39 关键话造势：这一话播出时口碑 × (1 + N‰)。0 不写。</summary>
    [JsonProperty(DefaultValueHandling = DefaultValueHandling.Ignore)]
    public int SpotlightPermille { get; set; }

    /// <summary>v0.39 BD 修正后这一话的质量（只用于 BD 销量；0 = 没修过）。0 不写。</summary>
    [JsonProperty(DefaultValueHandling = DefaultValueHandling.Ignore)]
    public int BdQuality { get; set; }

    /// <summary>质量是否已结算（交片时一次；总集篇 NoQuality 也置 true 但 Quality 为空）。</summary>
    public bool QualitySettled { get; set; }

    /// <summary>DeadlineApproaching 事件是否已发过（一次）。</summary>
    public bool DeadlineWarningNotified { get; set; }

    /// <summary>EpisodeCompleted 事件是否已发过（防止每周重复发）。</summary>
    public bool CompletedNotified { get; set; }
}
