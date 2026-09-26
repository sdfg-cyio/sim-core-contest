using System;
using AnimeStudio.Core.Data;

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

    /// <summary>按维度键取技能值（v0.6 质量系统用）。未知键抛异常（校验器保证工序维度合法）。</summary>
    public int Get(string dimension) => dimension switch
    {
        Dimensions.Script => Script,
        Dimensions.Direction => Direction,
        Dimensions.Animation => Animation,
        Dimensions.Visual => Visual,
        Dimensions.Sound => Sound,
        _ => throw new ArgumentException($"未知技能维度：{dimension}", nameof(dimension)),
    };

    /// <summary>按维度键写技能值。</summary>
    public void Set(string dimension, int value)
    {
        switch (dimension)
        {
            case Dimensions.Script: Script = value; break;
            case Dimensions.Direction: Direction = value; break;
            case Dimensions.Animation: Animation = value; break;
            case Dimensions.Visual: Visual = value; break;
            case Dimensions.Sound: Sound = value; break;
            default: throw new ArgumentException($"未知技能维度：{dimension}", nameof(dimension));
        }
    }
}
