using System;
using System.Collections.Generic;
using AnimeStudio.Core.Common;
using AnimeStudio.Core.Data;
using AnimeStudio.Core.Model;

namespace AnimeStudio.Core.Sim;

/// <summary>
/// 5 维质量系统（v0.6 起，v0.19 改为「分数 + 相对质量」，全程整数）。
///
/// 分数（Score，不封顶，v0.19）：
///   有效技能 = 技能[工序维度] + 波动（不封顶，下限 0）；波动 ∈ [−a, a]，a = (1000 − 稳定性) × qualityVariance ÷ 1000；
///   班长拉动：有效技能 += (班长水平 − 有效技能) × leaderPull ÷ 1000（外包贡献只拉一半），班长水平 = 其五维技能最高值；
///   工序分 = Σ(贡献点数 × skillValue(有效技能)) ÷ max(Σ点数, 工作量)——做得越多、做的人越强，分越高；
///   无贡献的纯外包工序（配音）：skillValue(外包质量 / 声优演技，经班长拉动) × 完成度；
///   事件 / 工程包的「质量 +N」= 分数 + PointsToScore(N)。
/// 质量（Quality 0～100）= Rating(分数) = ratingCurve(分数 × 1000 ÷ 市场基准)。人气、授权费、评论、事件、评价都读质量。
/// 市场基准 = benchmarkBase × (1 + 年增长)^(开播年 − 基准年) × (1 ± 同季竞品浮动)，由存档种子派生、不抽随机数。
///
/// 单话（交片时结算，一次）：
///   维度分 = 对应工序分（未完工按当前进度现算）；单话分 = Σ(话型权重 × 维度分) ÷ Σ权重 − PointsToScore(惩罚)；
///   惩罚 = 强行交片 forcedDeliveryPenalty + 未完成版 unfinishedPenalty − 余裕打磨 PolishBonus（单位：质量点）；
///   崩坏：总质量 &lt; breakdownThreshold 必崩；强行 / 未完成时再按概率判定（负担 ≥ breakdownHighLoad 用高负担概率）；
///   崩坏后作画分 × breakdownAnimationFactor‰ 并重算；神作画：作画质量 ≥ godAnimationThreshold 且未崩坏。
///   NoQuality 话型（总集篇）只置 QualitySettled，不算质量、不抽随机数。
///
/// score 段为空（旧测试 fixture）时走旧口径：分数 = 质量 = 技能加权平均（钳制 0～100），与 v0.18 逐字节相同。
/// </summary>
public static class QualitySystem
{
    // ---- 刻度换算 ----

    /// <summary>有效技能 → 分值。旧口径：技能本身（0～100）。</summary>
    public static int SkillValue(BalanceDef balance, int skill) =>
        balance.Score.Enabled ? Capacity.Interpolate(balance.Score.SkillValueCurve, Math.Max(0, skill)) : Clamp(skill, 0, 100);

    /// <summary>作品的市场基准分（v0.19）。旧口径恒 100。</summary>
    public static int Benchmark(GameState state, AnimeWork work)
    {
        ScoreBalanceDef score = state.Data.Balance.Score;
        if (!score.Enabled)
        {
            return 100;
        }

        int week = work.AirStartWeekIndex > 0 ? work.AirStartWeekIndex : state.WeekIndex;
        int year = GameClock.GetDate(week, state.StartYear).Year;
        long benchmark = score.BenchmarkBase;
        for (int y = score.BenchmarkAnchorYear; y < year && y < score.BenchmarkAnchorYear + 200; y++)
        {
            benchmark = benchmark * (1000 + score.BenchmarkYearGrowth) / 1000;
        }

        benchmark = benchmark * (1000 + CompetitionSystem.Swing(state, work)) / 1000; // v0.27：读同季对手（没有业界时退回种子抖动）
        benchmark = benchmark * work.EraWorkloadPermille / 1000; // v0.27.8：张数多了，观众胃口同步变大（和工序分同一个倍率，相对质量不变）
        return (int)Math.Max(1, Math.Min(int.MaxValue, benchmark));
    }

    /// <summary>同季竞品强度‰（−rivalSwing～+rivalSwing）：存档种子 × 季序号派生（同一季所有作品同一个值，读档后不变，不抽随机数）。</summary>
    public static int RivalSwing(GameState state, int week)
    {
        ScoreBalanceDef score = state.Data.Balance.Score;
        if (score.RivalSwing <= 0)
        {
            return 0;
        }

        ulong x = state.WorldSeed ^ ((ulong)(uint)VoiceSystem.Season(week) * 0xD1B54A32D192ED03UL);
        x = (x ^ (x >> 30)) * 0xBF58476D1CE4E5B9UL;
        x = (x ^ (x >> 27)) * 0x94D049BB133111EBUL;
        x ^= x >> 31;
        return (int)(x % (ulong)(2 * score.RivalSwing + 1)) - score.RivalSwing;
    }

    /// <summary>分数 → 质量 0～100（相对基准）。旧口径：分数本身。</summary>
    public static int Rating(BalanceDef balance, int score, int benchmark)
    {
        if (!balance.Score.Enabled)
        {
            return Clamp(score, 0, 100);
        }

        if (score <= 0)
        {
            return 0;
        }

        int ratio = (int)Math.Min(1000000, (long)score * 1000 / Math.Max(1, benchmark));
        return Clamp(Capacity.Interpolate(balance.Score.RatingCurve, ratio), 0, 100);
    }

    /// <summary>「质量 N 点」换成分数（事件加成、强行交片惩罚等仍按质量点配置）。旧口径：N。</summary>
    public static int PointsToScore(BalanceDef balance, int points, int benchmark) =>
        balance.Score.Enabled ? (int)((long)points * benchmark * balance.Score.BonusRatioPerPoint / 1000) : points;

    // ---- 工序 ----

    /// <summary>工序完工（PipelineSystem 调用一次）：写入分数与质量，叠加并清零待加成。会消耗 PipelineRng。</summary>
    public static void CompleteProcess(GameState state, AnimeWork work, ProcessState process, ProcessDef def)
    {
        BalanceDef balance = state.Data.Balance;
        int benchmark = Benchmark(state, work);
        int score = balance.Score.Enabled
            ? ComputeScore(state, work, process, def, state.PipelineRng, projected: false)
            : LegacyQuality(state, work, process, def, state.PipelineRng);
        process.Score = score + PointsToScore(balance, process.PendingQualityBonus, benchmark);
        process.Quality = Math.Min(100, Rating(balance, process.Score, benchmark));
        process.PendingQualityBonus = 0;
    }

    /// <summary>按当前贡献算一道工序「做完时」的质量 0～100（不写状态；会消耗 PipelineRng）。测试与旧接口用。</summary>
    public static int ProcessQuality(GameState state, AnimeWork work, ProcessState process, ProcessDef def)
    {
        BalanceDef balance = state.Data.Balance;
        return balance.Score.Enabled
            ? Rating(balance, ComputeScore(state, work, process, def, state.PipelineRng, projected: true), Benchmark(state, work))
            : LegacyQuality(state, work, process, def, state.PipelineRng);
    }

    /// <summary>给已完工工序加「质量 +N」（事件 bonus、工程包）：加到分数上再重算质量。</summary>
    public static void AddBonus(GameState state, AnimeWork work, ProcessState process, int points)
    {
        BalanceDef balance = state.Data.Balance;
        int benchmark = Benchmark(state, work);
        process.Score += PointsToScore(balance, points, benchmark);
        process.Quality = Math.Min(100, Rating(balance, process.Score, benchmark));
    }

    /// <summary>工序重开 / 作废：分数与质量清零。</summary>
    public static void ResetProcess(ProcessState process)
    {
        process.Score = 0;
        process.Quality = 0;
    }
    /// <summary>看板预估（v0.18 / v0.19）：Score = 到目前为止累积的分数（每周往上涨）；Quality = 按现在的做法做完时的质量。</summary>
    public readonly struct ProcessPreview
    {
        public ProcessPreview(int score, int quality)
        {
            Score = score;
            Quality = quality;
        }

        public int Score { get; }

        public int Quality { get; }
    }

    /// <summary>
    /// 预估（界面用）：已完工返回已写入的值；未完工按当前贡献现算、不加波动，<b>不消耗随机数</b>，打开看板不改变结果。
    /// 还没有人做的员工工序返回 null。
    /// </summary>
    public static ProcessPreview? Preview(GameState state, AnimeWork work, ProcessState process)
    {
        if (process.IsCompleted)
        {
            return new ProcessPreview(process.Score, process.Quality);
        }

        ProcessDef? def = state.Data.GetProcess(process.ProcessId);
        if (def is null || (process.Contributions.Count == 0 && def.AllowedJobs.Count > 0))
        {
            return null;
        }

        BalanceDef balance = state.Data.Balance;
        if (!balance.Score.Enabled)
        {
            int q = LegacyQuality(state, work, process, def, rng: null);
            return new ProcessPreview(q * process.Completion / 1000, q);
        }

        int benchmark = Benchmark(state, work);
        int sofar = ComputeScore(state, work, process, def, rng: null, projected: false);
        int final = ComputeScore(state, work, process, def, rng: null, projected: true);
        return new ProcessPreview(sofar, Rating(balance, final, benchmark));
    }

    /// <summary>预估质量（v0.18 接口，等于 Preview(...).Quality）。</summary>
    public static int? PreviewProcessQuality(GameState state, AnimeWork work, ProcessState process) =>
        Preview(state, work, process)?.Quality;

    /// <summary>
    /// 工序分（v0.19）。projected = false：除以 max(Σ点数, 工作量)，即到目前为止的累积分（完工时就是最终分）；
    /// projected = true：只除以 Σ点数，即「照这样做完」的分数。rng 为 null 时不加波动。
    /// </summary>
    private static int ComputeScore(GameState state, AnimeWork work, ProcessState process, ProcessDef def, Rng? rng, bool projected)
    {
        BalanceDef balance = state.Data.Balance;
        int? leader = LeaderLevelFor(state, work);
        if (process.Contributions.Count == 0)
        {
            if (def.AllowedJobs.Count > 0)
            {
                return 0;
            }

            // v0.27 试玩反馈 F11：纯外包工序（配音）不吃班长拉动——编剧班长的剧本技能不该把配音分拉高。
            // 自家有音响部时由音响部出音響監督（成员最高声音技能），见 PureOutsourcedLevel。
            int value = (int)((long)SkillValue(balance, PureOutsourcedLevel(state, work, process, def)) * work.EraWorkloadPermille / 1000);
            return projected || process.IsCompleted ? value : (int)((long)value * process.Completion / 1000);
        }

        // v0.27.2 题材熟练度：自家员工做熟悉的题材，有效技能 + 加成、个人波动收窄（外包不吃）。
        int masteryBonus = GenreMasterySystem.SkillBonus(state, work);
        int masteryNoise = GenreMasterySystem.NoisePermille(state, work);
        long weighted = 0;
        long points = 0;
        foreach (Contribution contribution in process.Contributions)
        {
            int skill = 0;
            if (contribution.IsOutsourced)
            {
                OutsourcerDef? outsourcer = state.Data.GetOutsourcer(contribution.OutsourcerId!);
                if (outsourcer is not null)
                {
                    skill = Math.Max(0, outsourcer.Quality + Noise(balance, outsourcer.Stability, rng));
                }
            }
            else
            {
                Employee? employee = FindEmployee(state, contribution.EmployeeId);
                if (employee is not null)
                {
                    skill = Math.Max(0, employee.Skills.Get(def.SkillDimension) + masteryBonus + Noise(balance, employee.Stability, rng, masteryNoise));
                }
            }

            if (leader is not null)
            {
                // 班长管不住外面的人：外包贡献只按一半拉动。
                int pull = contribution.IsOutsourced ? balance.LeaderPull / 2 : balance.LeaderPull;
                skill += (leader.Value - skill) * pull / 1000;
            }

            weighted += (long)contribution.Points * SkillValue(balance, Math.Max(0, skill));
            points += contribution.Points;
        }

        // v0.27.8：工序分 × 年代工作量（张数多了，同样的人做出来的分数更高；基准按同一倍率涨）。
        long divisor = projected ? points : Math.Max(points, process.WorkloadTotal);
        return divisor <= 0 ? 0 : (int)Math.Min(int.MaxValue, weighted / divisor * work.EraWorkloadPermille / 1000);
    }

    /// <summary>个人波动（顺序与 v0.6 相同：每名贡献者一次）。rng 为 null 时为 0。</summary>
    private static int Noise(BalanceDef balance, int stability, Rng? rng, int permille = 1000)
    {
        int amplitude = (1000 - Clamp(stability, 0, 1000)) * balance.QualityVariance / 1000 * permille / 1000;
        return rng?.Next(-amplitude, amplitude + 1) ?? 0;
    }

    /// <summary>
    /// 纯外包工序（没有可参与职种）的水平。
    /// 评分口径（v0.19 起）：声优演技只进表演层（ScoreSystem），声音维度是音响工程，避免同一个人的演技算两次。
    ///   v0.27：声音工序 = 自家音响部成员（在岗、未休假）的最高声音技能（音響監督由自家出），没有音响部 = outsourcedQuality（交给音响制作公司）。
    /// 旧口径（score 段为空）：配音 = 本话声优演技；没签声优或其他工序 = outsourcedQuality。
    /// </summary>
    private static int PureOutsourcedLevel(GameState state, AnimeWork work, ProcessState process, ProcessDef def)
    {
        int level = state.Data.Balance.OutsourcedQuality;
        if (def.SkillDimension == Dimensions.Sound && state.Data.Balance.Score.Enabled)
        {
            // v0.27 录音棚：有音响部时音響監督 + 加成；没有音响部（外包录音）时外包水平 + 加成的一半。
            int bonus = RoomSystem.SoundSkillBonus(state);
            int? director = SoundDirectorSkill(state);
            return Math.Min(100, director is int d ? d + bonus : level + bonus / 2);
        }

        if (def.SkillDimension == Dimensions.Sound && !state.Data.Balance.Score.Enabled)
        {
            Episode? owner = work.Episodes.Find(e => e.Processes.Contains(process));
            int? voice = owner is null ? null : VoiceSystem.DubbingQuality(state, work, owner);
            if (voice is not null)
            {
                level = voice.Value;
            }
        }

        return level;
    }

    /// <summary>
    /// 自家音響監督的水平（v0.27）：所有音响部（skillDimension = sound 的部门）里、未休假成员的最高声音技能；没有这样的成员为 null。
    /// 不论成员是否被工程包占用——监督录音和做配乐包不冲突。
    /// </summary>
    public static int? SoundDirectorSkill(GameState state)
    {
        int? best = null;
        foreach (Team team in state.Teams)
        {
            if (!team.IsDepartment || state.Data.GetDepartment(team.DepartmentTypeId!)?.SkillDimension != Dimensions.Sound)
            {
                continue;
            }

            foreach (Employee e in state.Employees)
            {
                if (e.TeamId == team.Id && e.LeaveWeeks == 0)
                {
                    int skill = e.Skills.Get(Dimensions.Sound);
                    best = best is null ? skill : Math.Max(best.Value, skill);
                }
            }
        }

        return best;
    }

    private static int? LeaderLevelFor(GameState state, AnimeWork work)
    {
        Team? team = state.GetTeam(work.TeamId);
        if (team is null || team.LeaderId <= 0)
        {
            return null;
        }

        Employee? leader = FindEmployee(state, team.LeaderId);
        return leader is not null && leader.TeamId == team.Id ? LeaderLevel(leader) : null;
    }

    /// <summary>旧口径工序质量（v0.6～v0.18，score 段为空时使用）：技能加权平均，钳制 0～100，班长按整体拉动。</summary>
    private static int LegacyQuality(GameState state, AnimeWork work, ProcessState process, ProcessDef def, Rng? rng)
    {
        BalanceDef balance = state.Data.Balance;
        int quality;
        long outsourcedPoints = 0;
        long totalPoints = 0;
        if (process.Contributions.Count == 0)
        {
            quality = def.AllowedJobs.Count == 0 ? PureOutsourcedLevel(state, work, process, def) : 0;
        }
        else
        {
            long weighted = 0;
            long points = 0;
            foreach (Contribution contribution in process.Contributions)
            {
                int personal = 0;
                if (contribution.IsOutsourced)
                {
                    OutsourcerDef? outsourcer = state.Data.GetOutsourcer(contribution.OutsourcerId!);
                    if (outsourcer is not null)
                    {
                        personal = Clamp(outsourcer.Quality + Noise(balance, outsourcer.Stability, rng), 0, 100);
                    }

                    outsourcedPoints += contribution.Points;
                }
                else
                {
                    Employee? employee = FindEmployee(state, contribution.EmployeeId);
                    if (employee is not null)
                    {
                        personal = Clamp(employee.Skills.Get(def.SkillDimension) + Noise(balance, employee.Stability, rng), 0, 100);
                    }
                }

                weighted += (long)personal * contribution.Points;
                points += contribution.Points;
            }

            quality = points <= 0 ? 0 : (int)(weighted / points);
            totalPoints = points;
        }

        int? leader = LeaderLevelFor(state, work);
        if (leader is not null)
        {
            int pull = balance.LeaderPull;
            if (outsourcedPoints > 0 && totalPoints > 0)
            {
                pull = (int)((long)pull * (totalPoints - outsourcedPoints / 2) / totalPoints);
            }

            quality += (leader.Value - quality) * pull / 1000;
        }

        return Clamp(quality, 0, 100);
    }

    // ---- 单话 ----

    /// <summary>交片时结算单话质量（一次）。已结算则跳过。</summary>
    public static void SettleEpisode(GameState state, AnimeWork work, Episode episode)
    {
        if (episode.QualitySettled)
        {
            return;
        }

        episode.QualitySettled = true;
        EpisodeTypeDef? type = state.Data.GetEpisodeType(episode.EpisodeTypeId);
        if (type is null || type.NoQuality)
        {
            return;
        }

        BalanceDef balance = state.Data.Balance;
        int benchmark = Benchmark(state, work);
        episode.Quality.Clear();
        episode.DimensionScores.Clear();
        // v0.25 预算档：作画、画面维度分 ± 档位加成（乘在维度分上，神作画看的作画分也跟着变）。旧口径不加。
        BudgetTierDef? tier = balance.Score.Enabled ? BudgetSystem.TierOf(state, episode) : null;
        foreach (string dimension in Dimensions.All)
        {
            int score = BudgetSystem.ApplyDimension(tier, dimension, DimensionScore(state, work, episode, dimension));
            episode.DimensionScores.Add(score);
            episode.Quality.Add(Rating(balance, score, benchmark));
        }

        // 余裕打磨（v0.9）：只有全部完成的话才会积累 PolishBonus，这里作为负惩罚并入。
        int penalty = (episode.ForcedDelivery ? balance.ForcedDeliveryPenalty : 0)
            + (episode.Unfinished ? balance.UnfinishedPenalty : 0)
            - episode.PolishBonus;
        SetOverall(state, work, type, episode, penalty, benchmark);

        bool breakdown = episode.OverallQuality < balance.BreakdownThreshold;
        if (!breakdown && (episode.ForcedDelivery || episode.Unfinished))
        {
            int chance = type.Load >= balance.BreakdownHighLoad ? balance.BreakdownChanceHighLoad : balance.BreakdownChance;
            breakdown = state.PipelineRng.ChancePermille(chance);
        }

        int animationIndex = IndexOf(Dimensions.Animation);
        if (breakdown)
        {
            episode.DimensionScores[animationIndex] = episode.DimensionScores[animationIndex] * balance.BreakdownAnimationFactor / 1000;
            episode.Quality[animationIndex] = balance.Score.Enabled
                ? Rating(balance, episode.DimensionScores[animationIndex], benchmark)
                : episode.Quality[animationIndex] * balance.BreakdownAnimationFactor / 1000;
            SetOverall(state, work, type, episode, penalty, benchmark);
        }

        episode.Breakdown = breakdown;
        episode.GodAnimation = !breakdown && episode.Quality[animationIndex] >= balance.GodAnimationThreshold
            && BudgetSystem.AllowsGodAnimation(state, episode); // v0.25：节约档张数不够，画不出神作画

        state.PendingEvents.Add(new EpisodeQualitySettledEvent(
            state.WeekIndex, work.Title, episode.EpisodeId, episode.EpisodeNo,
            episode.Quality, episode.OverallQuality, episode.Breakdown, episode.GodAnimation));
    }

    /// <summary>
    /// 总分与总质量。旧口径：总质量 = 维度质量按话型权重平均 − 惩罚（v0.6 公式）。
    /// 新口径：单话分 = 维度分按话型权重平均 − PointsToScore(惩罚)，总质量 = Rating(单话分)。
    /// </summary>
    private static void SetOverall(GameState state, AnimeWork work, EpisodeTypeDef type, Episode episode, int penalty, int benchmark)
    {
        BalanceDef balance = state.Data.Balance;
        if (!balance.Score.Enabled)
        {
            episode.OverallQuality = Clamp(Weighted(type, episode.Quality) - penalty, 0, 100);
            episode.Score = episode.OverallQuality;
            return;
        }

        // v0.19：单话分 = 制作分 × Π(1 + 单话各层因子)；惩罚与打磨在完成度层（见 ScoreSystem），不再按点数扣。
        episode.CraftScore = Weighted(type, episode.DimensionScores);
        episode.ScoreFactors.Clear();
        ScoreSystem.EpisodeFactors(state, work, episode, type, episode.ScoreFactors);
        AddBudgetFactor(state, type, episode, episode.DimensionScores, episode.CraftScore, episode.ScoreFactors);
        episode.Score = ScoreSystem.Apply(balance.Score, episode.CraftScore, episode.ScoreFactors, ScoreLayers.Episode);
        episode.OverallQuality = Rating(balance, episode.Score, benchmark);
    }

    /// <summary>
    /// v0.25：预算档让制作分变了多少‰，记一条 budget 因子（layer = craft，Apply 不读，只给界面看）。
    /// 不加档位时的维度分 = 加后 × 1000 ÷ (1000 + 加成)。
    /// </summary>
    private static void AddBudgetFactor(GameState state, EpisodeTypeDef type, Episode episode, List<int> scores, int craft, List<ScoreFactor> into)
    {
        BudgetTierDef? tier = BudgetSystem.TierOf(state, episode);
        if (tier is null || tier.DimensionBonus.Count == 0)
        {
            return;
        }

        var raw = new List<int>(scores.Count);
        for (int i = 0; i < scores.Count; i++)
        {
            int bonus = BudgetSystem.DimensionBonus(tier, Dimensions.All[i]);
            raw.Add(bonus == 0 ? scores[i] : (int)((long)scores[i] * 1000 / (1000 + bonus)));
        }

        int before = Weighted(type, raw);
        int value = before <= 0 ? 0 : (int)((long)(craft - before) * 1000 / before);
        if (value != 0)
        {
            into.Add(new ScoreFactor { Id = ScoreFactorIds.Budget, Layer = ScoreLayers.Craft, Value = value, Arg = tier.Name });
        }
    }

    /// <summary>
    /// 单话质量预估（v0.25，问题清单 #7）：照现在的做法做完时的成片质量，含预算档、单话因子层；不改状态、不抽随机数。
    /// 已结算返回结算值；总集篇、或还有员工工序没人做过时返回 null。
    /// 完全做完的话，预估与结算只差在打磨（交片前还在涨）和事件。
    /// </summary>
    public static int? EstimateEpisode(GameState state, AnimeWork work, Episode episode)
    {
        if (episode.QualitySettled)
        {
            return episode.Quality.Count > 0 ? episode.OverallQuality : null;
        }

        EpisodeTypeDef? type = state.Data.GetEpisodeType(episode.EpisodeTypeId);
        BalanceDef balance = state.Data.Balance;
        if (type is null || type.NoQuality || !balance.Score.Enabled)
        {
            return null;
        }

        int benchmark = Benchmark(state, work);
        BudgetTierDef? tier = BudgetSystem.TierOf(state, episode);
        var scores = new List<int>();
        foreach (string dimension in Dimensions.All)
        {
            int? score = ProjectedDimensionScore(state, work, episode, dimension, benchmark);
            if (score is null)
            {
                return null;
            }

            scores.Add(BudgetSystem.ApplyDimension(tier, dimension, score.Value));
        }

        int craft = Weighted(type, scores);
        var factors = new List<ScoreFactor>();
        ScoreSystem.EpisodeFactors(state, work, episode, type, factors);
        return Rating(balance, ScoreSystem.Apply(balance.Score, craft, factors, ScoreLayers.Episode), benchmark);
    }

    /// <summary>维度分预估：完工用已写入的分；未完工按「照这样做完」现算（不加波动）+ 待加成；没人做过的员工工序 = null。</summary>
    private static int? ProjectedDimensionScore(GameState state, AnimeWork work, Episode episode, string dimension, int benchmark)
    {
        foreach (ProcessDef def in state.Data.Processes)
        {
            if (def.SkillDimension != dimension)
            {
                continue;
            }

            ProcessState? process = episode.Processes.Find(p => p.ProcessId == def.Id);
            if (process is null)
            {
                return 0;
            }

            if (process.IsCompleted)
            {
                return process.Score;
            }

            if (process.Contributions.Count == 0 && def.AllowedJobs.Count > 0)
            {
                return null;
            }

            return ComputeScore(state, work, process, def, rng: null, projected: true)
                + PointsToScore(state.Data.Balance, process.PendingQualityBonus, benchmark);
        }

        return 0;
    }

    /// <summary>维度分：取该维度第一道工序（按工序 order）。完工的用已写入的分，未完工的按当前进度现算（会消耗 PipelineRng）。</summary>
    private static int DimensionScore(GameState state, AnimeWork work, Episode episode, string dimension)
    {
        BalanceDef balance = state.Data.Balance;
        foreach (ProcessDef def in state.Data.Processes)
        {
            if (def.SkillDimension != dimension)
            {
                continue;
            }

            foreach (ProcessState process in episode.Processes)
            {
                if (process.ProcessId != def.Id)
                {
                    continue;
                }

                if (process.IsCompleted)
                {
                    return balance.Score.Enabled ? process.Score : process.Quality;
                }

                if (process.WorkloadDone <= 0)
                {
                    return 0;
                }

                return balance.Score.Enabled
                    ? ComputeScore(state, work, process, def, state.PipelineRng, projected: false)
                    : LegacyQuality(state, work, process, def, state.PipelineRng) * process.Completion / 1000;
            }
        }

        return 0;
    }

    private static int Weighted(EpisodeTypeDef type, List<int> values)
    {
        long weighted = 0;
        long weightSum = 0;
        for (int i = 0; i < Dimensions.All.Count; i++)
        {
            int weight = type.DimensionWeights.TryGetValue(Dimensions.All[i], out int w) ? w : 0;
            weighted += (long)weight * values[i];
            weightSum += weight;
        }

        return weightSum <= 0 ? 0 : (int)(weighted / weightSum);
    }

    private static int LeaderLevel(Employee leader)
    {
        int level = 0;
        foreach (string dimension in Dimensions.All)
        {
            level = Math.Max(level, leader.Skills.Get(dimension));
        }

        return level;
    }

    private static Employee? FindEmployee(GameState state, int id)
    {
        foreach (Employee employee in state.Employees)
        {
            if (employee.Id == id)
            {
                return employee;
            }
        }

        return null;
    }

    private static int IndexOf(string dimension)
    {
        for (int i = 0; i < Dimensions.All.Count; i++)
        {
            if (Dimensions.All[i] == dimension)
            {
                return i;
            }
        }

        throw new ArgumentException(dimension);
    }

    private static int Clamp(int value, int min, int max) => value < min ? min : value > max ? max : value;
}
