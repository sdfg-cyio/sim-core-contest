using System.Collections.Generic;
using System.Linq;
using AnimeStudio.Core.Data;
using AnimeStudio.Core.Model;
using AnimeStudio.Core.Sim;
using Newtonsoft.Json;
using Xunit;

namespace AnimeStudio.Core.Tests;

/// <summary>
/// v0.27 对手工作室模拟：独立运转（开张、立项、播出、兴衰、市值），确定性、存档往返，
/// 而且不影响玩家的任何数值（玩家这边不读业界状态）。
/// </summary>
public class RivalTests
{
    private static GameState Run(ulong seed, int years, GameData? data = null, int start = 2003)
    {
        var state = new GameState(start, seed, data ?? TestEnv.LoadRealData());
        var sim = new Simulation(state);
        RivalSystem.EnsureInitialized(state);
        for (int i = 0; i < years * GameClock.WeeksPerYear; i++)
        {
            sim.AdvanceWeek();
            state.PendingEvents.Clear();
        }

        return state;
    }

    [Trait("Data", "Full")]
    [Fact]
    public void NewGame_StartsWithAnIndustry()
    {
        GameState s = NewGame.Create(TestEnv.LoadRealData(), 7UL, 2003, StartType.Mid);
        Assert.NotNull(s.Market);
        int founded = s.Data.Rivals.Studios.Count(d => d.Founded <= 2003);
        Assert.Equal(founded, s.Market!.Studios.Count);
        Assert.InRange(founded, 10, 30);
        Assert.Contains(s.Market.Works, w => w.AirStartWeek <= RivalSystem.WeeksPerSeason); // 开局这一季就有对手在播
        Assert.All(s.Market.Studios, st => Assert.True(st.MarketValue > 0));
    }

    [Trait("Data", "Full")]
    [Fact]
    public void Industry_RunsForDecades_WithRiseAndFall()
    {
        GameState s = Run(3UL, 20);
        RivalMarket m = s.Market!;
        RivalBalanceDef b = s.Data.Rivals.Balance;
        int active = RivalSystem.Active(m);
        // 编好的工作室按成立年份入场、不看上限，所以可以略超 activeMax；v0.27.11 低端作品观众抬高后弱社少倒闭，余量 3 → 5。
        Assert.InRange(active, b.ActiveMin, b.ActiveMax + 5);
        Assert.Contains(m.Studios, st => st.Closed);                         // 有倒闭
        Assert.Contains(m.Studios, st => st.DefId.Length == 0);              // 有新开（不在表里的）
        Assert.Contains(m.Studios, st => !st.Closed && st.FoundedYear > 2003);

        // 最近一季有新番在播，评价有好有坏。
        List<RivalWork> recent = m.Works.Where(w => w.Aired).ToList();
        Assert.True(recent.Count > 20);
        Assert.Contains(recent, w => w.Evaluation >= 60);
        Assert.Contains(recent, w => w.Evaluation < 40);

        // 能力各不相同、都在上下限内；题材热度在范围内且平均回到基线附近。
        List<RivalStudio> open = m.Studios.Where(st => !st.Closed).ToList();
        Assert.True(open.Select(RivalSystem.BestDimension).Distinct().Count() >= 3);
        Assert.All(open, st => Assert.All(st.Skills.Values, v => Assert.InRange(v, b.SkillMin, b.SkillMax)));
        Assert.All(m.Trends.Values, t => Assert.InRange(t, b.TrendMin, b.TrendMax));
        Assert.InRange((int)m.Trends.Values.Average(), b.TrendBase - 100, b.TrendBase + 100);
    }

    [Fact]
    public void Ranking_IncludesPlayer_AndTiersByValue()
    {
        GameState s = Run(5UL, 3);
        List<RivalSystem.Ranked> ranking = RivalSystem.Ranking(s, "我们");
        Assert.Single(ranking, r => r.IsPlayer);
        Assert.Equal(Enumerable.Range(1, ranking.Count), ranking.Select(r => r.Rank));
        Assert.True(ranking.Zip(ranking.Skip(1)).All(p => p.First.Value >= p.Second.Value));
        Assert.All(ranking.Take(s.Data.Rivals.Balance.MajorCount), r => Assert.Equal(RivalSystem.TierMajor, r.Tier));
        Assert.Equal(RivalSystem.TierMid, ranking[s.Data.Rivals.Balance.MajorCount].Tier);
    }

    [Fact]
    public void SameSeed_SameIndustry_AndSaveRoundTripContinuesIdentically()
    {
        GameState a = Run(11UL, 4);
        GameState b = Run(11UL, 4);
        Assert.Equal(JsonConvert.SerializeObject(a.Market), JsonConvert.SerializeObject(b.Market));

        // 存档往返后继续跑 1 年，和不存档一直跑的一样。
        string json = JsonConvert.SerializeObject(a.Capture());
        GameState restored = GameState.Restore(JsonConvert.DeserializeObject<GameSnapshot>(json)!, TestEnv.LoadRealData());
        var simA = new Simulation(b);
        var simR = new Simulation(restored);
        for (int i = 0; i < GameClock.WeeksPerYear; i++)
        {
            simA.AdvanceWeek();
            simR.AdvanceWeek();
        }

        Assert.Equal(JsonConvert.SerializeObject(b.Market), JsonConvert.SerializeObject(restored.Market));
    }

    /// <summary>
    /// 竞争开关关掉时，业界不影响玩家：同一局有没有 rivals.json，玩家的作品、资金、三路随机流逐字节相同。
    /// （v0.27 5.3 起竞争默认开，影响见 CompetitionTests。）
    /// </summary>
    [Fact]
    public void Rivals_WithCompetitionOff_DoNotTouchPlayerNumbers()
    {
        GameData withData = TestEnv.LoadRealData();
        withData.Rivals.Competition.Enabled = false;
        GameState with = Season(withData);
        GameData empty = TestEnv.LoadRealData();
        empty.Rivals = new RivalsDef();
        GameState without = Season(empty);

        Assert.NotNull(with.Market);
        Assert.Null(without.Market);
        GameSnapshot sa = with.Capture();
        GameSnapshot sb = without.Capture();
        sa.Market = null;
        // v0.44：大事记里对手 / 题材的条目属于业界（和 Market 一起去掉）；本社的条目两边必须一样。
        sa.Chronicle.RemoveAll(e => e.StudioId != 0 || e.RivalWorkId != 0 || e.Type.StartsWith("market.", System.StringComparison.Ordinal));
        Assert.NotEmpty(sb.Chronicle);
        Assert.Equal(JsonConvert.SerializeObject(sb), JsonConvert.SerializeObject(sa));
    }

    private static GameState Season(GameData data)
    {
        var state = new GameState(2003, 20260926UL, data);
        ScenarioSetup.AddStandardTeam(state);
        AnimeWork work = ScenarioSetup.CreateSeason(state, "业界无关", ScenarioSetup.StandardPreweeks);
        var sim = new Simulation(state);
        for (int i = 0; i < 80 && !work.Evaluated; i++)
        {
            while (state.PendingDecisions.Count > 0)
            {
                sim.ApplyCommand(new ResolveDeadlineCommand { DecisionId = state.PendingDecisions[0].Id, Option = DropOption.Delay });
            }

            sim.AdvanceWeek();
            state.PendingEvents.Clear();
        }

        Assert.True(work.Evaluated);
        return state;
    }

    [Fact]
    public void OldSave_GetsIndustryOnFirstAdvance()
    {
        GameState s = NewGame.Create(TestEnv.LoadRealData(), 9UL, 2010, StartType.Mid);
        GameSnapshot snapshot = s.Capture();
        snapshot.Market = null; // 模拟 v25 以前的存档
        GameState restored = GameState.Restore(JsonConvert.DeserializeObject<GameSnapshot>(JsonConvert.SerializeObject(snapshot))!, TestEnv.LoadRealData());
        Assert.Null(restored.Market);
        new Simulation(restored).AdvanceWeek();
        Assert.NotNull(restored.Market);
        Assert.Equal(s.Data.Rivals.Studios.Count(d => d.Founded <= 2010), restored.Market!.Studios.Count);
    }

    [Fact]
    public void ISqrt_IsExact()
    {
        foreach (long n in new long[] { 0, 1, 2, 3, 4, 15, 16, 17, 999_999, 1_000_000, 4_000_000_000_000 })
        {
            int r = RivalSystem.ISqrt(n);
            Assert.True((long)r * r <= n && ((long)r + 1) * (r + 1) > n, $"√{n} = {r}");
        }
    }
}
