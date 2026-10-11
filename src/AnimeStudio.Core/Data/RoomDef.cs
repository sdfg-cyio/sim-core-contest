using System.Collections.Generic;

namespace AnimeStudio.Core.Data;

/// <summary>
/// 特殊房间（v0.27，rooms.json）：一次性建造费 + 每周维护费，换一个长期效果。每种只能建一间。
/// 第一个是录音棚；精修室 / 3DCG 室 / 资料室以后加（侧视办公室出来后再挪进楼层）。
/// </summary>
public sealed class RoomDef
{
    public string Id { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public string Description { get; set; } = string.Empty;

    /// <summary>建造费（万，按年代成本）。</summary>
    public int BuildCost { get; set; }

    /// <summary>每周维护费（万，按年代成本；和房租一起扣）。</summary>
    public int WeeklyUpkeep { get; set; }

    /// <summary>纯外包工序的每话外包费倍率‰（工序 ID → ‰）。录音棚：配音只付这么多（棚租省了，只剩声优和录音师）。</summary>
    public Dictionary<string, int> OutsourceCostPermille { get; set; } = new();

    /// <summary>声音维度加成：有音响部时，音響監督（音响部最高声音技能）+N；没有音响部时外包水平 +N/2。</summary>
    public int SoundSkillBonus { get; set; }
}
