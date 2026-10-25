using System.Collections.Generic;

namespace AnimeStudio.Core.Data;

/// <summary>
/// 事件定义（incidents.json；v0.28 重写格式）。一个事件 = 标题 + 插图 + 内容 + 触发条件 + 随机时间刻 + 选项（各带条件）。
///   触发：trigger.type 决定对象（员工 / 员工对 / 某话 / 某工序 / 作品 / 工作室），conditions 再筛，chance‰ 抽 EventRng。
///   冷却：按「事件 × 对象」计；perWork 限制同一部作品最多几次；oncePerGame（风味事件）一局只出一次。
///   时间刻：一周 28 刻（7 天 × 早 / 午 / 晚 / 深夜），在 time 允许的窗口里抽一刻，只决定这周哪一刻弹出（效果仍从下一周起）。
///   选项：requires 不成立时灰掉（requiresText 写原因）；default 是不处理时自动选的项，不能带条件。
/// </summary>
public sealed class IncidentDef
{
    public string Id { get; set; } = string.Empty;

    /// <summary>标题（可带占位 {employee} {work} {episode} 等，见 IncidentText）。</summary>
    public string Title { get; set; } = string.Empty;

    /// <summary>插图（必填）。</summary>
    public IncidentArtDef Art { get; set; } = new();

    /// <summary>
    /// 正文：2～4 句，写清起因。多条 = 按这件事第几次发生轮换（第 1 次用第 1 条…用完停在最后一条），重复的机制事件不会每次一样。
    /// </summary>
    public List<string> Body { get; set; } = new();

    /// <summary>风味事件（v0.28 开发者定：一局一次）。触发过就不再进候选；每周上限里最多占 balance.incidents.flavorPerWeek 个。</summary>
    public bool OncePerGame { get; set; }

    public IncidentTriggerDef Trigger { get; set; } = new();

    /// <summary>触发条件满足时的发生概率（千分比）。</summary>
    public int Chance { get; set; }

    /// <summary>同一对象再次触发前的冷却周数。</summary>
    public int CooldownWeeks { get; set; }

    /// <summary>同一部作品最多触发几次（0 = 不限）。返修这类机制事件用它防止一季全是它。</summary>
    public int PerWork { get; set; }

    /// <summary>随机时间刻窗口。</summary>
    public IncidentTimeDef Time { get; set; } = new();

    public List<IncidentChoiceDef> Choices { get; set; } = new();

    /// <summary>默认选项 ID：玩家未处理就推进下一周时自动采用（最不折腾的项，不能带 requires）。</summary>
    public string Default { get; set; } = string.Empty;

    /// <summary>评论/新闻标签（内容层用，不影响模拟）。</summary>
    public List<string> CommentTags { get; set; } = new();

    /// <summary>
    /// 附加条件（规则引擎）：trigger 找到的候选对象还要满足这些才进入概率判定。
    /// 在抽 EventRng 之前判定——不成立时不消耗随机数。上下文：候选的作品 / 话 / 员工 / 角色 / 团队 / 工序。
    /// </summary>
    public List<Rules.ConditionDef> Conditions { get; set; } = new();
}

/// <summary>插图：场景图 id（Unity Resources/IncidentArt/&lt;scene&gt;，没出图时显示占位 + 画面描述）+ 画面描述 + 人物位。</summary>
public sealed class IncidentArtDef
{
    /// <summary>场景图 id（小写字母 / 数字 / - / _）。</summary>
    public string Scene { get; set; } = string.Empty;

    /// <summary>画面描述（给出图用，也是没出图时的占位文字）。</summary>
    public string Prompt { get; set; } = string.Empty;

    /// <summary>叠在场景上的人物：employee / other / president / character / voice（当事人立绘；没有立绘前用剪影）。</summary>
    public List<string> People { get; set; } = new();
}

/// <summary>
/// 时间刻窗口。anchor = "week"：days（1 = 周一…7 = 周日，空 = 每天）× periods（morning / afternoon / evening / night，空 = 全部）；
/// anchor = "air"：以本话 / 本作的播出日为准，dayOffset 天之后（0 = 播出当天，1 = 次日），periods 同上。
/// </summary>
public sealed class IncidentTimeDef
{
    public string Anchor { get; set; } = IncidentTime.Week;

    public List<int> Days { get; set; } = new();

    public List<string> Periods { get; set; } = new();

    public int DayOffset { get; set; }
}

/// <summary>一周 28 刻：tick = (day − 1) × 4 + period（day 1～7，period 0 早 / 1 午 / 2 晚 / 3 深夜）。</summary>
public static class IncidentTime
{
    public const string Week = "week";

    public const string Air = "air";

    public const int PeriodsPerDay = 4;

    public const int TicksPerWeek = 7 * PeriodsPerDay;

    public static readonly IReadOnlyList<string> Periods = new[] { "morning", "afternoon", "evening", "night" };

    public static readonly IReadOnlyList<string> PeriodNames = new[] { "早上", "下午", "晚上", "深夜" };

    public static readonly IReadOnlyList<string> DayNames = new[] { "周一", "周二", "周三", "周四", "周五", "周六", "周日" };

    public static int PeriodIndex(string period)
    {
        for (int i = 0; i < Periods.Count; i++)
        {
            if (Periods[i] == period)
            {
                return i;
            }
        }

        return -1;
    }

    /// <summary>「周五 深夜」。UI 时间线按 (tick + 0.5) / TicksPerWeek 的进度弹出（浮点只在表现层）。</summary>
    public static string Label(int tick)
    {
        int t = tick < 0 ? 0 : tick >= TicksPerWeek ? TicksPerWeek - 1 : tick;
        return $"{DayNames[t / PeriodsPerDay]} {PeriodNames[t % PeriodsPerDay]}";
    }
}

/// <summary>
/// 标题 / 正文可用的占位（IncidentSystem.Render 实现，DataLoader 校验）。选项文字 / 代价 / 条件原因不套占位，写「Ta」「本话」。
/// </summary>
public static class IncidentPlaceholders
{
    public static readonly IReadOnlyList<string> All = new[]
    {
        "employee", "other", "president", "work", "episode", "process", "character", "voice", "value", "pct", "weeksLeft", "year",
    };

    /// <summary>文本里第一个不认识的占位（null = 都认识）。</summary>
    public static string? Unknown(string text)
    {
        int start = text.IndexOf('{');
        while (start >= 0)
        {
            int end = text.IndexOf('}', start + 1);
            if (end < 0)
            {
                return text.Substring(start);
            }

            string name = text.Substring(start + 1, end - start - 1);
            bool known = false;
            foreach (string p in All)
            {
                known |= p == name;
            }

            if (!known)
            {
                return "{" + name + "}";
            }

            start = text.IndexOf('{', end + 1);
        }

        return null;
    }
}

/// <summary>触发条件。各参数含义随 type 变化（见 IncidentTriggers）。</summary>
public sealed class IncidentTriggerDef
{
    public string Type { get; set; } = string.Empty;

    /// <summary>阈值（疲劳/完成度/占比用千分比，质量用 0～100）。</summary>
    public int Threshold { get; set; }

    /// <summary>周数参数（连续周数 / 距交片周数）。</summary>
    public int Weeks { get; set; }

    /// <summary>工序参数（soloProcess / lowProcessQuality / processActive / processCompleted）。</summary>
    public string ProcessId { get; set; } = string.Empty;

    /// <summary>fanDemand 用：带这些标签的话型卡不作为换卡候选（结构性话：引入、转折、高潮、收尾）。</summary>
    public List<string> ProtectTags { get; set; } = new();
}

public sealed class IncidentChoiceDef
{
    public string Id { get; set; } = string.Empty;

    /// <summary>选项文字。</summary>
    public string Text { get; set; } = string.Empty;

    /// <summary>选项条件（规则引擎，上下文同触发条件）；不成立时灰掉。默认项不能带。</summary>
    public List<Rules.ConditionDef> Requires { get; set; } = new();

    /// <summary>条件不成立时显示的原因（「队里没有作画 70 以上的人」）。有 requires 时必填。</summary>
    public string RequiresText { get; set; } = string.Empty;

    /// <summary>代价说明（玩家选之前看到的后果，一句话）。</summary>
    public string Cost { get; set; } = string.Empty;

    /// <summary>效果列表，格式 target.verb[:arg]，见 IncidentEffects。</summary>
    public List<string> Effects { get; set; } = new();
}

/// <summary>触发类型常量与各类型可用的效果目标。</summary>
public static class IncidentTriggers
{
    /// <summary>员工疲劳 ≥ maxFatigue×90% 连续 weeks 周。对象：员工。</summary>
    public const string FatigueStreak = "fatigueStreak";

    /// <summary>距交片 ≤ weeks 周且加权完成度 &lt; threshold‰。对象：某话 + 最落后的工序（团队 = 作品团队）。</summary>
    public const string DeadlineRisk = "deadlineRisk";

    /// <summary>某话 processId 完工且单人贡献 ≥ threshold‰。对象：某话 + 工序 + 该员工。</summary>
    public const string SoloProcess = "soloProcess";

    /// <summary>某话 processId 完工、质量 &lt; threshold，且距交片 ≥ weeks 周（还来得及返修）。对象：某话 + 工序。</summary>
    public const string LowProcessQuality = "lowProcessQuality";

    /// <summary>在队员工忠诚 &lt; threshold‰。对象：员工。</summary>
    public const string LowLoyalty = "lowLoyalty";

    /// <summary>同队两名员工士气都 &lt; threshold（取 Id 最小的一对）。对象：员工 + other。</summary>
    public const string LowMoralePair = "lowMoralePair";

    /// <summary>
    /// 播出中：本作人气第一的角色人气 ≥ threshold，未播出的话里没有她 / 他的戏份，
    /// 且还有未锁卡（脚本未开工）、不带 protectTags 的正片。对象：某话（换卡候选）+ 角色。
    /// </summary>
    public const string FanDemand = "fanDemand";

    /// <summary>作品本周完结且评价 ≥ threshold。对象：本作贡献点数最多的在队员工（社长除外，同分取 Id 小）。</summary>
    public const string WorkAcclaim = "workAcclaim";

    /// <summary>播出类：本周播出的正片作画崩坏。对象：某话。强行 / 未完成 → schedule，否则 staffing。</summary>
    public const string AiredBreakdown = "airedBreakdown";

    /// <summary>播出类：本周播出后，本作最近 weeks 话正片总质量都 ≥ threshold。对象：作品。</summary>
    public const string AiredStreak = "airedStreak";

    /// <summary>成长类：员工主技能比上次定薪时高 talent.raiseGap 以上。对象：员工。</summary>
    public const string SkillGrowth = "skillGrowth";

    /// <summary>v0.28：processId 这道工序已开工、未完工、未交片的话（每话一次候选，靠冷却防重复）。对象：某话 + 工序 + 目前贡献最多的员工。</summary>
    public const string ProcessActive = "processActive";

    /// <summary>v0.28：本周刚完工的 processId（不限质量 / 占比，情境靠 conditions）。对象：某话 + 工序 + 贡献最多的员工。</summary>
    public const string ProcessCompleted = "processCompleted";

    /// <summary>v0.28：本周播出的正片（情境靠 conditions：第几话、观众变化、宣传判定…）。对象：某话。</summary>
    public const string EpisodeAired = "episodeAired";

    /// <summary>v0.28：每名在队、未休假的员工（社长除外），情境靠 conditions。对象：员工。</summary>
    public const string Employee = "employee";

    /// <summary>v0.28：工作室本身，每周一个候选（季节、年末这类日历事件）。对象：工作室。</summary>
    public const string Calendar = "calendar";

    public static readonly IReadOnlyList<string> All = new[]
    {
        FatigueStreak, DeadlineRisk, SoloProcess, LowProcessQuality, LowLoyalty, LowMoralePair, FanDemand, WorkAcclaim,
        AiredBreakdown, AiredStreak, SkillGrowth, ProcessActive, ProcessCompleted, EpisodeAired, Employee, Calendar,
    };

    /// <summary>需要 processId 的类型。</summary>
    public static bool NeedsProcess(string type) =>
        type is SoloProcess or LowProcessQuality or ProcessActive or ProcessCompleted;

    /// <summary>该触发类型下效果可用的目标（所有类型都能用 all / president / studio）。</summary>
    public static IReadOnlyList<string> Targets(string type)
    {
        string[] own = type switch
        {
            FatigueStreak or LowLoyalty or SkillGrowth or Employee => new[] { "employee", "team" },
            LowMoralePair => new[] { "employee", "other", "pair", "team" },
            WorkAcclaim => new[] { "employee", "team", "work" },
            DeadlineRisk => new[] { "process", "team", "work" },
            SoloProcess or ProcessActive or ProcessCompleted => new[] { "employee", "process", "team", "work" },
            LowProcessQuality => new[] { "process", "team", "work" },
            FanDemand => new[] { "episode", "character", "team", "work" },
            AiredBreakdown or AiredStreak or EpisodeAired => new[] { "work", "team" },
            Calendar => new string[0],
            _ => null!,
        };
        if (own is null)
        {
            return new string[0];
        }

        var result = new List<string>(own) { "all", "president", "studio" };
        return result;
    }
}

/// <summary>
/// 效果解析。格式 target.verb[:arg]（arg 取第一个冒号之后的全部内容，可以是带命名空间的 ID）。
/// 人员目标（employee / other / pair / team / all / president）：
///   leave:N（N 周不在）、overtime:on|off、morale:±N（0～100 点）、loyalty:±N、fatigue:±N（‰）、
///   salary:±N（周薪 ±N‰，至少 1 万）、pay:N（发 N 周周薪的奖金 / 红包，从资金里扣）。
/// 工序（process）：retake:N（完成量回退 N‰、清质量）、bonus:N（质量 +N）、hold:N（暂停 N 周）、
///   assist:N（外包公司 balance.incidents.assistOutsourcer 接手剩余量的 N‰，按它的单价收费）。
/// 话（episode）：swap:话型卡ID。角色（character）：attention:±N、affection:±N。
/// 作品（work）：funds:±N（记入本作收入 / 成本）、castAttention:±N‰、hype:±N（开播前进期待因子，开播后改当前观众 ‰）、
///   delay:N（未播出的话整体后延 N 周）。
/// 工作室（studio）：funds:±N（万）、star:N（星级进度）、standing:±N（外单信誉）、payAll:N（每人 N 万，按在职人数）。
/// </summary>
public static class IncidentEffects
{
    public static readonly IReadOnlyList<string> PersonTargets = new[] { "employee", "other", "pair", "team", "all", "president" };

    public static readonly IReadOnlyList<string> PersonVerbs = new[] { "leave", "overtime", "morale", "loyalty", "fatigue", "salary", "pay" };

    public static readonly IReadOnlyList<string> ProcessVerbs = new[] { "retake", "bonus", "hold", "assist" };

    public static readonly IReadOnlyList<string> EpisodeVerbs = new[] { "swap" };

    public static readonly IReadOnlyList<string> CharacterVerbs = new[] { "attention", "affection" };

    public static readonly IReadOnlyList<string> WorkVerbs = new[] { "funds", "castAttention", "hype", "delay" };

    public static readonly IReadOnlyList<string> StudioVerbs = new[] { "funds", "star", "standing", "payAll" };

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
        "studio" => StudioVerbs,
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
        else if ((verb is "leave" or "retake" or "bonus" or "hold" or "assist" or "delay" or "pay" or "star" or "payAll") && value <= 0)
        {
            error = $"{verb} 参数必须为正";
            return false;
        }
        else if (verb is "retake" or "assist" && value > 1000)
        {
            error = $"{verb} 参数必须 ≤ 1000（千分比）";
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
