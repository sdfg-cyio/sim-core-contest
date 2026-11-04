using System;
using System.Collections.Generic;
using AnimeStudio.Core.Data;
using AnimeStudio.Core.Model;

namespace AnimeStudio.Core.Sim;

/// <summary>
/// 工作室评级（v0.27，全程整数，不抽随机数）。参数见 StudioRatingDef。
///
/// 1★ 十八线 → 5★ 顶级（6★ 全球瞩目只显示，等海外市场）。阶梯式、只升不降：
///   每一档一根进度条，作品完结（评价）、承包守约 / 对赌达成、自家 IP 评级、制作班外单做得好都往条里加点；
///   条满升一星，超出的只带 carryPermille‰ 进下一根条；每档至少待 minWeeksPerStar 周（条满了就等，够了自动升）。
///   烂作品、违约不扣进度（违约扣的是外单信誉，影响以后的委托）。
/// 所有「名气门槛」（人才市场档、委托档次）都看它：TalentSystem.Reputation = 星数 − 1。
/// </summary>
public static class StudioRatingSystem
{
    public static bool Enabled(GameState state) => state.Data.Balance.StudioRating.Enabled;

    public static int Stars(GameState state) => Math.Max(1, state.StudioStars);

    /// <summary>星的名字（1★ 起）。</summary>
    public static string Name(GameState state, int stars)
    {
        List<string> names = state.Data.Balance.StudioRating.Names;
        return stars >= 1 && stars <= names.Count ? names[stars - 1] : $"{stars}★";
    }

    public static string Name(GameState state) => Name(state, Stars(state));

    /// <summary>当前这根进度条的长度（已到最高星 = 0）。</summary>
    public static int Bar(GameState state)
    {
        StudioRatingDef def = state.Data.Balance.StudioRating;
        int stars = Stars(state);
        return stars >= def.MaxStars ? 0 : def.Bars[stars - 1];
    }

    /// <summary>开局：按开局类型给星数（standard / mid / tiny / minimum / rich）。</summary>
    public static void SetStart(GameState state, string startType)
    {
        StudioRatingDef def = state.Data.Balance.StudioRating;
        if (!def.Enabled)
        {
            return;
        }

        state.StudioStars = Math.Max(1, Math.Min(def.MaxStars, def.StartStars.TryGetValue(startType, out int s) ? s : 1));
        state.StarProgress = 0;
        state.StarSinceWeek = state.WeekIndex;
    }

    /// <summary>旧存档（v22 及以前没有星数）：按旧名气公式换算（名气 0～4 → 1～5★），进度从 0 开始。</summary>
    public static void EnsureInitialized(GameState state)
    {
        StudioRatingDef def = state.Data.Balance.StudioRating;
        if (!def.Enabled || state.StudioStars > 0)
        {
            return;
        }

        state.StudioStars = Math.Max(1, Math.Min(def.MaxStars, TalentSystem.LegacyReputation(state) + 1));
        state.StarProgress = 0;
        state.StarSinceWeek = state.WeekIndex;
    }

    /// <summary>加进度（≤ 0 忽略），记一条日志，能升就升。</summary>
    public static void Gain(GameState state, int points, string source)
    {
        StudioRatingDef def = state.Data.Balance.StudioRating;
        if (!def.Enabled || points <= 0)
        {
            return;
        }

        EnsureInitialized(state);
        if (Stars(state) < def.MaxStars)
        {
            state.StarProgress += points;
        }

        state.StarLog.Add(new StarGain { Week = state.WeekIndex, Source = source, Points = points });
        while (state.StarLog.Count > Math.Max(1, def.LogSize))
        {
            state.StarLog.RemoveAt(0);
        }

        TryPromote(state);
    }

    /// <summary>每周（AdvanceWeek 开头）：条满了、但当时还没待够周数的，够了就升。</summary>
    public static void RunWeek(GameState state)
    {
        if (Enabled(state))
        {
            EnsureInitialized(state);
            TryPromote(state);
        }
    }

    /// <summary>升一星（一次最多一星）：超出的只带 carryPermille‰ 进下一根条。</summary>
    private static void TryPromote(GameState state)
    {
        StudioRatingDef def = state.Data.Balance.StudioRating;
        int bar = Bar(state);
        if (bar <= 0 || state.StarProgress < bar || state.WeekIndex - state.StarSinceWeek < def.MinWeeksPerStar)
        {
            return;
        }

        int over = state.StarProgress - bar;
        state.StudioStars++;
        state.StarSinceWeek = state.WeekIndex;
        int next = Bar(state);
        state.StarProgress = next <= 0 ? 0 : Math.Min(next - 1, (int)((long)over * def.CarryPermille / 1000));
        state.PendingEvents.Add(new StudioStarEvent(state.WeekIndex, state.StudioStars, Name(state)));
        ChronicleSystem.RecordStudio(state, ChronicleTypes.StarUp, state.StudioStars); // v0.44 大事记
    }

    /// <summary>作品完结（CommissionSystem / IpSystem 之后）：评价点数（承包打折）+ 自家 IP 评级点数。</summary>
    public static void OnWorkEvaluated(GameState state, AnimeWork work)
    {
        StudioRatingDef def = state.Data.Balance.StudioRating;
        if (!def.Enabled)
        {
            return;
        }

        int points = def.EvaluationPoints.Count == 0 ? 0 : Capacity.Interpolate(def.EvaluationPoints, work.Evaluation);
        if (work.Commission is not null)
        {
            points = points * def.CommissionedPermille / 1000;
        }

        Gain(state, points, $"《{work.Title}》完结（评价 {work.Evaluation}{(work.Commission is not null ? "，承包" : string.Empty)}）");

        IpRecord? ip = state.GetIp(work.IpId);
        if (ip is not null && !ip.ClientOwned && def.IpRatingPoints.Count > 0)
        {
            int rating = IpSystem.Rating(state.Data.Balance, ip.TotalFans);
            Gain(state, def.IpRatingPoints[Math.Min(rating, def.IpRatingPoints.Count - 1)], $"自家 IP《{ip.Name}》（{rating} 星）");
        }
    }

    /// <summary>承包结项守约（CommissionSystem 调用）：守约点数 + 每条达成的对赌。</summary>
    public static void OnCommissionKept(GameState state, AnimeWork work, int kpiMet)
    {
        StudioRatingDef def = state.Data.Balance.StudioRating;
        Gain(state, def.KeptPoints + kpiMet * def.KpiPoints, $"《{work.Title}》守约结项{(kpiMet > 0 ? $"（对赌达成 {kpiMet} 条）" : string.Empty)}");
    }

    /// <summary>本社作品拿下季霸权（FashionSystem 调用，v0.27.9）：hegemonPoints，承包作品打折。</summary>
    public static int OnHegemon(GameState state, AnimeWork work, string seasonName)
    {
        StudioRatingDef def = state.Data.Balance.StudioRating;
        int points = work.Commission is null ? def.HegemonPoints : def.HegemonPoints * def.CommissionedPermille / 1000;
        string note = work.Commission is null ? string.Empty : $"（承包作品 × {def.CommissionedPermille / 10}%）";
        Gain(state, points, $"{seasonName}季霸权《{work.Title}》{note}");
        return points;
    }

    /// <summary>季度榜上榜（v0.27.10）：第 rank 名按 chartPoints 加点，承包作品打折。返回加了多少点。</summary>
    public static int OnChart(GameState state, AnimeWork work, int rank, string seasonName)
    {
        StudioRatingDef def = state.Data.Balance.StudioRating;
        int points = rank >= 1 && rank <= def.ChartPoints.Count ? def.ChartPoints[rank - 1] : 0;
        points = work.Evaluation < def.ChartMinEvaluation ? 0 : points; // v0.27.11：评价太低不算业界认可
        int permille = ChartEvaluationPermille(def, work.Evaluation);
        points = points * permille / 1000; // v0.27.13：评价越高，上榜加的名气越多
        points = work.Commission is null ? points : points * def.CommissionedPermille / 1000;
        if (points > 0)
        {
            // v0.27.14：日志写明按评价打了几成（升星要靠评价，玩家从这里就能看出来）。
            // v0.27.14：用百分比（成数截断会把 950‰ 写成 9 成）；承包打折也写出来。
            var parts = new List<string>();
            if (permille < 1000)
            {
                parts.Add($"评价 {work.Evaluation}，按评价拿 {permille / 10}%");
            }

            if (work.Commission is not null)
            {
                parts.Add($"承包作品 × {def.CommissionedPermille / 10}%");
            }

            string note = parts.Count > 0 ? $"（{string.Join("；", parts)}）" : string.Empty;
            Gain(state, points, $"{seasonName}季度榜第 {rank} 名《{work.Title}》{note}");
        }

        return points;
    }

    /// <summary>季度榜点数按评价拿几成‰（chartEvaluationCurve；没配 = 1000）。界面说明也用。</summary>
    public static int ChartEvaluationPermille(StudioRatingDef def, int evaluation) =>
        def.ChartEvaluationCurve.Count >= 2 ? Capacity.Interpolate(def.ChartEvaluationCurve, evaluation) : 1000;

    /// <summary>制作班外单做得好（TalentSystem 调用）。</summary>
    public static void OnContractGood(GameState state, string client) =>
        Gain(state, state.Data.Balance.StudioRating.ContractPoints, $"外单「{client}」做得好");
}
