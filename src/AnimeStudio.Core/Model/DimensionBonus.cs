namespace AnimeStudio.Core.Model;

/// <summary>
/// v0.32 维度加成层的一条来源：某一维 +Permille‰（同维相加后软钳，见 QualitySystem.DimensionPercent）。
/// v0.36 看点：Tenths = 作品级固定加点（十分之一点），和各工序的 BonusPoints 同维相加后一起受固定加点软界限；Source = 看点 id。
/// </summary>
public sealed class DimensionBonus
{
    public string Source { get; set; } = string.Empty;

    /// <summary>维度 ID（Dimensions.All）。</summary>
    public string Dimension { get; set; } = string.Empty;

    /// <summary>加成‰（可以为负）。</summary>
    [Newtonsoft.Json.JsonProperty(DefaultValueHandling = Newtonsoft.Json.DefaultValueHandling.Ignore)]
    public int Permille { get; set; }

    /// <summary>v0.36：作品级固定加点（十分之一点，1 点 = 维度基准 × bonusRatioPerPoint‰）。0 不写。</summary>
    [Newtonsoft.Json.JsonProperty(DefaultValueHandling = Newtonsoft.Json.DefaultValueHandling.Ignore)]
    public int Tenths { get; set; }
}
