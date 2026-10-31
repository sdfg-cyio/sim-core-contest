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

    /// <summary>培养室（v0.24.1）：成员不干活、按团队的课程方向学；班长 = 讲师。</summary>
    public bool Training { get; set; }

    /// <summary>研究部（v0.34）：成员每周出研究点（ResearchSystem），不做工程包、不接外单；不限职种。</summary>
    public bool Research { get; set; }

    /// <summary>建造费（万，v0.24.1；0 = 免费）。</summary>
    public int BuildCost { get; set; }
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

    public static readonly IReadOnlyList<string> All = new[] { Work, Episodes };
}

/// <summary>
/// 工程包效果，格式 verb:process:N 或 verb:N。N × 成功度 ÷ 1000 后生效。
///   workload:&lt;工序&gt;:−N  尚未开工的话，该工序工作量 −N‰（最多 −500）
///   quality:&lt;工序&gt;:+N   目标话（work 目标 = 本作所有制作中的话）该工序质量 +N；未完工时完工再加
///   revenue:+N            完结收益 +N 万（固定额，给 mod 留着；本体不再用）；未评价则评价时一起到账
///   soundtrack:+N         原声碟：完结时 BD / 商品收入 × N‰ 另算收入（v0.27，按核心粉丝走）
///   breakdownFix:+N       本作每个崩坏话，完结收益 +N 万（BD 修正）
/// </summary>
public static class PackageEffects
{
    public static readonly IReadOnlyList<string> Verbs = new[] { "workload", "quality", "revenue", "soundtrack", "breakdownFix", "castingBonus" };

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
        bool needsProcess = verb is "workload" or "quality";
        if (!Contains(Verbs, verb) || parts.Length != (needsProcess ? 3 : 2))
        {
            error = $"格式应为 workload:工序:N / quality:工序:N / revenue:N / soundtrack:N / breakdownFix:N / castingBonus:N";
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
