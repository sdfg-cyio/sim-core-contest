using AnimeStudio.Core.Data;
using AnimeStudio.Core.Model;
using AnimeStudio.Core.Sim;
using Xunit;

namespace AnimeStudio.Core.Tests;

/// <summary>
/// v0.27.7 工作室名气：星数抬高开播期待（首话来的人多）；名气够了，老观众按这家近作的水平要求，做得不如平时就失望。
/// 不按规模卡分：同样的作品，大厂和小作坊的评分公式一样，差别只在期待落差。
/// </summary>
public class StudioFameTests
{
    private static GameState NewState() => new(2003, 20261012UL, TestEnv.LoadRealData());

    [Fact]
    public void Stars_RaiseHype()
    {
        GameState s = NewState();
        AnimeWork work = ScenarioSetup.CreateSeason(s, "测试", ScenarioSetup.StandardPreweeks, ScenarioSetup.ThoughtfulSeason);
        int perStar = s.Data.Balance.Heat.StudioFamePerStar;
        Assert.True(perStar > 0);
        Assert.DoesNotContain(HeatSystem.HypeFactors(s, work), f => f.Id == ScoreFactorIds.StudioFame); // 1★ 没有

        s.StudioStars = 4;
        ScoreFactor fame = Assert.Single(HeatSystem.HypeFactors(s, work), f => f.Id == ScoreFactorIds.StudioFame);
        Assert.Equal(3 * perStar, fame.Value);
    }

    [Fact]
    public void Track_OnlyCountsForFamousStudios_AndUsesRecentWorks()
    {
        GameState s = NewState();
        HeatBalanceDef heat = s.Data.Balance.Heat;
        AnimeWork old = ScenarioSetup.CreateSeason(s, "旧作", ScenarioSetup.StandardPreweeks, ScenarioSetup.ThoughtfulSeason);
        old.Evaluated = true;
        old.Evaluation = 80;
        AnimeWork next = ScenarioSetup.CreateSeason(s, "新作", ScenarioSetup.StandardPreweeks + 1, ScenarioSetup.ThoughtfulSeason);

        Assert.Equal(0, HeatSystem.StudioTrack(s, next)); // 1★：没人盯
        s.StudioStars = heat.StudioTrackMinStars;
        Assert.Equal(80 * heat.StudioTrackPermille / 1000, HeatSystem.StudioTrack(s, next));
    }

    [Fact]
    public void Track_MakesAnOrdinaryWorkDisappoint_EvenWithoutHype()
    {
        HeatBalanceDef heat = TestEnv.LoadRealData().Balance.Heat;
        // 期待平平（1000‰），评价 60：没有近作要求时不罚（也算不上黑马之外的事）；近作要求 76 时失望。
        Assert.True(HeatSystem.ExpectationGap(heat, 1000, 60, 0) >= 0);
        int gap = HeatSystem.ExpectationGap(heat, 1000, 60, 76);
        Assert.Equal(-System.Math.Min(heat.GapMax, 16 * heat.DisappointPerPoint), gap);
        // 做到近作水平：不罚，也不算黑马（大家都知道你行）。
        Assert.Equal(0, HeatSystem.ExpectationGap(heat, 1000, 80, 76));
        // 近作要求不超过 expectedQualityMax。
        Assert.Equal(HeatSystem.ExpectationGap(heat, 1000, 70, heat.ExpectedQualityMax), HeatSystem.ExpectationGap(heat, 1000, 70, 99));
    }
}
