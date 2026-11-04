namespace AnimeStudio.Core.Data;

/// <summary>
/// 专业部门重修（v0.39，balance.json 的 department 段；见 docs/设计稿/专业部门工程重修.md、Sim/DepartmentSystem）。
/// 数值都是机制版起点，v0.46 统一平衡版再调。
/// </summary>
public sealed class DepartmentBalanceDef
{
    /// <summary>外单来单概率‰ = externalOfferChance + (星数 − 1) × offerChancePerStar（每个部门每周一次）。</summary>
    public int OfferChancePerStar { get; set; } = 40;

    /// <summary>外单报酬 × (1000 + (星数 − 1) × payPerStar)‰。</summary>
    public int PayPerStar { get; set; } = 250;

    /// <summary>外单被拒收（成功度 &lt; externalFailPower）后，这个部门这种外单几周不来。</summary>
    public int ClientCooldownWeeks { get; set; } = 24;

    /// <summary>声优选角：下单完成后几周内有效。</summary>
    public int CastingWaiverWeeks { get; set; } = 12;

    /// <summary>BD 修正：修过的话平均质量每 +1，BD / 商品收入 +N‰。</summary>
    public int BdFixPerQuality { get; set; } = 40;

    /// <summary>神曲：做了插入曲的话配音质量 ≥ 这个值。</summary>
    public int GodSongThreshold { get; set; } = 75;

    /// <summary>每出一首神曲，BD / 商品收入（原声碟部分）+N‰。</summary>
    public int GodSongSoundtrack { get; set; } = 50;

    /// <summary>工作室品牌最高几级、几周不续降一级、每级把人才市场「差一档」的加价减少几‰（满级 = 不加价）。</summary>
    public int BrandMaxLevel { get; set; } = 3;

    public int BrandDecayWeeks { get; set; } = 52;

    public int BrandPremiumCut { get; set; } = 333;

    /// <summary>防漏单：开播前几周、本作还没下过任何制作类工程包时，周报提醒一次（0 = 不提醒）。</summary>
    public int ReminderWeeks { get; set; } = 2;
}
