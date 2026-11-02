using System.Collections.Generic;

namespace AnimeStudio.Core.Data;

/// <summary>
/// 专业部门类型（departments.json，v0.14）。部门是团队的一种：单一专业的办公室，成员也是本社员工。
/// 部门不接作品排班（不参与流水线人员池），而是执行工程包（PackageDef）。
/// </summary>
public sealed class DepartmentDef
{
    public string Id { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    /// <summary>可以进这个部门的职种。</summary>
    public List<string> Jobs { get; set; } = new();

    /// <summary>成员水平按哪个维度的技能算（工程包成功度）。</summary>
    public string SkillDimension { get; set; } = string.Empty;

    /// <summary>
    /// 副属性（v0.33，宣传部和以后的新部门）：成员水平 = 主 × departmentMainPermille‰ + 副 × (1000 − departmentMainPermille)‰，
    /// 干活经验也按同样比例分给两项。空 = 只看主维度（作画部 / 画面部 / 音响部）。
    /// </summary>
    public string SubDimension { get; set; } = string.Empty;

    /// <summary>培养室 / 培训班（v0.24.1）：成员不干活、按团队的课程方向学（v0.27.4 起没有讲师）。v0.40 开研究的局并进人力部（Sim/CoverageSystem）。</summary>
    public bool Training { get; set; }

    /// <summary>覆盖率部门（v0.40）："quality" 质量部 / "hr" 人力部；空 = 不是（见 Sim/CoverageSystem）。</summary>
    public string Coverage { get; set; } = string.Empty;

    /// <summary>研究部（v0.34）：成员每周出研究点（ResearchSystem），不做工程包、不接外单；不限职种。</summary>
    public bool Research { get; set; }

    /// <summary>建造费（万，v0.24.1；0 = 免费）。</summary>
    public int BuildCost { get; set; }

    /// <summary>一次性升级（v0.39，例：音响部的自建录音棚）。</summary>
    public List<DepartmentUpgradeDef> Upgrades { get; set; } = new();

    /// <summary>外单种类（v0.39）：别家公司找这个部门做的活。来单频率、单价看工作室星级。</summary>
    public List<ExternalJobDef> ExternalJobs { get; set; } = new();
}

/// <summary>
/// 部门升级（v0.39，录音棚并入音响部）：一次性建造费 + 每周维护费，换一个长期效果。建在某个部门上（Team.Upgrades），
/// 部门没了升级也就没了。效果由读的人查：EconomySystem（纯外包工序的每话外包费倍率）、QualitySystem（声音维度加成）。
/// </summary>
public sealed class DepartmentUpgradeDef
{
    public string Id { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public string Description { get; set; } = string.Empty;

    /// <summary>建造费（万，按年代成本）。</summary>
    public int BuildCost { get; set; }

    /// <summary>每周维护费（万，按年代成本；和房租一起扣）。</summary>
    public int WeeklyUpkeep { get; set; }

    /// <summary>纯外包工序的每话外包费倍率‰（工序 ID → ‰）。录音棚：配音只付这么多。</summary>
    public Dictionary<string, int> OutsourceCostPermille { get; set; } = new();

    /// <summary>声音维度加成：音響監督（音响部最高声音技能）+N。</summary>
    public int SoundSkillBonus { get; set; }
}

/// <summary>
/// 外单种类（v0.39）：报酬 = payPerStaffWeek × 人数 × 周数 × 年代成本 × (1 + (星数 − 1) × externalPayPerStar‰)，旺季再 × busySeasonMultiplier。
/// </summary>
public sealed class ExternalJobDef
{
    public string Id { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    /// <summary>工作室星级 ≥ 这个才会来这种单。</summary>
    public int MinStars { get; set; } = 1;

    public int MinWeeks { get; set; } = 1;

    public int MaxWeeks { get; set; } = 1;

    public int Staff { get; set; } = 1;

    /// <summary>每人每周的报酬（万，2003 年物价）。</summary>
    public int PayPerStaffWeek { get; set; }
}

/// <summary>
/// 工程包（packages.json，v0.14）：部门提供的一件具体的活。玩家为某部作品下单，付预算、占用部门人员若干周，
/// 完成时按参与成员的水平得出成功度（‰），效果 × 成功度作用到作品上。
/// 设计原则：部门交付「作品级的决策」，不是一条自动流进作品的产能。
/// </summary>
public sealed class PackageDef
{
    public string Id { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    /// <summary>哪个部门类型能做（departments.json 的 id）。</summary>
    public string Department { get; set; } = string.Empty;

    /// <summary>production（作品播完之前）/ postAir（作品已评价）。</summary>
    public string Phase { get; set; } = PackagePhases.Production;

    /// <summary>work（整部作品）/ episodes（指定 1～maxTargets 话）。</summary>
    public string Target { get; set; } = PackageTargets.Work;

    public int MaxTargets { get; set; } = 1;

    /// <summary>
    /// 下单截止：本作任何一话的这道工序开工后就不能再下单（例如美术设定集必须在画面开工前做）。为空 = 不限。
    /// </summary>
    public string BeforeProcess { get; set; } = string.Empty;

    /// <summary>预算（万日元）：work 目标为总价，episodes 目标为每话单价。开工时一次付清。</summary>
    public int Cost { get; set; }

    public int Weeks { get; set; } = 1;

    /// <summary>占用的部门人数（按技能从高到低选空闲成员）。</summary>
    public int Staff { get; set; } = 1;

    /// <summary>成功度波动放大倍率‰（1000 = 普通；名场面冲刺更赌）。</summary>
    public int VolatilityPermille { get; set; } = 1000;

    /// <summary>效果（见 PackageEffects），数值 × 成功度 ÷ 1000。宣传包（Promo 非空）可以没有。</summary>
    public List<string> Effects { get; set; } = new();

    /// <summary>宣传包（v0.23）：balance.promotion.kinds 的 id。完成时交给 PromotionSystem 记一条宣传记录。</summary>
    public string Promo { get; set; } = string.Empty;

    /// <summary>固定成功度‰（v0.23：外包 PV / 海报质量固定、不看部门成员）。0 = 按成员技能。</summary>
    public int FixedPower { get; set; }

    /// <summary>完成后给部门留下的资产（按「部门 × 题材」），同题材再做这个包时预算打折。为空 = 不留资产。</summary>
    public string Asset { get; set; } = string.Empty;

    public List<string> CommentTags { get; set; } = new();

    /// <summary>v0.39 解锁：工作室星级 ≥ minStars（1 = 开局就有）。</summary>
    public int MinStars { get; set; } = 1;

    /// <summary>v0.39 解锁：研究完这一项才能下单（research.json 的 id；空 = 不要研究）。不开研究的局看不到这类包。</summary>
    public string Research { get; set; } = string.Empty;

    /// <summary>v0.39 占人到作品完结（音响监督）：weeks 周后效果生效，成员一直占到作品评价。</summary>
    public bool FullSeason { get; set; }

    /// <summary>v0.39 常驻包（粉丝社群运营）：每 weeks 周扣一次 cost，直到停掉。</summary>
    public bool Ongoing { get; set; }

    /// <summary>v0.39 只作用于这些话型（例：动作作画设计 = 高潮话、最终话）。空 = 不限。</summary>
    public List<string> EpisodeTypes { get; set; } = new();

    /// <summary>v0.39 作品至少有一个题材带这些标签 / 属于这些分类才能下单（例：动作作画设计 = 动作类、运动类）。空 = 不限。</summary>
    public List<string> ElementTags { get; set; } = new();

    /// <summary>v0.39 这些话型上 quality 效果翻倍（插入曲：高潮话、最终话、演唱会话）。</summary>
    public List<string> DoubleOn { get; set; } = new();
}

public static class PackagePhases
{
    public const string Production = "production";
    public const string PostAir = "postAir";

    public static readonly IReadOnlyList<string> All = new[] { Production, PostAir };
}

public static class PackageTargets
{
    public const string Work = "work";
    public const string Episodes = "episodes";

    /// <summary>v0.39 指定本作一个角色（角色歌）。</summary>
    public const string Character = "character";

    /// <summary>v0.39 作用于整个工作室（音效素材库、工作室品牌），不挂作品。</summary>
    public const string Studio = "studio";

    /// <summary>v0.39 作用于所选作品的 IP（粉丝社群运营）。</summary>
    public const string Ip = "ip";

    public static readonly IReadOnlyList<string> All = new[] { Work, Episodes, Character, Studio, Ip };
}

/// <summary>
/// 工程包效果，格式 verb:维度或工序:N 或 verb:N。N × 成功度 ÷ 1000 后生效（castingWaiver、brand、bizDev 不乘）。
///   workload:&lt;工序&gt;:−N   尚未开工的话，该工序工作量 −N‰（最多 −500）
///   quality:&lt;工序&gt;:+N    目标话（work 目标 = 本作所有制作中的话）该工序固定加点 +N；未完工时完工再加
///   percent:&lt;维度&gt;:+N    v0.39 全作包：作品该维度 +N‰（进维度加成层，和看点一起软钳）；已交片的话拿不到
///   calm:&lt;维度&gt;:+N       v0.39 该维度员工贡献的波动 −N‰
///   stability:+N          v0.39 作画稳定度 +N（0～100 刻度）
///   acting:+N             v0.39 声优演技读数 × (1 + N‰)
///   castingWaiver:+N      v0.39 castingWaiverWeeks 周内免 N 次「一线档期紧」谈判惩罚
///   insertSong:+N         v0.39 目标话标记插入曲（神曲判定）；N 没用，写 1
///   affection:+N          v0.39 目标角色长期喜爱 +N
///   sfxLibrary:+N         v0.39 以后所有作品配音 +N 十分之一点（配音工艺换代后失效）
///   brand:+N              v0.39 工作室品牌 +N 级（封顶 brandMaxLevel）
///   fanDecay:+N           v0.39 常驻：所选 IP 没有新作时粉丝衰减 −N‰
///   revenue:+N            完结收益 +N 万（固定额，给 mod 留着；本体不再用）；未评价则评价时一起到账
///   soundtrack:+N         原声碟：完结时 BD / 商品收入 × N‰ 另算收入（v0.27，按核心粉丝走）
///   breakdownFix:+N       v0.39 BD 修正：各崩坏话修掉 N 处，重算 BD 用的质量，BD / 商品收入按质量提升 × bdFixPerQuality‰ 加
///   merchRecord:+N        v0.41 角色歌对周边的那一半：目标角色 RecordBonus +N‰（底本作品演员表里有他的唱片线吸引力 +N‰，见 MerchSystem）
///   bizDev:+N             v0.42 商务拓展：之后 N 周内版权合作邀约更多、报价更高（不乘成功度，做成了就有；见 CollabSystem）
/// </summary>
public static class PackageEffects
{
    public static readonly IReadOnlyList<string> Verbs = new[]
    {
        "workload", "quality", "percent", "calm", "stability", "acting", "castingWaiver", "insertSong", "affection",
        "sfxLibrary", "brand", "fanDecay", "revenue", "soundtrack", "breakdownFix", "merchRecord", "bizDev",
    };

    /// <summary>要带「维度或工序」的动词。</summary>
    private static bool NeedsTarget(string verb) => verb is "workload" or "quality" or "percent" or "calm";

    public readonly struct Parsed
    {
        public Parsed(string verb, string processId, int value)
        {
            Verb = verb;
            ProcessId = processId;
            Value = value;
        }

        public string Verb { get; }

        public string ProcessId { get; }

        public int Value { get; }
    }

    public static bool TryParse(string text, out Parsed parsed, out string error)
    {
        parsed = default;
        error = string.Empty;
        string[] parts = text.Split(':');
        string verb = parts[0];
        bool needsProcess = NeedsTarget(verb);
        if (!Contains(Verbs, verb) || parts.Length != (needsProcess ? 3 : 2))
        {
            error = $"格式应为 workload / quality:工序:N、percent / calm:维度:N，或 {string.Join(" / ", Verbs)}:N";
            return false;
        }

        if (!int.TryParse(parts[parts.Length - 1], System.Globalization.NumberStyles.AllowLeadingSign,
                System.Globalization.CultureInfo.InvariantCulture, out int value))
        {
            error = "数值必须是整数";
            return false;
        }

        if ((verb == "workload" && value is > 0 or < -500) || (verb != "workload" && value <= 0))
        {
            error = verb == "workload" ? "workload 必须在 −500～0" : $"{verb} 必须为正";
            return false;
        }

        parsed = new Parsed(verb, needsProcess ? parts[1] : string.Empty, value);
        return true;
    }

    private static bool Contains(IReadOnlyList<string> list, string value)
    {
        foreach (string item in list)
        {
            if (item == value)
            {
                return true;
            }
        }

        return false;
    }
}
