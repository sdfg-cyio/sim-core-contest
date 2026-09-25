namespace AnimeStudio.Core.Model;

/// <summary>
/// 员工的 5 维技能，对应 5 个质量维度（剧本/演出/作画/画面/音响），内部 0～100。
/// 与 Data 命名空间的 Dimensions 键一一对应（script/direction/animation/visual/sound）。
/// </summary>
public sealed class SkillSet
{
    public int Script { get; set; }
    public int Direction { get; set; }
    public int Animation { get; set; }
    public int Visual { get; set; }
    public int Sound { get; set; }
}
