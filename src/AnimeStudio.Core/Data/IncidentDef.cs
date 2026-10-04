using System.Collections.Generic;

namespace AnimeStudio.Core.Data;

/// <summary>
/// 事件定义（incidents.json，v0.7）。事件 = 状态满足触发条件 → 按 chance‰ 抽 EventRng → 玩家从选项中选一个（不选则走 default）。
/// 触发对象（员工 / 员工对 / 某话）由 trigger.type 决定；冷却按「事件 × 对象」计。
/// </summary>
public sealed class IncidentDef
{
    public string Id { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public IncidentTriggerDef Trigger { get; set; } = new();

    /// <summary>触发条件满足时的发生概率（千分比）。</summary>
    public int Chance { get; set; }

    /// <summary>同一对象再次触发前的冷却周数。</summary>
    public int CooldownWeeks { get; set; }

    public List<IncidentChoiceDef> Choices { get; set; } = new();

    /// <summary>默认选项 ID：玩家未处理就推进下一周时自动采用。</summary>
    public string Default { get; set; } = string.Empty;

    /// <summary>评论/新闻标签（内容层用，不影响模拟）。</summary>
    public List<string> CommentTags { get; set; } = new();

    /// <summary>
    /// 附加条件（v0.11 规则引擎）：trigger 找到的候选对象还要满足这些条件才进入概率判定。
    /// 在抽 EventRng 之前判定——不成立时不消耗随机数。上下文：候选的作品 / 话 / 员工 / 角色。
    /// </summary>
    public List<Rules.ConditionDef> Conditions { get; set; } = new();
}

/// <summary>触发条件。各参数含义随 type 变化（见 IncidentTriggers）。</summary>
public sealed class IncidentTriggerDef
{
    public string Type { get; set; } = string.Empty;

    /// <summary>阈值（疲劳/完成度/占比用千分比，质量用 0～100）。</summary>
    public int Threshold { get; set; }

    /// <summary>周数参数（连续周数 / 距交片周数）。</summary>
    public int Weeks { get; set; }

    /// <summary>工序参数（soloProcess / lowProcessQuality）。</summary>
    public string ProcessId { get; set; } = string.Empty;

    /// <summary>fanDemand 用：带这些标签的话型卡不作为换卡候选（结构性话：引入、转折、高潮、收尾）。</summary>
    public List<string> ProtectTags { get; set; } = new();
}

public sealed class IncidentChoiceDef
{
    public string Id { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    /// <summary>效果列表，格式 target.verb[:arg]，见 IncidentEffects。</summary>
    public List<string> Effects { get; set; } = new();
}

/// <summary>触发类型常量与各类型可用的效果目标。</summary>
public static class IncidentTriggers
{
    /// <summary>员工疲劳 ≥ maxFatigue×90% 连续 weeks 周。对象：员工。</summary>
    public const string FatigueStreak = "fatigueStreak";

    /// <summary>距交片 ≤ weeks 周且加权完成度 &lt; threshold‰。对象：某话（团队 = 作品团队）。</summary>
    public const string DeadlineRisk = "deadlineRisk";

    /// <summary>某话 processId 完工且单人贡献 ≥ threshold‰。对象：某话 + 该员工。</summary>
    public const string SoloProcess = "soloProcess";

    /// <summary>某话 processId 完工、质量 &lt; threshold，且距交片 ≥ weeks 周（还来得及返修）。对象：某话 + 工序。</summary>
    public const string LowProcessQuality = "lowProcessQuality";

    /// <summary>在队员工忠诚 &lt; threshold‰。对象：员工。</summary>
    public const string LowLoyalty = "lowLoyalty";

    /// <summary>同队两名员工士气都 &lt; threshold‰（取 Id 最小的一对）。对象：员工 + other。</summary>
    public const string LowMoralePair = "lowMoralePair";

    /// <summary>
    /// 播出中（v0.8）：本作人气第一的角色人气 ≥ threshold，未播出的话里没有她 / 他的戏份，
    /// 且还有未锁卡（脚本未开工）、不带 protectTags 的正片。对象：某话（换卡候选）+ 角色。
    /// </summary>
    public const string FanDemand = "fanDemand";

    /// <summary>
    /// 作品本周完结且评价 ≥ threshold（v0.9）。对象：本作贡献点数最多的在队员工（社长除外，同分取 Id 小）。
    /// 用于「涨薪要求」：作品好评，主力要求加薪。
    /// </summary>
    public const string WorkAcclaim = "workAcclaim";

    /// <summary>播出类（v0.10）：本周播出的正片作画崩坏。对象：某话（团队 = 作品团队）。强行 / 未完成 → schedule，否则 staffing。</summary>
    public const string AiredBreakdown = "airedBreakdown";

    /// <summary>播出类（v0.10）：本周播出后，本作最近 weeks 话正片总质量都 ≥ threshold。对象：作品。追溯码 staffing。</summary>
    public const string AiredStreak = "airedStreak";

    /// <summary>成长类（v0.24.1）：员工主技能比上次定薪时高 talent.raiseGap 以上（练出来了，要加薪）。对象：员工（Id 小者优先）。追溯码 staffing。</summary>
    public const string SkillGrowth = "skillGrowth";

    public static readonly IReadOnlyList<string> All = new[]
    {
        FatigueStreak, DeadlineRisk, SoloProcess, LowProcessQuality, LowLoyalty, LowMoralePair, FanDemand, WorkAcclaim,
        AiredBreakdown, AiredStreak, SkillGrowth,
    };

    /// <summary>该触发类型下效果可用的目标。</summary>
    public static IReadOnlyList<string> Targets(string type) => type switch
    {
        FatigueStreak or LowLoyalty => new[] { "employee", "team" },
        LowMoralePair => new[] { "employee", "other", "pair", "team" },
        DeadlineRisk => new[] { "team" },
        SoloProcess => new[] { "employee", "process", "team" },
        LowProcessQuality => new[] { "process", "team" },
        FanDemand => new[] { "episode", "character", "team" },
        WorkAcclaim or SkillGrowth => new[] { "employee", "team" },
        AiredBreakdown or AiredStreak => new[] { "work", "team" },
        _ => new string[0],
    };
}

/// <summary>
/// 效果解析。格式 target.verb[:arg]（arg 取第一个冒号之后的全部内容，可以是带命名空间的 ID）。
/// 人员目标（employee/other/pair/team）可用：leave:N（休假 N 周）、overtime:on|off、morale:±N、loyalty:±N、fatigue:±N。
/// 工序目标（process）可用：retake:N（完成量回退 N‰ 并清空质量，重做完工后重新结算）、bonus:N（该工序质量 +N，返修中则完工时再加）。
/// 话目标（episode，v0.8）可用：swap:话型卡ID（换成该卡，主角色 = 事件角色；卡必须只要求 1 名角色）。
/// 角色目标（character，v0.8）可用：attention:±N、affection:±N（钳制 ≥ 0）。
/// </summary>
public static class IncidentEffects
{
    /// <summary>salary:±N（v0.9）：周薪按千分比调整（+200 = 涨 20%），至少变动 1 万日元，最低 1。</summary>
    public static readonly IReadOnlyList<string> PersonVerbs = new[] { "leave", "overtime", "morale", "loyalty", "fatigue", "salary" };

    public static readonly IReadOnlyList<string> ProcessVerbs = new[] { "retake", "bonus" };

    public static readonly IReadOnlyList<string> EpisodeVerbs = new[] { "swap" };

    public static readonly IReadOnlyList<string> CharacterVerbs = new[] { "attention", "affection" };

    /// <summary>作品目标（v0.10）：funds:±N（资金增减，记入本作收入 / 成本）、castAttention:±N（本作全体演员当前关注度 ±N‰）。</summary>
    public static readonly IReadOnlyList<string> WorkVerbs = new[] { "funds", "castAttention" };

    public readonly struct Parsed
    {
        public Parsed(string target, string verb, int value, string text = "")
        {
            Target = target;
            Verb = verb;
            Value = value;
            Text = text;
        }

        public string Target { get; }

        public string Verb { get; }

        /// <summary>数值参数；overtime 为 1（on）/ 0（off）。</summary>
        public int Value { get; }

        /// <summary>文本参数（episode.swap 的话型卡 ID）；其余为空。</summary>
        public string Text { get; }
    }

    private static IReadOnlyList<string> VerbsFor(string target) => target switch
    {
        "process" => ProcessVerbs,
        "episode" => EpisodeVerbs,
        "character" => CharacterVerbs,
        "work" => WorkVerbs,
        _ => PersonVerbs,
    };

    /// <summary>解析并校验单条效果。失败时返回 false 并给出原因。</summary>
    public static bool TryParse(string text, out Parsed parsed, out string error)
    {
        parsed = default;
        error = string.Empty;
        int dot = text.IndexOf('.');
        if (dot <= 0 || dot == text.Length - 1)
        {
            error = "格式应为 target.verb[:arg]";
            return false;
        }

        string target = text.Substring(0, dot);
        string rest = text.Substring(dot + 1);
        int colon = rest.IndexOf(':');
        string verb = colon < 0 ? rest : rest.Substring(0, colon);
        string? arg = colon < 0 ? null : rest.Substring(colon + 1);

        IReadOnlyList<string> verbs = VerbsFor(target);
        if (!Contains(verbs, verb))
        {
            error = $"目标 {target} 不支持动作 {verb}（可用：{string.Join("/", verbs)}）";
            return false;
        }

        if (verb == "swap")
        {
            if (string.IsNullOrEmpty(arg))
            {
                error = "swap 需要话型卡 ID 参数";
                return false;
            }

            parsed = new Parsed(target, verb, 0, arg!);
            return true;
        }

        int value;
        if (verb == "overtime")
        {
            if (arg == "on")
            {
                value = 1;
            }
            else if (arg == "off")
            {
                value = 0;
            }
            else
            {
                error = "overtime 参数必须是 on 或 off";
                return false;
            }
        }
        else if (arg is null || !int.TryParse(arg, System.Globalization.NumberStyles.AllowLeadingSign,
                     System.Globalization.CultureInfo.InvariantCulture, out value))
        {
            error = $"{verb} 需要整数参数";
            return false;
        }
        else if ((verb is "leave" or "retake" or "bonus") && value <= 0)
        {
            error = $"{verb} 参数必须为正";
            return false;
        }
        else if (verb == "retake" && value > 1000)
        {
            error = "retake 参数必须 ≤ 1000（千分比）";
            return false;
        }

        parsed = new Parsed(target, verb, value);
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
