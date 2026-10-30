using System.Collections.Generic;

namespace AnimeStudio.Core.Data;

/// <summary>
/// 制作规格（v0.25；v0.31 改成整部作品一档，balance.json 的 budget 段；tiers 为空 = 不启用，所有作品都是现状）。
/// 预算档 = 「这部作品每话画多少张」：立项时定下，之后不能改（想把某一话做好，用部门冲刺包）。
///   工作量：各工序 × workload‰；基准（相对质量的分母）：× benchmark‰（没列 = 等于 workload‰，即质量不变）。
///   代价与回报同步：档位越高，工作量（工时、加班、外包费）和质量、收入（revenuePermille）一起涨。
/// </summary>
public sealed class BudgetBalanceDef
{
    public List<BudgetTierDef> Tiers { get; set; } = new();

    /// <summary>没指定档位的作品用哪一档（必须是 tiers 里的 id）。</summary>
    public string DefaultTier { get; set; } = string.Empty;

    /// <summary>超过 12 话的部分，完结收入（BD / 周边）按这个‰折算：卷数多了，单卷销量下降。0 = 不折算（旧口径）。</summary>
    public int LongSeriesRevenuePermille { get; set; }

    /// <summary>大制作：开播前做完的宣传包预算合计 ≥ 这个值（万日元，× 年代倍率）。宣传没花钱，观众就不知道是大作。</summary>
    public int BigProductionPromotion { get; set; }

    /// <summary>大制作带来的开播期待‰（hype 层因子 big-production）。</summary>
    public int BigProductionHype { get; set; }

    /// <summary>大制作前三话口碑为负时再放大的‰（「预算都花哪了」）：wom × (1000 + 这个) ÷ 1000。</summary>
    public int BigProductionDisappoint { get; set; }

    /// <summary>大制作播出中缩水（v0.31：播出的话出现大崩坏或强行交片）后，剩下每话的口碑‰（负数）。</summary>
    public int ShrinkWom { get; set; }

    /// <summary>精良以上 = rank ≥ 这个值（v0.31 起：泡面 0、节约 1、标准 2、精良 3、剧场级 4）。</summary>
    public int PremiumRank { get; set; } = 3;

    public bool Enabled => Tiers.Count > 0;
}

/// <summary>一个预算档。</summary>
public sealed class BudgetTierDef
{
    public string Id { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    /// <summary>高低顺序（v0.31：泡面 0、节约 1、标准 2、精良 3、剧场级 4）。</summary>
    public int Rank { get; set; }

    /// <summary>工序 id → 工作量‰（没列的工序 = 1000）。</summary>
    public Dictionary<string, int> Workload { get; set; } = new();

    /// <summary>
    /// 工序 id → 基准‰（v0.31）：同一支队伍做满时，质量 = 评分曲线(workload ÷ benchmark)。没列 = 等于该工序的 workload‰（质量不变）。
    /// 按「目标质量反推」配：先定这一档满完成时该有多少质量，再算 benchmark = workload ÷ 目标比值。
    /// </summary>
    public Dictionary<string, int> Benchmark { get; set; } = new();

    /// <summary>基本收入倍率‰（v0.31，像游戏分价位）：乘在授权费和 BD（核心粉丝那部分）上，承包制作费也按它。没写 = 1000。</summary>
    public int RevenuePermille { get; set; } = 1000;

    /// <summary>这一档出不了神作画（泡面、节约：张数不够，画不出来）。</summary>
    public bool NoGodAnimation { get; set; }

    /// <summary>一行说明（立项页）。</summary>
    public string Hint { get; set; } = string.Empty;
}
