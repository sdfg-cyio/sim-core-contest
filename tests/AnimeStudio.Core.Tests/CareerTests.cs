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

    /// <summary>外单信誉只随承包变：对赌全达成且没落下 +repGain，否则 −repLoss（不低于 0）；自制不变。</summary>
    [Fact]
    public void Standing_MovesOnlyWithCommissions()
    {
        CommissionBalanceDef def = TestEnv.LoadRealData().Balance.Commission;
        foreach (CareerRun r in Runs.Value)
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
}
