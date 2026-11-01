using System;
using System.Collections.Generic;
using AnimeStudio.Core.Data;
using AnimeStudio.Core.Model;

namespace AnimeStudio.Core.Sim;

/// <summary>
/// 宣传（v0.23，全程整数，不抽随机数；成功度波动在 DepartmentSystem.Power 里抽一次 PipelineRng，与其他工程包相同）。
/// 公式见 PromotionBalanceDef。宣传包走部门工程包框架（PackageDef.Promo），完成时 OnPackageCompleted 记一条 PromoRecord。
/// 挂载点：
///   开播前期待：HypeFactor（hype 层因子 promotion）；
///   首话盘子：AwarenessMultiplier（DemographicSystem.GroupPool 乘上）；
///   播出中：ShapeWordOfMouth（黑马 + 口碑放大）、ChurnCut、AfterAired（定位判定、先行上映会、破圈）；
///   完结：OnWorkEvaluated（联名收入，v0.39 起 core 没有联名包，留给 mod）、TailMultiplier（宣传战役 / 广播还开着时延长配信长尾）。
/// promotion 段未启用、作品没有宣传计划时，全部返回中性值（与 v0.22.1 完全一致）。
/// </summary>
public static class PromotionSystem
{
    public static bool Enabled(GameState state) => state.Data.Balance.Promotion.Enabled && DemographicSystem.Enabled(state);

    public static PromotionPlan PlanOf(AnimeWork work) => work.Promotion ??= new PromotionPlan();

    public static PromoKindDef? KindOf(GameState state, PackageDef package) =>
        package.Promo.Length > 0 && state.Data.Balance.Promotion.Kinds.TryGetValue(package.Promo, out PromoKindDef? kind) ? kind : null;

    public static bool Aired(AnimeWork work) => work.Hype > 0;

    /// <summary>
    /// 立项即公告（v0.23.1，CreateWorkCommand / 续作 / 批量改编调用）：按 IP 评级（前作粉丝、原作读者）给一条 announce 记录。
    /// 没人认识的 IP 不建记录（= 不宣传）。
    /// </summary>
    public static void Announce(GameState state, AnimeWork work)
    {
        if (!Enabled(state) || !state.Data.Balance.Promotion.Kinds.TryGetValue("announce", out PromoKindDef? kind))
        {
            return;
        }

        PromotionBalanceDef promo = state.Data.Balance.Promotion;
        IpRecord? ip = state.GetIp(work.IpId);
        int rating = ip is null ? 0 : IpSystem.Rating(state.Data.Balance, ip.TotalFans);
        int power = Math.Min(promo.AnnounceMax, rating * promo.AnnouncePerRating);
        if (power <= 0)
        {
            return;
        }

        PromotionPlan plan = PlanOf(work);
        plan.Records.RemoveAll(r => r.Kind == "announce");
        var record = new PromoRecord { Kind = "announce", PackageId = string.Empty, Week = state.WeekIndex, Power = power, Hype = kind.Hype * power / 1000, Buzz = kind.Buzz * power / 1000 };
        foreach (KeyValuePair<string, int> pair in kind.Reach)
        {
            record.Reach[pair.Key] = Math.Min(promo.MaxReach, pair.Value * power / 1000);
        }

        plan.Records.Add(record);
    }

    // ---- 下单 ----

    /// <summary>宣传包的额外下单条件（DepartmentSystem.Validate 调用）。通过返回 null。</summary>
    public static string? Validate(GameState state, PackageDef package, AnimeWork work)
    {
        PromotionBalanceDef promo = state.Data.Balance.Promotion;
        PromoKindDef? kind = KindOf(state, package);
        if (kind is null)
        {
            return null;
        }

        if (!Enabled(state))
        {
            return "宣传没有启用。";
        }

        if (kind.NeedsVoice && !work.Cast.Exists(m => m.VoiceActorId is not null))
        {
            return "还没签声优，办不了声优活动。";
        }

        bool aired = Aired(work);
        int month = GameClock.GetDate(state.WeekIndex, state.StartYear).Month;
        switch (kind.Window)
        {
            case "preAir" when aired:
                return $"{package.Name}要在开播前做。";
            case "convention" when aired || !promo.ConventionMonths.Contains(month):
                return $"{package.Name}只能在展会月（{string.Join(" / ", promo.ConventionMonths)} 月）、开播前做。";
            case "tvWindow" when aired || work.AirStartWeekIndex - state.WeekIndex > promo.TvAdWindow:
                return $"电视广告只能在开播前 {promo.TvAdWindow} 周内投放。";
            case "afterEp1":
            {
                Episode? first = FirstRegular(work);
                if (aired || first is null || !first.QualitySettled)
                {
                    return "先行上映会要在第 1 话交片后、开播前办。";
                }

                break;
            }
        }

        return null;
    }

    // ---- 完成 ----

    /// <summary>
    /// 宣传包做完（DepartmentSystem.Complete 调用）：按成功度、缩放、目标人群、重复递减记一条宣传记录。
    /// v0.39 关键话造势（kind.spotlight）：选中的话（还没播的）口碑 × (1 + spotlight × 成功度)。
    /// </summary>
    public static void OnPackageCompleted(GameState state, AnimeWork work, PackageDef package, int power, IReadOnlyList<int>? episodeIds = null)
    {
        PromoKindDef? kind = KindOf(state, package);
        if (kind is null || !Enabled(state))
        {
            return;
        }

        PromotionBalanceDef promo = state.Data.Balance.Promotion;
        PromotionPlan plan = PlanOf(work);
        plan.Records.Add(BuildRecord(state, work, package, kind, plan, power, state.WeekIndex));
        if (kind.Spotlight > 0 && episodeIds is not null)
        {
            foreach (Episode ep in work.Episodes)
            {
                if (ep.DeliveryStatus != DeliveryStatus.Aired && IndexOf(episodeIds, ep.EpisodeId) >= 0)
                {
                    ep.SpotlightPermille += kind.Spotlight * power / 1000;
                }
            }
        }

        if (kind.Featured && plan.FeaturedCharacterId > 0 && state.GetCharacter(plan.FeaturedCharacterId) is Character featured)
        {
            featured.Attention += promo.FeaturedAttention * power / 1000;
        }

        if (kind.Window == "afterEp1")
        {
            int scale = Scale(state, work, kind, plan);
            plan.PreviewWom = scale > 0 ? promo.PreviewWom * scale / 1000 : scale < 0 ? -promo.PreviewWom : 0;
        }
    }

    /// <summary>按成功度、缩放、目标人群、重复递减算一条宣传记录（不改状态；下单前的预估也用）。</summary>
    private static PromoRecord BuildRecord(GameState state, AnimeWork work, PackageDef package, PromoKindDef kind, PromotionPlan plan, int power, int week)
    {
        PromotionBalanceDef promo = state.Data.Balance.Promotion;
        int scale = Scale(state, work, kind, plan);
        int repeat = 1000;
        foreach (PromoRecord r in plan.Records)
        {
            if (r.Kind == package.Promo)
            {
                repeat = repeat * promo.RepeatFactor / 1000;
            }
        }

        long factor = (long)power * Math.Abs(scale) / 1000 * repeat / 1000; // 成功度 × 缩放 × 重复（‰）
        var record = new PromoRecord
        {
            Kind = package.Promo,
            PackageId = package.Id,
            Week = week,
            Power = power,
            Hype = (int)(kind.Hype * factor / 1000) * Math.Sign(scale == 0 ? 1 : scale),
            Buzz = (int)(kind.Buzz * factor / 1000),
            Amplify = (int)(kind.Amplify * factor / 1000),
            ChurnCut = (int)(kind.ChurnCut * factor / 1000),
            ActiveUntil = kind.ActiveWeeks > 0 ? week + kind.ActiveWeeks : 0,
        };

        foreach (KeyValuePair<string, int> pair in kind.Reach)
        {
            int target = plan.TargetGroups.Count == 0 ? 1000 : plan.TargetGroups.Contains(pair.Key) ? promo.TargetBoost : promo.OtherFactor;
            long reach = pair.Value * factor / 1000 * target / 1000;
            if (scale < 0)
            {
                reach = 0; // 先行上映会口碑差：没人被拉进来，只掉期待
            }

            record.Reach[pair.Key] = (int)Math.Min(promo.MaxReach, reach);
        }

        return record;
    }

    // ---- 对玩家的解释（v0.23.2，不改状态） ----

    /// <summary>
    /// 宣传带来的首话观众（人，可为负：宣传定位骗错人、跳票）= 首话观众 − 「完全不宣传」时的首话观众。
    /// 不宣传 = 没有任何宣传记录（含大 IP 立项自带的公告）：盘子不乘知名度、期待里没有宣传因子。
    /// </summary>
    public static long PromotionViewers(GameState state, AnimeWork work)
    {
        if (!Enabled(state) || work.Promotion is null || work.Promotion.Records.Count == 0)
        {
            return 0;
        }

        HeatBalanceDef heat = state.Data.Balance.Heat;
        long actual = HeatSystem.PreviewPremiere(state, work);
        List<ScoreFactor> factors = work.Hype > 0 ? work.HypeFactors : HeatSystem.HypeFactors(state, work);
        int hypeWithout = HeatSystem.Hype(heat, factors.FindAll(f => f.Id != ScoreFactorIds.Promotion));
        long poolWithout = Without(work, () => DemographicSystem.PoolOf(state, work, revealed: false));
        return actual - Math.Max(1, poolWithout * hypeWithout / 1000);
    }

    /// <summary>宣传包做完后的预计效果（下单前看）：首话观众 +人、期待 +‰。已开播的作品两项都是 0（只剩放大口碑等持续效果）。</summary>
    public readonly struct PackagePreview
    {
        public PackagePreview(long viewers, int hype)
        {
            Viewers = viewers;
            Hype = hype;
        }

        public long Viewers { get; }

        public int Hype { get; }
    }

    /// <summary>
    /// 预估一个宣传包（不改状态）：按「现在这批空闲成员、不抽波动」的成功度，在 包工期 周后做完，
    /// 比较加这一条记录前后的预计首话观众与期待。
    /// </summary>
    public static PackagePreview Preview(GameState state, AnimeWork work, PackageDef package, int power)
    {
        PromoKindDef? kind = KindOf(state, package);
        if (kind is null || !Enabled(state) || Aired(work))
        {
            return default;
        }

        HeatBalanceDef heat = state.Data.Balance.Heat;
        PromotionPlan? original = work.Promotion;
        PromotionPlan plan = original ?? new PromotionPlan();
        long viewersBefore = HeatSystem.PreviewPremiere(state, work);
        int hypeBefore = HeatSystem.Hype(heat, HeatSystem.HypeFactors(state, work));
        PromoRecord record = BuildRecord(state, work, package, kind, plan, power, state.WeekIndex + package.Weeks);
        work.Promotion = plan;
        plan.Records.Add(record);
        try
        {
            long viewers = HeatSystem.PreviewPremiere(state, work);
            int hype = HeatSystem.Hype(heat, HeatSystem.HypeFactors(state, work));
            return new PackagePreview(viewers - viewersBefore, hype - hypeBefore);
        }
        finally
        {
            plan.Records.Remove(record);
            work.Promotion = original;
        }
    }

    /// <summary>临时去掉宣传计划算一个值（算完放回）。</summary>
    private static T Without<T>(AnimeWork work, Func<T> compute)
    {
        PromotionPlan? plan = work.Promotion;
        work.Promotion = null;
        try
        {
            return compute();
        }
        finally
        {
            work.Promotion = plan;
        }
    }

    /// <summary>效果缩放‰（可为负：先行上映会第 1 话太差）。</summary>
    private static int Scale(GameState state, AnimeWork work, PromoKindDef kind, PromotionPlan plan)
    {
        PromotionBalanceDef promo = state.Data.Balance.Promotion;
        switch (kind.Scale)
        {
            case "voice":
            {
                int fame = 0;
                foreach (CastMember m in work.Cast)
                {
                    VoiceActorDef? va = m.VoiceActorId is null ? null : state.GetVoiceActor(m.VoiceActorId);
                    fame = va is null ? fame : Math.Max(fame, VoiceSystem.Fame(state, va));
                }

                return 300 + fame * 1200 / 1000; // 无名 0.3 ～ 顶流 1.5
            }

            case "reputation":
            {
                IpRecord? ip = state.GetIp(work.IpId);
                int rating = ip is null ? 0 : IpSystem.Rating(state.Data.Balance, ip.TotalFans);
                return Math.Min(1500, 200 + DemographicSystem.BestEvaluation(state) * 10 + rating * 150);
            }

            case "slot":
                return DemographicSystem.SlotOf(state, work)?.TvAdEffect ?? 1000;

            case "preview":
            {
                Episode? first = FirstRegular(work);
                int q = first?.OverallQuality ?? 0;
                if (q >= promo.PreviewGood)
                {
                    return 500 + (q - promo.PreviewGood) * 20;
                }

                return q < promo.PreviewBad ? -1000 : 0;
            }

            default:
                return 1000;
        }
    }

    // ---- 开播前：期待与知名度 ----

    /// <summary>期待因子 promotion‰（开播前现算，含衰减与跳票）。</summary>
    public static int HypeFactor(GameState state, AnimeWork work)
    {
        if (!Enabled(state) || work.Promotion is null)
        {
            return 0;
        }

        PromotionBalanceDef promo = state.Data.Balance.Promotion;
        int premiere = PremiereWeek(state, work);
        long sum = 0;
        foreach (PromoRecord r in work.Promotion.Records)
        {
            if (r.Week > premiere)
            {
                continue; // 播出中做的宣传不改开播前期待
            }

            sum += (long)r.Hype * Decay(promo, r, premiere) / 1000;
        }

        sum -= (long)work.Promotion.Delays * promo.DelayPenalty;
        return (int)Math.Max(-500, Math.Min(5000, sum));
    }

    /// <summary>某人群的知名度‰：开播后读记下的值；开播前按记录现算。</summary>
    public static int Awareness(GameState state, AnimeWork work, string groupId)
    {
        PromotionBalanceDef promo = state.Data.Balance.Promotion;
        if (work.Promotion is null)
        {
            return promo.BaseAwareness;
        }

        if (work.Promotion.Awareness.TryGetValue(groupId, out int frozen))
        {
            return frozen;
        }

        int premiere = PremiereWeek(state, work);
        long unaware = 1000 - promo.BaseAwareness;
        foreach (PromoRecord r in work.Promotion.Records)
        {
            if (r.Week <= premiere && r.Reach.TryGetValue(groupId, out int reach))
            {
                long effective = (long)reach * Decay(promo, r, premiere) / 1000;
                unaware = unaware * (1000 - effective) / 1000;
            }
        }

        return (int)(1000 - unaware);
    }

    /// <summary>盘子乘数‰ = 知名度 ÷ 基础知名度（不宣传 = 1000）。</summary>
    public static int AwarenessMultiplier(GameState state, AnimeWork work, string groupId)
    {
        if (!Enabled(state) || work.Promotion is null)
        {
            return 1000;
        }

        int base0 = Math.Max(1, state.Data.Balance.Promotion.BaseAwareness);
        return Awareness(state, work, groupId) * 1000 / base0;
    }

    /// <summary>开播时（HeatSystem 定首话观众之前）：把各人群知名度固定下来。</summary>
    public static void FreezeAwareness(GameState state, AnimeWork work)
    {
        if (!Enabled(state) || work.Promotion is null || work.Promotion.Awareness.Count > 0)
        {
            return;
        }

        var frozen = new Dictionary<string, int>();
        foreach (AudienceGroupDef g in state.Data.Balance.Audience.Groups)
        {
            frozen[g.Id] = Awareness(state, work, g.Id);
        }

        work.Promotion.Awareness = frozen;
    }

    private static int Decay(PromotionBalanceDef promo, PromoRecord r, int premiere)
    {
        int weeks = Math.Max(0, premiere - r.Week);
        int perWeek = r.Kind == "announce" ? promo.AnnounceDecay : promo.WeeklyDecay;
        return Math.Max(0, 1000 - weeks * perWeek);
    }

    private static int PremiereWeek(GameState state, AnimeWork work)
    {
        int first = int.MaxValue;
        foreach (Episode e in work.Episodes)
        {
            if (e.BroadcastWeekIndex > 0)
            {
                first = Math.Min(first, e.BroadcastWeekIndex);
            }
        }

        return first == int.MaxValue ? state.WeekIndex : first;
    }

    // ---- 播出中 ----

    /// <summary>
    /// 这一话口碑（本话质量带来的变化‰，流失之前）的知名度修正：好口碑 × (没听说过的人 ÷ 不宣传时没听说过的人)，
    /// 夹在 [darkHorseMin, darkHorseMax]。宣传做得越多，好口碑越不「惊喜」（v0.23.2 起和期待放大合成「名气」一条显示）。
    /// </summary>
    public static int FameDamping(GameState state, AnimeWork work, int wom)
    {
        if (!Enabled(state) || wom <= 0)
        {
            return wom;
        }

        PromotionBalanceDef promo = state.Data.Balance.Promotion;
        long unawareBase = 1000 - promo.BaseAwareness;
        long unaware = 1000 - AverageAwareness(state, work);
        int darkHorse = (int)Math.Max(promo.DarkHorseMin, Math.Min(promo.DarkHorseMax, unaware * 1000 / Math.Max(1, unawareBase)));
        return (int)((long)wom * darkHorse / 1000);
    }

    /// <summary>口碑放大（宣传战役 / 广播：好番更好、烂番更烂；神作画、神曲回加倍）。返回放大后的口碑‰。</summary>
    public static int Amplify(GameState state, AnimeWork work, Episode episode, int wom)
    {
        if (!Enabled(state))
        {
            return wom;
        }

        PromotionBalanceDef promo = state.Data.Balance.Promotion;
        int amplify = ActiveSum(state, work, r => r.Amplify, promo.AmplifyMax);
        if (episode.GodAnimation || episode.GodSong)
        {
            amplify = amplify * promo.SpecialBuzz / 1000;
        }

        return (int)((long)wom * (1000 + amplify) / 1000);
    }

    /// <summary>这一话的流失减少（‰ 点）。</summary>
    public static int ChurnCut(GameState state, AnimeWork work) =>
        Enabled(state) ? ActiveSum(state, work, r => r.ChurnCut, state.Data.Balance.Promotion.ChurnCutMax) : 0;

    /// <summary>
    /// 一话播出、受众更新之后（HeatSystem 调用）：先行上映会（首话一次）、宣传定位判定（第 judgeEpisode 话一次）、破圈。
    /// 下一话的口碑修正加进 factors（wom-preview / wom-judgement）。
    /// </summary>
    public static void AfterAired(GameState state, AnimeWork work, Episode episode, List<ScoreFactor> factors)
    {
        if (!Enabled(state) || episode.EpisodeNo <= 0)
        {
            return;
        }

        PromotionBalanceDef promo = state.Data.Balance.Promotion;
        if (work.Promotion is null)
        {
            // 没做任何宣传的番也能靠质量慢慢破圈（孤独摇滚模式）：真的开始破圈时才建计划。
            if (episode.OverallQuality < promo.BreakoutQuality)
            {
                return;
            }

            work.Promotion = new PromotionPlan { Judgement = PromoJudgements.None };
        }

        PromotionPlan plan = work.Promotion;
        int wom = 0;
        int aired = AiredRegular(work);
        if (aired == 1 && plan.PreviewWom != 0)
        {
            HeatSystem.AddWom(factors, ScoreFactorIds.WomPreview, plan.PreviewWom);
        }

        // 宣传定位判定：真实的关系 / 调性显形（第 judgeEpisode 话，关系回一般已经播了），和宣传的一比。
        // 两个盘子都不算破圈，只比「宣传说的内容」和「真实内容」各自吸引多少人。
        bool claimed = plan.ClaimRelation.Length > 0 || plan.ClaimMood.Length > 0;
        if (plan.Judgement.Length == 0 && (aired >= promo.JudgeEpisode || aired >= RegularCount(work)))
        {
            if (!claimed)
            {
                plan.Judgement = PromoJudgements.None;
            }
            else
            {
                long claimPool = Math.Max(1, DemographicSystem.PoolOf(state, work, revealed: true, withBreakout: false));
                bool relationOk = plan.ClaimRelation.Length == 0 || plan.ClaimRelation == work.Relation;
                bool moodOk = plan.ClaimMood.Length == 0 || TopMoods(state, work, 2).Contains(plan.ClaimMood);
                plan.ClaimPool = claimPool;
                plan.Judgement = PromoJudgements.Match; // 先置上，PoolOf 才按真实内容算
                long actual = DemographicSystem.PoolOf(state, work, revealed: true, withBreakout: false);
                if (relationOk && moodOk)
                {
                    wom += promo.MatchWom;
                }
                else if (actual * 1000 >= claimPool * promo.DeceiveKeep)
                {
                    plan.Judgement = PromoJudgements.DeceivedGood;
                    wom += promo.DeceiveGoodWom;
                }
                else
                {
                    plan.Judgement = PromoJudgements.DeceivedBad;
                    wom -= promo.DeceiveBadWom;
                }

                work.Pool = DemographicSystem.PoolOf(state, work, revealed: true);
            }
        }

        // 破圈：质量过硬 + 话题（宣传 buzz + 观众规模）。观众规模的话题只按「超出开播盘子」的部分算——
        // 圈内看满了还在涨，才说明路人在进来。
        long beyond = Math.Max(0, work.Viewers - work.PremierePool);
        int buzz = ActiveBuzz(state, work) + (int)(beyond / 100_000 * promo.BreakoutPerViewers);
        if (episode.OverallQuality >= promo.BreakoutQuality)
        {
            plan.Breakout += (episode.OverallQuality - promo.BreakoutQuality) * promo.BreakoutPerPoint + buzz * promo.BreakoutPerBuzz / 1000;
        }
        else
        {
            plan.Breakout -= promo.BreakoutDecay;
        }

        plan.Breakout = Math.Max(0, Math.Min(1000, plan.Breakout));
        HeatSystem.AddWom(factors, ScoreFactorIds.WomJudgement, wom);
    }

    /// <summary>破圈后某人群的覆盖‰ 与吸引度‰（DemographicSystem.GroupPool 调用；未破圈原样返回）。</summary>
    public static (int Coverage, int Appeal) Breakout(GameState state, AnimeWork work, string groupId, int coverage, int appeal)
    {
        PromotionBalanceDef promo = state.Data.Balance.Promotion;
        int breakout = work.Promotion?.Breakout ?? 0;
        if (!Enabled(state) || breakout <= 0 || !promo.BreakoutGroups.Contains(groupId))
        {
            return (coverage, appeal);
        }

        // 平方：小打小闹的破圈几乎不起作用，真正破圈（破圈度高）时路人才大量涌入。
        int effective = (int)((long)breakout * breakout / 1000);
        int c = coverage + (Math.Max(coverage, promo.BreakoutCoverage) - coverage) * effective / 1000;
        long a = appeal + (long)appeal * effective * (promo.BreakoutAppeal - 1000) / 1_000_000;
        return (c, (int)Math.Min(1000, a));
    }

    // ---- 完结 ----

    /// <summary>作品评价时（EconomySystem 之前）：联名收入按本作最高人气角色的星级（v0.39 本体不再有联名包，给 mod 留着）。</summary>
    public static void OnWorkEvaluated(GameState state, AnimeWork work)
    {
        if (!Enabled(state) || work.Promotion is null)
        {
            return;
        }

        int collabs = 0;
        foreach (PromoRecord r in work.Promotion.Records)
        {
            PackageDef? p = state.Data.GetPackage(r.PackageId);
            if (p is not null && KindOf(state, p) is { Collab: true })
            {
                collabs += r.Power;
            }
        }

        if (collabs <= 0)
        {
            return;
        }

        List<Character> ranked = PopularitySystem.RankCast(state, work);
        int stars = ranked.Count > 0 ? StarRatings.Character(state.Data.Balance, ranked[0]) : 1;
        work.PackageRevenueBonus += (long)(stars - 1) * state.Data.Balance.Promotion.CollabPerStar * collabs / 1000;
    }

    /// <summary>完结时宣传战役 / 广播还开着：配信长尾倍率‰。</summary>
    public static int TailMultiplier(GameState state, AnimeWork work)
    {
        if (!Enabled(state) || work.Promotion is null)
        {
            return 1000;
        }

        bool active = work.Promotion.Records.Exists(r => r.ActiveUntil > state.WeekIndex && r.Amplify > 0);
        return active ? 1000 + state.Data.Balance.Promotion.SnsTailBonus : 1000;
    }

    /// <summary>开播前延期（ScheduleSystem 选「延期」时调用）：已公告、还没开播 → 跳票。</summary>
    public static void OnDelayed(GameState state, AnimeWork work)
    {
        // 立项即公告；有宣传记录（大 IP 自带的公告、做过的宣传）的作品开播前延期 = 跳票。没人知道的作品延期没人在意。
        if (Enabled(state) && work.Promotion is not null && work.Promotion.Records.Count > 0 && !Aired(work))
        {
            work.Promotion!.Delays++;
        }
    }

    // ---- 工具 ----

    /// <summary>按「会感兴趣的人」（未乘知名度的盘子）加权的平均知名度‰。</summary>
    public static int AverageAwareness(GameState state, AnimeWork work)
    {
        PromotionBalanceDef promo = state.Data.Balance.Promotion;
        if (work.Promotion is null)
        {
            return promo.BaseAwareness;
        }

        int year = DemographicSystem.AirYear(state, work);
        long people = 0;
        long weighted = 0;
        foreach (AudienceGroupDef g in state.Data.Balance.Audience.Groups)
        {
            long pool = DemographicSystem.InterestPool(state, work, g, year);
            people += pool;
            weighted += pool * Awareness(state, work, g.Id);
        }

        return people > 0 ? (int)(weighted / people) : promo.BaseAwareness;
    }

    /// <summary>现在还在生效的宣传记录（宣传战役、广播）之和，封顶 max。</summary>
    private static int ActiveSum(GameState state, AnimeWork work, Func<PromoRecord, int> pick, int max)
    {
        if (work.Promotion is null)
        {
            return 0;
        }

        long sum = 0;
        foreach (PromoRecord r in work.Promotion.Records)
        {
            if (r.ActiveUntil >= state.WeekIndex)
            {
                sum += pick(r);
            }
        }

        return (int)Math.Min(max, sum);
    }

    /// <summary>话题强度：一次性宣传按开播衰减算，持续宣传（宣传战役）在生效期间全额。</summary>
    private static int ActiveBuzz(GameState state, AnimeWork work)
    {
        PromotionBalanceDef promo = state.Data.Balance.Promotion;
        int premiere = PremiereWeek(state, work);
        long sum = 0;
        foreach (PromoRecord r in work.Promotion!.Records)
        {
            if (r.ActiveUntil > 0)
            {
                sum += r.ActiveUntil >= state.WeekIndex ? r.Buzz : 0;
            }
            else
            {
                // 一次性宣传：从做完那周起，每周 −weeklyDecay（播出中也继续淡）。
                int weeks = Math.Max(0, state.WeekIndex - Math.Max(r.Week, Math.Min(r.Week, premiere)));
                sum += (long)r.Buzz * Math.Max(0, 1000 - weeks * promo.WeeklyDecay) / 1000;
            }
        }

        return (int)Math.Min(3000, sum);
    }

    /// <summary>
    /// 预计判定时的调性前两名（v0.27 试玩反馈 F8，界面用，只读、不抽随机数）：
    /// 假设按当前季构成播到第 judgeEpisode 话，按 MoodVector 同一公式（题材底色 × 已播话数 + 各话推力）排序。
    /// 换卡、换题材后结果会变；这是「现在这么排会怎样」，不是承诺。
    /// </summary>
    public static List<string> PredictJudgedMoods(GameState state, AnimeWork work)
    {
        AudienceBalanceDef audience = state.Data.Balance.Audience;
        var regular = work.Episodes.FindAll(e => e.EpisodeNo > 0);
        regular.Sort((a, b) => a.AirSlot != b.AirSlot ? a.AirSlot.CompareTo(b.AirSlot) : a.EpisodeNo.CompareTo(b.EpisodeNo));
        int judged = Math.Max(1, Math.Min(state.Data.Balance.Promotion.JudgeEpisode, regular.Count));
        Dictionary<string, int> baseMood = DemographicSystem.BaseMood(state, work);
        var vector = new Dictionary<string, long>();
        foreach (string id in MoodIds.All)
        {
            vector[id] = (long)baseMood[id] * audience.MoodBaseWeight * judged / 1000;
        }

        for (int i = 0; i < judged && i < regular.Count; i++)
        {
            EpisodeTypeDef? type = state.Data.GetEpisodeType(regular[i].EpisodeTypeId);
            if (type is null)
            {
                continue;
            }

            foreach (string id in MoodIds.All)
            {
                vector[id] += type.MoodPush.TryGetValue(id, out int p) ? p : 0;
            }
        }

        var ids = new List<string>(MoodIds.All);
        ids.Sort((a, b) => vector[b] != vector[a] ? vector[b].CompareTo(vector[a]) : string.CompareOrdinal(a, b));
        return ids.GetRange(0, Math.Min(2, ids.Count));
    }

    /// <summary>题材底色前两名（占比 ‰ 降序），界面「本作底色」用。</summary>
    public static List<(string Mood, int Share)> BaseMoodTop(GameState state, AnimeWork work)
    {
        var list = new List<(string Mood, int Share)>();
        foreach (KeyValuePair<string, int> kv in DemographicSystem.BaseMood(state, work))
        {
            list.Add((kv.Key, kv.Value));
        }

        list.Sort((a, b) => a.Share != b.Share ? b.Share.CompareTo(a.Share) : string.CompareOrdinal(a.Mood, b.Mood));
        return list.GetRange(0, Math.Min(2, list.Count));
    }

    /// <summary>当前调性占比最高的前 n 维（宣传定位的调性「沾边」就算对得上）。</summary>
    private static List<string> TopMoods(GameState state, AnimeWork work, int n)
    {
        Dictionary<string, long> vector = DemographicSystem.MoodVector(state, work);
        var ids = new List<string>(MoodIds.All);
        ids.Sort((a, b) => vector[b] != vector[a] ? vector[b].CompareTo(vector[a]) : string.CompareOrdinal(a, b));
        return ids.GetRange(0, Math.Min(n, ids.Count));
    }

    private static int IndexOf(IReadOnlyList<int> list, int value)
    {
        for (int i = 0; i < list.Count; i++)
        {
            if (list[i] == value)
            {
                return i;
            }
        }

        return -1;
    }

    private static Episode? FirstRegular(AnimeWork work)
    {
        Episode? first = null;
        foreach (Episode e in work.Episodes)
        {
            if (e.EpisodeNo > 0 && (first is null || e.AirSlot < first.AirSlot))
            {
                first = e;
            }
        }

        return first;
    }

    private static int AiredRegular(AnimeWork work)
    {
        int n = 0;
        foreach (Episode e in work.Episodes)
        {
            n += e.EpisodeNo > 0 && e.DeliveryStatus == DeliveryStatus.Aired ? 1 : 0;
        }

        return n;
    }

    private static int RegularCount(AnimeWork work)
    {
        int n = 0;
        foreach (Episode e in work.Episodes)
        {
            n += e.EpisodeNo > 0 ? 1 : 0;
        }

        return n;
    }
}
