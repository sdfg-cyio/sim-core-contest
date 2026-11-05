using System;
using System.Collections.Generic;
using System.Linq;
using AnimeStudio.Core.Data;
using AnimeStudio.Core.Sim;
using Newtonsoft.Json;
using Xunit;

namespace AnimeStudio.Core.Tests;

/// <summary>
/// v0.27 大测试（承包部分）：生涯模拟连做 6 部、真公告板挑单。这里只守不变量和方向，具体数值看 `batch --career`。
/// </summary>
public class CareerTests
{
    private const int Seeds = 6;

    private static readonly Lazy<List<CareerRun>> Runs = new(() => CareerSimulation.RunAll(TestEnv.LoadRealData(), Seeds));

    /// <summary>关掉事件的同一批生涯（只给信誉结算测试用，见 Standing_MovesOnlyWithCommissions）。</summary>
    private static readonly Lazy<List<CareerRun>> NoIncidentRuns = new(() =>
    {
        GameData data = TestEnv.LoadRealData();
        data.Incidents.Clear();
        return CareerSimulation.RunAll(data, Seeds, CareerSimulation.Strategies.Where(s => s.Policy != FundingPolicy.Self).ToList());
    });

    private static List<CareerRun> Of(string id) => Runs.Value.FindAll(r => r.StrategyId == id);

    private static CareerStrategy Strategy(string id) => CareerSimulation.Strategies.First(s => s.Id == id);

    [Fact]
    public void SameSeed_SameCareer()
    {
        GameData data = TestEnv.LoadRealData();
        string a = JsonConvert.SerializeObject(CareerSimulation.Run(data, Strategy("board-std"), 3));
        string b = JsonConvert.SerializeObject(CareerSimulation.Run(data, Strategy("board-std"), 3));
        Assert.Equal(a, b);
    }

    [Trait("Data", "Full")]
    [Fact]
    public void EveryCareer_FinishesAllWorks()
    {
        Assert.All(Runs.Value, r =>
        {
            Assert.True(r.Completed, $"{r.StrategyId} 种子 {r.Seed} 有作品没完结");
            Assert.Equal(Strategy(r.StrategyId).Works, r.Works.Count); // v0.27.5 多班并行做 12 部
        });
    }

    [Fact]
    public void SelfPolicy_NeverTouchesTheBoard()
    {
        Assert.All(Runs.Value.Where(r => r.StrategyId.StartsWith("self-")), r =>
        {
            Assert.All(r.Works, w => Assert.False(w.Commissioned));
            Assert.Equal(0, r.FinalStanding);
        });
    }

    /// <summary>公告板策略真能从板上接到单子（不是一直等、退回自制），而且各档次、带原作和原创都接过。</summary>
    [Fact]
    public void BoardPolicy_SignsRealOffers()
    {
        List<CareerWork> works = Of("board-std").Concat(Of("board-mid")).Concat(Of("board-tiny")).SelectMany(r => r.Works).ToList();
        Assert.True(works.Count(w => w.Commissioned) * 10 >= works.Count * 9, "公告板策略九成以上的作品应是承包");
        Assert.Contains(works, w => w.Commissioned && w.Adaptation);
        Assert.Contains(works, w => w.Commissioned && !w.Adaptation);
        Assert.Contains(works, w => w.Grade > 0);
        Assert.All(works.Where(w => w.Commissioned), w => Assert.True(w.Fee > 0));
    }

    /// <summary>
    /// 外单信誉只随承包变：对赌全达成且没落下 +repGain，否则 −repLoss（不低于 0）；自制不变。
    /// v0.28：「委托方临时加需求」这类事件也会改信誉（studio.standing），所以这里用关掉事件的数据跑，只验承包结算本身。
    /// </summary>
    [Fact]
    public void Standing_MovesOnlyWithCommissions()
    {
        CommissionBalanceDef def = TestEnv.LoadRealData().Balance.Commission;
        foreach (CareerRun r in NoIncidentRuns.Value)
        {
            int standing = 0;
            foreach (CareerWork w in r.Works)
            {
                int expected = !w.Commissioned ? standing
                    : w.KpiFailed == 0 && !w.FloorFailed && w.Unfinished == 0 ? standing + def.RepGain + w.KpiMet * def.RepPerKpi
                    : Math.Max(0, standing - def.RepLoss);
                Assert.True(expected == w.Standing, $"{r.StrategyId} 种子 {r.Seed}《{w.Title}》信誉 {w.Standing}，应为 {expected}");
                standing = w.Standing;
            }
        }
    }

    /// <summary>挑单口味生效：safe 策略从不接对赌、精良档；所有承包作品的条款都判完了。</summary>
    [Fact]
    public void Preferences_AreHonoured_AndClausesSettle()
    {
        Assert.All(Of("board-std-safe").SelectMany(r => r.Works).Where(w => w.Commissioned), w =>
        {
            Assert.Equal(0, w.KpiMet + w.KpiFailed);
            Assert.False(w.Premium);
        });
        Assert.Contains(Of("board-std").SelectMany(r => r.Works), w => w.KpiMet + w.KpiFailed > 0);
    }

    /// <summary>
    /// 方向：承包的现金流更稳（全程最低资金高于只自制）；只自制的利润波动更大。
    /// 两种出资方式谁也不能在评价和利润上同时压倒对方（中等工作室为准，标准团队见 batch --career）。
    /// </summary>
    [Fact]
    public void Commission_SmoothsCashflow_ButDoesNotDominate()
    {
        foreach ((string self, string board) in new[] { ("self-std", "board-std"), ("self-mid", "board-mid"), ("self-tiny", "board-tiny") })
        {
            Assert.True(Of(board).Average(r => r.MinFunds) > Of(self).Average(r => r.MinFunds), $"{board} 的最低资金应高于 {self}");
        }

        List<CareerRun> s = Of("self-mid");
        List<CareerRun> b = Of("board-mid");
        int boardWins = s.Count(x => b.First(y => y.Seed == x.Seed) is CareerRun y
            && y.Works.Average(w => w.Evaluation) >= x.Works.Average(w => w.Evaluation) && y.Profit >= x.Profit);
        Assert.True(boardWins * 10 < Seeds * 9, "承包不应在评价和利润上同时压倒自主出资");
    }

    /// <summary>v0.27.6 接力：作品之间不等播完，所以作品重叠——下一部的立项周早于上一部的完结（评价）周；而且记了制作周。</summary>
    [Fact]
    public void Relay_OverlapsWorks()
    {
        foreach (CareerRun r in Of("new-mid-relay").Concat(Of("new-mid-cheap-relay")))
        {
            Assert.All(r.Works, w => Assert.True(w.ProducedWeek > w.GreenlitWeek, $"{r.StrategyId} 种子 {r.Seed}《{w.Title}》没记制作周"));
            // 上一部 12 话还在播（开播后 12 周内），下一部已经立项。
            Assert.True(Enumerable.Range(1, r.Works.Count - 1).Any(i => r.Works[i].GreenlitWeek < r.Works[i - 1].AirWeek + 12),
                $"{r.StrategyId} 种子 {r.Seed} 没有一部是在上一部播出中立项的");
        }
    }

    /// <summary>v0.27.6 节约档 + 接力：同样的时间里赚得比不接力多（做得快变成了钱）。</summary>
    [Fact]
    public void Relay_TurnsFrugalSpeedIntoMoney()
    {
        double PerYear(string id) => Of(id).Average(r => r.Profit * 48.0 / r.Weeks);
        Assert.True(PerYear("new-mid-cheap-relay") > PerYear("new-mid-cheap-smart"), "节约档接力的年利润应高于不接力");
    }

    /// <summary>v0.27.8 年代工作量：2020 年中等开局（编制按年代放大）认真做仍然盈利，评价和 2003 年开局差不多。</summary>
    [Trait("Data", "Full")]
    [Fact]
    public void Era_LateStartStillWorks()
    {
        List<CareerRun> late = Of("new-mid-self-2020");
        Assert.All(late, r => Assert.True(r.Profit > 0, $"种子 {r.Seed} 亏了 {r.Profit}"));
        double early = Of("new-mid-self").Average(r => r.Works.Average(w => w.Evaluation));
        // v0.29：2020 开局的声优池是「演变到 2020」的（老一线退了一批、换成新人），评价比 2003 略高；容差 ±6。
        Assert.InRange(late.Average(r => r.Works.Average(w => w.Evaluation)), early - 6, early + 6);
    }

    /// <summary>v0.27.9 玩家霸权：会经营的玩家大多 5 年内拿到第一次霸权（目标第 3～4 年、八成的局；现在约第 4.6 年、四分之三）；只连做的拿不到。</summary>
    [Fact]
    public void Hegemon_ManagerUsuallyGetsOne_PlainBotDoesNot()
    {
        List<CareerRun> m = Of("new-mid-manager");
        Assert.True(m.Count(r => r.FirstHegemonWeek > 0 && r.FirstHegemonWeek < 5 * GameClock.WeeksPerYear) * 2 >= m.Count, "过半的局 5 年内拿到霸权");
        Assert.True(m.Average(r => r.PlayerHegemons) >= 3);
        Assert.All(Of("new-mid-self"), r => Assert.Equal(0, r.PlayerHegemons));
    }

    /// <summary>v0.27.6 会经营：人涨了、评价明显高于只连做的 bot，规则本身不封顶（做得出霸权）；编制不超过座位。</summary>
    [Fact]
    public void Manager_GrowsPastTheBotCeiling()
    {
        List<CareerRun> m = Of("new-mid-manager");
        Assert.True(m.Average(r => r.Works.Skip(10).Average(w => w.Evaluation)) > Of("new-mid-self").Average(r => r.Works.Average(w => w.Evaluation)) + 10);
        Assert.True(m.Average(r => r.Works[r.Works.Count - 1].Headcount) > m.Average(r => r.Works[0].Headcount));
        Assert.Contains(m.SelectMany(r => r.Works), w => w.Evaluation >= 75);
        Assert.All(m.SelectMany(r => r.Works), w => Assert.True(w.Headcount <= CareerManager.MaxSeats + 10, $"人数 {w.Headcount}"));
    }
}
