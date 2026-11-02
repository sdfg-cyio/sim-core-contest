using System.Collections.Generic;

namespace AnimeStudio.Core.Data;

/// <summary>
/// 周边（v0.41，balance.json 的 merch 段；见 docs/设计稿/新部门设计.md 第五节、Sim/MerchSystem）。
/// 一条商品线 = 一个 IP 的一类周边印一个对象；开线定数量和售价，一次付清开线费 + 数量 × 单件成本，锁定 lockWeeks 周。
/// 数值都是机制版起点，v0.45 统一平衡版再调。
/// </summary>
public sealed class MerchBalanceDef
{
    /// <summary>同时在售线数上限 = 市场部在岗人数 × N。</summary>
    public int LinesPerMarketer { get; set; } = 2;

    /// <summary>开线 / 追加 / 改价后锁定几周（数量和价格不能改）。</summary>
    public int LockWeeks { get; set; } = 13;

    /// <summary>单件成本 = 参考价 × N‰。</summary>
    public int UnitCostPermille { get; set; } = 400;

    /// <summary>售价范围：参考价 × [min, max]‰。</summary>
    public int PriceMinPermille { get; set; } = 500;

    public int PriceMaxPermille { get; set; } = 2000;

    /// <summary>一条线一次最多做多少件。</summary>
    public int MaxQuantity { get; set; } = 1_000_000;

    /// <summary>每周卖出「还没买的那部分人」的 N‰（需求总量见 MerchSystem.Demand）。</summary>
    public int WeeklyPacePermille { get; set; } = 120;

    /// <summary>买家盘子：IP 动画粉丝 + 还没完结的作品当前观众 × N‰（播出中就能卖）。</summary>
    public int AiringPoolPermille { get; set; } = 300;

    /// <summary>印人物：吸引力‰ = 人气 × 1000 ÷ referencePopularity（封顶 maxAttraction）。</summary>
    public int ReferencePopularity { get; set; } = 500;

    public int MaxAttraction { get; set; } = 4000;

    /// <summary>印两个人物：是官方 CP 或在 CP 之争里时吸引力 +N‰。</summary>
    public int PairCpBonus { get; set; } = 300;

    /// <summary>印题材：吸引力‰ 按 IP 评级（E～S，六档）。</summary>
    public List<int> ElementByRating { get; set; } = new();

    /// <summary>唱片 / 出版读底本作品的维度质量：吸引力‰ = 质量 × 1000 ÷ referenceQuality。</summary>
    public int ReferenceQuality { get; set; } = 70;

    /// <summary>题材周边（merch_genres.json）：类在「适合周边」里 +suitableBonus‰，印法对上「印法偏好」+printBonus‰。只加不减。</summary>
    public int SuitableBonus { get; set; } = 300;

    public int PrintBonus { get; set; } = 200;

    /// <summary>钱包分摊：同一 IP 每多一条在售线，需求 ÷ (1 + Σ 重叠‰)。同类同对象 / 同类不同对象 / 不同类。</summary>
    public int OverlapSameTarget { get; set; } = 800;

    public int OverlapSameKind { get; set; } = 400;

    public int OverlapOtherKind { get; set; } = 150;

    /// <summary>年代系数：eraFromYear 时各类按 eraStart，到 eraToYear 线性回到 1000。</summary>
    public int EraFromYear { get; set; } = 2003;

    public int EraToYear { get; set; } = 2013;

    /// <summary>六类周边。</summary>
    public List<MerchKindDef> Kinds { get; set; } = new();
}

/// <summary>一类周边（v0.41）。</summary>
public sealed class MerchKindDef
{
    public string Id { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    /// <summary>参考价（日元，2003 年价格，× 年代成本）。</summary>
    public int Price { get; set; }

    /// <summary>开线费（万，× 年代成本）。</summary>
    public int OpenFee { get; set; }

    /// <summary>价格弹性‰：卖出 ×（参考价 ÷ 售价）^(N ÷ 1000)。谷子最高、手办最低。</summary>
    public int Elasticity { get; set; } = 1000;

    /// <summary>买家盘子里会买这一类的人 N‰（吸引力 1000、按参考价卖时）。</summary>
    public int Reach { get; set; }

    /// <summary>年代系数起点‰（eraFromYear 那年；0 = 1000，不随年代变）。</summary>
    public int EraStart { get; set; }

    /// <summary>能印什么（MerchTargets）。</summary>
    public List<string> Targets { get; set; } = new();

    /// <summary>读底本作品的哪一维质量（唱片 = sound、出版 = script；空 = 不要底本）。</summary>
    public string BaseDimension { get; set; } = string.Empty;
}

/// <summary>印什么（v0.41）。</summary>
public static class MerchTargets
{
    /// <summary>作品本身（唱片与收藏版）。</summary>
    public const string Work = "work";

    public const string Character = "character";

    /// <summary>人物 × 人物（两个角色）。</summary>
    public const string Pair = "pair";

    public const string Element = "element";

    /// <summary>人物 + 题材（两边各取一半）。</summary>
    public const string CharacterElement = "characterElement";

    public static readonly IReadOnlyList<string> All = new[] { Work, Character, Pair, Element, CharacterElement };
}

/// <summary>题材周边一行（merch_genres.json，v0.41）。</summary>
public sealed class MerchGenreDef
{
    public string Element { get; set; } = string.Empty;

    /// <summary>适合周边（merch.kinds 的 id）。</summary>
    public List<string> Kinds { get; set; } = new();

    /// <summary>印法偏好：character / element / characterElement。</summary>
    public string Print { get; set; } = string.Empty;
}
