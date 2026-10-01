namespace AnimeStudio.Core.Data;

/// <summary>
/// 员工特质（traits.json，v0.15）。特质既能当规则引擎条件（employeeTrait），也可以带系统效果：
///   autoSkill &gt; 0：入职时五维最高技能 ≥ autoSkill 的员工自动获得这个特质（「明星」）；
///   moraleDrainPerPeer &gt; 0：每周，同一团队里每多一个也带 clashWith 特质的其他成员，士气 −N（明星扎堆会内耗）。
/// </summary>
public sealed class TraitDef
{
    /// <summary>特质 ID（机制 ID，不带命名空间，与 Employee.Traits 中的字符串一致）。</summary>
    public string Id { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public int AutoSkill { get; set; }

    public int MoraleDrainPerPeer { get; set; }

    /// <summary>和哪个特质的人合不来（常见的是自己：两个明星互相看不顺眼）。</summary>
    public string ClashWith { get; set; } = string.Empty;

    /// <summary>内耗最多按几个人算（0 = 不封顶）。两三个明星就吵，二十个也不会吵得更凶。</summary>
    public int MaxPeers { get; set; }
}
