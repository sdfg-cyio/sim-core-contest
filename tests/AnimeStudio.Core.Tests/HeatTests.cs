using System.Linq;
using AnimeStudio.Core.Data;
using AnimeStudio.Core.Model;
using AnimeStudio.Core.Sim;
using Xunit;

namespace AnimeStudio.Core.Tests;

/// <summary>
/// v0.20 热度：期待（题材、声优名气凸曲线、竞品）、口碑推动观众、三话定律、软上限、期待落差、三个收入渠道、不抽随机数。
/// </summary>
public class HeatTests
{
    private const ulong Seed = 20261001UL;

    [Trait("Data", "Full")]
    [Fact]
    public void Hype_OnlyTopVoiceActorsMoveIt_AndRareElementsHelp()
    {
        GameState state = NewState();
        AnimeWork work = ScenarioSetup.CreateSeason(state, "期待", ScenarioSetup.StandardPreweeks);
        work.ElementIds.Clear();
        work.ElementIds.Add("core:band"); // 不稀有也不饱和
        int plain = Hype(state, work);

        CastMember lead = work.Cast.First(m => m.Role == CastRole.Lead);
        lead.VoiceActorId = "core:minase-koharu"; // 名气 25
        int rookie = Hype(state, work);
        lead.VoiceActorId = "core:amagi-makoto"; // 名气 900
        int top = Hype(state, work);

        Assert.True(rookie - plain < 10, $"新人声优几乎不拉期待：{plain} → {rookie}");
        // v0.22.1：一线主角 +15～20%（以前 +50%，试玩觉得太夸张）。
        Assert.True(top - plain > 120 && top - plain < 300, $"一线声优明显但不夸张地拉高期待：{plain} → {top}");

        lead.VoiceActorId = null;
        work.ElementIds[0] = "core:dinosaur";
        Assert.True(Hype(state, work) > plain);
        work.ElementIds[0] = "core:jk";
        Assert.True(Hype(state, work) < plain);
    }

    [Fact]
    public void Viewers_FollowWordOfMouth_AndRecapOnlyLoses()
    {
        GameState state = NewState();
        AnimeWork work = ScenarioSetup.CreateSeason(state, "口碑", ScenarioSetup.StandardPreweeks);
        Episode first = work.Episodes[0];
        Episode second = work.Episodes[1];
        first.Quality.Add(1);
        first.OverallQuality = 90;
        second.Quality.Add(1);
        second.OverallQuality = 15;

        HeatSystem.OnEpisodeAired(state, work, first);
        long premiere = work.PremiereViewers;
        Assert.Equal(premiere, first.Viewers);
        Assert.True(work.Viewers > premiere, "好的一话之后观众涨");

        HeatSystem.OnEpisodeAired(state, work, second);
        Assert.True(work.Viewers < second.Viewers, "烂的一话之后观众掉");
        Assert.True(second.ViewerChange < -state.Data.Balance.Heat.Churn * 3, "前 3 话烂了掉得狠（三话定律）");

        Episode recap = ProductionSetup.CreateCompletedEpisode(state, state.Data.GetEpisodeType(EpisodeTypeIds.Recap)!, 0);
        HeatSystem.OnEpisodeAired(state, work, recap);
        // 总集篇没有质量口碑，只有自然流失（v0.38 起声明的关系类型开播就算，调性显形还会带一点「内容对路」）。
        Assert.DoesNotContain(recap.WomFactors, f => f.Id == ScoreFactorIds.WomQuality);
        Assert.Equal(-state.Data.Balance.Heat.Churn, recap.WomFactors.Single(f => f.Id == ScoreFactorIds.WomChurn).Value);
        Assert.True(recap.ViewerChange <= 0);

        long before = work.Viewers;
        HeatSystem.OnEpisodeAired(state, work, second); // 同一话只结算一次
        Assert.Equal(before, work.Viewers);
    }

    [Fact]
    public void Growth_SlowsNearSoftCap()
    {
        GameState state = NewState();
        HeatBalanceDef heat = state.Data.Balance.Heat;
        AnimeWork work = ScenarioSetup.CreateSeason(state, "上限", ScenarioSetup.StandardPreweeks);
        work.Hype = 1000;
        Episode late = work.Episodes[8];
        late.Quality.Add(1);
        late.OverallQuality = 100;

        work.Viewers = heat.BaseViewers;
        HeatSystem.OnEpisodeAired(state, work, late);
        int low = late.ViewerChange;

        late.Viewers = 0;
        work.Viewers = (long)heat.BaseViewers * heat.SoftCap / 1000 * 9 / 10;
        HeatSystem.OnEpisodeAired(state, work, late);
        Assert.True(late.ViewerChange < low / 4, $"接近软上限涨得慢：{low} → {late.ViewerChange}");
    }

    [Fact]
    public void ExpectationGap_PunishesHypedFlops_AndRewardsDarkHorses()
    {
        HeatBalanceDef heat = TestEnv.LoadRealData().Balance.Heat;
        Assert.True(HeatSystem.ExpectationGap(heat, 2000, 40) < 0, "期待高做砸了扣分");
        Assert.Equal(0, HeatSystem.ExpectationGap(heat, 2000, 80));
        Assert.True(HeatSystem.ExpectationGap(heat, 800, 70) > 0, "没人看好却做得好，小加");
        Assert.Equal(0, HeatSystem.ExpectationGap(heat, 800, 20)); // 没人期待就没人失望
        Assert.Equal(-heat.GapMax, HeatSystem.ExpectationGap(heat, 3000, 0));
    }

    [Fact]
    public void Season_SplitsRevenueIntoThreeChannels_WithoutConsumingRng()
    {
        GameState state = NewState();
        ScenarioSetup.AddStandardTeam(state);
        AnimeWork work = ScenarioSetup.CreateSeason(state, "渠道", ScenarioSetup.StandardPreweeks);
        var sim = new Simulation(state);
        while (!work.Evaluated && state.WeekIndex < 80)
        {
            sim.AdvanceWeek();
            while (state.PendingDecisions.Count > 0)
            {
                sim.ApplyCommand(new ResolveDeadlineCommand { DecisionId = state.PendingDecisions[0].Id, Option = DropOption.Delay });
            }
        }

        Assert.True(work.Evaluated);
        Assert.True(work.Hype > 0 && work.PremiereViewers > 0 && work.PeakViewers >= work.PremiereViewers);
        Assert.True(work.CoreFans > 0 && work.CoreFans < work.Viewers);
        Assert.True(work.LicenseRevenue > 0 && work.StreamingRevenue > 0 && work.AftermarketRevenue > 0);
        Assert.All(work.Episodes.Where(e => e.EpisodeNo > 0), e => Assert.True(e.Viewers > 0));
        // 已到账收入 + 未到账完结收益 = 三个渠道之和（外单等不属于作品）。
        Assert.Equal(work.LicenseRevenue + work.StreamingRevenue + work.AftermarketRevenue,
            work.Revenue + work.CompletionRevenueTotal - work.CompletionRevenuePaid);

        // 同种子再跑一次逐字节相同（热度不抽随机数，结果确定）。
        GameState again = NewState();
        ScenarioSetup.AddStandardTeam(again);
        AnimeWork work2 = ScenarioSetup.CreateSeason(again, "渠道", ScenarioSetup.StandardPreweeks);
        var sim2 = new Simulation(again);
        while (!work2.Evaluated && again.WeekIndex < 80)
        {
            sim2.AdvanceWeek();
            while (again.PendingDecisions.Count > 0)
            {
                sim2.ApplyCommand(new ResolveDeadlineCommand { DecisionId = again.PendingDecisions[0].Id, Option = DropOption.Delay });
            }
        }

        Assert.Equal(work.Viewers, work2.Viewers);
        Assert.Equal(work.Revenue, work2.Revenue);
    }

    [Fact]
    public void LegacyData_WithoutHeatSection_IsInert()
    {
        GameData data = TestEnv.LoadRealData();
        data.Balance.Heat = new HeatBalanceDef();
        var state = new GameState(2003, Seed, data);
        AnimeWork work = ScenarioSetup.CreateSeason(state, "旧口径", ScenarioSetup.StandardPreweeks);
        Episode first = work.Episodes[0];
        first.Quality.Add(1);
        first.OverallQuality = 50;
        HeatSystem.OnEpisodeAired(state, work, first);
        Assert.Equal(0, work.Hype);
        Assert.Equal(0, work.Viewers);
        Assert.Equal(0, HeatSystem.PreviewPremiere(state, work));
    }

    private static int Hype(GameState state, AnimeWork work) =>
        HeatSystem.Hype(state.Data.Balance.Heat, HeatSystem.HypeFactors(state, work));

    private static GameState NewState() => new(2003, Seed, TestEnv.LoadRealData());
}
