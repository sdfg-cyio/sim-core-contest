using System.Collections.Generic;
using System.Linq;
using AnimeStudio.Core.Data;
using AnimeStudio.Core.Model;
using AnimeStudio.Core.Rules;
using AnimeStudio.Core.Sim;
using Newtonsoft.Json;
using Xunit;

namespace AnimeStudio.Core.Tests;

/// <summary>v0.27 工作室评级：阶梯式、只升不降、一次最多一星、每档至少待满周数。</summary>
public class StudioRatingTests
{
    private static GameState Fresh() => new(2003, 7UL, TestEnv.LoadRealData());

    private static StudioRatingDef Def(GameState s) => s.Data.Balance.StudioRating;

    [Fact]
    public void BigGain_ClimbsOneStar_AndCarriesOnlyPartOfTheOverflow()
    {
        GameState s = Fresh();
        Assert.Equal(1, s.StudioStars);
        s.StarSinceWeek = -1000; // 当作 1★ 已经待够了
        StudioRatingSystem.Gain(s, 5000, "爆款");
        Assert.Equal(2, s.StudioStars);
        int carry = (5000 - Def(s).Bars[0]) * Def(s).CarryPermille / 1000;
        Assert.Equal(System.Math.Min(Def(s).Bars[1] - 1, carry), s.StarProgress);
        Assert.True(s.StarProgress < Def(s).Bars[1]); // 一部爆款不会连升两星
        Assert.Single(s.PendingEvents.OfType<StudioStarEvent>());
    }

    [Fact]
    public void FullBar_WaitsForMinWeeks_ThenPromotesWeekly()
    {
        GameState s = Fresh();
        s.StarSinceWeek = -1000;
        StudioRatingSystem.Gain(s, Def(s).Bars[0], "第一部");
        Assert.Equal(2, s.StudioStars);
        Assert.Equal(s.WeekIndex, s.StarSinceWeek);
        StudioRatingSystem.Gain(s, Def(s).Bars[1], "马上又一部");
        Assert.Equal(2, s.StudioStars); // 条满了，但 2★ 才待了 0 周

        s.StarSinceWeek = s.WeekIndex - (Def(s).MinWeeksPerStar - 1); // 相当于过了 minWeeks − 1 周
        StudioRatingSystem.RunWeek(s);
        Assert.Equal(2, s.StudioStars);
        s.StarSinceWeek--; // 再过一周
        StudioRatingSystem.RunWeek(s);
        Assert.Equal(3, s.StudioStars);
    }

    [Fact]
    public void NeverGoesDown_BadWorksAddNothing()
    {
        GameState s = Fresh();
        s.StudioStars = 3;
        s.StarProgress = 50;
        AnimeWork flop = ScenarioSetup.CreateSeason(s, "烂作", 10);
        flop.Evaluated = true;
        flop.Evaluation = 20;
        StudioRatingSystem.OnWorkEvaluated(s, flop);
        StudioRatingSystem.Gain(s, -500, "负数不算");
        Assert.Equal(3, s.StudioStars);
        Assert.Equal(50, s.StarProgress);
    }

    [Fact]
    public void TopStar_IsCapped_SixthIsNamedButUnreachable()
    {
        GameState s = Fresh();
        s.StudioStars = Def(s).MaxStars;
        s.StarSinceWeek = -1000;
        StudioRatingSystem.Gain(s, 100_000, "神作");
        Assert.Equal(5, s.StudioStars);
        Assert.Equal(0, StudioRatingSystem.Bar(s));
        Assert.Equal("全球瞩目", StudioRatingSystem.Name(s, 6));
        Assert.Equal(4, TalentSystem.Reputation(s));
    }

    [Fact]
    public void StartStars_ByStartType_AndReputationIsStarsMinusOne()
    {
        GameData data = TestEnv.LoadRealData();
        GameState veteran = NewGame.Create(data, 3UL, 2003, StartType.Standard);
        GameState mid = NewGame.Create(data, 3UL, 2003, StartType.Mid);
        Assert.Equal(3, veteran.StudioStars);
        Assert.Equal(2, TalentSystem.Reputation(veteran));
        Assert.Equal(1, mid.StudioStars);
        Assert.Equal(0, TalentSystem.Reputation(mid));
        Assert.NotEmpty(mid.Commissions); // 开局第 0 周公告板就有单子
    }

    [Fact]
    public void OldSave_ConvertsLegacyReputation_AndRoundTrips()
    {
        GameState s = Fresh();
        s.ReputationBonus = 2; // 旧存档：老牌工作室
        GameSnapshot old = s.Capture();
        old.StudioStars = 0;
        old.SchemaVersion = 22;
        GameState restored = GameState.Restore(JsonConvert.DeserializeObject<GameSnapshot>(JsonConvert.SerializeObject(old))!, s.Data);
        Assert.Equal(3, restored.StudioStars);

        StudioRatingSystem.Gain(restored, 40, "测试");
        GameState again = GameState.Restore(JsonConvert.DeserializeObject<GameSnapshot>(JsonConvert.SerializeObject(restored.Capture()))!, s.Data);
        Assert.Equal(restored.StudioStars, again.StudioStars);
        Assert.Equal(restored.StarProgress, again.StarProgress);
        Assert.Equal(restored.StarLog.Select(g => g.Source), again.StarLog.Select(g => g.Source));
    }

    /// <summary>3★ 解锁「大型委员会」档（原 4★ 的新委托内容移到 3★）；1★ 看不到。</summary>
    [Fact]
    public void BigCommitteeGrade_UnlocksAtThreeStars()
    {
        GameData data = TestEnv.LoadRealData();
        int big = data.Balance.Commission.Grades.FindIndex(g => g.Name == "大型委员会");
        Assert.True(big >= 0);
        var low = new List<Commission>();
        var high = new List<Commission>();
        for (ulong seed = 1; seed <= 20; seed++)
        {
            var a = new GameState(2003, seed, data);
            CommissionSystem.Refresh(a);
            low.AddRange(a.Commissions);
            var b = new GameState(2003, seed, data) { StudioStars = 3 };
            CommissionSystem.Refresh(b);
            high.AddRange(b.Commissions);
        }

        Assert.DoesNotContain(low, c => c.Grade == big);
        Assert.Contains(high, c => c.Grade == big);
        Assert.Contains(CommissionSystem.Letter(new GameState(2003, 1UL, data) { StudioStars = 3 }, high.First(c => c.Grade == big)), l => l.StartsWith("【大型委员会】"));
    }

    [Fact]
    public void StarsField_ForRules()
    {
        GameState s = Fresh();
        s.StudioStars = 4;
        Assert.True(RuleEngine.Evaluate(new RuleContext(s), new List<ConditionDef> { new() { Type = "compare", Field = "studio.stars", Op = ">=", Value = 4 } }));
    }
}
