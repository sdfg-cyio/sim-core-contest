using System.Collections.Generic;

namespace AnimeStudio.Core.Model;

/// <summary>
/// 单集的生产状态。模拟粒度 = 第几话 × 哪道工序（见 ProcessState）。
/// 话型卡、角色等配置只存 ID 引用，不持对象引用，序列化和快照都简单。
/// </summary>
public sealed class Episode
{
    /// <summary>话数，1 起（12 话季番为 1～12）。</summary>
    public int Index { get; set; }

    /// <summary>话型卡 ID（episode_types.json）。</summary>
    public string EpisodeTypeId { get; set; } = string.Empty;

    /// <summary>本话主角色 ID：角色回 1 人、关系回 2 人，其余为空。</summary>
    public List<int> CharacterIds { get; } = new();

    /// <summary>各工序状态，按工序 order 有序排列。遍历必须用本列表，不用字典。</summary>
    public List<ProcessState> Processes { get; } = new();

    /// <summary>EpisodeCompleted 事件是否已发过（防止每周重复发）。</summary>
    public bool CompletedNotified { get; set; }
}
