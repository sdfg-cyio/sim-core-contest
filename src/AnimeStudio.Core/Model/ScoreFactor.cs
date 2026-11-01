using System.Collections.Generic;

namespace AnimeStudio.Core.Model;

/// <summary>
/// 评分因子（v0.19）：结果 = 基础分 × Π(1 + 层内因子之和‰，钳制到层上下限)。
/// 因子随结果存进快照，结算界面逐条列出。新系统 = 往某层加一种因子（新 Id），不改公式；
/// 旧存档里没有的因子就是没有（等于 0），迁移不用特殊处理。
/// Arg：显示参数（如角色名），不参与计算。
/// </summary>
public sealed class ScoreFactor
{
    public string Id { get; set; } = string.Empty;

    public string Layer { get; set; } = string.Empty;

    public int Value { get; set; }

    [Newtonsoft.Json.JsonProperty(NullValueHandling = Newtonsoft.Json.NullValueHandling.Ignore)]
    public string? Arg { get; set; }
}

/// <summary>评分层 ID（计算顺序 = 这里的声明顺序）。</summary>
public static class ScoreLayers
{
    /// <summary>单话企划：话型卡放得对不对、主角色魅力、题材擅长的话型。</summary>
    public const string EpisodePlan = "episode-plan";

    /// <summary>表演：声优演技 × 原型匹配 × 话型表演权重。</summary>
    public const string Performance = "performance";

    /// <summary>完成度：崩坏（−，v0.31 整话修正）；旧档里的强行交片、未完成版、打磨因子只读显示。</summary>
    public const string Finish = "finish";

    /// <summary>作品企划：系列构成、题材新鲜度与调性、角色阵容。</summary>
    public const string WorkPlan = "work-plan";

    /// <summary>作品整体修正：作画稳定度、烂尾。</summary>
    public const string WorkAdjust = "work-adjust";

    /// <summary>开播前期待（v0.20，不参与分数，作用于首话观众与授权费）：题材新鲜度、声优名气、同季竞品。</summary>
    public const string Hype = "hype";

    /// <summary>
    /// 口碑（v0.23.2，不参与分数）：一话播出后「下一话观众变化‰」的逐条来源。和其他层不同，这一层是加法：
    /// 各条之和 = Episode.ViewerChange（乘法步骤记成「乘之后 − 乘之前」的差）。
    /// </summary>
    public const string Wom = "wom";

    /// <summary>
    /// 制作（v0.25，不参与 Apply）：已经算进制作分（CraftScore）的变化，只用来在界面上说明「制作分为什么高 / 低」。
    /// 目前只有预算档：作画、画面维度分 ±‰ 之后，制作分比不加时变了多少‰。
    /// </summary>
    public const string Craft = "craft";

    public static readonly IReadOnlyList<string> Episode = new[] { EpisodePlan, Performance, Finish };

    public static readonly IReadOnlyList<string> Work = new[] { WorkPlan, WorkAdjust };
}

/// <summary>评分因子 ID（显示名在 Content/ScoreText）。</summary>
public static class ScoreFactorIds
{
    public const string SlotFit = "slot-fit";
    public const string FeaturedAppeal = "featured-appeal";
    public const string ElementType = "element-type";
    public const string Voice = "voice";
    public const string Forced = "forced";
    public const string Unfinished = "unfinished";
    public const string Polish = "polish";

    /// <summary>崩坏（v0.31，完成度层）：全话崩坏比例查曲线扣‰。</summary>
    public const string Breakdown = "breakdown";
    public const string SoftRule = "soft-rule";
    public const string CleanStructure = "clean-structure";
    public const string Novelty = "novelty";
    public const string ToneClash = "tone-clash";
    public const string Stability = "stability";
    public const string BadEnding = "bad-ending";
    public const string VoiceFame = "voice-fame";
    public const string Rival = "rival";
    public const string ExpectationGap = "expectation-gap";
    public const string IpFans = "ip-fans";
    public const string Promotion = "promotion";

    /// <summary>预算档（v0.25）：作画、画面两维的加减在制作分里带来的变化（layer = craft，只显示，不再乘一次）。</summary>
    public const string Budget = "budget";

    /// <summary>大制作带来的开播期待（v0.25，hype 层）。</summary>
    public const string BigProduction = "big-production";

    /// <summary>大制作前三话做砸了，骂得更狠（v0.25，口碑层）。</summary>
    public const string WomBigProduction = "wom-big-production";

    /// <summary>大制作播出中缩水（v0.25，口碑层）。</summary>
    public const string WomShrink = "wom-shrink";

    /// <summary>本年潮流 / 冷淡题材（v0.27.2，hype 层）。</summary>
    public const string Fashion = "fashion";

    /// <summary>开播前事件选择带来的期待（v0.28，hype 层）。</summary>
    public const string Incident = "incident";

    /// <summary>宣传标的关系类型正是潮流片类型（v0.27.2，hype 层）。</summary>
    public const string FashionRelation = "fashion-relation";

    /// <summary>季初开播的新番导视（v0.27.2，hype 层）。</summary>
    public const string SeasonStart = "season-start";

    /// <summary>播出中显形成潮流片类型（v0.27.2，口碑层，一次）。</summary>
    public const string WomFashion = "wom-fashion";

    /// <summary>去年潮流的余热（v0.27.3，hype 层；年初 linger 周内线性退掉）。</summary>
    public const string FashionLinger = "fashion-linger";

    /// <summary>续作整季比前作差（v0.27.3，作品整体修正层）。</summary>
    public const string SequelLetdown = "sequel-letdown";

    /// <summary>续作第一话比前作差，老观众失望弃番（v0.27.3，口碑层，一次）。</summary>
    public const string WomSequelLetdown = "wom-sequel-letdown";

    /// <summary>观众挑不挑（v0.27.5，口碑层）：做差了时按当前观众构成的质量敏感度放大 / 缩小流失。</summary>
    public const string WomTolerance = "wom-tolerance";

    /// <summary>工作室名气（v0.27.7，hype 层）：星数越高开播期待越高。</summary>
    public const string StudioFame = "studio-fame";

    // ---- 口碑层（v0.23.2，ScoreLayers.Wom）：每条都是「下一话观众 ±‰」 ----

    /// <summary>本话质量（口碑曲线）。</summary>
    public const string WomQuality = "wom-quality";

    /// <summary>神作画带来的话题。</summary>
    public const string WomGodAnimation = "wom-god-animation";

    /// <summary>v0.39 神曲带来的话题。</summary>
    public const string WomGodSong = "wom-god-song";

    /// <summary>v0.39 关键话造势（这一话口碑放大）。</summary>
    public const string WomSpotlight = "wom-spotlight";

    /// <summary>三话定律：前几话的口碑放大。</summary>
    public const string WomEarly = "wom-early";

    /// <summary>黑马：没人看好的番做好了，涨得更快。</summary>
    public const string WomDarkHorse = "wom-dark-horse";

    /// <summary>期待高 / 名气大：做砸了掉得更狠，做好了也没那么惊喜（v0.20 期待放大 + v0.23 知名度合成一条）。</summary>
    public const string WomFame = "wom-fame";

    /// <summary>宣传放大口碑（宣传战役、广播：好番更好、烂番更烂）。</summary>
    public const string WomAmplify = "wom-amplify";

    /// <summary>自然流失。</summary>
    public const string WomChurn = "wom-churn";

    /// <summary>宣传留住观众（流失减少）。</summary>
    public const string WomChurnCut = "wom-churn-cut";

    /// <summary>风格突变（做好了是话题，做砸了是乱改）。</summary>
    public const string WomMoodShift = "wom-mood-shift";

    /// <summary>超尺度打码。</summary>
    public const string WomCensor = "wom-censor";

    /// <summary>考证（v0.40）：质量部挂靠、题材属于历史 / 军事 / 职业。</summary>
    public const string WomResearch = "wom-research";

    /// <summary>内容对路：内容显形后吸引的人比开播时多（+）或少（−）。</summary>
    public const string WomFit = "wom-fit";

    /// <summary>先行上映会的口碑（首话后一次）。</summary>
    public const string WomPreview = "wom-preview";

    /// <summary>宣传定位判定（对得上 / 骗对了 / 被骗）。</summary>
    public const string WomJudgement = "wom-judgement";

    /// <summary>单话涨跌封顶（stepMin / stepMax）。</summary>
    public const string WomLimit = "wom-limit";

    /// <summary>接近盘子上限：能来的人差不多都来了。</summary>
    public const string WomSaturation = "wom-saturation";

    // ---- v0.36 看点（SellingPointSystem）----

    /// <summary>作品企划：题材搭配（主题材 × 每个副题材）。</summary>
    public const string GenrePairing = "genre-pairing";

    /// <summary>作品企划：内核 × 题材（主题材全额、副题材减半；第 2 个内核打折）。</summary>
    public const string ThemeGenre = "theme-genre";

    /// <summary>作品企划：两个内核之间（相辅 +、相冲 −）。</summary>
    public const string ThemePairing = "theme-pairing";

    /// <summary>开播期待：见效为「期待」的技法。</summary>
    public const string Technique = "technique";

    /// <summary>口碑：技法的人群偏好（按该人群在观众里的占比）+ 见效为「口碑」的技法。</summary>
    public const string WomTechnique = "wom-technique";

    /// <summary>口碑：谜之光遮挡，首话一次。</summary>
    public const string WomMysteryLight = "wom-mystery-light";

    // ---- v0.37 机制组技法（MechanismSystem）----

    /// <summary>口碑：专属卡判定、受骗观众、赞助商商业味、ED 舞蹈热度。</summary>
    public const string WomMechanism = "wom-mechanism";

    /// <summary>口碑：抄袭被发现（已播各话一起追究，一次）。</summary>
    public const string WomPlagiarism = "wom-plagiarism";

    /// <summary>作品整体修正：终话的卡判败、循环没破局（烂尾）。</summary>
    public const string MechanismEnding = "mechanism-ending";

    /// <summary>v0.38 完结名实检查（作品整体修正）：主角的 CP 和声明的关系类型对不上的那部分。</summary>
    public const string NameCheck = "name-check";
}
