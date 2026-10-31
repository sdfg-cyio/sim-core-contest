using System;
using System.Linq;
using AnimeStudio.Core.Content;
using AnimeStudio.Core.Data;
using AnimeStudio.Core.Model;
using AnimeStudio.Core.Rules;
using AnimeStudio.Core.Sim;
using Xunit;

namespace AnimeStudio.Core.Tests;

/// <summary>
/// v0.32 质量底座：维度加成层 + 软钳、精修修崩坏按概率、谁修 / 修哪话、指定精修、5% 上限按维度、崩坏模糊档、新标记。
/// </summary>
public class QualityLayerTests
{
    private static ProcessState Process(Episode episode, string processId) =>
        episode.Processes.Single(p => p.ProcessId == processId);

    /// <summary>一话做完、各维度分 = 基准（比值 1000‰）。</summary>
    private static (GameState state, AnimeWork work, Episode episode) Finished(int broadcastWeek = 30, int episodes = 1)
    {
        var state = new GameState(2003, 42, TestEnv.LoadRealData());
        AnimeWork work = ProductionSetup.CreateWork(state, "作品", broadcastWeek, Enumerable.Repeat("climax", episodes).ToArray());
        foreach (Episode episode in work.Episodes)
        {
            foreach (ProcessState process in episode.Processes)
            {
                process.WorkloadDone = process.WorkloadTotal;
                process.Phase = ProcessPhase.Completed;
                process.Score = QualitySystem.ProcessBenchmark(state, work, process);
            }
        }

        return (state, work, work.Episodes[0]);
    }

    private static Employee Animator(GameState state, int id, int skill = 50, int stability = 500)
    {
        var e = new Employee { Id = id, Name = "原画" + id, JobId = "key-animator", Stability = stability, TeamId = Team.StartingTeamId };
        e.Skills.Animation = skill;
        state.AddEmployee(e);
        return e;
    }

    private static void Polish(GameState state) =>
        QualitySystem.AutoPolish(state, new System.Collections.Generic.Dictionary<int, bool>(), new System.Collections.Generic.HashSet<int>());

    // ---- 软钳 ----

    [Fact]
    public void SoftClamp_TwoSegments_AndHardFloor()
    {
        Assert.Equal(200, QualitySystem.SoftClamp(200, 300, -500)); // 界限以内照算
        Assert.Equal(350, QualitySystem.SoftClamp(400, 300, -500)); // 超出 100 只算 50
        Assert.Equal(450, QualitySystem.SoftClamp(600, 300, -500)); // 第一段 300 → 150
        Assert.Equal(500, QualitySystem.SoftClamp(800, 300, -500)); // 再超出 200 → 50
        Assert.Equal(-500, QualitySystem.SoftClamp(-900, 300, -500)); // 硬下限
        Assert.Equal(-300, QualitySystem.SoftClamp(-300, 300, -500));
    }

    [Fact]
    public void DimensionPercent_MultipliesScore_BeforeFixedPoints()
    {
        var (state, work, episode) = Finished();
        ProcessState animation = Process(episode, "animation");
        int bench = QualitySystem.ProcessBenchmark(state, work, animation);
        work.DimensionBonuses.Add(new DimensionBonus { Source = "test:a", Dimension = Dimensions.Animation, Permille = 250 });
        work.DimensionBonuses.Add(new DimensionBonus { Source = "test:b", Dimension = Dimensions.Animation, Permille = 150 }); // 合计 400 → 软钳 350
        work.DimensionBonuses.Add(new DimensionBonus { Source = "test:c", Dimension = Dimensions.Visual, Permille = 100 });
        QualitySystem.AddBonus(state, work, animation, 10);

        QualitySystem.SettleEpisode(state, work, episode);

        Assert.Equal(350, QualitySystem.DimensionPercent(state.Data.Balance, work, Dimensions.Animation));
        long expected = (long)animation.Score * 1350 / 1000 + QualitySystem.PointsToScore(state.Data.Balance, 10, bench); // 固定加点不吃百分比
        Assert.Equal(expected, episode.DimensionScores[2]);
        Assert.Equal(QualitySystem.ProcessBenchmark(state, work, Process(episode, "visual")) * 1100L / 1000, episode.DimensionScores[3]);
        Assert.Equal(episode.Quality[2], animation.Quality); // 工序质量和单话维度质量同一口径
    }

    [Fact]
    public void BonusPoints_SoftCapped_AndScoreNeverDropsBelowFloor()
    {
        var (state, work, episode) = Finished();
        ScoreBalanceDef s = state.Data.Balance.Score;
        ProcessState animation = Process(episode, "animation");
        int bench = QualitySystem.ProcessBenchmark(state, work, animation);
        QualitySystem.AddBonus(state, work, animation, 50); // 30 + 20 × 50% = 40 点
        QualitySystem.SettleEpisode(state, work, episode);
        Assert.Equal(animation.Score + QualitySystem.PointsToScore(state.Data.Balance, 40, bench), episode.DimensionScores[2]);

        (state, work, episode) = Finished();
        animation = Process(episode, "animation");
        work.DimensionBonuses.Add(new DimensionBonus { Source = "test:bad", Dimension = Dimensions.Animation, Permille = -900 });
        QualitySystem.AddBonus(state, work, animation, -200);
        QualitySystem.SettleEpisode(state, work, episode);
        Assert.Equal((long)animation.Score * (1000 + s.DimensionPercentFloor) / 1000, episode.DimensionScores[2]); // 扣到下限为止
        Assert.True(episode.Quality[2] > 0);
    }

    // ---- 修崩坏按概率 ----

    [Fact]
    public void RepairChance_Anchor_About80PointsPerSpot()
    {
        BalanceDef b = TestEnv.LoadRealData().Balance;
        ScoreBalanceDef s = b.Score;
        int normal = QualitySystem.RepairChance(b, 50, 500, 0);
        Assert.Equal(s.RepairBaseChance, normal); // 行业平均、稳定 500、不累 = 基础
        Assert.InRange(s.RepairCheckPoints * 1000 / normal, 75, 85); // 期望约 80 点精修量修 1 处
        Assert.True(QualitySystem.RepairChance(b, 75, 900, 0) > normal * 2); // 高手又稳修得快
        Assert.True(QualitySystem.RepairChance(b, 30, 300, b.MaxFatigue) < normal / 3); // 新手累到顶修得慢
    }

    /// <summary>开局作画组水平（技能 50、稳定 500）10 人整周精修：约修 3～5 处（崩坏设计.md §四锚点），10 周统计。</summary>
    [Fact]
    public void AutoPolish_OpeningAnimationTeam_RepairsAbout3To5PerWeek()
    {
        var (state, work, episode) = Finished(broadcastWeek: 200);
        ProcessState animation = Process(episode, "animation");
        animation.Breakdowns = 1000;
        for (int i = 1; i <= 10; i++)
        {
            Animator(state, i);
        }

        const int Weeks = 10;
        for (int w = 0; w < Weeks; w++)
        {
            Polish(state);
        }

        int perWeekTimes10 = animation.Repaired * 10 / Weeks;
        Assert.InRange(perWeekTimes10, 30, 50);
        Assert.Equal(1000 - animation.Repaired, animation.Breakdowns);
        Assert.Equal(0, animation.PolishScore); // 崩坏没修完不加分
    }

    [Fact]
    public void AutoPolish_AfterRepairsDone_AddsScore_UpToDimensionCap()
    {
        var (state, work, episode) = Finished(broadcastWeek: 200);
        ProcessState animation = Process(episode, "animation");
        animation.Breakdowns = 1;
        for (int i = 1; i <= 10; i++)
        {
            Animator(state, i);
        }

        for (int w = 0; w < 40; w++)
        {
            Polish(state);
        }

        Assert.Equal(0, animation.Breakdowns);
        Assert.Equal(1, animation.Repaired);
        int cap = (int)((long)QualitySystem.ProcessBenchmark(state, work, animation) * state.Data.Balance.Score.AutoPolishCap / 1000);
        Assert.Equal(cap, animation.PolishScore); // 作画一维只有一道工序：本话该维度基准 × 5%
    }

    [Fact]
    public void AutoPolish_PriorityEpisodeFirst_ThenEarliestDeadline()
    {
        var (state, work, _) = Finished(broadcastWeek: 100, episodes: 2);
        Episode early = work.Episodes[0];
        Episode late = work.Episodes[1];
        Assert.True(early.BroadcastWeekIndex < late.BroadcastWeekIndex);
        Process(early, "animation").Breakdowns = 50;
        Process(late, "animation").Breakdowns = 50;
        Animator(state, 1);

        PolishWeeks(state, 20); // 没指定：交片早的先修（一人一周 30 点 = 3 次判定，跑几周才稳）
        Assert.True(Process(early, "animation").Repaired > 0);
        Assert.Equal(0, Process(late, "animation").Repaired);

        new SetPolishPriorityCommand { EpisodeId = late.EpisodeId, On = true }.Apply(state);
        int before = Process(early, "animation").Repaired;
        PolishWeeks(state, 20);
        Assert.Equal(before, Process(early, "animation").Repaired); // 指定之后早的没人修
        Assert.True(Process(late, "animation").Repaired > 0);
    }

    private static void PolishWeeks(GameState state, int weeks)
    {
        for (int w = 0; w < weeks; w++)
        {
            Polish(state);
        }
    }

    [Fact]
    public void AutoPolish_PriorityProcess_OnlyForStaffWhoCanDoIt()
    {
        var (state, work, episode) = Finished(broadcastWeek: 100);
        Process(episode, "animation").Breakdowns = 50;
        Process(episode, "visual").Breakdowns = 50;
        Employee e = Animator(state, 1, skill: 60);
        e.Skills.Visual = 20;

        // 原画做不了画面：指定画面也照常修作画
        new SetPolishPriorityCommand { EpisodeId = episode.EpisodeId, On = true, ProcessId = "visual" }.Apply(state);
        PolishWeeks(state, 20);
        Assert.True(Process(episode, "animation").Repaired > 0);
        Assert.Equal(0, Process(episode, "visual").Repaired);

        // 职种能做两道时：指定的那道优先于自己技能最高的那道
        state.Data.GetJob("key-animator")!.Processes.Add("visual");
        int animationBefore = Process(episode, "animation").Repaired;
        PolishWeeks(state, 20);
        Assert.True(Process(episode, "visual").Repaired > 0);
        Assert.Equal(animationBefore, Process(episode, "animation").Repaired);
    }

    [Fact]
    public void SetPolishPriority_Validates_AndClears()
    {
        var (state, work, episode) = Finished();
        new SetPolishPriorityCommand { EpisodeId = episode.EpisodeId, On = true, ProcessId = "animation" }.Apply(state);
        Assert.True(episode.PolishPriority);
        Assert.Equal("animation", episode.PolishProcessId);
        Assert.Throws<ArgumentException>(() => new SetPolishPriorityCommand { EpisodeId = episode.EpisodeId, On = true, ProcessId = "nope" }.Apply(state));
        new SetPolishPriorityCommand { EpisodeId = episode.EpisodeId, On = false }.Apply(state);
        Assert.False(episode.PolishPriority);
        Assert.Null(episode.PolishProcessId);
    }

    // ---- 模糊显示 ----

    [Fact]
    public void BreakdownTier_FourBands()
    {
        ScoreBalanceDef s = TestEnv.LoadRealData().Balance.Score; // 大崩坏门槛 max(5, 判定 × 5%)
        Assert.Equal(BreakdownTier.None, QualitySystem.TierOf(s, 0, 200));
        Assert.Equal(BreakdownTier.Few, QualitySystem.TierOf(s, 4, 200));
        Assert.Equal(BreakdownTier.Some, QualitySystem.TierOf(s, 5, 200)); // 200 次判定的门槛是 10
        Assert.Equal(BreakdownTier.Some, QualitySystem.TierOf(s, 9, 200));
        Assert.Equal(BreakdownTier.Many, QualitySystem.TierOf(s, 10, 200));
        Assert.Equal(BreakdownTier.Many, QualitySystem.TierOf(s, 5, 60)); // 门槛压到 5 时「不少」档为空
    }

    [Fact]
    public void BreakdownText_HidesCount_WithoutQualityDepartment()
    {
        var (state, work, episode) = Finished();
        Process(episode, "animation").Breakdowns = 3;
        Assert.False(QualitySystem.BreakdownCountVisible(state));
        string text = ScoreText.Breakdowns(state, episode);
        Assert.Equal("崩坏有一些", text);
        Assert.DoesNotContain("3", text);
    }

    // ---- 标记化 ----

    [Fact]
    public void Flags_And_Fields_ForContent()
    {
        var (state, work, episode) = Finished(broadcastWeek: 200);
        ProcessState animation = Process(episode, "animation");
        animation.Breakdowns = 3;
        work.DimensionBonuses.Add(new DimensionBonus { Source = "test:a", Dimension = Dimensions.Animation, Permille = 120 });
        var ctx = new RuleContext(state) { Work = work, Episode = episode };
        ConditionDef Flag(string id) => new() { Type = "episodeFlag", Id = id };
        ConditionDef Field(string field, int value) => new() { Type = "compare", Field = field, Op = "==", Value = value };

        Assert.False(RuleEngine.Evaluate(ctx, Flag("repaired")));
        Assert.True(RuleEngine.Evaluate(ctx, Field("episode.breakdownTier", (int)BreakdownTier.Few)));
        Assert.True(RuleEngine.Evaluate(ctx, Field("work.bonus.animation", 120)));

        Animator(state, 1, skill: 75, stability: 900);
        for (int w = 0; w < 10 && animation.Breakdowns > 0; w++)
        {
            Polish(state);
        }

        Assert.True(RuleEngine.Evaluate(ctx, Flag("repaired")));
        Assert.True(RuleEngine.Evaluate(ctx, Field("episode.repaired", 3)));
        Assert.True(RuleEngine.Evaluate(ctx, Field("episode.breakdownTier", (int)BreakdownTier.None)));
        new SetPolishPriorityCommand { EpisodeId = episode.EpisodeId, On = true }.Apply(state);
        Assert.True(RuleEngine.Evaluate(ctx, Flag("polishPriority")));
    }

    [Fact]
    public void NewFlagsAndFields_HaveChineseNames()
    {
        GameData data = TestEnv.LoadRealData();
        foreach (string field in new[] { "episode.repaired", "episode.breakdownTier", "work.bonus.animation" })
        {
            Assert.NotEqual(field, IncidentCatalog.FieldName(data, field));
        }
    }

}
