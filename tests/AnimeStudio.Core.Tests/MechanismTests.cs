using System;
using System.Collections.Generic;
using System.Linq;
using AnimeStudio.Core.Data;
using AnimeStudio.Core.Model;
using AnimeStudio.Core.Sim;
using Xunit;

namespace AnimeStudio.Core.Tests;

/// <summary>
/// v0.37 看点·机制（看点设计.md 第四节）：10 张专属卡的摆放与成 / 败、烂尾、一人原画（画风断层）、赞助商、抄袭描摹、ED 舞蹈、存档字段。
/// 判定值 = 本话比值 − 950 + 噪声（±60）+ 每条前后条件 ±100；碰到失败触发直接大败。
/// </summary>
public class MechanismTests
{
    private static GameData Data => TestEnv.LoadRealData();

    /// <summary>默认季（1 引入 2 日常 3 事件 4 角色 5 日常 6 关系 7 事件 8 转折 9 泳装 10 高潮 11 角色 12 收尾）上改几话。</summary>
    private static string[] Season(params (int No, string Type)[] at)
    {
        string[] types = (string[])ScenarioSetup.DefaultSeason.Clone();
        foreach ((int no, string type) in at)
        {
            types[no - 1] = type;
        }

        return types;
    }

    /// <summary>不开研究的场景：一部 12 话作品（校园日常 × 史前），选这些技法；各话比值 1000、五维质量 50。</summary>
    private static (GameState State, AnimeWork Work) Scene(string[] types, params string[] techniques)
    {
        var state = new GameState(2003, 42, Data);
        string[] qualified = techniques.Select(t => ContentIds.Qualify(t)).ToArray();
        AnimeWork work = ProductionSetup.CreateWork(state, "作品", 30, MechanismSystem.ResolveEpisodeTypes(state.Data, types, qualified));
        work.ElementIds.AddRange(ScenarioSetup.DefaultElements);
        SellingPointSystem.Apply(state, work, Array.Empty<string>(), techniques, charge: false);
        MechanismSystem.Apply(state, work);
        foreach (Episode e in work.Episodes)
        {
            e.Score = 1000;
            e.Quality.AddRange(new[] { 50, 50, 50, 50, 50 });
        }

        return (state, work);
    }

    private static Episode Ep(AnimeWork work, int no) => work.Episodes.First(e => e.EpisodeNo == no);

    /// <summary>播第 no 话（只走机制系统），返回这一话的 wom-mechanism。</summary>
    private static int Air(GameState state, AnimeWork work, int no, int score = 1000)
    {
        Episode e = Ep(work, no);
        e.Score = score;
        var factors = new List<ScoreFactor>();
        MechanismSystem.OnEpisodeAired(state, work, e, factors);
        e.WomFactors.AddRange(factors);
        return factors.Where(f => f.Id == ScoreFactorIds.WomMechanism).Sum(f => f.Value);
    }

    private static MechanismCardDef Card(GameState state, string id) => MechanismSystem.Card(state, id)!;

    private static int Strength(GameState state, AnimeWork work, string technique) => MechanismSystem.StrengthPermille(state, work, ContentIds.Qualify(technique));

    // ---- 摆放 ----

    [Fact]
    public void Embedded_TwistAndFinale_PlacedAutomatically_AndCannotBeSwappedAway()
    {
        (GameState state, AnimeWork work) = Scene(ScenarioSetup.DefaultSeason, "episode3-twist", "op-callback");
        Assert.Equal(EpisodeTypeIds.Twist, Ep(work, 3).EpisodeTypeId);
        Assert.Equal(EpisodeTypeIds.OpFinale, Ep(work, 12).EpisodeTypeId);
        Assert.Contains("不能换", CardSystem.Validate(state, work, Ep(work, 3), EpisodeTypeIds.Daily, Array.Empty<int>()));
        Assert.Contains("固定在", CardSystem.Validate(state, work, Ep(work, 5), EpisodeTypeIds.Twist, Array.Empty<int>()));
        Assert.Null(CardSystem.Validate(state, work, Ep(work, 5), EpisodeTypeIds.Event, Array.Empty<int>()));

        // 意识流结局和 OP 回收互斥（selling_points 成对互斥）；话数不够 3 话不能选第三集反转。
        Assert.NotNull(SellingPointSystem.Validate(state, Array.Empty<string>(), new[] { "stream-ending", "op-callback" }, null));
        Assert.Contains("至少 3 话", MechanismSystem.PlacementError(state.Data, new[] { EpisodeTypeIds.Intro, EpisodeTypeIds.Finale }, new[] { "core:episode3-twist" }));
    }

    [Fact]
    public void Placement_ExclusiveNeedsTechnique_AfterLoop_SecondHalf_Run()
    {
        GameData data = Data;
        string[] loop = { "core:time-loop" };
        Assert.Contains("专属卡", MechanismSystem.PlacementError(data, Season((5, EpisodeTypeIds.Loop)), Array.Empty<string>()));
        Assert.Contains("前面要有循环回", MechanismSystem.PlacementError(data, Season((5, EpisodeTypeIds.LoopBreak), (6, EpisodeTypeIds.Loop)), loop));
        Assert.Null(MechanismSystem.PlacementError(data, Season((5, EpisodeTypeIds.Loop), (6, EpisodeTypeIds.LoopBreak)), loop));
        Assert.Contains("只能放后半", MechanismSystem.PlacementError(data, Season((3, EpisodeTypeIds.Reveal)), new[] { "core:unreliable-narrator" }));
        Assert.Contains("连着放", MechanismSystem.PlacementError(data, Season((5, EpisodeTypeIds.Repeat)), new[] { "core:malicious-repeat" }));
        Assert.Null(MechanismSystem.PlacementError(data, Season((5, EpisodeTypeIds.Repeat), (6, EpisodeTypeIds.Repeat)), new[] { "core:malicious-repeat" }));

        // 下拉：只列作品技法的摆放类专属卡，嵌入类不列。
        Assert.DoesNotContain(MechanismSystem.Choices(data, Array.Empty<string>()), t => t.IsExclusive);
        List<EpisodeTypeDef> withLoop = MechanismSystem.Choices(data, new[] { "core:time-loop", "core:episode3-twist" });
        Assert.Contains(withLoop, t => t.Id == EpisodeTypeIds.Loop);
        Assert.Contains(withLoop, t => t.Id == EpisodeTypeIds.LoopBreak);
        Assert.DoesNotContain(withLoop, t => t.Id == EpisodeTypeIds.Twist);
    }

    [Fact]
    public void CreateWork_EmbedsTwist_AndRejectsBadPlacement()
    {
        var state = new GameState(2003, 7, Data);
        var sim = new Simulation(state);
        CreateWorkCommand Make(string[] types, params string[] techniques) => new()
        {
            Title = "机制" + state.Works.Count + types.Length + techniques.Length,
            ElementIds = ScenarioSetup.DefaultElements,
            Cast = ScenarioSetup.DefaultCast.Select((c, i) => new CastSpec { Name = c.Name, ArchetypeId = c.ArchetypeId, Role = c.Role, Position = ScenarioSetup.DefaultPositions[i] }).ToArray(),
            EpisodeTypeIds = types,
            AirStartWeekIndex = state.WeekIndex + 11,
            TechniqueIds = techniques,
        };

        Assert.Contains("只能放后半", sim.TryApplyCommand(Make(Season((2, "reveal")), "unreliable-narrator")));
        Assert.Null(sim.TryApplyCommand(Make(ScenarioSetup.DefaultSeason, "episode3-twist")));
        Assert.Equal(EpisodeTypeIds.Twist, Ep(state.Works[0], 3).EpisodeTypeId);
    }

    // ---- 专属卡判定：每张卡成 / 败 ----

    [Fact]
    public void Twist_CalmOpening_Succeeds_TenseOpening_FailsAndKeepsHurting()
    {
        (GameState state, AnimeWork work) = Scene(ScenarioSetup.DefaultSeason, "episode3-twist");
        Assert.Equal(Card(state, "twist").Success.Wom * Strength(state, work, "episode3-twist") / 1000, Air(state, work, 3));
        Assert.Equal(MechanismResults.Success, Ep(work, 3).MechanismResult);
        Assert.Contains("twist-success", work.Tags);

        (GameState s2, AnimeWork bad) = Scene(Season((1, EpisodeTypeIds.Climax)), "episode3-twist");
        Assert.Equal(Card(s2, "twist").Fail.Wom, Air(s2, bad, 3));
        Assert.Equal(MechanismResults.BigFail, Ep(bad, 3).MechanismResult);
        Assert.Contains("没有反差", Ep(bad, 3).MechanismNote);
        Assert.Equal(Card(s2, "twist").Fail.WomAfter, Air(s2, bad, 5)); // 受骗观众之后每话还扣
    }

    [Fact]
    public void StreamFinale_MovesCoreFansAndTail_NotWom()
    {
        (GameState state, AnimeWork work) = Scene(ScenarioSetup.DefaultSeason, "stream-ending");
        Assert.Equal(0, Air(state, work, 12)); // 终话不动口碑
        Assert.Equal(MechanismResults.Success, Ep(work, 12).MechanismResult);
        Assert.Equal(Card(state, "stream-finale").Success.CoreFans, MechanismSystem.CoreFanPermille(state, work));
        Assert.Equal(Card(state, "stream-finale").Success.Tail, MechanismSystem.TailPermille(state, work));

        (GameState s2, AnimeWork bad) = Scene(Season((10, EpisodeTypeIds.Daily)), "stream-ending");
        Air(s2, bad, 12);
        Assert.Equal(MechanismResults.BigFail, Ep(bad, 12).MechanismResult);
        MechanismEffectDef fail = Card(s2, "stream-finale").Fail;
        Assert.Equal(fail.CoreFans, MechanismSystem.CoreFanPermille(s2, bad));
        Assert.Equal(fail.Evaluation, MechanismSystem.EvaluationFactor(s2, bad));
        Assert.True(MechanismSystem.TailPermille(s2, bad) > 0); // 烂尾也出梗：长尾小加
    }

    [Fact]
    public void OpFinale_NeedsClimaxAndGoodSound()
    {
        (GameState state, AnimeWork work) = Scene(ScenarioSetup.DefaultSeason, "op-callback");
        Ep(work, 12).Quality[4] = 70;
        Air(state, work, 12);
        Assert.Equal(MechanismResults.Success, Ep(work, 12).MechanismResult);
        Assert.True(MechanismSystem.CoreFanPermille(state, work) > 0);

        (GameState s2, AnimeWork bad) = Scene(Season((10, EpisodeTypeIds.Daily)), "op-callback");
        Air(s2, bad, 12);
        Assert.Equal(MechanismResults.BigFail, Ep(bad, 12).MechanismResult);
        Assert.Contains("尬燃", Ep(bad, 12).MechanismNote);
        Assert.Equal(Card(s2, "op-finale").Fail.Evaluation, MechanismSystem.EvaluationFactor(s2, bad));
    }

    [Fact]
    public void Loop_DiminishingThenTired_LoopBreakScalesWithLoops_MissingBreakIsBadEnding()
    {
        string[] types = Season((4, EpisodeTypeIds.Loop), (5, EpisodeTypeIds.Loop), (6, EpisodeTypeIds.Loop), (7, EpisodeTypeIds.Loop), (8, EpisodeTypeIds.LoopBreak));
        (GameState state, AnimeWork work) = Scene(types, "time-loop");
        int strength = Strength(state, work, "time-loop");
        int first = Air(state, work, 4);
        int third = Air(state, work, 6);
        Assert.True(first > third && third > 0, $"{first} > {third} > 0");
        Assert.Equal(Card(state, "loop").Fail.Wom, Air(state, work, 7)); // 第 4 张：重复疲劳
        Assert.Equal(MechanismResults.BigFail, Ep(work, 7).MechanismResult);
        Assert.Equal(Card(state, "loop-break").Success.Wom * strength / 1000 * 4, Air(state, work, 8));
        Assert.Equal(0, MechanismSystem.EvaluationFactor(state, work));

        (GameState s2, AnimeWork unbroken) = Scene(Season((4, EpisodeTypeIds.Loop), (5, EpisodeTypeIds.Loop)), "time-loop");
        MechanismEffectDef missing = Card(s2, "loop-break").Missing;
        Assert.Equal(missing.Evaluation, MechanismSystem.EvaluationFactor(s2, unbroken));
        Assert.Equal(missing.CoreFans, MechanismSystem.CoreFanPermille(s2, unbroken));
        MechanismSystem.OnWorkEvaluated(s2, unbroken);
        Assert.Contains(WorkTags.LoopUnbroken, unbroken.Tags);
    }

    [Fact]
    public void Reveal_NeedsSeeds_FailsOnFinalEpisode()
    {
        (GameState state, AnimeWork work) = Scene(Season((9, EpisodeTypeIds.Reveal)), "unreliable-narrator");
        Assert.Equal(Card(state, "reveal").Success.Wom * Strength(state, work, "unreliable-narrator") / 1000, Air(state, work, 9));

        (GameState s2, AnimeWork late) = Scene(Season((12, EpisodeTypeIds.Reveal)), "unreliable-narrator");
        Assert.Equal(Card(s2, "reveal").Fail.Wom, Air(s2, late, 12));
        Assert.Contains("来不及解释", Ep(late, 12).MechanismNote);
    }

    [Fact]
    public void Payoff_TailGrowsWithDistance_FailsWithoutFirstHalfSeeds()
    {
        (GameState state, AnimeWork work) = Scene(Season((11, EpisodeTypeIds.Payoff)), "foreshadow-payoff");
        Air(state, work, 11, score: 1100);
        Assert.Equal(MechanismResults.Success, Ep(work, 11).MechanismResult);
        // 最早的伏笔在第 3 话（事件），回收在第 11 话：距离 8 话。
        Assert.Equal(Math.Min(100, Card(state, "payoff").Success.Tail * 8), MechanismSystem.TailPermille(state, work));

        (GameState s2, AnimeWork bad) = Scene(Season((3, EpisodeTypeIds.Daily), (11, EpisodeTypeIds.Payoff)), "foreshadow-payoff");
        Air(s2, bad, 11, score: 1500);
        Assert.Equal(MechanismResults.BigFail, Ep(bad, 11).MechanismResult);
    }

    [Fact]
    public void Repeat_JudgedAtEndOfRun_StakeScalesWithRun()
    {
        (GameState state, AnimeWork work) = Scene(Season((5, EpisodeTypeIds.Repeat), (6, EpisodeTypeIds.Repeat)), "malicious-repeat");
        Ep(work, 4).WomFactors.Add(new ScoreFactor { Id = ScoreFactorIds.WomQuality, Layer = ScoreLayers.Wom, Value = 30 });
        Assert.Equal(0, Air(state, work, 5));
        Assert.Equal(MechanismResults.Running, Ep(work, 5).MechanismResult);
        Assert.Equal(Card(state, "repeat").Success.Wom * Strength(state, work, "malicious-repeat") / 1000 * 2, Air(state, work, 6));

        string[] five = Season((4, EpisodeTypeIds.Repeat), (5, EpisodeTypeIds.Repeat), (6, EpisodeTypeIds.Repeat), (7, EpisodeTypeIds.Repeat), (8, EpisodeTypeIds.Repeat));
        (GameState s2, AnimeWork bad) = Scene(five, "malicious-repeat");
        Assert.Equal(Card(s2, "repeat").Fail.Wom * 5, Air(s2, bad, 8));
        Assert.Contains("弃了", Ep(bad, 8).MechanismNote);
    }

    [Fact]
    public void Homage_AndMeta_ReadNeighbours()
    {
        (GameState state, AnimeWork work) = Scene(Season((9, EpisodeTypeIds.Homage)), "parody"); // 挨着第 10 话高潮
        Assert.True(Air(state, work, 9) > 0);

        (GameState s2, AnimeWork lonely) = Scene(Season((5, EpisodeTypeIds.Homage)), "parody"); // 前后是角色回、关系回
        Air(s2, lonely, 5, score: 850);
        Assert.True(MechanismSystem.IsFail(Ep(lonely, 5).MechanismResult));

        (GameState s3, AnimeWork meta) = Scene(Season((3, EpisodeTypeIds.Meta)), "fourth-wall"); // 挨着第 2 话日常
        Assert.True(Air(s3, meta, 3) > 0);

        (GameState s4, AnimeWork broken) = Scene(Season((11, EpisodeTypeIds.Meta)), "fourth-wall"); // 挨着第 10 话高潮
        Assert.Equal(Card(s4, "meta").Fail.Wom, Air(s4, broken, 11));
        Assert.Contains("破坏沉浸", Ep(broken, 11).MechanismNote);
    }

    [Fact]
    public void MajorBreakdown_IsAlwaysBigFail()
    {
        (GameState state, AnimeWork work) = Scene(Season((9, EpisodeTypeIds.Reveal)), "unreliable-narrator");
        Ep(work, 9).MajorBreakdown = true;
        Air(state, work, 9, score: 2000);
        Assert.Equal(MechanismResults.BigFail, Ep(work, 9).MechanismResult);
    }

    // ---- 全作 4 个 ----

    private static (GameState State, AnimeWork Work) StaffedScene(params string[] techniques)
    {
        var state = new GameState(2003, 42, Data);
        ScenarioSetup.AddStandardTeam(state);
        AnimeWork work = ProductionSetup.CreateWork(state, "作品", 30, ScenarioSetup.DefaultSeason);
        work.ElementIds.AddRange(ScenarioSetup.DefaultElements);
        SellingPointSystem.Apply(state, work, Array.Empty<string>(), techniques, charge: false);
        MechanismSystem.Apply(state, work);
        return (state, work);
    }

    [Fact]
    public void SoloKeyAnimator_BestAnimatorCarries_CollapseCausesStyleBreak()
    {
        (GameState state, AnimeWork work) = StaffedScene("solo-key-animator");
        Employee solo = state.Employees.Single(e => e.Id == work.SoloAnimatorId);
        Assert.Equal(MechanismSystem.KeyAnimatorJob, solo.JobId);
        Assert.Equal(state.Employees.Where(e => e.JobId == MechanismSystem.KeyAnimatorJob).Max(e => e.Skills.Get(Dimensions.Animation)), solo.Skills.Get(Dimensions.Animation));

        Employee other = state.Employees.First(e => e.JobId == MechanismSystem.KeyAnimatorJob && e.Id != solo.Id);
        Employee inbetweener = state.Employees.First(e => e.JobId == "inbetweener");
        Assert.Same(solo, MechanismSystem.SkillSource(state, work, other, Dimensions.Animation));
        Assert.Null(MechanismSystem.SkillSource(state, work, inbetweener, Dimensions.Animation)); // 动画（中割）不受影响
        Assert.Equal(state.Data.Balance.Mechanism.SoloFatiguePermille, MechanismSystem.FatiguePermille(state, solo));
        Assert.Equal(1000, MechanismSystem.FatiguePermille(state, other));

        // 指定者累垮 → 画风断层：剩下的话按各人技能算，作画崩坏概率升。
        solo.Fatigue = state.Data.Balance.MaxFatigue;
        MechanismSystem.RunWeek(state);
        Assert.Contains(WorkTags.StyleBreak, work.Tags);
        Assert.Contains(state.PendingEvents, e => e is MechanismEvent m && m.Kind == MechanismEvent.StyleBreak);
        Assert.Null(MechanismSystem.SkillSource(state, work, other, Dimensions.Animation));
        Assert.Equal(state.Data.Balance.Mechanism.StyleBreakBreakdownPermille, MechanismSystem.BreakdownPermille(state, work, Dimensions.Animation));
        MechanismSystem.OnWorkEvaluated(state, work);
        Assert.DoesNotContain(WorkTags.SoloStyle, work.Tags);

        (GameState s2, AnimeWork kept) = StaffedScene("solo-key-animator");
        MechanismSystem.OnWorkEvaluated(s2, kept);
        Assert.Contains(WorkTags.SoloStyle, kept.Tags);
        Assert.True(s2.Employees.Single(e => e.Id == kept.SoloAnimatorId).Famous);
    }

    [Fact]
    public void SoloKeyAnimator_WeakAnimatorScoresWithSoloSkill()
    {
        int Score(bool solo)
        {
            (GameState state, AnimeWork work) = StaffedScene(solo ? new[] { "solo-key-animator" } : Array.Empty<string>());
            // 标准队的原画技能都一样：取 Id 最大的（指定者是同分里 Id 最小的），压到 20。
            Employee weak = state.Employees.Where(e => e.JobId == MechanismSystem.KeyAnimatorJob).OrderBy(e => e.Id).Last();
            weak.Skills.Set(Dimensions.Animation, 20);
            ProcessState process = Ep(work, 1).Processes.Single(p => p.ProcessId == "animation");
            QualitySystem.Contribute(state, work, process, state.Data.GetProcess("animation")!, weak, 100);
            return process.Score;
        }

        int withSolo = Score(solo: true), without = Score(solo: false);
        Assert.True(withSolo > without * 3 / 2, $"{withSolo} vs {without}");
    }

    [Fact]
    public void Sponsor_PaysAtCreation_CostsWomEachEpisode()
    {
        (GameState state, AnimeWork work) = StaffedScene("sponsor-placement");
        MechanismBalanceDef b = state.Data.Balance.Mechanism;
        Assert.InRange(work.SponsorFee, b.SponsorFeeMin, b.SponsorFeeMax);
        Assert.Equal(work.SponsorFee, work.Revenue);
        Assert.Contains(state.PendingEvents, e => e is MechanismEvent m && m.Kind == MechanismEvent.Sponsor);
        Assert.Equal(b.SponsorWom, Air(state, work, 1)); // 校园日常不在赞助商适配题材里
    }

    [Fact]
    public void Trace_SavesAnimationAndAddsPolish_ExposureIsAScandal()
    {
        (GameState state, AnimeWork work) = StaffedScene("trace-plagiarism");
        (GameState s0, AnimeWork plain) = StaffedScene();
        MechanismBalanceDef b = state.Data.Balance.Mechanism;
        ProcessState traced = Ep(work, 1).Processes.Single(p => p.ProcessId == "animation");
        ProcessState normal = Ep(plain, 1).Processes.Single(p => p.ProcessId == "animation");
        Assert.Equal(normal.WorkloadTotal * (1000 + b.TraceWorkloadPermille) / 1000, traced.WorkloadTotal);
        Assert.Equal(normal.BenchmarkLoad, traced.BenchmarkLoad); // 省的活不进基准
        Assert.Contains(work.DimensionBonuses, x => x.Source == MechanismSystem.TracePlagiarism && x.Permille == b.TracePercentPermille);

        int standing = state.ContractStanding;
        Episode first = Ep(work, 1);
        first.Viewers = 100_000_000; // 观众极多：每话判到上限
        var factors = new List<ScoreFactor>();
        for (int i = 0; i < 200 && !work.Tags.Contains(WorkTags.Plagiarism); i++)
        {
            factors.Clear();
            MechanismSystem.OnEpisodeAired(state, work, first, factors);
        }

        Assert.Contains(WorkTags.Plagiarism, work.Tags);
        Assert.Equal(standing + b.TraceStanding, state.ContractStanding);
        Assert.Contains(factors, f => f.Id == ScoreFactorIds.WomPlagiarism && f.Value < 0);
        Assert.Equal(b.TraceCoreFans, MechanismSystem.CoreFanPermille(state, work));
        Assert.Contains(state.PendingEvents, e => e is MechanismEvent m && m.Kind == MechanismEvent.Exposed);
    }

    [Fact]
    public void EdDance_AddsAnimationToWorkloadAndBenchmark_AndWom()
    {
        (GameState state, AnimeWork work) = StaffedScene("ed-dance");
        (GameState s0, AnimeWork plain) = StaffedScene();
        int permille = 1000 + state.Data.Balance.Mechanism.EdDanceWorkloadPermille;
        ProcessState dance = Ep(work, 1).Processes.Single(p => p.ProcessId == "animation");
        ProcessState normal = Ep(plain, 1).Processes.Single(p => p.ProcessId == "animation");
        Assert.Equal(normal.WorkloadTotal * permille / 1000, dance.WorkloadTotal);
        Assert.Equal(normal.BenchmarkLoad * permille / 1000, dance.BenchmarkLoad); // 只花时间、不加正片分

        // 换卡重算时基准也带上 ED 舞蹈。
        ProcessDef animation = state.Data.GetProcess("animation")!;
        EpisodeTypeDef climax = state.Data.GetEpisodeType(EpisodeTypeIds.Climax)!;
        Assert.Equal(ProductionSetup.BenchmarkLoad(s0, animation, climax, plain) * permille / 1000, ProductionSetup.BenchmarkLoad(state, animation, climax, work));
        Assert.Equal(state.Data.Balance.Mechanism.EdDanceWom * Strength(state, work, "ed-dance") / 1000, Air(state, work, 1));
    }

    [Fact]
    public void NoMechanismTechnique_ChangesNothing()
    {
        (GameState state, AnimeWork work) = Scene(ScenarioSetup.DefaultSeason);
        Assert.Equal(0, Air(state, work, 3));
        Assert.Equal(0, MechanismSystem.CoreFanPermille(state, work));
        Assert.Equal(0, MechanismSystem.TailPermille(state, work));
        Assert.Equal(0, MechanismSystem.EvaluationFactor(state, work));
        Assert.All(work.Episodes, e => Assert.Equal(string.Empty, e.MechanismResult));
        Assert.Empty(work.Tags);
    }
}
