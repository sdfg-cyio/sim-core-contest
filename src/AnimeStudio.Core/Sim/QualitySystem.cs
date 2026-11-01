using System;
using System.Collections.Generic;
using AnimeStudio.Core.Common;
using AnimeStudio.Core.Data;
using AnimeStudio.Core.Model;

namespace AnimeStudio.Core.Sim;

/// <summary>
/// 5 维质量系统（v0.6 起；v0.19 分数 + 相对质量；v0.31 累加制，全程整数）。
///
/// 贡献（每周干活时当场算，PipelineSystem 调用 Contribute）：
///   有效技能 = 技能[工序维度] + 题材熟练度加成 + 波动（下限 0），再经班长拉高：+= max(0, 班长水平 − 有效技能) × leaderPull ÷ 1000（外包减半，v0.33 只往上拉）；
///   波动 ∈ [−a, a]，a = (1000 − 稳定性) × qualityVariance ÷ 1000 × 熟练度波动‰；每人每周每道工序每话抽一次；
///   贡献分 = 点数 × skillValue(有效技能) ÷ contributionDivisor × 职种年代系数‰ × (1000 + 班长加分)‰（v0.33；外包不看年代、班长加分减半）
///     × 工艺代倍率‰（v0.34：本社这道工序的工艺代，外包按业界当年那一代；工序基准同样 × 立项时业界那一代，见 ResearchSystem）。
///   工序分 = Σ贡献分：人多只是做得快，技能决定每点值多少分。
///   纯外包工序（配音）没有贡献记录：每周推进的点数 × skillValue(音響監督或外包水平) ÷ contributionDivisor 直接记进工序分。
/// 基准（立项时定死，对齐决议第 26 条）：
///   工序基准分 = BenchmarkLoad × 基准技能分值 ÷ contributionDivisor；基准技能分值 = benchmarkBase × (1 + 年增长)^年数 × (1 ± 同季竞品)。
///   BenchmarkLoad = 立项时的标准工作量 × 预算档基准‰（年代工作量已经在工作量里，分和基准都不再另乘）。
/// 质量（0～100）= ratingCurve(分 × 1000 ÷ 基准)。
///
/// 单话（交片时结算一次）：
///   缺工作量折算崩坏：没做的判定次数 × shortfallBreakdownPermille‰ 记为崩坏；
///   维度加成层（v0.32）：维度分 = 维度工序分 × (1 + 软钳(Σ作品维度百分比)) + 软钳(Σ固定加点) × 维度基准 × bonusRatioPerPoint‰
///     （v0.36：固定加点 = 工序固定加点 + 看点定分，按十分之一点相加后软钳；作画波动另 × 稳定技法‰），
///     不低于维度工序分 × (1 + dimensionPercentFloor‰)；一维挂多道工序时分和基准都按该维各工序相加。维度比值‰ = 维度分 × 1000 ÷ 维度基准；
///   制作比值 = 维度比值按实际权重平均，实际权重 = dimensionBaseWeight + 话型卡权重 × dimensionFocusWeight（每一维都算）；
///   单话比值 = 制作比值 × Π(1 + 单话各层因子)；崩坏是整话修正：全话处数 ÷ 全话判定次数查 breakdownPenaltyCurve，进完成度层；
///   总质量 = ratingCurve(单话比值)。
///   大崩坏（标签）= 崩坏 ≥ max(majorBreakdownMin, 判定次数 × majorBreakdownPermille‰)；
///   神作画 = 作画质量 ≥ godAnimationThreshold、作画崩坏比例 < godAnimationMaxBreakdownPermille‰、不是大崩坏、档位允许。
///   NoQuality 话型（总集篇）只置 QualitySettled，不算质量。
/// 作品层用比值（RatioScale = 1000 = 刚好达到基准），见 WorkEvaluationSystem。
/// </summary>
public static class QualitySystem
{
    /// <summary>v0.31：单话 / 作品比值的分母（1000‰ = 刚好达到市场基准）。</summary>
    public const int RatioScale = 1000;

    // ---- 刻度换算 ----

    /// <summary>有效技能 → 分值。</summary>
    public static int SkillValue(BalanceDef balance, int skill) => Capacity.Interpolate(balance.Score.SkillValueCurve, Math.Max(0, skill));

    /// <summary>作品比值的分母（v0.31 起恒为 RatioScale）。作品分 / 单话分都已经是相对基准的比值。</summary>
    public static int Benchmark(GameState state, AnimeWork work) => RatioScale;

    /// <summary>基准技能分值（v0.31）：普通 TV 动画每点工作量值多少分值 = benchmarkBase × 年增长 × 同季竞品浮动。</summary>
    public static int BenchmarkSkillValue(GameState state, AnimeWork work)
    {
        ScoreBalanceDef score = state.Data.Balance.Score;
        int week = work.AirStartWeekIndex > 0 ? work.AirStartWeekIndex : state.WeekIndex;
        int year = GameClock.GetDate(week, state.StartYear).Year;
        long value = score.BenchmarkBase;
        for (int y = score.BenchmarkAnchorYear; y < year && y < score.BenchmarkAnchorYear + 200; y++)
        {
            value = value * (1000 + score.BenchmarkYearGrowth) / 1000;
        }

        value = value * (1000 + CompetitionSystem.Swing(state, work)) / 1000; // v0.27：读同季对手（没有业界时退回种子抖动）
        return (int)Math.Max(1, Math.Min(int.MaxValue, value));
    }

    /// <summary>一道工序的基准分（v0.31）= BenchmarkLoad × 基准技能分值 ÷ contributionDivisor。没记基准工作量的按 WorkloadTotal。</summary>
    public static int ProcessBenchmark(GameState state, AnimeWork work, ProcessState process) =>
        ProcessBenchmark(state, work, process, BenchmarkSkillValue(state, work));

    /// <summary>
    /// 同上，基准技能分值由调用方先算好（同季竞品浮动要扫业界，一话 / 一部里只算一次）。
    /// v0.34：× 业界工艺代倍率（作品立项时冻结的 CraftEra；不开研究 / 剧本 = 1000，见 ResearchSystem.BenchmarkCraftPermille）。
    /// </summary>
    private static int ProcessBenchmark(GameState state, AnimeWork work, ProcessState process, int benchmarkSkillValue)
    {
        int load = process.BenchmarkLoad > 0 ? process.BenchmarkLoad : process.WorkloadTotal;
        long value = (long)load * benchmarkSkillValue / Math.Max(1, state.Data.Balance.Score.ContributionDivisor);
        value = value * ResearchSystem.BenchmarkCraftPermille(state, work, process.ProcessId) / 1000;
        return (int)Math.Max(1, Math.Min(int.MaxValue, value));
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

    /// <summary>分数 → 质量 0～100（相对基准）。</summary>
    public static int Rating(BalanceDef balance, int score, int benchmark)
    {
        if (score <= 0)
        {
            return 0;
        }

        // 四舍五入到 ‰：基准 × 1.5 取整后差一点也算 1500‰（累加分 / 基准都是取整过的大数）。
        long b = Math.Max(1, benchmark);
        int ratio = (int)Math.Min(1000000, ((long)score * 1000 + b / 2) / b);
        return Clamp(Capacity.Interpolate(balance.Score.RatingCurve, ratio), 0, 100);
    }

    /// <summary>比值‰ → 质量 0～100（单话、作品用）。</summary>
    public static int RatingOfRatio(BalanceDef balance, int ratio) => Rating(balance, ratio, RatioScale);

    /// <summary>「质量 N 点」换成分数：N × 基准 × bonusRatioPerPoint‰（工程包、事件的固定加点）。</summary>
    public static int PointsToScore(BalanceDef balance, int points, int benchmark) =>
        (int)((long)points * benchmark * balance.Score.BonusRatioPerPoint / 1000);

    // ---- 维度加成层（v0.32） ----

    /// <summary>
    /// 软钳：界限以内照算；超出部分的第一段（和界限一样长）只算一半，再往上只算 1/4；低于下限按下限（硬钳）。
    /// 例：界限 300‰ → 400 算 350，600 算 450，800 算 500。
    /// </summary>
    public static int SoftClamp(int value, int softCap, int floor)
    {
        if (value < floor)
        {
            return floor;
        }

        if (value <= softCap)
        {
            return value;
        }

        long over = (long)value - softCap;
        long first = Math.Min(over, Math.Max(1, softCap));
        return (int)Math.Min(int.MaxValue, softCap + first / 2 + (over - first) / 4);
    }

    /// <summary>作品某一维的百分比加成‰（DimensionBonuses 同维相加后软钳）。</summary>
    public static int DimensionPercent(BalanceDef balance, AnimeWork work, string dimension)
    {
        long sum = 0;
        foreach (DimensionBonus bonus in work.DimensionBonuses)
        {
            if (bonus.Dimension == dimension)
            {
                sum += bonus.Permille;
            }
        }

        int raw = (int)Math.Max(int.MinValue, Math.Min(int.MaxValue, sum));
        return SoftClamp(raw, balance.Score.DimensionPercentSoftCap, balance.Score.DimensionPercentFloor);
    }

    /// <summary>
    /// 维度分 = 工序分 × (1 + 维度百分比) + 软钳(固定加点) 换成分；不低于工序分 × (1 + dimensionPercentFloor‰)（下限硬钳，扣不到 0）。
    /// 崩坏不在这一层（整话修正，见 EpisodeBreakdownPenalty）。
    /// </summary>
    private static int DimensionValue(BalanceDef balance, AnimeWork work, string? dimension, long score, int bonusPoints, int benchmark, int extraTenths = 0)
    {
        ScoreBalanceDef s = balance.Score;
        int percent = dimension is null ? 0 : DimensionPercent(balance, work, dimension);
        // v0.36：工序固定加点（整点）+ 看点定分（作品级，十分之一点）按十分之一点相加，再一起过软界限（界限也 × 10）。
        // v0.39：extraTenths = 工作室级固定加点（音效素材库，只在单话维度分里加）。
        long tenths = (long)bonusPoints * 10 + extraTenths + (dimension is null ? 0 : SellingPointSystem.DimensionTenths(work, dimension));
        int clamped = SoftClamp((int)Math.Max(int.MinValue, Math.Min(int.MaxValue, tenths)), s.BonusPointsSoftCap * 10, s.BonusPointsFloor * 10);
        long value = score * (1000 + percent) / 1000 + (long)clamped * benchmark * s.BonusRatioPerPoint / 10000;
        long floor = score * (1000 + s.DimensionPercentFloor) / 1000;
        return (int)Math.Max(0, Math.Min(int.MaxValue, Math.Max(value, floor)));
    }

    private static string? DimensionOf(GameState state, ProcessState process) => state.Data.GetProcess(process.ProcessId)?.SkillDimension;

    // ---- 贡献（每周） ----

    /// <summary>
    /// 员工本周给这道工序做了 points 点：按当时的有效技能算贡献分，记进贡献与工序分。会消耗 PipelineRng（每次一个波动）。
    /// </summary>
    /// 同时按这次跨过的判定点判崩坏（看这个人当时的技能、稳定性、疲劳、加班和本话负担）。调用前 WorkloadDone 已经加上 points。
    /// </summary>
    public static void Contribute(GameState state, AnimeWork work, ProcessState process, ProcessDef def, Employee employee, int points,
        int load = DefaultLoad, bool overtime = false)
    {
        BalanceDef balance = state.Data.Balance;
        // v0.37 一人原画：原画的贡献按指定者的作画技能折算、波动小（没选 = 按自己）。
        Employee? solo = MechanismSystem.SkillSource(state, work, employee, def.SkillDimension);
        int noise = NoisePermille(state, work, def.SkillDimension);
        noise = solo is null ? noise : (int)((long)noise * MechanismSystem.Balance(state).SoloNoisePermille / 1000);
        int skill = (solo ?? employee).Skills.Get(def.SkillDimension) + GenreMasterySystem.SkillBonus(state, work)
            + Noise(balance, employee.Stability, state.PipelineRng, noise);
        int pulled = Pull(state, work, Math.Max(0, skill), outsourced: false);
        int score = Scale(ScoreOf(balance, points, pulled), StaffScorePermille(state, work, employee, process.ProcessId));
        AddContribution(process, employee.Id, null, points, score);
        process.Score = (int)Math.Min(int.MaxValue, (long)process.Score + score);
        int chance = BreakdownChance(balance, pulled, employee.Stability, employee.Fatigue, overtime, load);
        int styleBreak = MechanismSystem.BreakdownPermille(state, work, def.SkillDimension); // v0.37：画风断层之后崩坏变多
        chance = styleBreak == 1000 ? chance : (int)Math.Min(1_000_000, (long)chance * styleBreak / 1000);
        JudgeBreakdowns(state, process, chance > 0 ? (int)((long)chance * CoverageSystem.BreakdownPermille(state, outsourced: false) / 1000) : 0); // v0.40 质量部 100%
    }

    /// <summary>外包公司本周做了 points 点（整话外包、作品订单、事件 assist）。会消耗 PipelineRng。崩坏按公司质量和稳定性判（不算疲劳、加班）。</summary>
    public static void ContributeOutsourced(GameState state, AnimeWork work, ProcessState process, OutsourcerDef outsourcer, int points,
        int load = DefaultLoad)
    {
        BalanceDef balance = state.Data.Balance;
        string? dimension = DimensionOf(state, process);
        int noise = dimension == Dimensions.Animation ? SellingPointSystem.AnimationNoisePermille(state, work) : 1000;
        noise = dimension is null ? noise : (int)((long)noise * PackageNoisePermille(work, dimension) / 1000);
        int skill = Math.Max(0, outsourcer.Quality + Noise(balance, outsourcer.Stability, state.PipelineRng, noise));
        int pulled = Pull(state, work, skill, outsourced: true);
        int score = Scale(ScoreOf(balance, points, pulled),
            (int)((long)(1000 + LeaderBonusFor(state, work) / 2) * ResearchSystem.ContributionCraftPermille(state, work, process.ProcessId, outsourced: true) / 1000));
        AddContribution(process, 0, outsourcer.Id, points, score);
        process.Score = (int)Math.Min(int.MaxValue, (long)process.Score + score);
        int chance = BreakdownChance(balance, pulled, outsourcer.Stability, 0, false, load);
        JudgeBreakdowns(state, process, chance > 0 ? (int)((long)chance * CoverageSystem.BreakdownPermille(state, outsourced: true) / 1000) : 0); // v0.40 质量部 60% / 100%
    }

    /// <summary>员工贡献的波动倍率‰：题材熟练度（v0.27.2）× 作画维度的稳定技法（v0.36 统一设计语言）× 部门包的降波动（v0.39 色彩摄影监修）。</summary>
    private static int NoisePermille(GameState state, AnimeWork work, string dimension)
    {
        int permille = GenreMasterySystem.NoisePermille(state, work);
        permille = dimension == Dimensions.Animation ? (int)((long)permille * SellingPointSystem.AnimationNoisePermille(state, work) / 1000) : permille;
        return (int)((long)permille * PackageNoisePermille(work, dimension) / 1000);
    }

    /// <summary>v0.39 部门包的降波动倍率‰（1000 = 不变）。</summary>
    private static int PackageNoisePermille(AnimeWork work, string dimension) =>
        work.NoiseCut.TryGetValue(dimension, out int cut) ? Math.Max(100, 1000 - cut) : 1000;

    /// <summary>没传话型负担时按日常回（负担 2，负担系数 ×1.0）。</summary>
    public const int DefaultLoad = 2;

    /// <summary>这一话的话型负担（总集篇 / 找不到话型按默认）。</summary>
    public static int EpisodeLoad(GameState state, Episode episode) =>
        state.Data.GetEpisodeType(episode.EpisodeTypeId)?.Load ?? DefaultLoad;

    /// <summary>没做完的工序交片时折算的崩坏 = 没做的判定次数 × shortfallBreakdownPermille‰。</summary>
    public static int ShortfallBreakdowns(BalanceDef balance, ProcessState process)
    {
        int missing = CheckCount(balance, process) - process.WorkloadDone / Math.Max(1, balance.Score.BreakdownCheckPoints);
        return missing <= 0 ? 0 : missing * balance.Score.ShortfallBreakdownPermille / 1000;
    }

    /// <summary>大崩坏 = 全话崩坏 ≥ max(majorBreakdownMin, 全话判定次数 × majorBreakdownPermille‰)。</summary>
    public static bool IsMajorBreakdown(ScoreBalanceDef s, int spots, int checks) =>
        spots > 0 && spots >= Math.Max(s.MajorBreakdownMin, checks * s.MajorBreakdownPermille / 1000);

    private static ProcessState? AnimationProcess(GameState state, Episode episode)
    {
        foreach (ProcessDef def in state.Data.Processes)
        {
            if (def.SkillDimension == Dimensions.Animation)
            {
                return episode.Processes.Find(p => p.ProcessId == def.Id);
            }
        }

        return null;
    }

    /// <summary>纯外包工序（配音）本周推进了 points 点：按音響監督 / 外包录音的水平记分（没有贡献记录，不抽随机数）。</summary>
    public static void ContributePureOutsourced(GameState state, AnimeWork work, ProcessState process, ProcessDef def, int points)
    {
        // v0.34：配音的工艺按本社的代（录音工艺是自己的设备和流程）。
        int score = Scale(ScoreOf(state.Data.Balance, points, PureOutsourcedLevel(state, def)),
            ResearchSystem.ContributionCraftPermille(state, work, process.ProcessId, outsourced: false));
        process.Score = (int)Math.Min(int.MaxValue, (long)process.Score + score);
    }

    /// <summary>贡献分 = 点数 × skillValue(有效技能) ÷ contributionDivisor。</summary>
    public static int ScoreOf(BalanceDef balance, int points, int skill) =>
        (int)Math.Min(int.MaxValue, (long)points * SkillValue(balance, skill) / Math.Max(1, balance.Score.ContributionDivisor));

    /// <summary>
    /// 班长拉高（v0.33 只往上拉，不往下拽；外包贡献只按一半拉：班长管不住外面的人）。
    /// 有效技能 += max(0, 班长水平 − 有效技能) × leaderPull ÷ 1000。
    /// </summary>
    private static int Pull(GameState state, AnimeWork work, int skill, bool outsourced)
    {
        int? leader = LeaderLevelFor(state, work);
        if (leader is null || leader.Value <= skill)
        {
            return skill;
        }

        int pull = outsourced ? state.Data.Balance.LeaderPull / 2 : state.Data.Balance.LeaderPull;
        return Math.Max(0, skill + (leader.Value - skill) * pull / 1000);
    }

    /// <summary>分 × permille‰（整数，向零取整）。</summary>
    private static int Scale(int score, int permille) =>
        permille == 1000 ? score : (int)Math.Min(int.MaxValue, Math.Max(0L, (long)score * permille / 1000));

    /// <summary>
    /// 本社员工每次贡献分的倍率‰ = 职种年代系数 × (1000 + 班长加分) × 工艺代倍率：
    ///   年代系数见 JobEraPermille（v0.33，摄影·CG 2003 年 400‰ → 2020 年 1000‰）；班长加分见 LeaderBonus；
    ///   工艺见 ResearchSystem.ContributionCraftPermille（v0.34，本社这道工序的工艺代）。
    /// </summary>
    public static int StaffScorePermille(GameState state, AnimeWork work, Employee employee, string processId)
    {
        long p = (long)JobEraPermille(state, employee.JobId) * (1000 + LeaderBonusFor(state, work)) / 1000;
        return (int)(p * ResearchSystem.ContributionCraftPermille(state, work, processId, outsourced: false) / 1000);
    }

    /// <summary>职种年代系数‰（jobs.json eraCurve；没配 = 1000）：按当前年份查曲线，两端外取端点值。</summary>
    public static int JobEraPermille(GameState state, string jobId)
    {
        JobDef? job = state.Data.GetJob(jobId);
        if (job is null || job.EraCurve.Count == 0)
        {
            return 1000;
        }

        return Math.Max(0, Capacity.Interpolate(job.EraCurve, EraSystem.Year(state)));
    }

    /// <summary>
    /// 班长加分‰（v0.33，职种重修.md §四第 2 部分）= min(leaderBonusCap, Σ max(0, 八项属性 − leaderBonusThreshold) × leaderBonusPerPoint)。
    /// 提高的是分，不是工作量。
    /// </summary>
    public static int LeaderBonus(BalanceDef balance, Employee leader)
    {
        if (balance.LeaderBonusPerPoint <= 0)
        {
            return 0;
        }

        long over = 0;
        foreach (string dimension in Dimensions.AllEight)
        {
            over += Math.Max(0, leader.Skills.Get(dimension) - balance.LeaderBonusThreshold);
        }

        return (int)Math.Min(balance.LeaderBonusCap, over * balance.LeaderBonusPerPoint);
    }

    /// <summary>这部作品所在团队班长的加分‰（没有班长 = 0）。</summary>
    public static int LeaderBonusFor(GameState state, AnimeWork work)
    {
        Employee? leader = LeaderOf(state, work.TeamId);
        return leader is null ? 0 : LeaderBonus(state.Data.Balance, leader);
    }

    /// <summary>贡献：外包条目在前（按 ID 序数），员工按 Id 升序排在后面。</summary>
    private static void AddContribution(ProcessState process, int employeeId, string? outsourcerId, int points, int score)
    {
        foreach (Contribution c in process.Contributions)
        {
            if (outsourcerId is not null ? c.OutsourcerId == outsourcerId : !c.IsOutsourced && c.EmployeeId == employeeId)
            {
                c.Points += points;
                c.Score = (int)Math.Min(int.MaxValue, (long)c.Score + score);
                return;
            }
        }

        int insertAt = 0;
        while (insertAt < process.Contributions.Count && Before(process.Contributions[insertAt], employeeId, outsourcerId))
        {
            insertAt++;
        }

        process.Contributions.Insert(insertAt, new Contribution { EmployeeId = employeeId, OutsourcerId = outsourcerId, Points = points, Score = score });
    }

    private static bool Before(Contribution existing, int employeeId, string? outsourcerId)
    {
        if (outsourcerId is not null)
        {
            return existing.IsOutsourced && string.CompareOrdinal(existing.OutsourcerId, outsourcerId) < 0;
        }

        return existing.IsOutsourced || existing.EmployeeId < employeeId;
    }

    // ---- 崩坏判定（每周） ----

    /// <summary>
    /// 每次判定的崩坏概率（百万分之一）= 基础 × 技能 × 稳定性 × 疲劳 × 加班 × 负担（崩坏设计.md §二）。
    /// 技能 = 做这份活时的有效技能（含熟练度、波动、班长拉动），和行业平均 50 比。
    /// </summary>
    public static int BreakdownChance(BalanceDef balance, int skill, int stability, int fatigue, bool overtime, int load)
    {
        ScoreBalanceDef s = balance.Score;
        if (s.BreakdownBaseChance <= 0)
        {
            return 0;
        }

        long chance = s.BreakdownBaseChance;
        chance = chance * Capacity.Interpolate(s.BreakdownSkillCurve, Math.Max(0, skill)) / 1000;
        chance = chance * Math.Max(0, s.BreakdownStabilityBase - Clamp(stability, 0, 1000)) / 1000;
        chance = chance * (1000 + (long)s.BreakdownFatigueScale * Clamp(fatigue, 0, balance.MaxFatigue) / Math.Max(1, balance.MaxFatigue)) / 1000;
        if (overtime)
        {
            chance = chance * s.BreakdownOvertimeFactor / 1000;
        }

        chance = chance * Math.Max(0, s.BreakdownLoadBase + s.BreakdownLoadPerLevel * load) / 1000;
        return (int)Math.Min(1_000_000, chance);
    }

    /// <summary>
    /// 按完成量补判崩坏：每满 breakdownCheckPoints 点判一次（重做退回的部分不重复判），每次按 chance（百万分之一）抽一次 PipelineRng。
    /// chance 为 0 时只推进判定计数，不抽随机数。
    /// </summary>
    public static void JudgeBreakdowns(GameState state, ProcessState process, int chance = 0)
    {
        ScoreBalanceDef score = state.Data.Balance.Score;
        int target = process.WorkloadDone / Math.Max(1, score.BreakdownCheckPoints);
        while (process.BreakdownChecks < target)
        {
            process.BreakdownChecks++;
            if (chance > 0 && state.PipelineRng.Next(1_000_000) < chance)
            {
                process.Breakdowns++;
            }
        }
    }

    // ---- 工序 ----

    /// <summary>工序完工（PipelineSystem 调用一次）：写入质量。分数已经在每周贡献里攒好，不抽随机数。</summary>
    public static void CompleteProcess(GameState state, AnimeWork work, ProcessState process, ProcessDef def) =>
        RefreshQuality(state, work, process);

    /// <summary>照现在的做法做完时这道工序的质量 0～100（不写状态、不抽随机数）。测试与旧接口用。</summary>
    public static int ProcessQuality(GameState state, AnimeWork work, ProcessState process, ProcessDef def)
    {
        int bench = ProcessBenchmark(state, work, process);
        int projected = ProjectedScore(state, work, process, def) ?? 0;
        return Rating(state.Data.Balance, DimensionValue(state.Data.Balance, work, def.SkillDimension, projected, process.BonusPoints, bench), bench);
    }

    /// <summary>给工序加「质量 +N」固定加点（事件 bonus、工程包）。已完工的立刻重算质量；没完工的交片时一起算。</summary>
    public static void AddBonus(GameState state, AnimeWork work, ProcessState process, int points)
    {
        process.BonusPoints += points;
        if (process.IsCompleted)
        {
            RefreshQuality(state, work, process);
        }
    }

    /// <summary>工序重开 / 作废：分数、质量、固定加点、崩坏、精修都清零（贡献列表由调用方处理）。</summary>
    public static void ResetProcess(ProcessState process)
    {
        process.Score = 0;
        process.Quality = 0;
        process.BonusPoints = 0;
        process.Breakdowns = 0;
        process.BreakdownChecks = 0;
        process.PolishScore = 0;
        process.RepairPoints = 0;
        process.Repaired = 0;
    }

    /// <summary>工序质量 = Rating(这道工序过维度加成层后的分, 基准)。不含崩坏（整话修正）。</summary>
    internal static void RefreshQuality(GameState state, AnimeWork work, ProcessState process)
    {
        int bench = ProcessBenchmark(state, work, process);
        process.Quality = Rating(state.Data.Balance, DimensionValue(state.Data.Balance, work, DimensionOf(state, process), process.Score, process.BonusPoints, bench), bench);
    }

    /// <summary>全话崩坏处数与判定次数（判定次数 = 各工序工作量 ÷ breakdownCheckPoints 之和）。</summary>
    public static (int Spots, int Checks) EpisodeBreakdowns(BalanceDef balance, Episode episode)
    {
        int spots = 0;
        int checks = 0;
        foreach (ProcessState process in episode.Processes)
        {
            spots += process.Breakdowns;
            checks += process.WorkloadTotal / Math.Max(1, balance.Score.BreakdownCheckPoints);
        }

        return (spots, checks);
    }

    /// <summary>
    /// v0.32 崩坏档（模糊反馈，崩坏设计.md §五）：0 处 = 几乎没有；1～(majorBreakdownMin − 1) = 有一些；到大崩坏门槛以下 = 不少；达到大崩坏门槛 = 很多。
    /// 规则引擎（episode.breakdownTier）读的是事实档，和玩家能不能看到准确处数无关。
    /// </summary>
    public static BreakdownTier TierOf(ScoreBalanceDef s, int spots, int checks) =>
        spots <= 0 ? BreakdownTier.None
        : IsMajorBreakdown(s, spots, checks) ? BreakdownTier.Many
        : spots < s.MajorBreakdownMin ? BreakdownTier.Few
        : BreakdownTier.Some;

    /// <summary>这一话现在的崩坏档（制作中读各工序剩下的处数；交片后处数不再变）。</summary>
    public static BreakdownTier EpisodeTier(BalanceDef balance, Episode episode)
    {
        (int spots, int checks) = EpisodeBreakdowns(balance, episode);
        return TierOf(balance.Score, spots, checks);
    }

    /// <summary>玩家能不能看到每话剩几处崩坏的准确数（崩坏设计.md §五：v0.40 质量部覆盖率 ≥ 20%；不够只给 BreakdownTier 四档）。</summary>
    public static bool BreakdownCountVisible(GameState state) => CoverageSystem.BreakdownCountVisible(state);

    /// <summary>
    /// 整话崩坏扣分‰（完成度层）：全话崩坏处数 ÷ 全话判定次数，查 breakdownPenaltyCurve。
    /// 崩坏镜头落在哪一维观众都看得见，所以不按维度权重摊。
    /// </summary>
    public static int EpisodeBreakdownPenalty(BalanceDef balance, Episode episode)
    {
        (int spots, int checks) = EpisodeBreakdowns(balance, episode);
        if (spots <= 0)
        {
            return 0;
        }

        int ratio = (int)Math.Min(1000, (long)spots * 1000 / Math.Max(1, checks));
        return Clamp(Capacity.Interpolate(balance.Score.BreakdownPenaltyCurve, ratio), 0, 1000);
    }

    /// <summary>这道工序的判定次数 = 总工作量 ÷ breakdownCheckPoints（至少 1）。</summary>
    public static int CheckCount(BalanceDef balance, ProcessState process) =>
        Math.Max(1, process.WorkloadTotal / Math.Max(1, balance.Score.BreakdownCheckPoints));

    /// <summary>崩坏比例‰ = 处数 ÷ 判定次数。</summary>
    public static int BreakdownRatio(BalanceDef balance, ProcessState process) =>
        (int)Math.Min(1000, (long)process.Breakdowns * 1000 / CheckCount(balance, process));

    /// <summary>看板预估：Score = 到目前为止攒下的分（每周往上涨，含固定加点）；Quality = 照现在的做法做完时的质量。</summary>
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

    /// <summary>预估（界面用）：不改状态、不抽随机数。还没有人做的员工工序返回 null。</summary>
    public static ProcessPreview? Preview(GameState state, AnimeWork work, ProcessState process)
    {
        ProcessDef? def = state.Data.GetProcess(process.ProcessId);
        if (def is null)
        {
            return null;
        }

        BalanceDef balance = state.Data.Balance;
        int bench = ProcessBenchmark(state, work, process);
        int sofar = DimensionValue(balance, work, def.SkillDimension, process.Score, process.BonusPoints, bench);
        if (process.IsCompleted)
        {
            return new ProcessPreview(sofar, process.Quality);
        }

        int? projected = ProjectedScore(state, work, process, def);
        return projected is null ? null : new ProcessPreview(sofar,
            Rating(balance, DimensionValue(balance, work, def.SkillDimension, projected.Value, process.BonusPoints, bench), bench));
    }

    /// <summary>预估质量（v0.18 接口，等于 Preview(...).Quality）。</summary>
    public static int? PreviewProcessQuality(GameState state, AnimeWork work, ProcessState process) =>
        Preview(state, work, process)?.Quality;

    /// <summary>
    /// 照现在的速度做完时的工序分：已攒的分 ÷ 已做点数 × 总工作量（不含固定加点）。
    /// 纯外包工序没开工时按现在的音響監督 / 外包水平算；员工工序没人做过 = null。
    /// </summary>
    private static int? ProjectedScore(GameState state, AnimeWork work, ProcessState process, ProcessDef def)
    {
        if (process.IsCompleted)
        {
            return process.Score;
        }

        if (process.WorkloadDone > 0)
        {
            return (int)Math.Min(int.MaxValue, (long)process.Score * process.WorkloadTotal / process.WorkloadDone);
        }

        return def.AllowedJobs.Count == 0 ? ScoreOf(state.Data.Balance, process.WorkloadTotal, PureOutsourcedLevel(state, def)) : null;
    }

    /// <summary>个人波动（每次贡献抽一次）。rng 为 null 时为 0。</summary>
    private static int Noise(BalanceDef balance, int stability, Rng? rng, int permille = 1000)
    {
        int amplitude = (1000 - Clamp(stability, 0, 1000)) * balance.QualityVariance / 1000 * permille / 1000;
        return rng?.Next(-amplitude, amplitude + 1) ?? 0;
    }

    /// <summary>
    /// 纯外包工序（没有可参与职种）的水平。声优演技只进表演层（ScoreSystem），声音维度是音响工程：
    ///   自家有音响部 = 成员（在岗、未休假）的最高声音技能 + 自建录音棚加成（音響監督由自家出）；没有 = outsourcedQuality。
    /// 不吃班长拉动（v0.27 试玩反馈 F11：编剧班长的剧本技能不该把配音分拉高）。
    /// </summary>
    private static int PureOutsourcedLevel(GameState state, ProcessDef def)
    {
        int level = state.Data.Balance.OutsourcedQuality;
        if (def.SkillDimension == Dimensions.Sound && SoundDirectorSkill(state) is int director)
        {
            return Math.Min(100, director + DepartmentSystem.SoundSkillBonus(state)); // v0.39：录音棚是音响部的升级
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
        Employee? leader = LeaderOf(state, work.TeamId);
        return leader is null ? null : LeaderLevel(leader);
    }

    /// <summary>团队的班长（得还在队里）。</summary>
    public static Employee? LeaderOf(GameState state, int teamId)
    {
        Team? team = state.GetTeam(teamId);
        if (team is null || team.LeaderId <= 0)
        {
            return null;
        }

        Employee? leader = FindEmployee(state, team.LeaderId);
        return leader is not null && leader.TeamId == team.Id ? leader : null;
    }

    // ---- 自动精修（每周） ----

    /// <summary>
    /// 自动精修（v0.31 起替代余裕打磨；v0.32 修崩坏改概率、分配规则定稿，崩坏设计.md §四）：
    /// 本周没排上工序的制作组员工（不在部门、没请假、没外派），去本队作品里「全部做完、还没交片」的话上打磨。
    ///   修哪一话：玩家指定精修（Episode.PolishPriority）的优先；同级里交片越早越先修。
    ///   修哪道：职种能做、自己技能最高、还有崩坏没修或该维还没加满的那道；指定了工序且自己能做时修指定的那道。
    ///   点数 = 周产能 × autoPolishEfficiency‰；先修崩坏：每 repairCheckPoints 点判一次（RepairChance，抽 PipelineRng），修失败不产生新崩坏；
    ///   崩坏修完剩下的点按当时技能记分，加到本话该维度基准 × autoPolishCap‰ 为止。不算干活（照常恢复疲劳）。
    /// </summary>
    public static void AutoPolish(GameState state, IReadOnlyDictionary<int, bool> worked, HashSet<int> busy)
    {
        BalanceDef balance = state.Data.Balance;
        ScoreBalanceDef s = balance.Score;
        if (s.AutoPolishEfficiency <= 0)
        {
            return;
        }

        foreach (Employee employee in state.Employees)
        {
            if (worked.ContainsKey(employee.Id) || busy.Contains(employee.Id) || employee.LeaveWeeks > 0)
            {
                continue;
            }

            Team? team = state.GetTeam(employee.TeamId);
            JobDef? job = state.Data.GetJob(employee.JobId);
            if (team is null || team.IsDepartment || job is null)
            {
                continue;
            }

            if (!FindPolishTarget(state, employee, job, team, out AnimeWork? work, out Episode? episode, out ProcessState? process, out ProcessDef? def))
            {
                continue;
            }

            int points = Capacity.WeeklyOutput(employee, balance) * s.AutoPolishEfficiency / 1000;
            if (points <= 0)
            {
                continue;
            }

            int skill = Pull(state, work!, employee.Skills.Get(def!.SkillDimension) + GenreMasterySystem.SkillBonus(state, work!), outsourced: false);
            int repaired = 0;
            if (process!.Breakdowns > 0)
            {
                int pool = process.RepairPoints + points;
                int step = Math.Max(1, s.RepairCheckPoints);
                int chance = RepairChance(balance, skill, employee.Stability, employee.Fatigue);
                while (process.Breakdowns > 0 && pool >= step)
                {
                    pool -= step;
                    if (chance > 0 && state.PipelineRng.Next(1000) < chance)
                    {
                        process.Breakdowns--;
                        process.Repaired++;
                        repaired++;
                    }
                }

                // 崩坏没修完：零头留到下周接着判；修完了：剩下的点照常加分。
                process.RepairPoints = process.Breakdowns > 0 ? pool : 0;
                points = process.Breakdowns > 0 ? 0 : pool;
            }

            int room = PolishRoom(state, work!, episode!, def.SkillDimension, BenchmarkSkillValue(state, work!));
            int score = Math.Min(room, Scale(ScoreOf(balance, points, skill), StaffScorePermille(state, work!, employee, process.ProcessId)));
            if (score > 0)
            {
                process.Score = (int)Math.Min(int.MaxValue, (long)process.Score + score);
                process.PolishScore += score;
            }

            if (repaired > 0 || score > 0)
            {
                RefreshQuality(state, work!, process);
                state.WeekPolish.Add((employee.Id, work!.Id, episode!.EpisodeId, process.ProcessId, repaired, score));
            }
        }
    }

    /// <summary>
    /// 每次修复判定的成功率‰ = repairBaseChance × 技能 × 稳定性 × 疲劳（方向和崩坏相反：技能高、稳、不累越容易修掉），0～1000。
    /// </summary>
    public static int RepairChance(BalanceDef balance, int skill, int stability, int fatigue)
    {
        ScoreBalanceDef s = balance.Score;
        long chance = s.RepairBaseChance;
        if (s.RepairSkillCurve.Count > 0)
        {
            chance = chance * Capacity.Interpolate(s.RepairSkillCurve, Math.Max(0, skill)) / 1000;
        }

        chance = chance * (s.RepairStabilityBase + Clamp(stability, 0, 1000)) / 1000;
        chance = chance * (1000 - (long)s.RepairFatigueScale * Clamp(fatigue, 0, balance.MaxFatigue) / Math.Max(1, balance.MaxFatigue)) / 1000;
        return (int)Math.Max(0, Math.Min(1000, chance));
    }

    /// <summary>精修还能给这一话这一维加多少分 = 本话该维度基准 × autoPolishCap‰ − 该维各工序已加的精修分。</summary>
    private static int PolishRoom(GameState state, AnimeWork work, Episode episode, string dimension, int benchmarkSkillValue)
    {
        int used = 0;
        foreach (ProcessState p in episode.Processes)
        {
            if (DimensionOf(state, p) == dimension)
            {
                used += p.PolishScore;
            }
        }

        long cap = (long)DimensionBenchmark(state, work, episode, dimension, benchmarkSkillValue) * state.Data.Balance.Score.AutoPolishCap / 1000;
        return (int)Math.Max(0, cap - used);
    }

    /// <summary>这一话能不能精修：做完、没交片、是正片、已定档。</summary>
    public static bool CanPolish(Episode e) =>
        e.DeliveryStatus == DeliveryStatus.InProduction && !e.QualitySettled && e.EpisodeNo > 0 && e.BroadcastWeekIndex > 0
        && e.Processes.TrueForAll(p => p.IsCompleted);

    /// <summary>先在玩家指定精修的话里找，找不到再在所有可修的话里找；同级里交片早的先修。</summary>
    private static bool FindPolishTarget(GameState state, Employee employee, JobDef job, Team team,
        out AnimeWork? work, out Episode? episode, out ProcessState? process, out ProcessDef? def) =>
        FindPolishTarget(state, employee, job, team, priorityOnly: true, out work, out episode, out process, out def)
        || FindPolishTarget(state, employee, job, team, priorityOnly: false, out work, out episode, out process, out def);

    private static bool FindPolishTarget(GameState state, Employee employee, JobDef job, Team team, bool priorityOnly,
        out AnimeWork? work, out Episode? episode, out ProcessState? process, out ProcessDef? def)
    {
        work = null;
        episode = null;
        process = null;
        def = null;
        int bestDeadline = int.MaxValue;
        foreach (AnimeWork w in state.Works)
        {
            if (w.TeamId != team.Id)
            {
                continue;
            }

            int? skillValue = null;
            foreach (Episode e in w.Episodes)
            {
                if ((priorityOnly && !e.PolishPriority) || e.BroadcastWeekIndex >= bestDeadline || !CanPolish(e))
                {
                    continue;
                }

                skillValue ??= BenchmarkSkillValue(state, w); // 只有真有做完的话时才算（要扫业界）
                if (PickPolishProcess(state, employee, job, w, e, skillValue.Value, out ProcessState? pick, out ProcessDef? pickDef))
                {
                    work = w;
                    episode = e;
                    process = pick;
                    def = pickDef;
                    bestDeadline = e.BroadcastWeekIndex;
                }
            }
        }

        return process is not null;
    }

    /// <summary>这一话里修哪道：指定了工序且自己能做、还有活 → 指定的；否则职种能做的里面自己技能最高的那道。</summary>
    private static bool PickPolishProcess(GameState state, Employee employee, JobDef job, AnimeWork work, Episode episode, int skillValue,
        out ProcessState? pick, out ProcessDef? pickDef)
    {
        pick = null;
        pickDef = null;
        int pickSkill = -1;
        foreach (ProcessState p in episode.Processes)
        {
            ProcessDef? d = state.Data.GetProcess(p.ProcessId);
            if (d is null || !job.Processes.Contains(d.Id)
                || (p.Breakdowns == 0 && PolishRoom(state, work, episode, d.SkillDimension, skillValue) <= 0))
            {
                continue;
            }

            if (episode.PolishProcessId == d.Id)
            {
                pick = p;
                pickDef = d;
                return true;
            }

            int skill = employee.Skills.Get(d.SkillDimension);
            if (skill > pickSkill)
            {
                pick = p;
                pickDef = d;
                pickSkill = skill;
            }
        }

        return pick is not null;
    }

    // ---- 读旧档（v29 及以前，平均制） ----

    /// <summary>
    /// v0.31 读旧档：把平均制的分数换成累加制（GameState.Restore 在迁移到 v30 后调用一次，只对 v29 及以前的存档）。
    ///   已结算的话 / 已评价的作品：旧分 ÷ 旧基准 = 比值，原样保留评价（单话分、作品分改存比值‰，作品基准改 1000）；
    ///     维度分不动，维度基准按旧作品基准回填（维度质量 = 旧值）。
    ///   没交片的话：基准工作量 = 这一话旧档位下的工作量 × 作品档基准‰ ÷ 作品档工作量‰（近似）；
    ///     贡献分按员工现在的技能补算（旧档没记当时的技能），工序分 = Σ贡献分（配音 = 完成量 × 现在的音響監督水平）；已完工的重算质量。
    ///   余裕打磨（PolishBonus）不迁移：还没交片的话改由自动精修接着磨。
    /// </summary>
    public static void MigrateFromAverage(GameState state)
    {
        BalanceDef balance = state.Data.Balance;
        foreach (AnimeWork work in state.Works)
        {
            // 旧作品基准（v0.27.8 起）= benchmarkBase × 年增长 × 同季竞品 × 年代工作量。
            int oldBench = work.Evaluated && work.Benchmark > 0
                ? work.Benchmark
                : (int)Math.Max(1, (long)BenchmarkSkillValue(state, work) * work.EraWorkloadPermille / 1000);
            BudgetTierDef? tier = BudgetSystem.TierOf(state, work);
            foreach (Episode episode in work.Episodes)
            {
                if (episode.QualitySettled)
                {
                    if (episode.Quality.Count > 0)
                    {
                        episode.Score = (int)((long)episode.Score * RatioScale / oldBench);
                        episode.CraftScore = (int)((long)episode.CraftScore * RatioScale / oldBench);
                        episode.DimensionBenchmarks.Clear();
                        foreach (int _ in episode.DimensionScores)
                        {
                            episode.DimensionBenchmarks.Add(oldBench);
                        }
                    }

                    continue;
                }

                BudgetTierDef? own = BudgetSystem.TierDef(balance, episode.LegacyBudgetTier);
                foreach (ProcessState process in episode.Processes)
                {
                    ProcessDef? def = state.Data.GetProcess(process.ProcessId);
                    if (def is null)
                    {
                        continue;
                    }

                    if (process.BenchmarkLoad <= 0)
                    {
                        long standard = (long)process.WorkloadTotal * 1000 / Math.Max(1, BudgetSystem.WorkloadPermille(own, def.Id));
                        process.BenchmarkLoad = (int)Math.Max(1, standard * BudgetSystem.BenchmarkPermille(tier, def.Id) / 1000);
                    }

                    long sum = 0;
                    foreach (Contribution c in process.Contributions)
                    {
                        if (c.Score <= 0 && c.Points > 0)
                        {
                            int skill = c.IsOutsourced
                                ? state.Data.GetOutsourcer(c.OutsourcerId!)?.Quality ?? balance.OutsourcedQuality
                                : FindEmployee(state, c.EmployeeId)?.Skills.Get(def.SkillDimension) ?? balance.OutsourcedQuality;
                            c.Score = ScoreOf(balance, c.Points, Pull(state, work, skill, c.IsOutsourced));
                        }

                        sum += c.Score;
                    }

                    process.Score = def.AllowedJobs.Count == 0
                        ? ScoreOf(balance, process.WorkloadDone, PureOutsourcedLevel(state, def))
                        : (int)Math.Min(int.MaxValue, sum);
                    process.BreakdownChecks = process.WorkloadDone / Math.Max(1, balance.Score.BreakdownCheckPoints);
                    if (process.IsCompleted)
                    {
                        RefreshQuality(state, work, process);
                    }
                }
            }

            if (work.Evaluated)
            {
                work.AggregateScore = (int)((long)work.AggregateScore * RatioScale / oldBench);
                work.Score = (int)((long)work.Score * RatioScale / oldBench);
                work.Benchmark = RatioScale;
            }
        }
    }

    // ---- 单话 ----

    /// <summary>交片时结算单话质量（一次）。已结算则跳过。不抽随机数。</summary>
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
        ScoreBalanceDef s = balance.Score;

        // 缺工作量折算崩坏：没做的判定次数 × shortfallBreakdownPermille‰ 记为崩坏（没修没补就送播的镜头），落在缺的那道工序（= 那一维）。
        foreach (ProcessState process in episode.Processes)
        {
            if (!process.IsCompleted)
            {
                process.Breakdowns += ShortfallBreakdowns(balance, process);
            }
        }

        (int spots, int checks) = EpisodeBreakdowns(balance, episode);

        episode.Quality.Clear();
        episode.DimensionScores.Clear();
        episode.DimensionBenchmarks.Clear();
        int skillValue = BenchmarkSkillValue(state, work);
        foreach (string dimension in Dimensions.All)
        {
            (int score, int bench) = DimensionScore(state, work, episode, dimension, projected: false, skillValue);
            episode.DimensionScores.Add(score);
            episode.DimensionBenchmarks.Add(bench);
            episode.Quality.Add(Rating(balance, score, bench));
        }

        episode.CraftScore = WeightedRatio(s, type, episode.DimensionScores, episode.DimensionBenchmarks);
        episode.ScoreFactors.Clear();
        ScoreSystem.EpisodeFactors(state, work, episode, type, episode.ScoreFactors);
        episode.Score = ScoreSystem.Apply(s, episode.CraftScore, episode.ScoreFactors, ScoreLayers.Episode);
        episode.OverallQuality = RatingOfRatio(balance, episode.Score);

        episode.BreakdownCount = spots;
        episode.MajorBreakdown = IsMajorBreakdown(s, spots, checks);
        episode.Breakdown = episode.MajorBreakdown; // 观众印象、评论、事件、BD 修正读的「作画崩坏」= 大崩坏；小崩坏读 BreakdownCount
        int animationIndex = IndexOf(Dimensions.Animation);
        ProcessState? animation = AnimationProcess(state, episode);
        bool cleanAnimation = animation is null || BreakdownRatio(balance, animation) < s.GodAnimationMaxBreakdownPermille;
        episode.GodAnimation = cleanAnimation && !episode.MajorBreakdown && episode.Quality[animationIndex] >= balance.GodAnimationThreshold
            && BudgetSystem.AllowsGodAnimation(state, work); // v0.25：泡面、节约张数不够，画不出神作画
        // v0.39 神曲：做了插入曲、配音质量过线（和神作画一样是交片时的标记，不另抽随机数）。
        episode.GodSong = episode.InsertSong && episode.Quality[IndexOf(Dimensions.Sound)] >= balance.Department.GodSongThreshold;

        state.PendingEvents.Add(new EpisodeQualitySettledEvent(
            state.WeekIndex, work.Title, episode.EpisodeId, episode.EpisodeNo,
            episode.Quality, episode.OverallQuality, episode.Breakdown, episode.GodAnimation) { GodSong = episode.GodSong });
    }

    /// <summary>
    /// v0.39 BD 修正后的单话质量：全话崩坏少 fixedSpots 处时的总质量（重算崩坏那一条因子，其余因子照旧）。不改状态、不抽随机数。
    /// </summary>
    public static int BdQuality(GameState state, AnimeWork work, Episode episode, int fixedSpots)
    {
        BalanceDef balance = state.Data.Balance;
        (int spots, int checks) = EpisodeBreakdowns(balance, episode);
        int left = Math.Max(0, spots - fixedSpots);
        int penalty = left <= 0 ? 0 : Clamp(Capacity.Interpolate(balance.Score.BreakdownPenaltyCurve, (int)Math.Min(1000, (long)left * 1000 / Math.Max(1, checks))), 0, 1000);
        var factors = new List<ScoreFactor>(episode.ScoreFactors.Count);
        foreach (ScoreFactor f in episode.ScoreFactors)
        {
            factors.Add(f.Id == ScoreFactorIds.Breakdown ? new ScoreFactor { Id = f.Id, Layer = f.Layer, Value = -penalty, Arg = f.Arg } : f);
        }

        return Math.Max(episode.OverallQuality, RatingOfRatio(balance, ScoreSystem.Apply(balance.Score, episode.CraftScore, factors, ScoreLayers.Episode)));
    }

    /// <summary>
    /// 单话质量预估（v0.25，问题清单 #7）：照现在的速度做完时的成片质量，含已判的崩坏、固定加点、单话因子层；不改状态、不抽随机数。
    /// 已结算返回结算值；总集篇、或还有员工工序没人做过时返回 null。不含之后的精修、事件和缺工作量折算的崩坏。
    /// </summary>
    public static int? EstimateEpisode(GameState state, AnimeWork work, Episode episode)
    {
        if (episode.QualitySettled)
        {
            return episode.Quality.Count > 0 ? episode.OverallQuality : null;
        }

        EpisodeTypeDef? type = state.Data.GetEpisodeType(episode.EpisodeTypeId);
        if (type is null || type.NoQuality)
        {
            return null;
        }

        var scores = new List<int>();
        var benches = new List<int>();
        int skillValue = BenchmarkSkillValue(state, work);
        foreach (string dimension in Dimensions.All)
        {
            (int score, int bench) = DimensionScore(state, work, episode, dimension, projected: true, skillValue);
            if (score < 0)
            {
                return null;
            }

            scores.Add(score);
            benches.Add(bench);
        }

        int craft = WeightedRatio(state.Data.Balance.Score, type, scores, benches);
        var factors = new List<ScoreFactor>();
        ScoreSystem.EpisodeFactors(state, work, episode, type, factors);
        return RatingOfRatio(state.Data.Balance, ScoreSystem.Apply(state.Data.Balance.Score, craft, factors, ScoreLayers.Episode));
    }

    /// <summary>
    /// 维度分与基准（v0.32）：该维度所有工序的分、固定加点、基准相加，再过维度加成层（百分比和固定加点各软钳一次）。
    /// projected = true 时按「照现在的速度做完」外推，员工工序没人做过返回 (-1, 1)。这一话没有该维度的工序 = (0, 1)。
    /// </summary>
    private static (int Score, int Benchmark) DimensionScore(GameState state, AnimeWork work, Episode episode, string dimension, bool projected, int skillValue)
    {
        long raw = 0;
        long bench = 0;
        int points = 0;
        bool any = false;
        foreach (ProcessDef def in state.Data.Processes)
        {
            if (def.SkillDimension != dimension)
            {
                continue;
            }

            ProcessState? process = episode.Processes.Find(p => p.ProcessId == def.Id);
            if (process is null)
            {
                continue;
            }

            int score = process.Score;
            if (projected)
            {
                int? p = ProjectedScore(state, work, process, def);
                if (p is null)
                {
                    return (-1, 1);
                }

                score = p.Value;
            }

            any = true;
            raw += score;
            bench += ProcessBenchmark(state, work, process, skillValue);
            points += process.BonusPoints;
        }

        if (!any)
        {
            return (0, 1);
        }

        int benchmark = (int)Math.Max(1, Math.Min(int.MaxValue, bench));
        int extra = dimension == Dimensions.Sound ? DepartmentSystem.SfxLibraryTenths(state) : 0; // v0.39 音效素材库
        return (DimensionValue(state.Data.Balance, work, dimension, raw, points, benchmark, extra), benchmark);
    }

    /// <summary>本话某一维的基准分（该维度各工序基准之和）。精修上限按它算。</summary>
    private static int DimensionBenchmark(GameState state, AnimeWork work, Episode episode, string dimension, int skillValue)
    {
        long bench = 0;
        foreach (ProcessState process in episode.Processes)
        {
            if (DimensionOf(state, process) == dimension)
            {
                bench += ProcessBenchmark(state, work, process, skillValue);
            }
        }

        return (int)Math.Max(1, Math.Min(int.MaxValue, bench));
    }

    /// <summary>某一维在这种话里的实际权重 = 底权重 + 话型卡权重 × 偏重倍数（每一维至少有底权重）。</summary>
    public static int DimensionWeight(ScoreBalanceDef s, EpisodeTypeDef type, string dimension) =>
        s.DimensionBaseWeight + (type.DimensionWeights.TryGetValue(dimension, out int w) ? w : 0) * s.DimensionFocusWeight;

    /// <summary>制作比值‰ = Σ(实际权重 × 维度分 × 1000 ÷ 维度基准) ÷ Σ实际权重。</summary>
    private static int WeightedRatio(ScoreBalanceDef s, EpisodeTypeDef type, List<int> scores, List<int> benches)
    {
        long weighted = 0;
        long weightSum = 0;
        for (int i = 0; i < Dimensions.All.Count; i++)
        {
            int weight = DimensionWeight(s, type, Dimensions.All[i]);
            weighted += (long)weight * Math.Min(1000000, (long)scores[i] * 1000 / Math.Max(1, benches[i]));
            weightSum += weight;
        }

        return weightSum <= 0 ? 0 : (int)(weighted / weightSum);
    }

    /// <summary>班长水平 = 八项属性里最高的一项（v0.33；之前只看五项制作技能）。</summary>
    public static int LeaderLevel(Employee leader) => leader.Skills.Top();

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
