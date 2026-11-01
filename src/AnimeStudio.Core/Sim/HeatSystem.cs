using System;
using System.Collections.Generic;
using System.Linq;
using AnimeStudio.Core.Data;
using AnimeStudio.Core.Model;

namespace AnimeStudio.Core.Sim;

/// <summary>
/// 热度（v0.20，全程整数，不抽随机数）：多少人在看。公式见 HeatBalanceDef。
/// 期待只在开播那一刻变成观众；之后观众由口碑推动，期待作为参照（前 3 话的放大、完结的期待落差）。
/// 播出顺序：VoiceSystem → PopularitySystem → HeatSystem → EconomySystem（配信收入读本话观众）。
/// heat 段未启用（baseViewers ≤ 0）时什么都不做。
/// </summary>
public static class HeatSystem
{
    /// <summary>口碑曲线、声优名气曲线的 y 必须为正（数据校验），所以存的是 1000 + 实际值‰。</summary>
    public const int CurveOffset = 1000;

    /// <summary>开播前期待因子（不改状态，界面预估也用）。</summary>
    public static List<ScoreFactor> HypeFactors(GameState state, AnimeWork work)
    {
        HeatBalanceDef heat = state.Data.Balance.Heat;
        var factors = new List<ScoreFactor>();

        // 题材新鲜度：主题材全额，副题材减半。v0.27：读题材风向（没有业界时按 rare / saturated 标签）。
        Add(factors, ScoreFactorIds.Novelty, CompetitionSystem.Novelty(state, work.ElementIds, heat.NoveltyRare, heat.NoveltySaturated));

        // 声优名气：每名签约声优按名气凸曲线 × 演员定位权重（低名气 ≈ 0，只有大牌拉得动开播观众）。
        if (heat.VoiceFameCurve.Count >= 2)
        {
            foreach (CastMember member in work.Cast)
            {
                VoiceActorDef? va = member.VoiceActorId is null ? null : state.GetVoiceActor(member.VoiceActorId);
                if (va is null)
                {
                    continue;
                }

                int weight = CastRoles.Weight(member.Role) switch
                {
                    CastWeight.Lead => heat.VoiceLeadWeight,
                    CastWeight.Main => heat.VoiceMainWeight,
                    _ => heat.VoiceSupportWeight,
                };
                int value = (int)((long)(Capacity.Interpolate(heat.VoiceFameCurve, VoiceSystem.Fame(state, va)) - CurveOffset) * weight / 1000);
                Add(factors, ScoreFactorIds.VoiceFame, value, va.Name);
            }
        }

        // v0.21 IP 粉丝：前作动画粉丝回流、原作读者来看改编（不在声优、题材的凸曲线里，按人数折算）。
        Add(factors, ScoreFactorIds.IpFans, IpSystem.HypeFactor(state, work), state.GetIp(work.IpId)?.Name);

        // v0.23 宣传：PV、声优活动……带来的期待（衰减到开播；跳票扣）。「该有」质量随之变高（期待落差）。
        Add(factors, ScoreFactorIds.Promotion, PromotionSystem.HypeFactor(state, work));

        // v0.25 大制作：制作发表 + PV 让人知道「这部很有钱」（开播前按现在的计划算，开播后是当时的判定）。
        Add(factors, ScoreFactorIds.BigProduction, BudgetSystem.HypeFactor(state, work));

        // 同季竞品：竞品强（基准上浮）的季，观众被分走，期待低。v0.27：读本季同题材对手（CompetitionSystem）。
        Add(factors, ScoreFactorIds.Rival, -(int)((long)CompetitionSystem.Swing(state, work) * heat.RivalExpectScale / 1000));

        // v0.27.2：本年潮流 / 冷淡题材、潮流片类型、季初导视（没启用时不加）。
        FashionSystem.HypeFactors(state, work, factors);

        // v0.27.7 工作室名气：星数越高，观众越愿意来看「那家的新番」。
        Add(factors, ScoreFactorIds.StudioFame, (StudioRatingSystem.Stars(state) - 1) * heat.StudioFamePerStar);

        // v0.28：开播前的事件选择（原作方意见、委托方、追加宣传……）。
        Add(factors, ScoreFactorIds.Incident, work.IncidentHype);

        // v0.36：见效为「期待」的技法（倒叙、新房演出……）。
        Add(factors, ScoreFactorIds.Technique, SellingPointSystem.HypeFactor(state, work));
        return factors;
    }

    /// <summary>
    /// v0.27.7 老观众按工作室近作要求的「该有」质量（0 = 不要求）：星数够、有近作时，
    /// = 近 studioTrackWorks 部已评完的自家作品（不含本作）平均评价 × studioTrackPermille‰。
    /// </summary>
    public static int StudioTrack(GameState state, AnimeWork work)
    {
        HeatBalanceDef heat = state.Data.Balance.Heat;
        if (heat.StudioTrackWorks <= 0 || heat.StudioTrackPermille <= 0 || StudioRatingSystem.Stars(state) < heat.StudioTrackMinStars)
        {
            return 0;
        }

        var recent = state.Works.Where(w => w.Id != work.Id && w.Evaluated && w.Evaluation > 0)
            .OrderByDescending(w => w.AirStartWeekIndex).ThenByDescending(w => w.Id).Take(heat.StudioTrackWorks).ToList();
        return recent.Count == 0 ? 0 : (int)(recent.Sum(w => (long)w.Evaluation) / recent.Count * heat.StudioTrackPermille / 1000);
    }

    /// <summary>期待‰ = 1000 + 因子之和，钳制到 [expectMin, expectMax]。</summary>
    public static int Hype(HeatBalanceDef heat, List<ScoreFactor> factors)
    {
        long sum = 1000;
        foreach (ScoreFactor f in factors)
        {
            sum += f.Value;
        }

        return (int)Math.Max(heat.ExpectMin, Math.Min(heat.ExpectMax, sum));
    }

    /// <summary>预计首话观众（人，不改状态）。</summary>
    public static long PreviewPremiere(GameState state, AnimeWork work)
    {
        HeatBalanceDef heat = state.Data.Balance.Heat;
        if (!heat.Enabled)
        {
            return 0;
        }

        return work.Hype > 0 ? work.PremiereViewers : Premiere(state, work, HypeFactors(state, work), out _);
    }

    /// <summary>
    /// 首话观众（人）。原创 / 第一季：题材盘子 × 期待。
    /// v0.27 续作（同一 IP 里有已完结的前作、balance.ip.sequel 启用）：新观众 + 回流老观众（见 SequelAudienceDef），
    /// 两部分都乘「不含前作粉丝」的期待（宣传、声优、竞品照样起作用；前作粉丝改由回流那一项体现，不重复算）。
    /// </summary>
    public static long Premiere(GameState state, AnimeWork work, List<ScoreFactor> factors, out long returning)
    {
        HeatBalanceDef heat = state.Data.Balance.Heat;
        long reference = DemographicSystem.ReferenceViewers(state, work);
        returning = 0;
        SequelAudienceDef sequel = state.Data.Balance.Ip.Sequel;
        int sequelIndex = 0;
        AnimeWork? prequel = sequel.Enabled ? Prequel(state, work, out sequelIndex) : null;
        if (prequel is null)
        {
            return Math.Max(1, reference * Hype(heat, factors) / 1000);
        }

        int hype = Hype(heat, factors.FindAll(f => f.Id != ScoreFactorIds.IpFans));
        long newcomers = reference * hype / 1000 * sequel.Newcomer(sequelIndex) / 1000;
        // v0.27 第 6 批：回流的底数 = 前作的首话观众和最终观众取平均（前作追到最后的人 + 中途弃了、但还记得这部的人），
        // 不再只按上一季的最终观众——否则每季复利打折，C 档 IP 一季掉 20%，第 13 季开始亏（现实里续作大约保留八九成）。
        long audience = (prequel.PremiereViewers + prequel.Viewers) / 2;
        // v0.29：老观众只吃期待超出部分的 returnHypePermille‰（新观众照乘满期待：宣传、声优主要拉新人）。
        returning = audience * Capacity.Interpolate(sequel.ReturnCurve, prequel.Evaluation) / 1000 * sequel.ReturnHype(hype) / 1000;
        return Math.Max(1, newcomers + returning);
    }

    /// <summary>同一 IP 里比这部早、已经完结的最近一部（没有 = null）；sequelIndex = 这是第几部续作（1 = 第二季）。</summary>
    public static AnimeWork? Prequel(GameState state, AnimeWork work, out int sequelIndex)
    {
        AnimeWork? prequel = null;
        sequelIndex = 0;
        if (work.IpId <= 0)
        {
            return null;
        }

        foreach (AnimeWork w in state.Works)
        {
            if (w.Id != work.Id && w.IpId == work.IpId && w.Id < work.Id && w.Evaluated && w.Viewers > 0)
            {
                sequelIndex++;
                prequel = w;
            }
        }

        return prequel;
    }

    /// <summary>一话播出（正片或总集篇）：首次播出时定下期待与首话观众；记下本话观众，按口碑算出下一话观众。</summary>
    public static void OnEpisodeAired(GameState state, AnimeWork work, Episode episode)
    {
        HeatBalanceDef heat = state.Data.Balance.Heat;
        if (!heat.Enabled || episode.Viewers > 0)
        {
            return;
        }

        if (work.Hype <= 0)
        {
            BudgetSystem.JudgeAtPremiere(state, work); // v0.25：大制作在开播这一刻定下
            work.FashionPoolPermille = FashionSystem.PoolBonus(state, work.ElementIds); // v0.27.3：潮流盘子在开播这一刻定下
            work.HypeFactors.Clear();
            work.HypeFactors.AddRange(HypeFactors(state, work));
            work.Hype = Hype(heat, work.HypeFactors);
            PromotionSystem.FreezeAwareness(state, work); // v0.23：开播那一刻的知名度
            if (DemographicSystem.Enabled(state))
            {
                // v0.22：首话观众 = 题材 × 时段 × 年份的人群盘子（关系 / 调性还没显形）× 期待。
                work.PremierePool = DemographicSystem.PoolOf(state, work, revealed: false);
            }

            work.Viewers = Premiere(state, work, work.HypeFactors, out long returning); // v0.27：续作 = 新观众 + 回流
            work.ReturningViewers = returning;
            work.PremiereViewers = work.Viewers;
        }

        long viewers = Math.Max(1, work.Viewers);
        episode.Viewers = viewers;
        work.PeakViewers = Math.Max(work.PeakViewers, viewers);

        // v0.23.2：口碑传导链 —— 每个系统往 episode.WomFactors 里加带名字的因子（下一话观众 ±‰），
        // 乘法步骤记成「乘之后 − 乘之前」，所以 ViewerChange 永远 = 各条之和，界面直接列出来。
        List<ScoreFactor> factors = episode.WomFactors;
        factors.Clear();
        AddWom(factors, ScoreFactorIds.WomChurn, -heat.Churn);
        if (episode.EpisodeNo > 0 && episode.Quality.Count > 0)
        {
            int wom = heat.WordOfMouthCurve.Count >= 2 ? Capacity.Interpolate(heat.WordOfMouthCurve, episode.OverallQuality) - CurveOffset : 0;
            AddWom(factors, ScoreFactorIds.WomQuality, wom);
            if (episode.GodAnimation)
            {
                wom += heat.GodAnimationBuzz;
                AddWom(factors, ScoreFactorIds.WomGodAnimation, heat.GodAnimationBuzz);
            }

            if (episode.GodSong)
            {
                wom += heat.GodAnimationBuzz; // v0.39 神曲：话题同神作画
                AddWom(factors, ScoreFactorIds.WomGodSong, heat.GodAnimationBuzz);
            }

            int order = RegularOrder(work, episode);
            if (order <= heat.EarlyEpisodes)
            {
                // 三话定律：前几话观众决定弃不弃。期待高的番做砸了掉得更狠（冲名头来的人走得快），
                // 期待低的番做好了涨得更快（黑马口碑）。v0.27.3：续作按不含 IP 粉丝的期待算（老粉看的是比上一季如何）。
                int judged = SequelSystem.JudgedHype(state, work);
                wom = Step(factors, ScoreFactorIds.WomEarly, wom, (int)((long)wom * heat.EarlyMultiplier / 1000));
                if (wom < 0 && judged > 1000)
                {
                    wom = Step(factors, ScoreFactorIds.WomFame, wom, (int)((long)wom * judged / 1000));
                }
                else if (wom > 0 && judged < 1000)
                {
                    wom = Step(factors, ScoreFactorIds.WomDarkHorse, wom, (int)((long)wom * (2000 - judged) / 1000));
                }

                // v0.25：大制作做砸了骂得更狠（「预算都花哪了」）。
                wom = Step(factors, ScoreFactorIds.WomBigProduction, wom, BudgetSystem.Disappoint(state, work, wom));
            }

            // v0.27.5 观众挑不挑：做差了（口碑为负）时，流失 × 当前观众的加权质量敏感度（大众 / 海外下班看爽片，不太挑）。
            if (wom < 0)
            {
                wom = Step(factors, ScoreFactorIds.WomTolerance, wom, (int)((long)wom * DemographicSystem.QualitySensitivity(state, work) / 1000));
            }

            // v0.27.3 续作首话落差：第一话比上一季差，老观众失望弃番（一次）。
            if (order == 1)
            {
                int letdown = SequelSystem.PremiereLetdown(state, work, episode.OverallQuality);
                wom += letdown;
                AddWom(factors, ScoreFactorIds.WomSequelLetdown, letdown);
            }

            // v0.25：大制作播出中缩水（计划里的精良话跌破门槛）。
            int shrink = BudgetSystem.ShrinkWom(state, work, episode);
            wom += shrink;
            AddWom(factors, ScoreFactorIds.WomShrink, shrink);

            // v0.23：知名度（宣传做得多 → 好口碑没那么惊喜）× 口碑放大（宣传战役）。没有宣传时原样返回。
            wom = Step(factors, ScoreFactorIds.WomFame, wom, PromotionSystem.FameDamping(state, work, wom));
            wom = Step(factors, ScoreFactorIds.WomAmplify, wom, PromotionSystem.Amplify(state, work, episode, wom));
            if (episode.SpotlightPermille != 0)
            {
                wom = Step(factors, ScoreFactorIds.WomSpotlight, wom, (int)((long)wom * (1000 + episode.SpotlightPermille) / 1000)); // v0.39 关键话造势
            }
        }

        AddWom(factors, ScoreFactorIds.WomChurnCut, PromotionSystem.ChurnCut(state, work));

        // v0.22：关系 / 调性显形、突变、打码、内容对路（未启用受众时不加）。
        DemographicSystem.OnEpisodeAired(state, work, episode, factors);

        // v0.36：技法的人群偏好、见效·口碑、谜之光（没选技法时什么都不加）。
        SellingPointSystem.OnEpisodeAired(state, work, episode, factors);

        // v0.23：先行上映会、宣传定位判定、破圈（没有宣传计划时不加）。
        PromotionSystem.AfterAired(state, work, episode, factors);

        int raw = SumOf(factors);
        int change = Math.Max(heat.StepMin, Math.Min(heat.StepMax, raw));
        AddWom(factors, ScoreFactorIds.WomLimit, change - raw);
        long cap = DemographicSystem.CapReference(state, work) * heat.SoftCap / 1000;
        if (change > 0)
        {
            // S 曲线：越接近软上限涨得越慢。
            change = Step(factors, ScoreFactorIds.WomSaturation, change, (int)(change * Math.Max(0, cap - viewers) / Math.Max(1, cap)));
        }

        episode.ViewerChange = change;
        work.Viewers = Math.Max(1, viewers + viewers * change / 1000);
    }

    /// <summary>口碑因子之和（= ViewerChange）。</summary>
    public static int SumOf(List<ScoreFactor> factors)
    {
        int sum = 0;
        foreach (ScoreFactor f in factors)
        {
            sum += f.Value;
        }

        return sum;
    }

    /// <summary>加一条口碑因子（0 不加；同 Id 已有则合并）。</summary>
    public static void AddWom(List<ScoreFactor> into, string id, int value)
    {
        if (value == 0)
        {
            return;
        }

        ScoreFactor? same = into.Find(f => f.Id == id);
        if (same is not null)
        {
            same.Value += value;
            if (same.Value == 0)
            {
                into.Remove(same);
            }

            return;
        }

        into.Add(new ScoreFactor { Id = id, Layer = ScoreLayers.Wom, Value = value });
    }

    /// <summary>乘法步骤：记下差值，返回新值。</summary>
    private static int Step(List<ScoreFactor> into, string id, int before, int after)
    {
        AddWom(into, id, after - before);
        return after;
    }

    /// <summary>
    /// 期待落差（作品整体修正层的因子‰）：rating = 作品因子作用前的评价。
    /// 期待 &gt; 1000‰ 且做得比「该有」差 → 扣（期待越高骂得越狠）；期待 ≤ 1000‰ 且做得比「该有」好 → 小加（黑马）。
    /// </summary>
    public static int ExpectationGap(HeatBalanceDef heat, int hype, int rating) => ExpectationGap(heat, hype, rating, 0);

    /// <summary>track = 老观众按工作室近作要求的质量（StudioTrack，0 = 不要求）：「该有」质量取两者较高；有近作要求时就算期待不高也会失望。</summary>
    public static int ExpectationGap(HeatBalanceDef heat, int hype, int rating, int track)
    {
        if (!heat.Enabled || hype <= 0)
        {
            return 0;
        }

        int expected = Math.Min(heat.ExpectedQualityMax, Math.Max(track, heat.ExpectedQualityBase + (int)((long)(hype - 1000) * heat.ExpectedQualityPerHype / 1000)));
        int diff = rating - expected;
        int value = 0;
        if (diff < 0 && (hype > 1000 || track > 0))
        {
            value = diff * heat.DisappointPerPoint;
        }
        else if (diff > 0 && hype <= 1000 && track <= 0)
        {
            value = diff * heat.DarkHorsePerPoint;
        }

        return Math.Max(-heat.GapMax, Math.Min(heat.GapMax, value));
    }

    /// <summary>完结：核心粉丝 = 最终观众 × coreFanCurve(评价)‰。</summary>
    public static void SettleCoreFans(GameState state, AnimeWork work)
    {
        HeatBalanceDef heat = state.Data.Balance.Heat;
        if (!heat.Enabled)
        {
            return;
        }

        int rate = heat.CoreFanCurve.Count >= 2 ? Capacity.Interpolate(heat.CoreFanCurve, work.Evaluation) : 0;
        work.CoreFans = work.Viewers * rate / 1000 * SequelSystem.SteadyCoreFans(state, work) / 1000; // v0.27.3：续作平稳落地，老粉更铁
        // v0.37：终话的专属卡、烂尾、抄袭被扒 —— 钱已经花出去了，伤的是 BD / 周边和续作的老粉。
        int mechanism = MechanismSystem.CoreFanPermille(state, work);
        work.CoreFans = mechanism == 0 ? work.CoreFans : work.CoreFans * (1000 + mechanism) / 1000;
    }

    /// <summary>这一话是第几个播出的正片（总集篇不算）。</summary>
    private static int RegularOrder(AnimeWork work, Episode episode)
    {
        int order = 0;
        foreach (Episode e in work.Episodes)
        {
            if (e.EpisodeNo > 0 && e.AirSlot <= episode.AirSlot)
            {
                order++;
            }
        }

        return order;
    }

    private static void Add(List<ScoreFactor> into, string id, int value, string? arg = null)
    {
        if (value != 0)
        {
            into.Add(new ScoreFactor { Id = id, Layer = ScoreLayers.Hype, Value = value, Arg = arg });
        }
    }
}
