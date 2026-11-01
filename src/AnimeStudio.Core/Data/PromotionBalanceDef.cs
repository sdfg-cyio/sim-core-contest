using System.Collections.Generic;

namespace AnimeStudio.Core.Data;

/// <summary>
/// 宣传（v0.23，balance.json 的 promotion 段；见 Sim/PromotionSystem、docs/设计稿/v0.23-宣传部.md）。kinds 为空 = 不启用。
///
/// 知名度：每个人群「会感兴趣的人里知道这部番的比例」。不宣传 = baseAwareness（标定成 v0.22.1 的首话观众）。
///   每条宣传记录对各人群有触达率 r（‰），开播时 知名度 = 1 − (1 − base) × Π(1 − r × 衰减)，渐近 100%（越往后越难涨）。
///   盘子(群) × 知名度 ÷ base —— 不宣传时 × 1，全知道时 × 1/base。
/// 期待：宣传带来的「期待」进 hype 层因子 promotion（PV、声优活动……），走现有期待落差：宣传越响，「该有」质量越高。
/// 播出中：宣传战役 / 声优广播放大口碑（正负都放大）、减少流失；低知名度的番好口碑涨得更快（黑马）。
/// 破圈：质量 ≥ breakoutQuality 且话题够（宣传 buzz + 观众规模）时破圈度上涨；破圈后大众 / 儿童 / 海外不受时段覆盖限制、吸引度上升。
/// </summary>
public sealed class PromotionBalanceDef
{
    /// <summary>宣传种类（id = PackageDef.Promo）。</summary>
    public Dictionary<string, PromoKindDef> Kinds { get; set; } = new();

    public bool Enabled => Kinds.Count > 0;

    /// <summary>不宣传时的知名度‰。</summary>
    public int BaseAwareness { get; set; } = 600;

    /// <summary>做完到开播，每周衰减‰（制作公告用 announceDecay）。</summary>
    public int WeeklyDecay { get; set; } = 40;

    public int AnnounceDecay { get; set; } = 10;

    /// <summary>
    /// 立项即公告（v0.23.1）：效果‰ = IP 评级（E=0 … S=5）× announcePerRating，≤ announceMax。
    /// 没人认识的原创 IP（E 级）= 0，不建宣传记录（与不宣传完全一样）。种类效果见 kinds.announce。
    /// </summary>
    public int AnnouncePerRating { get; set; } = 300;

    public int AnnounceMax { get; set; } = 1500;

    /// <summary>目标人群触达 × targetBoost‰，其余 × otherFactor‰（没选目标人群时都 × 1000）。</summary>
    public int TargetBoost { get; set; } = 1500;

    public int OtherFactor { get; set; } = 700;

    /// <summary>同一种宣传第 2、3… 次的效果‰（依次相乘）。</summary>
    public int RepeatFactor { get; set; } = 500;

    /// <summary>单条记录对单个人群的触达上限‰。</summary>
    public int MaxReach { get; set; } = 900;

    /// <summary>黑马：好口碑的涨幅 × (未知比例 ÷ 基础未知比例)，钳制到 [darkHorseMin, darkHorseMax]‰。</summary>
    public int DarkHorseMin { get; set; } = 500;

    public int DarkHorseMax { get; set; } = 1500;

    /// <summary>口碑放大（宣传战役等）封顶‰；神作画 / 风格突变那一话放大 × specialBuzz‰。</summary>
    public int AmplifyMax { get; set; } = 600;

    public int SpecialBuzz { get; set; } = 1500;

    /// <summary>流失减少封顶（‰ 点）。</summary>
    public int ChurnCutMax { get; set; } = 10;

    /// <summary>完结时宣传战役还开着：配信长尾 × (1000 + tailBonus)‰。</summary>
    public int SnsTailBonus { get; set; } = 300;

    /// <summary>先行上映会：第 1 话质量 ≥ previewGood 加期待、首话口碑 +previewWom‰；&lt; previewBad 反过来。</summary>
    public int PreviewGood { get; set; } = 50;

    public int PreviewBad { get; set; } = 35;

    public int PreviewWom { get; set; } = 40;

    /// <summary>宣传定位：调性标签让这一维的占比按 claimMoodShare‰ 计（开播前、判定前）。</summary>
    public int ClaimMoodShare { get; set; } = 500;

    /// <summary>第几话判定宣传定位（真实关系 / 调性显形）。</summary>
    public int JudgeEpisode { get; set; } = 6;

    /// <summary>
    /// 判定：显形后盘子 ≥ 宣传时盘子 × deceiveKeep‰ = 「骗对了」（真实内容反而吸引更多人，口碑 +deceiveGoodWom），
    /// 否则「骗错了」（被骗的人掉头就走，−deceiveBadWom）。默认 1000：真实内容必须不比宣传的差，才算骗对。
    /// </summary>
    public int DeceiveKeep { get; set; } = 1000;

    public int DeceiveGoodWom { get; set; } = 40;

    public int DeceiveBadWom { get; set; } = 120;

    /// <summary>对得上：口碑 +matchWom‰（一次）。</summary>
    public int MatchWom { get; set; } = 20;

    /// <summary>公告后每延期一次（开播前的话），宣传期待 −delayPenalty‰ 点。</summary>
    public int DelayPenalty { get; set; } = 30;

    /// <summary>主视觉：主推角色开播前关注 + featuredAttention × 成功度 ÷ 1000。</summary>
    public int FeaturedAttention { get; set; } = 60;

    /// <summary>联名：完结收入 + (最高人气角色星级 − 1) × collabPerStar 万。</summary>
    public int CollabPerStar { get; set; } = 250;

    /// <summary>电视广告：开播前几周内才能下单。</summary>
    public int TvAdWindow { get; set; } = 4;

    /// <summary>展会月份（3 = AnimeJapan、8 / 12 = Comiket）。</summary>
    public List<int> ConventionMonths { get; set; } = new() { 3, 8, 12 };

    // ---- 破圈 ----

    /// <summary>这一话质量 ≥ breakoutQuality 才会破圈。</summary>
    public int BreakoutQuality { get; set; } = 62;

    /// <summary>每话破圈度 + (质量 − 门槛) × breakoutPerPoint + buzz × breakoutPerBuzz ÷ 1000；质量不够 −breakoutDecay。</summary>
    public int BreakoutPerPoint { get; set; } = 6;

    public int BreakoutPerBuzz { get; set; } = 60;

    public int BreakoutDecay { get; set; } = 40;

    /// <summary>观众规模的话题：每 10 万观众 + breakoutPerViewers‰ buzz。</summary>
    public int BreakoutPerViewers { get; set; } = 60;

    /// <summary>破圈的人群：覆盖率趋向 breakoutCoverage‰，吸引度 × (1 + 破圈度 × (breakoutAppeal − 1000) ÷ 10⁶)。</summary>
    public List<string> BreakoutGroups { get; set; } = new() { "general", "kids", "overseas" };

    public int BreakoutCoverage { get; set; } = 400;

    public int BreakoutAppeal { get; set; } = 5000;
}

/// <summary>一种宣传。</summary>
public sealed class PromoKindDef
{
    /// <summary>人群 → 触达‰（成功度 1000 时）。</summary>
    public Dictionary<string, int> Reach { get; set; } = new();

    /// <summary>期待 +‰（成功度 1000、未衰减时）。</summary>
    public int Hype { get; set; }

    /// <summary>话题强度（破圈用；播出中 / 开播前都算）。</summary>
    public int Buzz { get; set; }

    /// <summary>效果按什么缩放：power（成功度）/ voice（签约声优名气）/ reputation（工作室名声）/ slot（时段对大众儿童的覆盖）/ preview（第 1 话质量）。</summary>
    public string Scale { get; set; } = "power";

    /// <summary>什么时候能下单：any / preAir / convention / tvWindow / afterEp1 / airing。</summary>
    public string Window { get; set; } = "any";

    /// <summary>必须签了声优。</summary>
    public bool NeedsVoice { get; set; }

    /// <summary>做完后持续生效几周（宣传战役、广播：播出中放大口碑）。0 = 一次性。</summary>
    public int ActiveWeeks { get; set; }

    /// <summary>持续期间：口碑放大‰、流失减少（‰ 点）。</summary>
    public int Amplify { get; set; }

    public int ChurnCut { get; set; }

    /// <summary>附带主推角色预热（主视觉）。</summary>
    public bool Featured { get; set; }

    /// <summary>联名：完结收入按角色星级（v0.39 本体不再用：联名咖啡移到市场部「版权合作」；给 mod 留着）。</summary>
    public bool Collab { get; set; }

    /// <summary>v0.39 关键话造势：选中的那一话播出时口碑 × (1 + N‰ × 成功度)。0 = 不是单话宣传。</summary>
    public int Spotlight { get; set; }
}

public static class PromoScales
{
    public static readonly IReadOnlyList<string> All = new[] { "power", "voice", "reputation", "slot", "preview" };
}

public static class PromoWindows
{
    public static readonly IReadOnlyList<string> All = new[] { "any", "preAir", "convention", "tvWindow", "afterEp1", "airing" };
}
