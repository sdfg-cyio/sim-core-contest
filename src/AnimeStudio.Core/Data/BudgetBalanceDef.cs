using System.Collections.Generic;

namespace AnimeStudio.Core.Data;

/// <summary>
/// 制作规格（v0.25，balance.json 的 budget 段；tiers 为空 = 不启用，所有话都是现状）。
/// 预算档 = 「这一话画多少张」：改工作量（作画、画面多，分镜略多）和作画 / 画面两维的分数。
/// 代价不另开一个数字：多出的工作量照常变成工时、加班、外包费；做不完时工序分除以更大的总量，比标准档更难看。
/// </summary>
public sealed class BudgetBalanceDef
{
    public List<BudgetTierDef> Tiers { get; set; } = new();

    /// <summary>没指定档位的话用哪一档（必须是 tiers 里的 id）。</summary>
    public string DefaultTier { get; set; } = string.Empty;

    /// <summary>超过 12 话的部分，完结收入（BD / 周边）按这个‰折算：卷数多了，单卷销量下降。0 = 不折算（旧口径）。</summary>
    public int LongSeriesRevenuePermille { get; set; }

    /// <summary>大制作：立项计划里精良以上的正片话占比 ≥ 这个‰。</summary>
    public int BigProductionShare { get; set; } = 667;

    /// <summary>大制作：开播前做完的宣传包预算合计 ≥ 这个值（万，× 年代倍率）。宣传没花钱，观众就不知道是大作。</summary>
    public int BigProductionPromotion { get; set; }

    /// <summary>大制作带来的开播期待‰（hype 层因子 big-production）。</summary>
    public int BigProductionHype { get; set; }

    /// <summary>大制作前三话口碑为负时再放大的‰（「预算都花哪了」）：wom × (1000 + 这个) ÷ 1000。</summary>
    public int BigProductionDisappoint { get; set; }

    /// <summary>大制作播出中缩水（精良以上占比跌破门槛）后，剩下每话的口碑‰（负数）。</summary>
    public int ShrinkWom { get; set; }

    /// <summary>精良以上 = rank ≥ 这个值。</summary>
    public int PremiumRank { get; set; } = 2;

    public bool Enabled => Tiers.Count > 0;
}

/// <summary>一个预算档。</summary>
public sealed class BudgetTierDef
{
    public string Id { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    /// <summary>高低顺序（节约 0、标准 1、精良 2、剧场级 3）。</summary>
    public int Rank { get; set; }

    /// <summary>工序 id → 工作量‰（没列的工序 = 1000）。</summary>
    public Dictionary<string, int> Workload { get; set; } = new();

    /// <summary>维度 id → 维度分 ±‰（没列的维度不变）。</summary>
    public Dictionary<string, int> DimensionBonus { get; set; } = new();

    /// <summary>这一档出不了神作画（节约：张数不够，画不出来）。</summary>
    public bool NoGodAnimation { get; set; }

    /// <summary>一行说明（立项页）。</summary>
    public string Hint { get; set; } = string.Empty;
}
