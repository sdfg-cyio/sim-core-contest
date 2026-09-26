using System.Collections.Generic;

namespace AnimeStudio.Core.Model;

/// <summary>
/// 单集的生产状态。模拟粒度 = 第几话 × 哪道工序（见 ProcessState）。
/// 话型卡、角色等配置只存 ID 引用，不持对象引用，序列化和快照都简单。
/// </summary>
public sealed class Episode
{
    /// <summary>话数（制作编号），1 起（12 话季番为 1～12）。
    /// 总集篇等「播出占位但不占制作编号」的插入话为 0；插入总集篇不重编号正片。</summary>
    public int Index { get; set; }

    /// <summary>播出槽位（第几个播出），1 起。总集篇占槽并使后续槽位 +1；延期不改槽位（特番填时间坑，不占槽）。
    /// 与 Index 分离：总集篇插入后正片编号不变，播出顺序由本字段描述。</summary>
    public int AirSlot { get; set; }

    /// <summary>话型卡 ID（episode_types.json）。</summary>
    public string EpisodeTypeId { get; set; } = string.Empty;

    /// <summary>本话主角色 ID：角色回 1 人、关系回 2 人，其余为空。</summary>
    public List<int> CharacterIds { get; } = new();

    /// <summary>各工序状态，按工序 order 有序排列。遍历必须用本列表，不用字典。</summary>
    public List<ProcessState> Processes { get; } = new();

    /// <summary>播出周（全局周序号）。0 = 未定档。</summary>
    public int BroadcastWeekIndex { get; set; }

    /// <summary>玩家覆盖的优先级（越大越优先；相同优先级才按截止日 EDF）。</summary>
    public int Priority { get; set; }

    /// <summary>交片/播出状态（持久化）。</summary>
    public DeliveryStatus DeliveryStatus { get; set; } = DeliveryStatus.InProduction;

    /// <summary>交片周完成度 70～99% 时强行交片的标记（W4 质量惩罚用）。</summary>
    public bool ForcedDelivery { get; set; }

    /// <summary>玩家选择「播出未完成版」的标记（W4 质量惩罚用）。</summary>
    public bool Unfinished { get; set; }

    /// <summary>DeadlineApproaching 事件是否已发过（一次）。</summary>
    public bool DeadlineWarningNotified { get; set; }

    /// <summary>EpisodeCompleted 事件是否已发过（防止每周重复发）。</summary>
    public bool CompletedNotified { get; set; }
}
