using System;
using System.Collections.Generic;
using AnimeStudio.Core.Data;
using AnimeStudio.Core.Model;

namespace AnimeStudio.Core.Sim;

/// <summary>
/// 作品综合评价（v0.7，全程整数，不消耗随机数）。作品全部话播出后结算一次（AnimeWork.Evaluated）。
///
/// 正片 = EpisodeNo &gt; 0 的话（总集篇不参与质量统计，但占播出档）；按 EpisodeNo 排序后判定。
///
/// 软规则（系列构成，设计 §7.4；每条命中扣 softRulePenalty）：
///   no_turning_before_climax —— 有高潮回，但第一个高潮回之前没有转折回；
///   ep3_daily                —— 第 3 话是日常；
///   three_dailies_in_a_row   —— 连续 3 话日常（「这番在水」）；
///   no_character_episode     —— 有核心角色没有自己的角色回（v0.8）；作品没有演员表时退化为「整季没有角色回」。
///
/// 作画稳定度（作品属性，设计 §10）：
///   MAD = 各正片作画质量与均值的平均绝对偏差；稳定度 = clamp(100 − MAD × animationStabilityScale ÷ 1000, 0, 100)。
///
/// 综合评价（设计 §12.2）：
///   基础 = (关键话均值 × evaluationKeyWeight + 全季均值 × (1000 − evaluationKeyWeight)) ÷ 1000，关键话 = 第 1、3、最终话；
///   − 最差 evaluationWorstCount 话惩罚 = (全季均值 − 最差几话均值) × evaluationWorstPenalty ÷ 1000；
///   − 作画波动惩罚 = (100 − 稳定度) × animationVolatilityPenalty ÷ 1000；
///   − 软规则扣分；钳制 0～100。
/// </summary>
public static class WorkEvaluationSystem
{
    public const string NoTurningBeforeClimax = "no_turning_before_climax";
    public const string Ep3Daily = "ep3_daily";
    public const string ThreeDailiesInARow = "three_dailies_in_a_row";
    public const string NoCharacterEpisode = "no_character_episode";

    /// <summary>全部软规则 ID（判定顺序）。</summary>
    public static readonly IReadOnlyList<string> AllSoftRules = new[]
    {
        NoTurningBeforeClimax, Ep3Daily, ThreeDailiesInARow, NoCharacterEpisode,
    };

    /// <summary>作品全部话已播出且未评价时结算评价并发出 WorkEvaluatedEvent，随后生成观众印象与期待（v0.8）。</summary>
    public static void EvaluateIfFinished(GameState state, AnimeWork work)
    {
        if (work.Evaluated || work.Episodes.Count == 0)
        {
            return;
        }

        foreach (Episode episode in work.Episodes)
        {
            if (episode.DeliveryStatus != DeliveryStatus.Aired)
            {
                return;
            }
        }

        Evaluate(state, work);
        state.PendingEvents.Add(new WorkEvaluatedEvent(
            state.WeekIndex, work.Id, work.Title, work.Evaluation, work.AnimationStability, work.SoftRuleIds));
        AudienceSystem.Generate(state, work);
        PromotionSystem.OnWorkEvaluated(state, work); // v0.23：联名收入（并进 PackageRevenueBonus，经济系统接着并入完结收益）
        EconomySystem.OnWorkEvaluated(state, work);
        CommissionSystem.OnWorkEvaluated(state, work); // v0.26：承包作品判剩下的条款、改外单信誉（没有委托时什么都不做）
        IpSystem.OnWorkEvaluated(state, work); // v0.21：核心粉丝并入 IP（读 EconomySystem 刚算好的 CoreFans）
        MoraleSystem.OnWorkEvaluated(state, work); // v0.27：口碑好全组加士气、烂作挨骂扣士气
        StudioRatingSystem.OnWorkEvaluated(state, work); // v0.27：评级进度（评价 + 自家 IP 评级；读 IpSystem 刚并入的粉丝）
        VoiceSystem.OnWorkEvaluated(state, work); // v0.16：合作关系、演技成长、角色记住声优
        GrowthSystem.OnWorkEvaluated(state, work); // v0.24.1：70 分以上只靠好作品成长
    }

    /// <summary>
    /// 计算并写入评价字段（不看播出状态）。测试可直接调用。
    /// v0.19（score 段启用）：作品分 = 汇总分（峰终权重）× (1 + 作品企划) × (1 + 整体修正)，评价 = Rating(作品分 ÷ 基准)。
    /// 旧口径：v0.7 公式（关键话加权 − 最差话 − 作画波动 − 软规则，0～100）。
    /// </summary>
    public static void Evaluate(GameState state, AnimeWork work)
    {
        BalanceDef balance = state.Data.Balance;
        List<Episode> regular = RegularEpisodes(work);

        work.SoftRuleIds.Clear();
        work.SoftRuleIds.AddRange(SoftRules(work, regular));
        work.AnimationStability = AnimationStability(state, work, regular);
        work.Benchmark = QualitySystem.Benchmark(state, work);
        work.ScoreFactors.Clear();
        var scored = regular.FindAll(e => e.Quality.Count > 0);
        if (balance.Score.Enabled)
        {
            work.AggregateScore = ScoreSystem.Aggregate(balance.Score, scored);
            ScoreSystem.WorkFactors(state, work, scored, work.AnimationStability, work.SoftRuleIds, work.ScoreFactors);

            // v0.20 期待落差：按汇总分（作品因子作用前）的评价和开播前期待比。
            // v0.27.3：续作的期待不含 IP 粉丝那一项（老粉的标准是上一季，见下面的续作落差）。
            int rating = QualitySystem.Rating(balance, work.AggregateScore, work.Benchmark);
            // v0.27.7：名气大的工作室，老观众按它近作的水平要求（「那家的新番怎么这样」）。
            int gap = HeatSystem.ExpectationGap(balance.Heat, SequelSystem.JudgedHype(state, work), rating, HeatSystem.StudioTrack(state, work));
            if (gap != 0)
            {
                work.ScoreFactors.Add(new ScoreFactor { Id = ScoreFactorIds.ExpectationGap, Layer = ScoreLayers.WorkAdjust, Value = gap });
            }

            // v0.27.3 续作落差：比上一季差才扣（是续作本身不扣）。
            int letdown = scored.Count == 0 ? 0 : SequelSystem.Letdown(state, work, rating);
            if (letdown != 0)
            {
                work.ScoreFactors.Add(new ScoreFactor { Id = ScoreFactorIds.SequelLetdown, Layer = ScoreLayers.WorkAdjust, Value = letdown });
            }

            work.Score = ScoreSystem.Apply(balance.Score, work.AggregateScore, work.ScoreFactors, ScoreLayers.Work);
            // v0.27.2 饱和放大：题材扎堆时，作品分相对基准的偏离放大（好的更好、差的更差）。没启用 / 不饱和 = 0。
            work.SpreadPermille = FashionSystem.Spread(state, work.ElementIds, excludePlayerWork: work.Id);
            work.Score = FashionSystem.ApplySpread(work.Score, work.Benchmark, work.SpreadPermille);
            work.Evaluation = scored.Count == 0 ? 0 : QualitySystem.Rating(balance, work.Score, work.Benchmark);
        }
        else
        {
            work.Evaluation = Score(balance, regular, work.AnimationStability, work.SoftRuleIds.Count);
            work.AggregateScore = work.Evaluation;
            work.Score = work.Evaluation;
        }

        work.Evaluated = true;
    }

    /// <summary>
    /// 只看季构成（话型 ID，按 EpisodeNo 顺序；不带命名空间视为 core）判定软规则，结果顺序固定。
    /// 不知道演员表时，no_character_episode 退化为「整季没有角色回」。
    /// </summary>
    public static List<string> SoftRules(IReadOnlyList<string> episodeTypeIds)
    {
        var types = new List<string>(episodeTypeIds.Count);
        foreach (string id in episodeTypeIds)
        {
            types.Add(ContentIds.Qualify(id));
        }

        List<string> hits = CompositionRules(types);
        if (!types.Contains(EpisodeTypeIds.Character))
        {
            hits.Add(NoCharacterEpisode);
        }

        return hits;
    }

    /// <summary>
    /// 作品软规则。有演员表时 no_character_episode = 有核心角色（主角 / 主要角色）没有自己的角色回（设计 §7.4「XX 就是个背景板」）；
    /// 角色回 = 只有这一名主角色的话（关系回不算）。没有演员表时同上面的退化版。
    /// </summary>
    private static List<string> SoftRules(AnimeWork work, List<Episode> regular)
    {
        var types = new List<string>(regular.Count);
        foreach (Episode episode in regular)
        {
            types.Add(episode.EpisodeTypeId);
        }

        if (work.Cast.Count == 0)
        {
            return SoftRules(types);
        }

        List<string> hits = CompositionRules(types);
        if (UncoveredCoreCharacters(work).Count > 0)
        {
            hits.Add(NoCharacterEpisode);
        }

        return hits;
    }

    /// <summary>没有自己角色回的核心角色 Id（按演员表顺序）。</summary>
    public static List<int> UncoveredCoreCharacters(AnimeWork work)
    {
        var uncovered = new List<int>();
        foreach (CastMember member in PopularitySystem.CoreCast(work))
        {
            bool covered = false;
            foreach (Episode episode in work.Episodes)
            {
                if (episode.EpisodeNo > 0 && episode.CharacterIds.Count == 1 && episode.CharacterIds[0] == member.CharacterId)
                {
                    covered = true;
                    break;
                }
            }

            if (!covered)
            {
                uncovered.Add(member.CharacterId);
            }
        }

        return uncovered;
    }

    /// <summary>与角色无关的三条构成规则（types 已带命名空间）。</summary>
    private static List<string> CompositionRules(List<string> types)
    {
        var hits = new List<string>();

        int firstClimax = types.IndexOf(EpisodeTypeIds.Climax);
        if (firstClimax >= 0)
        {
            bool turning = false;
            for (int i = 0; i < firstClimax; i++)
            {
                if (types[i] == EpisodeTypeIds.Turning)
                {
                    turning = true;
                    break;
                }
            }

            if (!turning)
            {
                hits.Add(NoTurningBeforeClimax);
            }
        }

        if (types.Count >= 3 && types[2] == EpisodeTypeIds.Daily)
        {
            hits.Add(Ep3Daily);
        }

        int run = 0;
        foreach (string type in types)
        {
            run = type == EpisodeTypeIds.Daily ? run + 1 : 0;
            if (run >= 3)
            {
                hits.Add(ThreeDailiesInARow);
                break;
            }
        }

        return hits;
    }

    private static int AnimationStability(GameState state, AnimeWork work, List<Episode> regular)
    {
        BalanceDef balance = state.Data.Balance;
        int animationIndex = AnimationIndex();
        int benchmark = QualitySystem.Benchmark(state, work);
        var values = new List<int>();
        foreach (Episode episode in regular)
        {
            if (episode.Quality.Count > animationIndex)
            {
                // v0.25：稳定度看「画得稳不稳」，不看预算档——关键话故意加预算不算作画不稳，节约档也不算。
                int bonus = BudgetSystem.DimensionBonus(BudgetSystem.TierOf(state, episode), Dimensions.Animation);
                values.Add(bonus == 0 || !balance.Score.Enabled || episode.DimensionScores.Count <= animationIndex
                    ? episode.Quality[animationIndex]
                    : QualitySystem.Rating(balance, (int)((long)episode.DimensionScores[animationIndex] * 1000 / (1000 + bonus)), benchmark));
            }
        }

        if (values.Count == 0)
        {
            return 100;
        }

        long sum = 0;
        foreach (int value in values)
        {
            sum += value;
        }

        // 偏差用 ×count 的整数形式避免均值截断：MAD = Σ|v×n − Σ| ÷ n²。
        long n = values.Count;
        long deviation = 0;
        foreach (int value in values)
        {
            deviation += Math.Abs(value * n - sum);
        }

        long madTimesScale = deviation * balance.AnimationStabilityScale / (n * n * 1000);
        return Clamp(100 - (int)Math.Min(madTimesScale, 100), 0, 100);
    }

    private static int Score(BalanceDef balance, List<Episode> regular, int stability, int softRuleHits)
    {
        var scored = new List<Episode>();
        foreach (Episode episode in regular)
        {
            if (episode.Quality.Count > 0)
            {
                scored.Add(episode);
            }
        }

        if (scored.Count == 0)
        {
            return 0;
        }

        long total = 0;
        foreach (Episode episode in scored)
        {
            total += episode.OverallQuality;
        }

        int average = (int)(total / scored.Count);

        // 关键话：第 1、3、最终话（去重；缺失则跳过）。
        var keys = new List<Episode>();
        AddKey(keys, scored, 1);
        AddKey(keys, scored, 3);
        AddKey(keys, scored, scored[scored.Count - 1].EpisodeNo);
        long keySum = 0;
        foreach (Episode episode in keys)
        {
            keySum += episode.OverallQuality;
        }

        int keyAverage = keys.Count == 0 ? average : (int)(keySum / keys.Count);
        int baseScore = (keyAverage * balance.EvaluationKeyWeight + average * (1000 - balance.EvaluationKeyWeight)) / 1000;

        // 最差几话：按总质量升序、EpisodeNo 升序（全序）。
        var sorted = new List<Episode>(scored);
        sorted.Sort((a, b) => a.OverallQuality != b.OverallQuality
            ? a.OverallQuality.CompareTo(b.OverallQuality)
            : a.EpisodeNo.CompareTo(b.EpisodeNo));
        int worstCount = Math.Min(balance.EvaluationWorstCount, sorted.Count);
        int worstPenalty = 0;
        if (worstCount > 0)
        {
            long worstSum = 0;
            for (int i = 0; i < worstCount; i++)
            {
                worstSum += sorted[i].OverallQuality;
            }

            int worstAverage = (int)(worstSum / worstCount);
            worstPenalty = (average - worstAverage) * balance.EvaluationWorstPenalty / 1000;
        }

        int volatilityPenalty = (100 - stability) * balance.AnimationVolatilityPenalty / 1000;
        int softPenalty = softRuleHits * balance.SoftRulePenalty;

        return Clamp(baseScore - worstPenalty - volatilityPenalty - softPenalty, 0, 100);
    }

    private static void AddKey(List<Episode> keys, List<Episode> scored, int episodeNo)
    {
        foreach (Episode episode in scored)
        {
            if (episode.EpisodeNo == episodeNo)
            {
                if (!keys.Contains(episode))
                {
                    keys.Add(episode);
                }

                return;
            }
        }
    }

    private static List<Episode> RegularEpisodes(AnimeWork work)
    {
        var regular = new List<Episode>();
        foreach (Episode episode in work.Episodes)
        {
            if (episode.EpisodeNo > 0)
            {
                regular.Add(episode);
            }
        }

        regular.Sort((a, b) => a.EpisodeNo != b.EpisodeNo
            ? a.EpisodeNo.CompareTo(b.EpisodeNo)
            : a.EpisodeId.CompareTo(b.EpisodeId));
        return regular;
    }

    private static int AnimationIndex()
    {
        for (int i = 0; i < Dimensions.All.Count; i++)
        {
            if (Dimensions.All[i] == Dimensions.Animation)
            {
                return i;
            }
        }

        throw new InvalidOperationException("缺少作画维度。");
    }

    private static int Clamp(int value, int min, int max) => value < min ? min : value > max ? max : value;
}
