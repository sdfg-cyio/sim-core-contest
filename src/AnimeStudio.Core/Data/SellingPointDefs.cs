using System.Collections.Generic;

namespace AnimeStudio.Core.Data;

/// <summary>
/// 看点（v0.36，设计 `看点设计.md`，数据 selling_points.json 由 content-lab/research/build_selling_points.py 从终版表生成）：
/// 立项时选、整部作品生效、立项后不能改。内核（theme）独立两栏；技法（technique）占预算档栏位。
/// 技法的效果都写在「形态」里（SellingPointSystem），这里只填表：哪一维、多大、连带什么。
/// </summary>
public sealed class SellingPointDef
{
    public string Id { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    /// <summary>theme（内核）/ technique（技法），见 SellingPointKinds。</summary>
    public string Kind { get; set; } = string.Empty;

    // ---- 内核 ----

    /// <summary>内核的方向（人际情感、个人成长……，展示用）。</summary>
    public string Direction { get; set; } = string.Empty;

    /// <summary>内核倾向：positive / neutral / critical（展示、以后评论用）。</summary>
    public string Tone { get; set; } = string.Empty;

    // ---- 技法 ----

    /// <summary>技法主维度（Dimensions.All）。</summary>
    public string Dimension { get; set; } = string.Empty;

    /// <summary>形态（TechniqueForms）：flat / percent / extra / deluxe / save / shift / stable / timing；机制组 = mechanism（v0.37）。</summary>
    public string Form { get; set; } = string.Empty;

    /// <summary>强度 1 小 / 2 中 / 3 大；主题材在适配题材里时高一档（最多 4）。</summary>
    public int Strength { get; set; }

    /// <summary>固定加点：每条 = 该维 flat 档位 × 强度‰ × share‰（fixed = 不乘强度）。</summary>
    public List<TechniqueEffect> Flat { get; set; } = new();

    /// <summary>百分比修正（进维度加成层）：每条 = 该维 percent 档位 × 强度‰ × share‰。</summary>
    public List<TechniqueEffect> Percent { get; set; } = new();

    /// <summary>工作量（不进基准）：每条 = 该维工序的 workload 档位 × 强度‰ × share‰，share 为负 = 减量。</summary>
    public List<TechniqueEffect> Workload { get; set; } = new();

    /// <summary>人群偏好：人群 id → +1 / −1（该人群口碑 ±）。</summary>
    public Dictionary<string, int> Audience { get; set; } = new();

    /// <summary>见效（主效果之外）：空 = 正片（没有附带）/ hype 开播期待 / wom 每话口碑 / tail 完结 BD、配信。</summary>
    public string Payoff { get; set; } = string.Empty;

    /// <summary>使用价档 1 低 / 2 中 / 3 高（每部作品立项时付，balance.sellingPoints.useCost）。</summary>
    public int UseTier { get; set; }

    /// <summary>作品标签（人群偏好的来源、评论 / 弹幕素材条件，规则原子 sellingPointTag）。</summary>
    public string Tag { get; set; } = string.Empty;

    /// <summary>适配题材：主题材在里面时强度高一档。</summary>
    public List<string> Genres { get; set; } = new();

    /// <summary>互斥组（同组最多选一个）。</summary>
    public List<string> Groups { get; set; } = new();

    /// <summary>成对互斥：不能和这些技法同时选。</summary>
    public List<string> Conflicts { get; set; } = new();

    /// <summary>代价或风险（展示用）。</summary>
    public string Risk { get; set; } = string.Empty;

    /// <summary>效果在哪个版本接（机制组 v0.37）；非空 = 这一版不能选。</summary>
    public string EffectVersion { get; set; } = string.Empty;
}

/// <summary>技法的一条效果：哪一维、占该形态档位的几‰。</summary>
public sealed class TechniqueEffect
{
    public string Dimension { get; set; } = string.Empty;

    /// <summary>占档位的 ‰（可以为负：工作量减量）。</summary>
    public int Share { get; set; } = 1000;

    /// <summary>不随强度变（副效果「小加分 / 小加量」）。</summary>
    public bool Fixed { get; set; }
}

public static class SellingPointKinds
{
    public const string Theme = "theme";
    public const string Technique = "technique";
}

public static class TechniqueForms
{
    public const string Flat = "flat";
    public const string Percent = "percent";
    public const string Extra = "extra";
    public const string Deluxe = "deluxe";
    public const string Save = "save";
    public const string Shift = "shift";
    public const string Stable = "stable";
    public const string Timing = "timing";
    public const string Mechanism = "mechanism";

    public static readonly IReadOnlyList<string> All = new[] { Flat, Percent, Extra, Deluxe, Save, Shift, Stable, Timing, Mechanism };

    public static string NameOf(string form) => form switch
    {
        Flat => "定分",
        Percent => "修正",
        Extra => "换分",
        Deluxe => "豪华",
        Save => "省工",
        Shift => "挪量",
        Stable => "稳定",
        Timing => "时点",
        Mechanism => "机制",
        _ => form,
    };
}

/// <summary>见效（TechniqueDef.Payoff）。</summary>
public static class TechniquePayoffs
{
    public const string Hype = "hype";
    public const string Wom = "wom";
    public const string Tail = "tail";
}

/// <summary>搭配表一行（pairings.json）：kind = genre（题材×题材）/ theme-genre（内核×题材）/ theme（内核×内核）。</summary>
public sealed class PairingDef
{
    public string Kind { get; set; } = string.Empty;

    public string A { get; set; } = string.Empty;

    public string B { get; set; } = string.Empty;

    /// <summary>档，按半档存：2 档 = 4、1 档 = 2、0.5 档 = 1、−1 档 = −2。</summary>
    public int Tier { get; set; }

    /// <summary>代表作（展示用）。</summary>
    public string Note { get; set; } = string.Empty;
}

public static class PairingKinds
{
    public const string Genre = "genre";
    public const string ThemeGenre = "theme-genre";
    public const string Theme = "theme";
}

/// <summary>balance.sellingPoints 段（v0.36）。没配 = 看点不起作用（栏位 0）。</summary>
public sealed class SellingPointBalanceDef
{
    /// <summary>技法栏位：预算档 id → 栏数（泡面 3、节约 5、标准 8、精良 12、剧场级 15）。</summary>
    public Dictionary<string, int> TechniqueSlots { get; set; } = new();

    /// <summary>内核栏位（精神卡 +1 以后做）。</summary>
    public int ThemeSlots { get; set; } = 2;

    /// <summary>强度 → ‰（下标 = 强度 − 1：小 / 中 / 大 / 适配后的超大）。</summary>
    public List<int> StrengthPermille { get; set; } = new();

    /// <summary>定分中档：维度 → 十分之一点（1 点 = 维度基准 × bonusRatioPerPoint‰）。按维度折算：同样 +1 分评价，配音要的点数是脚本的 2～3 倍。</summary>
    public Dictionary<string, int> FlatTenths { get; set; } = new();

    /// <summary>修正中档：维度 → ‰（进维度加成层）。</summary>
    public Dictionary<string, int> PercentPermille { get; set; } = new();

    /// <summary>换分 / 豪华 / 省工 / 挪量的工作量中档：维度 → ‰（加在该维度的工序上，不进基准）。</summary>
    public Dictionary<string, int> WorkloadPermille { get; set; } = new();

    /// <summary>稳定（统一设计语言）中档：作画波动 −‰。</summary>
    public int StableNoisePermille { get; set; }

    /// <summary>人群偏好：每个 ± 按该人群在观众里的占比给每话口碑 ±本值‰（全作合计钳到 ±audienceWomMax）。</summary>
    public int AudienceWom { get; set; }

    public int AudienceWomMax { get; set; }

    /// <summary>见效·期待：开播期待 +‰（每个技法）。</summary>
    public int HypePayoff { get; set; }

    /// <summary>见效·口碑：每话口碑 +‰（每个技法）。</summary>
    public int WomPayoff { get; set; }

    /// <summary>见效·长尾：完结 BD / 配信 +‰（每个技法）。</summary>
    public int TailPayoff { get; set; }

    /// <summary>时点（谜之光，中档）：首话口碑 −‰；完结 BD +‰；福利度 ≥ timingServiceMin 的话打码。</summary>
    public int TimingPremiereWom { get; set; }

    public int TimingDiscPermille { get; set; }

    public int TimingServiceMin { get; set; }

    /// <summary>使用价：档 1～3 → 万日元（× 年代成本，立项时付）。</summary>
    public List<int> UseCost { get; set; } = new();

    /// <summary>题材搭配：半档 → ‰（下标 = 半档数 0～4）。主题材 × 每个副题材算一次。</summary>
    public List<int> GenrePairPermille { get; set; } = new();

    /// <summary>内核 × 题材：半档 → ‰（下标 0～2）。对主题材全额、副题材减半。</summary>
    public List<int> ThemeGenrePermille { get; set; } = new();

    /// <summary>内核搭配：+1 档 / −1 档 → ‰。</summary>
    public int ThemePairGood { get; set; }

    public int ThemePairBad { get; set; }

    /// <summary>第 2 个内核的内核 × 题材加成打折‰（「什么都想表达」）。</summary>
    public int SecondThemePermille { get; set; } = 1000;
}

/// <summary>
/// balance.mechanism 段（v0.37 机制组技法，MechanismSystem）。没配 cards = 专属卡不判定。
/// 判定值 = 本话比值 − judgeBase + 噪声（±judgeNoise）+ 满足的前后条件 × conditionPermille − 没满足的 × conditionPermille。
/// </summary>
public sealed class MechanismBalanceDef
{
    public int JudgeBase { get; set; } = 950;

    public int ConditionPermille { get; set; } = 100;

    public int JudgeNoise { get; set; }

    /// <summary>判定值 ≥ 它是小败（效果 × smallFailPermille），更低是大败。</summary>
    public int SmallFailFloor { get; set; } = -150;

    public int SmallFailPermille { get; set; } = 500;

    /// <summary>专属卡 id（不带命名空间 = core）→ 成 / 败（/ 缺）的效果。</summary>
    public Dictionary<string, MechanismCardDef> Cards { get; set; } = new();

    /// <summary>第几张循环回起变成重复疲劳（成功效果换成失败效果）。</summary>
    public int LoopFatigueFrom { get; set; } = 4;

    /// <summary>破局回的成功加成最多按几张循环回算。</summary>
    public int LoopBreakMax { get; set; } = 4;

    /// <summary>回收回：长尾 + 回收距离（话数）× payoff.success.tail，最多本值‰。</summary>
    public int PayoffTailMax { get; set; } = 100;

    /// <summary>重复回最多连几张（再多 = 大败）。成败效果 × 连续张数。</summary>
    public int RepeatRunMax { get; set; } = 4;

    // ---- 一人原画 ----

    /// <summary>指定者疲劳累积 ×‰（也不受正常工时的平衡点限制）。</summary>
    public int SoloFatiguePermille { get; set; } = 1000;

    /// <summary>原画（作画工序）贡献的波动 ×‰。</summary>
    public int SoloNoisePermille { get; set; } = 1000;

    /// <summary>画风断层之后的作画崩坏概率 ×‰。</summary>
    public int StyleBreakBreakdownPermille { get; set; } = 1000;

    // ---- 赞助商植入 ----

    /// <summary>赞助费 = 开播盘子（万人）× 本值 × IP 评级系数‰（下标 E～S）× 年代成本，钳到 [min, max] 万日元。</summary>
    public int SponsorFeePerTenThousand { get; set; }

    public List<int> SponsorIpPermille { get; set; } = new();

    public int SponsorFeeMin { get; set; }

    public int SponsorFeeMax { get; set; }

    /// <summary>每话口碑‰（商业味）；主题材在适配题材里时用 sponsorFitWom。</summary>
    public int SponsorWom { get; set; }

    public int SponsorFitWom { get; set; }

    // ---- 抄袭描摹 ----

    /// <summary>作画工作量‰（不进基准）、作画修正‰（描得准）。</summary>
    public int TraceWorkloadPermille { get; set; }

    public int TracePercentPermille { get; set; }

    /// <summary>每播一话被发现的概率‰ = traceChance × (1 + 本话观众 ÷ 参照观众) × (1000 + 星数 × traceStarPermille)‰，最多 traceChanceMax。</summary>
    public int TraceChance { get; set; }

    public int TraceChanceMax { get; set; }

    public int TraceStarPermille { get; set; }

    /// <summary>被发现：外单信誉 ±、星级进度条 ×‰（只扣进度不降星）、核心粉丝率 ‰、口碑 = 已播话数 × traceWomPerEpisode（最多 traceWomMax）。</summary>
    public int TraceStanding { get; set; }

    public int TraceStarProgressPermille { get; set; }

    public int TraceCoreFans { get; set; }

    public int TraceWomPerEpisode { get; set; }

    public int TraceWomMax { get; set; }

    // ---- ED 舞蹈 ----

    /// <summary>作画工作量‰（同时乘进基准：只花时间、不加正片分）。</summary>
    public int EdDanceWorkloadPermille { get; set; }

    /// <summary>每播一话口碑 +‰（热度、二创）。</summary>
    public int EdDanceWom { get; set; }
}

/// <summary>一张专属卡成 / 败（/ 破局回没放 = missing）的效果。</summary>
public sealed class MechanismCardDef
{
    public MechanismEffectDef Success { get; set; } = new();

    public MechanismEffectDef Fail { get; set; } = new();

    public MechanismEffectDef Missing { get; set; } = new();
}

/// <summary>效果（都是 ‰）：本话口碑、之后每话口碑、完结核心粉丝率、完结 BD 配信、作品整体修正。</summary>
public sealed class MechanismEffectDef
{
    public int Wom { get; set; }

    public int WomAfter { get; set; }

    public int CoreFans { get; set; }

    public int Tail { get; set; }

    public int Evaluation { get; set; }
}
