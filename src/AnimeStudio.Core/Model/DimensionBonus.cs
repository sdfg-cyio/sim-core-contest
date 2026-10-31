namespace AnimeStudio.Core.Model;

/// <summary>
/// v0.32 一条维度百分比加成（进维度加成层，和同维其他条相加后软钳）。
/// Source 是来源的内容 ID（例 "core:animation-supervision" 工程包、"core:3d-bg" 技法），给界面列出处、给规则引擎和评论当素材。
/// </summary>
public sealed class DimensionBonus
{
    public string Source { get; set; } = string.Empty;

    /// <summary>维度 ID（Dimensions.All）。</summary>
    public string Dimension { get; set; } = string.Empty;

    /// <summary>加成‰（可以为负）。</summary>
    public int Permille { get; set; }
}
