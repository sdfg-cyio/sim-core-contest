using System.Collections.Generic;
using System.Globalization;
using System.Text;
using AnimeStudio.Core.Data;
using AnimeStudio.Core.Rules;
using AnimeStudio.Core.Sim;

namespace AnimeStudio.Core.Content;

/// <summary>
/// 事件清单（v0.28）：把 incidents.json 渲染成给人看的 Markdown（docs/事件/事件清单.md）。
/// 清单是生成的、不手改：`dotnet run --project src/AnimeStudio.Tools -- incidents` 重写，测试会对比文件和数据是否一致。
/// </summary>
public static class IncidentCatalog
{
    public const string DefaultPath = "docs/事件/事件清单.md";

    public static string Render(GameData data)
    {
        var sb = new StringBuilder();
        sb.Append("# 事件清单\n\n");
        sb.Append("> 由 `data/incidents.json` 生成，**不要手改**。改完事件跑 `dotnet run --project src/AnimeStudio.Tools -- incidents` 重写本文件（测试会检查两边一致）。\n");
        sb.Append("> 写新事件照 [事件模板.md](事件模板.md)。\n\n");

        int flavor = 0;
        foreach (IncidentDef def in data.Incidents)
        {
            flavor += def.OncePerGame ? 1 : 0;
        }

        IncidentBalanceDef pace = data.Balance.Incidents;
        sb.Append($"共 {data.Incidents.Count} 个：机制事件 {data.Incidents.Count - flavor} 个（会反复出现），风味事件 {flavor} 个（一局一次）。");
        sb.Append($"每周最多 {pace.PerWeek} 个，其中风味事件最多 {pace.FlavorPerWeek} 个；超出的按下表顺序丢弃。\n");
        sb.Append("同一周的几件事在本周画面里按随机时间刻错开弹出（只管先后，不对应周几 / 钟点），弹窗写「X月第Y周 · 下周起生效」。\n\n");

        sb.Append("## 总表\n\n");
        sb.Append("| # | 标题 | 类别 | 触发 | 概率 | 冷却 / 上限 | 默认 |\n|---|---|---|---|---|---|---|\n");
        for (int i = 0; i < data.Incidents.Count; i++)
        {
            IncidentDef def = data.Incidents[i];
            string trigger = Trigger(data, def.Trigger) + (def.Conditions.Count > 0 ? "，且 " + Conditions(data, def.Conditions) : string.Empty);
            sb.Append($"| {i + 1} | [{Cell(def.Title)}](#{Anchor(i, def)}) | {(def.OncePerGame ? "风味（一局一次）" : "机制")} | {Cell(trigger)} | " +
                $"{Pct(def.Chance)} | {Cell(Limits(def))} | {Cell(DefaultText(def))} |\n");
        }

        sb.Append("\n## 逐条\n");
        for (int i = 0; i < data.Incidents.Count; i++)
        {
            Detail(sb, data, i, data.Incidents[i]);
        }

        return sb.ToString();
    }

    private static void Detail(StringBuilder sb, GameData data, int index, IncidentDef def)
    {
        sb.Append($"\n### {index + 1}. {def.Title}<a id=\"{Anchor(index, def)}\"></a>\n\n");
        sb.Append($"- id：`{def.Id}`　类别：{(def.OncePerGame ? "风味事件（一局一次）" : "机制事件")}\n");
        string people = def.Art.People.Count == 0 ? "无" : string.Join("、", def.Art.People.ConvertAll(PersonName));
        sb.Append($"- 插图：`{def.Art.Scene}`（Resources/IncidentArt/{def.Art.Scene}.png）——{def.Art.Prompt}；人物：{people}\n");
        sb.Append($"- 触发：{Trigger(data, def.Trigger)}\n");
        if (def.Conditions.Count > 0)
        {
            sb.Append($"- 附加条件：{Conditions(data, def.Conditions)}\n");
        }

        sb.Append($"- 概率：{Pct(def.Chance)}　{Limits(def)}\n");
        sb.Append("- 正文：\n");
        for (int i = 0; i < def.Body.Count; i++)
        {
            string when = def.Body.Count == 1 ? "每次" : i == def.Body.Count - 1 ? $"第 {i + 1} 次起" : $"第 {i + 1} 次";
            sb.Append($"  - {when}：{def.Body[i]}\n");
        }

        sb.Append("\n| 选项 | 条件（不满足时灰掉） | 代价（玩家看到的） | 效果 |\n|---|---|---|---|\n");
        foreach (IncidentChoiceDef c in def.Choices)
        {
            string name = c.Id == def.Default ? $"**{c.Text}**（默认）" : c.Text;
            string requires = c.Requires.Count == 0 ? "—" : $"{Conditions(data, c.Requires)}；否则「{c.RequiresText}」";
            string effects = c.Effects.Count == 0 ? "无" : EffectText.DescribeAll(c.Effects);
            sb.Append($"| {Cell(name)} | {Cell(requires)} | {Cell(c.Cost)} | {Cell(effects)} |\n");
        }

        if (def.CommentTags.Count > 0)
        {
            sb.Append($"\n评论标签：{string.Join(" ", def.CommentTags)}\n");
        }
    }

    private static string Anchor(int index, IncidentDef def) => $"e{index + 1}-{def.Id.Replace("core:", string.Empty).Replace(':', '-')}";

    private static string DefaultText(IncidentDef def) => def.Choices.Find(c => c.Id == def.Default)?.Text ?? def.Default;

    private static string Cell(string text) => text.Replace("|", "\\|").Replace("\n", " ");

    /// <summary>千分比 → 「2.5%」（整数运算，Core 不用浮点）。</summary>
    private static string Pct(int permille) =>
        (permille / 10).ToString(CultureInfo.InvariantCulture) + (permille % 10 == 0 ? string.Empty : "." + (permille % 10).ToString(CultureInfo.InvariantCulture)) + "%";

    private static string Limits(IncidentDef def)
    {
        var parts = new List<string>();
        if (def.OncePerGame)
        {
            parts.Add("一局一次");
        }

        if (def.CooldownWeeks > 0)
        {
            parts.Add($"同一对象冷却 {def.CooldownWeeks} 周");
        }

        if (def.PerWork > 0)
        {
            parts.Add($"每部最多 {def.PerWork} 次");
        }

        return parts.Count == 0 ? "不限" : string.Join("，", parts);
    }

    /// <summary>触发类型 → 一句中文（参数代进去）。</summary>
    public static string Trigger(GameData data, IncidentTriggerDef t)
    {
        string process = data.GetProcess(t.ProcessId)?.Name ?? t.ProcessId;
        return t.Type switch
        {
            IncidentTriggers.FatigueStreak => $"员工疲劳 ≥ 90% 连续 {t.Weeks} 周",
            IncidentTriggers.DeadlineRisk => $"某话离交片 ≤ {t.Weeks} 周且完成度 < {t.Threshold / 10}%",
            IncidentTriggers.SoloProcess => $"某话{process}完工，单人贡献 ≥ {Pct(t.Threshold)}",
            IncidentTriggers.LowProcessQuality => $"某话{process}完工、质量 < {t.Threshold}，离交片 ≥ {t.Weeks} 周",
            IncidentTriggers.LowLoyalty => $"员工忠诚 < {t.Threshold}",
            IncidentTriggers.LowMoralePair => $"同队两人士气都 < {t.Threshold}",
            IncidentTriggers.FanDemand => $"播出中，人气第一的角色（人气 ≥ {t.Threshold}）后面没戏份",
            IncidentTriggers.WorkAcclaim => $"作品完结、评价 ≥ {t.Threshold}（对象：贡献最多的人）",
            IncidentTriggers.AiredBreakdown => "本周播出的正片作画崩坏",
            IncidentTriggers.AiredStreak => $"最近 {t.Weeks} 话质量都 ≥ {t.Threshold}",
            IncidentTriggers.SkillGrowth => "员工技能比上次定薪时涨了一截",
            IncidentTriggers.ProcessActive => $"某话{process}进行中",
            IncidentTriggers.ProcessCompleted => $"某话{process}本周完工",
            IncidentTriggers.EpisodeAired => "本周播出一话正片",
            IncidentTriggers.Employee => "每名员工（社长除外）",
            IncidentTriggers.Calendar => "每周（工作室）",
            _ => t.Type,
        };
    }

    /// <summary>规则引擎条件 → 中文（全部成立用「且」连接）。</summary>
    public static string Conditions(GameData data, List<ConditionDef> conditions) =>
        string.Join(" 且 ", conditions.ConvertAll(c => Condition(data, c)));

    public static string Condition(GameData data, ConditionDef c)
    {
        if (c.All is { Count: > 0 })
        {
            return "（" + string.Join(" 且 ", c.All.ConvertAll(x => Condition(data, x))) + "）";
        }

        if (c.Any is { Count: > 0 })
        {
            return "（" + string.Join(" 或 ", c.Any.ConvertAll(x => Condition(data, x))) + "）";
        }

        if (c.Not is not null)
        {
            return c.Not.Type == "episodeFlag" ? $"本话不是{FlagName(c.Not.Id)}" : "不是" + Condition(data, c.Not);
        }

        return c.Type switch
        {
            "compare" => $"{FieldName(data, c.Field)} {Op(c.Op)} {c.Value}",
            "element" => $"题材含{data.GetElement(c.Id)?.Name ?? c.Id}",
            "elementCategory" => $"题材属于{ElementCategories.NameOf(c.Id)}类",
            "episodeTag" => $"话型带「{c.Tag}」",
            "episodeType" => $"话型是{data.GetEpisodeType(c.Id)?.Name ?? c.Id}",
            "episodeFlag" => $"本话是{FlagName(c.Id)}",
            "workFlag" => c.Id switch
            {
                "pioneer" => "作品是先驱题材（现实里还没人做过）",
                "trendFollow" => "作品在跟风（主题材正流行）",
                "behindCraft" => "作品立项时工艺落后业界",
                "qualityAttached" => "质量部挂靠着这部作品",
                _ => c.Id,
            },
            "sellingPoint" => $"作品用了「{data.GetSellingPoint(c.Id)?.Name ?? c.Id}」",
            "sellingPointTag" => $"作品的技法带「{c.Tag}」",
            "workTag" => $"作品有隐形标签「{c.Tag}」",
            "mechanismResult" => $"本话专属卡判定「{MechanismText.ResultName(c.Id)}」",
            "employeeTrait" => $"员工有「{data.GetTrait(c.Id)?.Name ?? c.Id}」特质",
            "employeeJob" => $"员工是{data.GetJob(c.Id)?.Name ?? c.Id}",
            "slot" => $"{DemographicSystem.GetSlot(data, c.Id)?.Name ?? c.Id}",
            "mood" => $"调性是{DemographicSystem.MoodName(c.Id)}",
            "relation" => $"片类型是{DemographicSystem.RelationName(c.Id)}",
            "promoJudgement" => c.Id switch
            {
                "deceivedBad" => "宣传定位骗错了",
                "deceivedGood" => "宣传定位骗对了",
                "match" => "宣传定位对得上",
                _ => "没做宣传定位",
            },
            // v0.44 大事记 / 事件计数
            "chronicleCount" => $"{CountScope(c.Scope, c.Weeks)}大事记「{c.Id}」条数 {Op(c.Op)} {c.Value}",
            "incidentCount" => $"{CountScope(c.Scope, c.Weeks)}事件「{data.GetIncident(c.Id)?.Title ?? c.Id}」"
                + (c.Choice.Length > 0 ? $"选了「{data.GetIncident(c.Id)?.Choices.Find(x => x.Id == c.Choice)?.Text ?? c.Choice}」" : "发生")
                + $"的次数 {Op(c.Op)} {c.Value}",
            _ => $"{c.Type}({c.Id}{c.Tag})",
        };
    }

    private static string CountScope(string scope, int weeks) =>
        (scope == "work" ? "本作" : scope == "all" ? "全业界" : "本社") + (weeks > 0 ? $"最近 {weeks} 周" : "整局");

    private static string Op(string op) => op switch
    {
        ">=" => "≥",
        "<=" => "≤",
        "==" => "=",
        "!=" => "≠",
        _ => op,
    };

    private static string FlagName(string id) => id switch
    {
        "first" => "第一话",
        "last" => "最终话",
        "third" => "第三话",
        "penultimate" => "倒数第二话",
        "breakdown" => "作画崩坏的话",
        "godAnimation" => "神作画的话",
        "godSong" => "出了神曲的话",
        "insertSong" => "有插入曲的话",
        "forced" => "强行交片的话",
        "unfinished" => "未完成版",
        "outsourced" => "有外包的话",
        "minorBreakdown" => "有小崩坏的话",
        "repaired" => "精修修掉过崩坏的话",
        "polished" => "精修加过分的话",
        "polishPriority" => "指定了优先精修的话",
        _ => $"带标记 {id} 的话",
    };

    /// <summary>条件字段的中文名（新字段在这里补一行，否则清单里原样显示字段名）。</summary>
    public static string FieldName(GameData data, string field)
    {
        if (field.StartsWith(BuiltInAtoms.TeamBestPrefix, System.StringComparison.Ordinal))
        {
            return $"队里最高{DimensionName(field.Substring(BuiltInAtoms.TeamBestPrefix.Length))}技能";
        }

        if (field.StartsWith(BuiltInAtoms.WorkBonusPrefix, System.StringComparison.Ordinal))
        {
            return $"作品{DimensionName(field.Substring(BuiltInAtoms.WorkBonusPrefix.Length))}百分比加成‰";
        }

        if (field.StartsWith(BuiltInAtoms.MarketTrendPrefix, System.StringComparison.Ordinal))
        {
            string element = ContentIds.Qualify(field.Substring(BuiltInAtoms.MarketTrendPrefix.Length));
            return $"「{data.GetElement(element)?.Name ?? element}」题材热度";
        }

        if (field.StartsWith(BuiltInAtoms.TeamFreePrefix, System.StringComparison.Ordinal))
        {
            string job = field.Substring(BuiltInAtoms.TeamFreePrefix.Length);
            return $"队里不太累的{data.GetJob(job)?.Name ?? job}人数";
        }

        if (field.StartsWith(BuiltInAtoms.TeamTraitPrefix, System.StringComparison.Ordinal))
        {
            string trait = field.Substring(BuiltInAtoms.TeamTraitPrefix.Length);
            return $"队里有「{data.GetTrait(trait)?.Name ?? trait}」的人数";
        }

        return field switch
        {
            "work.hype" => "开播期待‰",
            "work.saveTechniques" => "作品用的省工技法项数（炎上白名单）",
            "studio.funds" => "资金（万）",
            "studio.month" => "月份",
            "studio.headcount" => "在职人数",
            "studio.standing" => "外单信誉",
            "studio.presidentFree" => "社长在岗（1 / 0）",
            "studio.teams" => "团队数",
            "studio.stars" => "工作室星数",
            "studio.year" => "年份",
            "process.quality" => "这道工序的质量",
            "process.completion" => "这道工序的完成度‰",
            "process.topShare" => "单人最大占比‰",
            "process.outsourcedShare" => "外包占比‰",
            "episode.weeksLeft" => "离交片周数",
            "episode.viewerChange" => "本话口碑‰",
            "episode.no" => "第几话",
            "episode.quality" => "本话质量",
            "episode.load" => "话型负担",
            "episode.breakdowns" => "本话崩坏处数",
            "episode.repaired" => "本话精修修掉的崩坏处数",
            "episode.breakdownTier" => "本话崩坏档（0 几乎没有～3 很多）",
            "episode.polish" => "本话精修加分",
            "work.adaptation" => "是改编作品（1 / 0）",
            "work.commissioned" => "是承包作品（1 / 0）",
            "work.leadVoiceFame" => "主角声优名气",
            "work.breakout" => "破圈度",
            "work.totalEpisodes" => "总话数",
            "work.evaluation" => "作品评价",
            "employee.loyalty" => "员工忠诚",
            "employee.morale" => "员工士气",
            "employee.fatigue" => "员工疲劳",
            "employee.skill" => "员工最高技能",
            "employee.careerYears" => "员工入行年数",
            "employee.research" => "员工研究",
            "employee.social" => "员工交际",
            "employee.management" => "员工管理",
            "employee.specialist" => "员工是专业职种（1 是 / 0 否）",
            "employee.leaderBonus" => "员工当班长的加分‰",
            "team.leaderBonus" => "班长加分‰",
            "studio.genresKnown" => "已研究的题材数",
            "studio.craftLowest" => "最落后那道工序的工艺代",
            "studio.craftIndustry" => "业界当年的工艺代",
            "studio.researchPoints" => "上周研究点",
            "studio.qualityCoverage" => "质量部覆盖率（‰）",
            "studio.qualityTier" => "质量部覆盖到第几档",
            "studio.hrCoverage" => "人力部覆盖率（‰）",
            "studio.hrTier" => "人力部覆盖到第几档",
            "studio.marketCoverage" => "市场部覆盖率（‰）",
            "studio.marketTier" => "市场部覆盖到第几档",
            "studio.merchLines" => "在售周边线数",
            "studio.adaptationRecords" => "适配记录条数",
            "work.merchLines" => "作品所属 IP 的在售周边线数",
            "work.merchProfit" => "作品所属 IP 的周边累计利润（万）",
            "studio.collabDeals" => "在约版权合作数",
            "studio.collabOffers" => "挂着的版权合作邀约数",
            "studio.bizDev" => "商务拓展有效（1 = 是）",
            "work.collabDeals" => "作品所属 IP 的在约版权合作数",
            "work.collabRevenue" => "作品所属 IP 的版权合作累计收入（万）",
            "work.collabFlops" => "作品所属 IP 的版权合作翻车次数",
            "team.leaderLevel" => "班长水平",
            "work.techniqueCount" => "作品用的技法数",
            "work.themeCount" => "作品的内核数",
            "work.pairingBonus" => "作品搭配加成‰",
            "work.loopCount" => "循环回张数",
            "episode.mechanismStreak" => "本话往前连着几张同一张卡",
            _ => field,
        };
    }

    private static string DimensionName(string dim) => Sim.TalentSystem.DimensionName(dim);

    private static string PersonName(string person) => person switch
    {
        "employee" => "当事员工",
        "other" => "另一名员工",
        "president" => "社长",
        "character" => "角色",
        "voice" => "主角声优",
        _ => person,
    };
}
