using System;
using AnimeStudio.Core.Data;
using Newtonsoft.Json;

namespace AnimeStudio.Core.Model;

/// <summary>
/// 员工的八项属性，内部 0～100（v0.33，职种重修.md §三）：
///   五项制作技能对应 5 个质量维度（剧本/演出/作画/画面/音响，Data.Dimensions 的 script/direction/animation/visual/sound）；
///   研究、交际、管理只在当班长和在新部门 / 宣传部干活时起作用。
/// v0.23～v0.32 的宣传技能（JSON 键 Promotion）读旧档时并入交际。
/// </summary>
public sealed class SkillSet
{
    public int Script { get; set; }
    public int Direction { get; set; }
    public int Animation { get; set; }
    public int Visual { get; set; }
    public int Sound { get; set; }

    /// <summary>研究（v0.33）。0 不写进快照。</summary>
    [JsonProperty(DefaultValueHandling = DefaultValueHandling.Ignore)]
    public int Research { get; set; }

    /// <summary>交际（v0.33，含原宣传）。0 不写进快照。</summary>
    [JsonProperty(DefaultValueHandling = DefaultValueHandling.Ignore)]
    public int Social { get; set; }

    /// <summary>管理（v0.33）。0 不写进快照。</summary>
    [JsonProperty(DefaultValueHandling = DefaultValueHandling.Ignore)]
    public int Management { get; set; }

    /// <summary>v0.32 及以前的宣传：只读，并入交际（取大），不写进快照。</summary>
    [JsonProperty("Promotion")]
    private int LegacyPromotion
    {
        set => Social = Math.Max(Social, value);
    }

    /// <summary>按维度键取技能值（v0.6 质量系统用）。未知键抛异常（校验器保证工序维度合法）。</summary>
    public int Get(string dimension) => dimension switch
    {
        Dimensions.Script => Script,
        Dimensions.Direction => Direction,
        Dimensions.Animation => Animation,
        Dimensions.Visual => Visual,
        Dimensions.Sound => Sound,
        Dimensions.Research => Research,
        Dimensions.Social => Social,
        Dimensions.Management => Management,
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
            case Dimensions.Research: Research = value; break;
            case Dimensions.Social: Social = value; break;
            case Dimensions.Management: Management = value; break;
            default: throw new ArgumentException($"未知技能维度：{dimension}", nameof(dimension));
        }
    }

    /// <summary>八项里最高的一项（班长水平、批量统计用；工资看本职主属性，见 EconomySystem）。</summary>
    public int Top()
    {
        int top = 0;
        foreach (string dimension in Dimensions.AllEight)
        {
            top = Math.Max(top, Get(dimension));
        }

        return top;
    }

    /// <summary>五项制作技能里最高的一项。</summary>
    public int TopProduction()
    {
        int top = 0;
        foreach (string dimension in Dimensions.All)
        {
            top = Math.Max(top, Get(dimension));
        }

        return top;
    }
}
