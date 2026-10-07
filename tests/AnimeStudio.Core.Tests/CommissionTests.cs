using System;
using System.Collections.Generic;
using System.Linq;
using AnimeStudio.Core.Data;
using AnimeStudio.Core.Model;
using AnimeStudio.Core.Rules;
using AnimeStudio.Core.Sim;
using Xunit;

namespace AnimeStudio.Core.Tests;

/// <summary>
/// v0.26 出资方式：公告板按季生成（确定、不消耗三路随机流）、委托书硬性要求、签约预付、
/// 承包时收入只有制作费（授权 / 配信 / 完结归委员会）、落下 / 赶工扣款、对赌与加分条款、IP 归委托方、大制作排除承包。
/// </summary>
public class CommissionTests
{
    private static GameState Std()
    {
        var state = new GameState(2003, 7UL, TestEnv.LoadRealData());
        ScenarioSetup.AddStandardTeam(state);
        return state;
    }

    /// <summary>手搓一张原创委托（不靠随机公告板）：主题材 = 默认企划的主题材、12 话、标准档。</summary>
    private static Commission Offer(GameState s, int airBy = 40, int minTier = 1, params CommissionClause[] clauses)
    {
        var c = new Commission
        {
            Id = s.NextCommissionId++, ClientId = "late-night-committee", ClientName = "测试委员会", Title = "委托作",
            Episodes = 12, ElementId = ScenarioSetup.DefaultElements[0], MinTierRank = minTier,
            AirByWeek = airBy, ExpiresWeek = s.WeekIndex + 10, Fee = 4800,
        };
        c.Clauses.AddRange(clauses);
        s.Commissions.Add(c);
        return c;
    }

    private static CreateWorkCommand Cmd(Commission c, string title = "委托作", int air = 12, string[]? episodes = null, string[]? tiers = null) => new()
    {
        Title = title,
        ElementIds = ScenarioSetup.DefaultElements.ToArray(),
        Cast = ScenarioSetup.DefaultCast.Select(m => new CastSpec { Name = m.Name, ArchetypeId = m.ArchetypeId, Role = m.Role }).ToArray(),
        EpisodeTypeIds = episodes ?? ScenarioSetup.DefaultSeason,
        AirStartWeekIndex = air,
        CommissionId = c.Id,
        BudgetTiers = tiers ?? new string[0],
    };

    [Fact]
    public void Board_IsSeasonal_Deterministic_AndLettersRead()
    {
        GameState a = Std();
        GameState b = Std();
        CommissionSystem.RunWeek(a);
        CommissionSystem.RunWeek(b);
        Assert.Equal(a.Data.Balance.Commission.OffersPerSeason, a.Commissions.Count);
        Assert.Equal(a.Commissions.Select(c => (c.Title, c.Fee, c.ClientName)), b.Commissions.Select(c => (c.Title, c.Fee, c.ClientName)));

        CommissionSystem.RunWeek(a); // 同一季不再补
        Assert.Equal(a.Data.Balance.Commission.OffersPerSeason, a.Commissions.Count);

        foreach (Commission c in a.Commissions)
        {
            // 名气 0 的工作室：只挂档次 ≤ 1 的单子（高一档看得到、接不了）
            Assert.True(c.MinReputation <= 1);
            Assert.True(c.Fee > 0 && c.AirByWeek > a.WeekIndex);
            List<string> letter = CommissionSystem.Letter(a, c);
            Assert.Contains(letter, l => l.Contains($"制作费 {c.Fee} 万"));
            Assert.Equal(c.Clauses.Count, letter.Count(l => l.StartsWith("对赌") || l.StartsWith("加分")));
            Assert.Equal(c.Source is null, c.ElementId.Length > 0);
        }
    }

    [Fact]
    public void Board_DoesNotTouchMainRngStreams()
    {
        GameState s = Std();
        string before = GoldenScenario.RngFingerprint(s);
        CommissionSystem.RunWeek(s);
        Assert.Equal(before, GoldenScenario.RngFingerprint(s));
    }

    [Fact]
    public void Sign_PaysAdvance_AndIpBelongsToClient()
    {
        GameState s = Std();
        Commission c = Offer(s);
        long funds = s.Funds;
        new Simulation(s).ApplyCommand(Cmd(c));
        AnimeWork work = s.Works.Last();
        Assert.Same(c, work.Commission);
        Assert.Empty(s.Commissions);
        long advance = c.Fee * s.Data.Balance.Commission.AdvancePermille / 1000;
        Assert.Equal(funds + advance, s.Funds);
        Assert.Equal(advance, work.CommissionRevenue);
        IpRecord ip = s.GetIp(work.IpId)!;
        Assert.True(ip.ClientOwned);

        CreateWorkCommand sequel = Cmd(c, "续作");
        sequel.CommissionId = 0;
        sequel.SourceIpId = ip.Id;
        Assert.Contains("委托方", CreateWorkCommand.Validate(s, sequel));
    }

    [Fact]
    public void Plan_MustMeetRequirements()
    {
        GameState s = Std();
        Commission c = Offer(s, airBy: 20, minTier: 2);
        string[] premium = Enumerable.Repeat("premium", 12).ToArray();
        Assert.Contains("12 话", CreateWorkCommand.Validate(s, Cmd(c, episodes: ScenarioSetup.ShortFilm, tiers: new[] { "premium", "premium", "premium" })));
        Assert.Contains("开播", CreateWorkCommand.Validate(s, Cmd(c, air: 30, tiers: premium)));
        Assert.Contains("预算档", CreateWorkCommand.Validate(s, Cmd(c)));
        CreateWorkCommand wrongElement = Cmd(c, tiers: premium);
        wrongElement.ElementIds = wrongElement.ElementIds.Reverse().ToArray();
        Assert.Contains("主题材", CreateWorkCommand.Validate(s, wrongElement));
        CreateWorkCommand both = Cmd(c, tiers: premium);
        both.RightsOfferId = 99;
        Assert.NotNull(CreateWorkCommand.Validate(s, both));
        Assert.Null(CreateWorkCommand.Validate(s, Cmd(c, tiers: premium)));

        // 签约后预算档也不能降到下限以下
        new Simulation(s).ApplyCommand(Cmd(c, tiers: premium));
        Episode ep = s.Works.Last().Episodes.Last();
        Assert.Contains("委托", BudgetSystem.Validate(s, ep, "standard"));
        Assert.Null(BudgetSystem.Validate(s, ep, "theater"));
    }

    [Fact]
    public void Commissioned_EarnsOnlyFee_AndClausesSettle()
    {
        GameState s = Std();
        Commission c = Offer(s, airBy: 40, minTier: 1,
            CommissionSystem.Kpi("work.evaluation", 1, 0, 0),     // 必然达成
            CommissionSystem.Kpi("work.evaluation", 101, 0, 0));  // 必然没达成
        c.Clauses[0].Reward = 300;
        c.Clauses[1].Penalty = 200;
        new Simulation(s).ApplyCommand(Cmd(c, air: 16));
        AnimeWork work = s.Works.Last();
        RunToEnd(s, work);

        Assert.Equal(0, work.LicenseRevenue);
        Assert.Equal(0, work.StreamingRevenue);
        Assert.Equal(0, work.AftermarketRevenue);
        Assert.Equal(0, work.CompletionRevenueTotal);
        Assert.True(work.CoreFans > 0); // 粉丝照算（进委托方的 IP）
        Assert.Equal(1, c.Clauses[0].Result);
        Assert.Equal(-1, c.Clauses[1].Result);
        Assert.Equal(100, c.ClauseNet);
        Assert.True(c.Settled);
        bool clean = !work.Episodes.Exists(e => e.EpisodeNo > 0 && (e.Unfinished || e.ForcedDelivery));
        if (clean)
        {
            Assert.Equal(c.Fee, c.Paid); // 全部按时交片 = 制作费一分不差
        }

        Assert.Equal(c.Paid + c.ClauseNet, work.CommissionRevenue);
        Assert.False(BudgetSystem.Qualifies(s, work)); // 承包作品不算大制作
        Assert.Equal(0, s.ContractStanding); // 有对赌没达成 → 信誉 −（已经是 0）
    }

    [Fact]
    public void Installment_CutsForcedAndUnfinished()
    {
        GameState s = Std();
        Commission c = Offer(s);
        new Simulation(s).ApplyCommand(Cmd(c));
        AnimeWork work = s.Works.Last();
        CommissionBalanceDef def = s.Data.Balance.Commission;
        long each = (c.Fee - c.Fee * def.AdvancePermille / 1000) / 12;

        Episode ok = work.Episodes[0];
        Assert.Equal(each, CommissionSystem.Installment(s, work, ok));
        Episode forced = work.Episodes[1];
        forced.ForcedDelivery = true;
        Assert.Equal(each * def.ForcedPayPermille / 1000, CommissionSystem.Installment(s, work, forced));
        Episode dropped = work.Episodes[2];
        dropped.ForcedDelivery = true;
        dropped.Unfinished = true;
        Assert.Equal(each * def.UnfinishedPayPermille / 1000, CommissionSystem.Installment(s, work, dropped));
    }

    [Fact]
    public void SourceCommission_IsAdaptation_WithoutRightsFee()
    {
        GameState s = Std();
        CommissionSystem.RunWeek(s);
        Commission? c = s.Commissions.FirstOrDefault(x => x.Source is not null);
        Assert.NotNull(c); // 种子 7 的第一季至少有一张出版社 / 游戏公司的单子
        var cmd = new CreateWorkCommand
        {
            Title = c!.Source!.Name,
            EpisodeTypeIds = c.Episodes == 24 ? ScenarioSetup.LongSeason : ScenarioSetup.DefaultSeason,
            AirStartWeekIndex = Math.Min(c.AirByWeek, 20),
            CommissionId = c.Id,
            SlotId = c.SlotId,
            BudgetTiers = c.MinTierRank > 1 ? Enumerable.Repeat("premium", c.Episodes).ToArray() : new string[0],
        };
        long funds = s.Funds;
        new Simulation(s).ApplyCommand(cmd);
        AnimeWork work = s.Works.Last();
        Assert.Equal(c.Source.ElementIds, work.ElementIds);
        Assert.Equal(0, work.RightsFee);
        Assert.Equal(c.Source.Characters.Count, work.Cast.Count);
        IpRecord ip = s.GetIp(work.IpId)!;
        Assert.True(ip.IsExternal && ip.ClientOwned);
        Assert.Equal(funds + c.Fee * s.Data.Balance.Commission.AdvancePermille / 1000, s.Funds);
    }

    [Fact]
    public void CastVoiceAtom_AndFields()
    {
        GameState s = Std();
        AnimeWork work = ScenarioSetup.CreateSeason(s, "原子", 10);
        VoiceActorDef voice = s.Data.VoiceActors[0];
        var ctx = new RuleContext(s) { Work = work };
        var cond = new List<ConditionDef> { new() { Type = BuiltInAtoms.CastVoice, Id = voice.Id, Role = "lead" } };
        Assert.False(RuleEngine.Evaluate(ctx, cond));
        work.Cast.First(m => m.Role == CastRole.Lead).VoiceActorId = voice.Id;
        Assert.True(RuleEngine.Evaluate(ctx, cond));

        work.PremiereViewers = 305_000;
        Assert.True(RuleEngine.Evaluate(ctx, new List<ConditionDef> { new() { Type = "compare", Field = "work.premiereViewers", Op = "==", Value = 30 } }));
        Assert.True(RuleEngine.Evaluate(ctx, new List<ConditionDef> { new() { Type = "compare", Field = "work.commissioned", Op = "==", Value = 0 } }));
    }

    [Fact]
    public void Disabled_IsInert()
    {
        GameData data = TestEnv.LoadRealData();
        data.Balance.Commission.Clients.Clear();
        var s = new GameState(2003, 7UL, data);
        CommissionSystem.RunWeek(s);
        Assert.Empty(s.Commissions);
    }

    private static void RunToEnd(GameState s, AnimeWork work)
    {
        var sim = new Simulation(s);
        for (int i = 0; i < 200 && !work.Evaluated; i++)
        {
            try
            {
                sim.AdvanceWeek();
            }
            catch (InvalidOperationException) when (s.PendingDecisions.Count > 0)
            {
                sim.ApplyCommand(new ResolveDeadlineCommand { DecisionId = s.PendingDecisions[0].Id, Option = DropOption.Delay });
            }

            s.PendingEvents.Clear();
        }

        Assert.True(work.Evaluated);
    }
}
