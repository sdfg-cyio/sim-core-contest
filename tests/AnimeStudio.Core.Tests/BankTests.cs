using System;
using System.Linq;
using AnimeStudio.Core.Common;
using AnimeStudio.Core.Model;
using AnimeStudio.Core.Sim;
using Xunit;

namespace AnimeStudio.Core.Tests;

/// <summary>
/// v0.29 银行信用：新开局开银行、测试场景 / 旧档不开；额度 = 资产 × 星级比例（有下限）；透支计息；超额不能花钱；
/// 连续超额 bankruptWeeks 周破产、破产后不能推进；试跑不破产；不抽随机数。
/// </summary>
public class BankTests
{
    private const ulong Seed = 20261101UL;

    /// <summary>把资金改成 funds（快照往返；Funds 只能由系统改）。</summary>
    private static GameState WithFunds(GameState s, long funds)
    {
        GameSnapshot snapshot = s.Capture();
        snapshot.Funds = funds;
        return GameState.Restore(snapshot, s.Data);
    }

    private static GameState Mid() => NewGame.Create(TestEnv.LoadRealData(), Seed, 2003, StartType.Mid);

    [Fact]
    public void Off_ForTestScenarios_LikeV028()
    {
        var s = new GameState(2003, Seed, TestEnv.LoadRealData());
        Assert.False(s.BankEnabled);
        Assert.False(BankSystem.Enabled(s));
        Assert.Equal(long.MaxValue, BankSystem.Limit(s));
        s = WithFunds(s, -50_000);
        Assert.False(BankSystem.OverLimit(s));
        var sim = new Simulation(s);
        for (int i = 0; i < 20; i++)
        {
            sim.AdvanceWeek();
        }

        Assert.False(s.Bankrupt);
        Assert.DoesNotContain(s.PendingEvents, e => e is BankInterestEvent);
    }

    [Fact]
    public void NewGame_HasCredit_FromAssetsAndStars_WithAFloor()
    {
        GameState s = Mid();
        Assert.True(BankSystem.Enabled(s));
        Assert.Equal(1, StudioRatingSystem.Stars(s));
        long floor = EraSystem.Cost(s, s.Data.Balance.Bank.MinLimit);
        long byAssets = BankSystem.Assets(s) * s.Data.Balance.Bank.LimitPermille[0] / 1000;
        Assert.Equal(Math.Max(floor, byAssets), BankSystem.Limit(s));
        Assert.True(BankSystem.Facilities(s) > 0);

        // 星级越高额度比例越高。
        Assert.True(s.Data.Balance.Bank.LimitPermille.SequenceEqual(s.Data.Balance.Bank.LimitPermille.OrderBy(x => x)));
        Assert.True(s.Data.Balance.Bank.InterestPermille.SequenceEqual(s.Data.Balance.Bank.InterestPermille.OrderByDescending(x => x)));
    }

    [Fact]
    public void Overdraft_ChargesInterest_WithoutTouchingRng()
    {
        GameState s = WithFunds(Mid(), -300);
        RngState pipeline = s.PipelineRng.Capture(), events = s.EventRng.Capture(), content = s.ContentRng.Capture();
        long before = s.Funds;
        BankSystem.RunWeek(s);
        BankInterestEvent interest = Assert.Single(s.PendingEvents.OfType<BankInterestEvent>());
        Assert.Equal(Math.Max(1, 300L * BankSystem.InterestPermille(s) / 1000 / GameClock.WeeksPerYear), interest.Interest);
        Assert.Equal(before - interest.Interest, s.Funds);
        Assert.Equal(pipeline.State, s.PipelineRng.Capture().State);
        Assert.Equal(events.State, s.EventRng.Capture().State);
        Assert.Equal(content.State, s.ContentRng.Capture().State);
    }

    [Fact]
    public void WithinLimit_CanStillSpend_OverLimit_Cannot()
    {
        GameState s = WithFunds(Mid(), -100);
        Assert.False(BankSystem.OverLimit(s));
        Assert.Null(BankSystem.CanSpend(s, 50, "测试"));
        Assert.NotNull(BankSystem.CanSpend(s, BankSystem.Limit(s), "测试")); // 超出剩余额度

        GameState over = WithFunds(Mid(), -BankSystem.Limit(Mid()) - 1);
        Assert.True(BankSystem.OverLimit(over));
        Assert.NotNull(BankSystem.CanSpend(over, 0, "立项"));
        Assert.NotNull(TalentSystem.ValidateHire(over, over.Candidates.First(c => c.MinReputation == 0).Id, Team.StartingTeamId, false));
        Assert.Throws<ArgumentException>(() => new ExpandRoomCommand { TeamId = Team.StartingTeamId }.Apply(over));
        Assert.Throws<ArgumentException>(() => new CreateDepartmentCommand { DepartmentTypeId = "promo-dept", TeamName = "宣传部", RoomCapacity = 4 }.Apply(over));
    }

    [Fact]
    public void OverLimit_ForBankruptWeeks_GoesBankrupt_AndTheGameStops()
    {
        GameState s = WithFunds(Mid(), -100_000);
        int weeks = s.Data.Balance.Bank.BankruptWeeks;
        var sim = new Simulation(s);
        for (int i = 1; i < weeks; i++)
        {
            sim.AdvanceWeek();
            OverLimitEvent warn = Assert.Single(s.PendingEvents.OfType<OverLimitEvent>());
            Assert.Equal(weeks - i, warn.WeeksLeft);
            s.PendingEvents.Clear();
        }

        Assert.False(s.Bankrupt);
        sim.AdvanceWeek();
        Assert.True(s.Bankrupt);
        Assert.Single(s.PendingEvents.OfType<BankruptEvent>());
        Assert.Throws<InvalidOperationException>(() => sim.AdvanceWeek());

        // 破产进存档。
        GameState copy = ForecastSystem.Clone(s);
        Assert.True(copy.Bankrupt);
    }

    [Fact]
    public void Limit_UsesRecentPeakAssets_SoItDoesNotCollapseTheWeekAWorkEnds()
    {
        GameState s = Mid();
        int keep = s.Data.Balance.Bank.PeakWeeks;
        Assert.True(keep > 0);
        s.RecentAssets.Add(50_000); // 上周还有一部在制的大作
        Assert.Equal(50_000, BankSystem.CreditAssets(s));
        Assert.Equal(50_000L * BankSystem.LimitPermille(s) / 1000, BankSystem.Limit(s));

        for (int i = 0; i < keep; i++)
        {
            BankSystem.RunWeek(s); // 每周记一次当前资产，旧的高点 keep 周后滚出去
        }

        Assert.Equal(keep, s.RecentAssets.Count);
        Assert.Equal(BankSystem.Assets(s), BankSystem.CreditAssets(s));
        Assert.Equal(s.RecentAssets, ForecastSystem.Clone(s).RecentAssets); // 进存档
    }

    [Fact]
    public void BackWithinLimit_ResetsTheCount()
    {
        GameState s = WithFunds(Mid(), -100_000);
        BankSystem.RunWeek(s);
        Assert.Equal(1, s.OverLimitWeeks);
        s = WithFunds(s, 0);
        BankSystem.RunWeek(s);
        Assert.Equal(0, s.OverLimitWeeks);
    }

    [Fact]
    public void Forecast_NeverGoesBankrupt()
    {
        GameState s = Mid();
        ScenarioSetup.CreateSeason(s, "试跑", ScenarioSetup.MidPreweeks);
        s = WithFunds(s, -100_000);
        ScheduleForecast f = ForecastSystem.Run(s, s.Works[0].Id);
        Assert.True(f.WeeksSimulated > s.Data.Balance.Bank.BankruptWeeks); // 一直跑到播完，没有半路破产
        Assert.False(s.Bankrupt);
    }
}
