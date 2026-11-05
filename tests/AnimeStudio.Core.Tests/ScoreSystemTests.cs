using System.Collections.Generic;
using System.Linq;
using AnimeStudio.Core.Data;
using AnimeStudio.Core.Model;
using AnimeStudio.Core.Sim;
using Newtonsoft.Json;
using Xunit;

namespace AnimeStudio.Core.Tests;

/// <summary>v0.19 评分：分数刻度、市场基准、因子层（层内相加、钳制、层间相乘）、峰终汇总、企划 / 表演因子。只锁关系，不锁具体数值。</summary>
public class ScoreSystemTests
{
    private static ScoreBalanceDef Score() => TestEnv.LoadRealData().Balance.Score;

    [Fact]
    public void Layers_AddWithin_ClampEach_MultiplyAcross()
    {
        ScoreBalanceDef score = Score();
        int max = score.Layers.Single(l => l.Id == ScoreLayers.Performance).Max;
        var factors = new List<ScoreFactor>
        {
            new() { Id = "a", Layer = ScoreLayers.Performance, Value = max },
            new() { Id = "b", Layer = ScoreLayers.Performance, Value = max }, // 同层再多也不超过上限
            new() { Id = "c", Layer = ScoreLayers.EpisodePlan, Value = 100 },
        };

        int result = ScoreSystem.Apply(score, 1000, factors, ScoreLayers.Episode);
        Assert.Equal(1000 * (1000 + 100) / 1000 * (1000 + max) / 1000, result);
        Assert.Equal(max, ScoreSystem.LayerSum(score, factors, ScoreLayers.Performance));
    }

    [Fact]
    public void SkillValue_IsConvex_AndUncappedAbove100()
    {
        BalanceDef b = TestEnv.LoadRealData().Balance;
        int v40 = QualitySystem.SkillValue(b, 40), v60 = QualitySystem.SkillValue(b, 60), v80 = QualitySystem.SkillValue(b, 80);
        Assert.True(v80 - v60 > v60 - v40, "技能越高，每点技能值越多分");
        Assert.True(QualitySystem.SkillValue(b, 130) > QualitySystem.SkillValue(b, 100));
    }

    /// <summary>
    /// v0.24：技能数字不随年份通胀，基准也不随年份涨（benchmarkYearGrowth = 0）；同一季稳定、各季只有同季竞品的浮动。
    /// 年代差别在 EraSystem（工资 / 外包价）里，见 TalentTests。
    /// </summary>
    [Fact]
    public void Benchmark_DoesNotInflateWithYears_AndIsStablePerSeason()
    {
        var early = new GameState(2003, 7UL, TestEnv.LoadRealData());
        var late = new GameState(2013, 7UL, TestEnv.LoadRealData());
        var w1 = new AnimeWork { AirStartWeekIndex = 20 };
        var w2 = new AnimeWork { AirStartWeekIndex = 22 }; // 同一季
        Assert.Equal(QualitySystem.BenchmarkSkillValue(early, w1), QualitySystem.BenchmarkSkillValue(early, w2));
        int swing = early.Data.Balance.Score.RivalSwing;
        int b0 = early.Data.Balance.Score.BenchmarkBase;
        Assert.InRange(QualitySystem.BenchmarkSkillValue(late, w1), b0 * (1000 - swing) / 1000 - 1, b0 * (1000 + swing) / 1000 + 1);
        Assert.Equal(QualitySystem.RatioScale, QualitySystem.Benchmark(early, w1)); // v0.31：作品分已经是比值
    }

    [Fact]
    public void Rating_IsMonotonic_AndFiftyAtBenchmark()
    {
        BalanceDef b = TestEnv.LoadRealData().Balance;
        Assert.Equal(50, QualitySystem.Rating(b, 600, 600));
        Assert.True(QualitySystem.Rating(b, 900, 600) > QualitySystem.Rating(b, 600, 600));
        Assert.True(QualitySystem.Rating(b, 300, 600) < QualitySystem.Rating(b, 600, 600));
        Assert.Equal(0, QualitySystem.Rating(b, 0, 600));
    }

    [Fact]
    public void Aggregate_PeakEnd_FinaleAndWorstEpisodesMatter()
    {
        ScoreBalanceDef score = Score();
        List<Episode> Season(int finale, int worst)
        {
            var list = Enumerable.Range(1, 12).Select(n => new Episode { EpisodeNo = n, Score = 600 }).ToList();
            list[11].Score = finale;
            list[5].Score = worst;
            return list;
        }

        int baseline = ScoreSystem.Aggregate(score, Season(600, 600));
        Assert.True(ScoreSystem.Aggregate(score, Season(900, 600)) > baseline + 40, "最终话拉高");
        Assert.True(ScoreSystem.Aggregate(score, Season(600, 200)) < baseline - 40, "崩一话拉低得比平均多");
    }

    [Fact]
    public void CarelessPlan_HasNegativeWorkPlanFactors_ThoughtfulPositive()
    {
        double Plan(string id) => BatchSimulation.Run(TestEnv.LoadRealData(), BatchSimulation.Strategies.Single(s => s.Id == id), 3UL)
            .Work!.ScoreFactors.Where(f => f.Layer == ScoreLayers.WorkPlan).Sum(f => f.Value);
        Assert.True(Plan("std-careless") < 0);
        Assert.True(Plan("std-thoughtful") > 0);
    }

    [Trait("Data", "Full")]
    [Fact]
    public void ScoredSeason_IsDeterministic_AndFactorsAreSaved()
    {
        BatchStrategy s = BatchSimulation.Strategies.Single(x => x.Id == "std-va-mid");
        AnimeWork a = BatchSimulation.Run(TestEnv.LoadRealData(), s, 11UL).Work!;
        AnimeWork b = BatchSimulation.Run(TestEnv.LoadRealData(), s, 11UL).Work!;
        Assert.Equal(JsonConvert.SerializeObject(a), JsonConvert.SerializeObject(b));
        Assert.True(a.Score > 0 && a.Benchmark > 0 && a.AggregateScore > 0);
        Assert.Contains(a.Episodes, e => e.ScoreFactors.Any(f => f.Id == ScoreFactorIds.Voice));
    }
}
