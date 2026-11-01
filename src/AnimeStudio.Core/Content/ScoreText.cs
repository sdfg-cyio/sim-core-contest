using System.Collections.Generic;
using System.Linq;
using AnimeStudio.Core.Model;
using AnimeStudio.Core.Sim;

namespace AnimeStudio.Core.Content;

/// <summary>评分因子的显示文字（v0.19，界面用）。新因子在这里加一行显示名；没登记的因子显示 Id。</summary>
public static class ScoreText
{
    private static readonly Dictionary<string, string> Names = new()
    {
        [ScoreFactorIds.SlotFit] = "话型卡位置",
        [ScoreFactorIds.FeaturedAppeal] = "主角色魅力",
        [ScoreFactorIds.ElementType] = "题材擅长的话型",
        [ScoreFactorIds.Voice] = "声优",
        [ScoreFactorIds.Forced] = "强行交片",
        [ScoreFactorIds.Unfinished] = "未完成版",
        [ScoreFactorIds.Polish] = "余裕打磨",
        [ScoreFactorIds.Breakdown] = "崩坏",
        [ScoreFactorIds.SoftRule] = "系列构成",
        [ScoreFactorIds.CleanStructure] = "系列构成完整",
        [ScoreFactorIds.Novelty] = "题材新鲜度",
        [ScoreFactorIds.ToneClash] = "题材调性冲突",
        [ScoreFactorIds.Stability] = "作画稳定度",
        [ScoreFactorIds.BadEnding] = "烂尾",
        [ScoreFactorIds.VoiceFame] = "声优名气",
        [ScoreFactorIds.Rival] = "同季竞品",
        [ScoreFactorIds.ExpectationGap] = "期待落差",
        [ScoreFactorIds.IpFans] = "IP 粉丝",
        [ScoreFactorIds.Promotion] = "宣传",
        // v0.23.2 口碑
        [ScoreFactorIds.WomQuality] = "本话质量",
        [ScoreFactorIds.WomGodAnimation] = "神作画",
        [ScoreFactorIds.WomGodSong] = "神曲",
        [ScoreFactorIds.WomSpotlight] = "关键话造势",
        [ScoreFactorIds.WomEarly] = "前三话定去留",
        [ScoreFactorIds.WomDarkHorse] = "黑马",
        [ScoreFactorIds.WomFame] = "名气大不惊喜",
        [ScoreFactorIds.WomAmplify] = "宣传放大口碑",
        [ScoreFactorIds.WomChurn] = "自然流失",
        [ScoreFactorIds.WomChurnCut] = "宣传留住观众",
        [ScoreFactorIds.WomMoodShift] = "风格突变",
        [ScoreFactorIds.WomCensor] = "打码",
        [ScoreFactorIds.WomResearch] = "考证",
        [ScoreFactorIds.WomFit] = "内容对路",
        [ScoreFactorIds.WomPreview] = "先行上映会",
        [ScoreFactorIds.WomJudgement] = "宣传定位",
        [ScoreFactorIds.WomLimit] = "单话涨跌封顶",
        [ScoreFactorIds.WomSaturation] = "能来的人差不多都来了",
        // v0.25 制作规格
        [ScoreFactorIds.Budget] = "预算",
        [ScoreFactorIds.BigProduction] = "大制作",
        [ScoreFactorIds.WomBigProduction] = "大作翻车",
        [ScoreFactorIds.WomShrink] = "预算缩水",
        // v0.27.2 潮流
        [ScoreFactorIds.Fashion] = "本年潮流",
        [ScoreFactorIds.Incident] = "制作期间的事",
        [ScoreFactorIds.FashionRelation] = "潮流片类型",
        [ScoreFactorIds.SeasonStart] = "季初新番导视",
        [ScoreFactorIds.WomFashion] = "正中潮流片类型",
        // v0.27.3 潮流余热、续作落差
        [ScoreFactorIds.FashionLinger] = "去年潮流余热",
        [ScoreFactorIds.SequelLetdown] = "不如上一季",
        [ScoreFactorIds.WomSequelLetdown] = "第一话不如上一季",
        // v0.27.5 自然经济
        [ScoreFactorIds.WomTolerance] = "观众挑不挑",
        // v0.27.7
        [ScoreFactorIds.StudioFame] = "工作室名气",
        // v0.36 看点
        [ScoreFactorIds.GenrePairing] = "题材搭配",
        [ScoreFactorIds.ThemeGenre] = "内核与题材",
        [ScoreFactorIds.ThemePairing] = "内核搭配",
        [ScoreFactorIds.Technique] = "技法",
        [ScoreFactorIds.WomTechnique] = "技法对胃口",
        [ScoreFactorIds.WomMysteryLight] = "谜之光",
        // v0.37 机制组技法
        [ScoreFactorIds.WomMechanism] = "技法机制",
        [ScoreFactorIds.WomPlagiarism] = "抄袭被扒",
        [ScoreFactorIds.MechanismEnding] = "结局没接住",
        // v0.38 人物
        [ScoreFactorIds.NameCheck] = "名实不符",
    };

    private static readonly Dictionary<string, string> Layers = new()
    {
        [ScoreLayers.EpisodePlan] = "企划",
        [ScoreLayers.Performance] = "表演",
        [ScoreLayers.Finish] = "完成度",
        [ScoreLayers.WorkPlan] = "企划",
        [ScoreLayers.WorkAdjust] = "整体",
        [ScoreLayers.Hype] = "期待",
        [ScoreLayers.Wom] = "口碑",
        [ScoreLayers.Craft] = "制作",
    };

    private static readonly Dictionary<string, string> SoftRules = new()
    {
        [WorkEvaluationSystem.NoTurningBeforeClimax] = "高潮前没有转折",
        [WorkEvaluationSystem.Ep3Daily] = "第 3 话就是日常",
        [WorkEvaluationSystem.ThreeDailiesInARow] = "连续 3 话日常",
        [WorkEvaluationSystem.NoCharacterEpisode] = "有核心角色没有角色回",
    };

    public static string LayerName(string layer) => Layers.TryGetValue(layer, out string? n) ? n : layer;

    /// <summary>「声优 天城 真琴 +12%」这种一行。</summary>
    public static string Describe(ScoreFactor f)
    {
        string name = Names.TryGetValue(f.Id, out string? n) ? n : f.Id;
        string arg = f.Arg is null ? "" : " " + (SoftRules.TryGetValue(f.Arg, out string? rule) ? rule : f.Arg);
        return $"{name}{arg} {Pct(f.Value)}";
    }

    /// <summary>按层合并后影响最大的几条（同 Id 同层的因子先相加，如多名声优合成一条「声优」）。</summary>
    public static List<string> Top(IEnumerable<ScoreFactor> factors, int count)
    {
        return factors
            .GroupBy(f => (f.Layer, f.Id, Arg: f.Id == ScoreFactorIds.Voice ? null : f.Arg))
            .Select(g => new ScoreFactor { Layer = g.Key.Layer, Id = g.Key.Id, Arg = g.Key.Arg, Value = g.Sum(x => x.Value) })
            .Where(f => f.Value != 0)
            .OrderByDescending(f => System.Math.Abs(f.Value))
            .ThenBy(f => f.Id, System.StringComparer.Ordinal)
            .Take(count)
            .Select(Describe)
            .ToList();
    }

    /// <summary>观众（人）→「30.4万人」（v0.20）。</summary>
    public static string Viewers(long people) => $"{people / 10000}.{people % 10000 / 1000}万人";

    /// <summary>v0.41 首话观众预估：「约 20.1万～26.5万人」（市场部覆盖率越高越窄；区间收成一个数时只给一个数）。</summary>
    public static string PremiereRange(GameState state, AnimeWork work)
    {
        (long min, long max) = MarketSystem.PremiereRange(state, work);
        return min == max ? Viewers(min) : $"约 {Viewers(min).Replace("人", "")}～{Viewers(max)}";
    }

    /// <summary>作品热度一行（v0.20）：「期待 +14% · 首话 30.4万人 → 现在 26.1万人（最高 31.0万人）」；没开播时给预计首话。</summary>
    public static string Heat(GameState state, AnimeWork work)
    {
        if (!state.Data.Balance.Heat.Enabled)
        {
            return string.Empty;
        }

        if (work.Hype <= 0)
        {
            int hype = HeatSystem.Hype(state.Data.Balance.Heat, HeatSystem.HypeFactors(state, work));
            return $"开播前期待 {Pct(hype - 1000)} · 预计首话 {PremiereRange(state, work)}";
        }

        // v0.22.1：work.Viewers 是「下一话预计」，完结后没有下一话了，显示最后一话的实际观众（以前会出现「现在」比「最高」还高）。
        long last = 0;
        int lastSlot = -1;
        foreach (Episode e in work.Episodes)
        {
            if (e.Viewers > 0 && e.AirSlot > lastSlot)
            {
                lastSlot = e.AirSlot;
                last = e.Viewers;
            }
        }

        string now = work.Evaluated ? $"最终 {Viewers(last)}" : $"下一话预计 {Viewers(work.Viewers)}";
        return $"期待 {Pct(work.Hype - 1000)} · 首话 {Viewers(work.PremiereViewers)} → {now}（最高 {Viewers(work.PeakViewers)}）";
    }

    /// <summary>分渠道收入一行（v0.20）。</summary>
    /// <summary>
    /// 观众眼中（v0.22）：完结后揭晓的关系 / 调性 + 观众构成（占比前 3）。没完结只显示时段（判定不明示）。
    /// </summary>
    public static string Audience(GameState state, AnimeWork work)
    {
        if (!DemographicSystem.Enabled(state))
        {
            return string.Empty;
        }

        string slot = DemographicSystem.SlotOf(state, work)?.Name ?? string.Empty;
        if (!work.Evaluated || string.IsNullOrEmpty(work.Mood))
        {
            return slot;
        }

        var composition = DemographicSystem.Composition(state, work);
        long total = 0;
        foreach (var c in composition)
        {
            total += c.People;
        }

        composition.Sort((a, b) => b.People.CompareTo(a.People));
        var top = new List<string>();
        for (int i = 0; i < composition.Count && i < 3 && total > 0; i++)
        {
            top.Add($"{composition[i].Group.Name} {composition[i].People * 100 / total}%");
        }

        string shifts = work.MoodShifts > 0 ? $"（风格突变 {work.MoodShifts} 次）" : string.Empty;
        return $"{slot} · 观众眼中：{DemographicSystem.MoodName(work.Mood)}·{DemographicSystem.RelationName(work.Relation)}番{shifts} · 主要观众 {string.Join(" / ", top)}";
    }

    // ---- v0.23.2：玩家只看「期待 → 观众（口碑涨跌）→ 核心粉丝 → 收入」，中间量（知名度、盘子、付费意愿……）不出现 ----

    /// <summary>带符号的观众数：「+2.1万人」「-0.4万人」。</summary>
    public static string SignedViewers(long people) => (people < 0 ? "-" : "+") + Viewers(System.Math.Abs(people));

    /// <summary>期待从哪来：「题材新鲜度 +10% · 声优名气 +6% · 宣传 +4%」（前 count 条）。</summary>
    public static string HypeSources(GameState state, AnimeWork work, int count = 4)
    {
        if (!state.Data.Balance.Heat.Enabled)
        {
            return string.Empty;
        }

        List<ScoreFactor> factors = work.Hype > 0 ? work.HypeFactors : HeatSystem.HypeFactors(state, work);
        return string.Join(" · ", Top(factors, count));
    }

    /// <summary>这一话口碑为什么涨 / 跌：「本话质量 +8% · 打码 -5% · 自然流失 -4%」（前 count 条，按影响大小）。旧档没有逐条来源时为空。</summary>
    public static string WomReasons(Episode episode, int count = 4) => string.Join(" · ", Top(episode.WomFactors, count));

    /// <summary>
    /// 话型偏重哪几维（v0.27 试玩反馈 F2）：「本话偏重：作画×2 画面×1」。权重全 0（总集篇）为空。
    /// v0.31 起每一维都有底权重，这几维只是权重更高；玩家据此知道「分低是因为本话偏重作画、而我的作画弱」。
    /// </summary>
    public static string Focus(Data.EpisodeTypeDef? type)
    {
        if (type is null)
        {
            return string.Empty;
        }

        var parts = new List<string>();
        foreach (string dim in Data.Dimensions.All)
        {
            if (type.DimensionWeights.TryGetValue(dim, out int w) && w > 0)
            {
                parts.Add($"{Sim.TalentSystem.DimensionName(dim)}×{w}");
            }
        }

        return parts.Count == 0 ? string.Empty : "本话偏重：" + string.Join(" ", parts); // v0.31：其余维度也算（底权重），只是占比小
    }

    /// <summary>宣传带来的首话观众一行：「宣传让首话多了 +2.1万人」；没宣传过为空。</summary>
    public static string PromotionGain(GameState state, AnimeWork work)
    {
        if (work.Promotion is null || work.Promotion.Records.Count == 0)
        {
            return string.Empty;
        }

        long gain = PromotionSystem.PromotionViewers(state, work);
        string when = work.Hype > 0 ? "首话" : "预计首话";
        return gain >= 0 ? $"宣传让{when}多了 {Viewers(gain)}" : $"宣传反而让{when}少了 {Viewers(-gain)}（定位骗错了人 / 跳票）";
    }

    /// <summary>崩坏档的玩家文案（v0.32 没有质量部时只给这一档）。</summary>
    public static string TierName(BreakdownTier tier) => tier switch
    {
        BreakdownTier.None => "几乎没有",
        BreakdownTier.Few => "有一些",
        BreakdownTier.Some => "不少",
        _ => "很多",
    };

    /// <summary>一话的崩坏情况：看得到准确数时写「N 处」，看不到时写档（QualitySystem.BreakdownCountVisible）。</summary>
    public static string Breakdowns(GameState state, Episode episode)
    {
        (int spots, _) = QualitySystem.EpisodeBreakdowns(state.Data.Balance, episode);
        BreakdownTier tier = QualitySystem.EpisodeTier(state.Data.Balance, episode);
        string text = QualitySystem.BreakdownCountVisible(state) ? $"崩坏 {spots} 处" : $"崩坏{TierName(tier)}";
        return tier == BreakdownTier.Many ? text + "（大崩坏）" : text;
    }

    /// <summary>破圈只给档位，不给数字。</summary>
    public static string Breakout(int breakout) => breakout switch
    {
        <= 0 => string.Empty,
        < 400 => "圈外有人在讨论了",
        < 750 => "开始出圈：平时不看动画的人也来了",
        _ => "现象级：路人都在看",
    };

    /// <summary>宣传包成功度 → 「完成质量 112%」（作画部 / 画面部 / 宣传部成员技能决定，外包固定）。</summary>
    public static string PromoQuality(int power) => $"完成质量 {power / 10}%";

    /// <summary>宣传包开播后的效果（不进首话观众的那部分），一句话。</summary>
    public static string PromoLasting(Data.PromoKindDef kind)
    {
        var parts = new List<string>();
        if (kind.Amplify > 0)
        {
            parts.Add($"播出中 {kind.ActiveWeeks} 周放大口碑（好番更红、烂番被骂得更多）");
        }

        if (kind.ChurnCut > 0)
        {
            parts.Add("留住一部分要弃番的人");
        }

        if (kind.Collab)
        {
            parts.Add("完结时按最高人气角色的星级多卖周边");
        }

        if (kind.Featured)
        {
            parts.Add("主推角色更受关注");
        }

        if (kind.Window == "afterEp1")
        {
            parts.Add("第 1 话好口碑提前传开，太差会反噬");
        }

        if (kind.Buzz >= 200)
        {
            parts.Add("话题大，有助于破圈");
        }

        return string.Join("；", parts);
    }

    public static string Channels(AnimeWork work) =>
        $"授权 {work.LicenseRevenue}万 · 配信 {work.StreamingRevenue}万 · BD/商品 {work.AftermarketRevenue}万";

    /// <summary>‰ → 「+12%」（保留一位小数时不足 1% 显示「+0.5%」）。</summary>
    public static string Pct(int permille) =>
        permille % 10 == 0 ? $"{permille / 10:+0;-0}%" : $"{(permille >= 0 ? "+" : "-")}{System.Math.Abs(permille) / 10}.{System.Math.Abs(permille) % 10}%";
}
