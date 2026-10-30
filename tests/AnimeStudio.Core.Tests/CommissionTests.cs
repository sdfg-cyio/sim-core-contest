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

    private static CreateWorkCommand Cmd(Commission c, string title = "委托作", int air = 12, string[]? episodes = null, string? tier = null) => new()
    {
        Title = title,
        ElementIds = ScenarioSetup.DefaultElements.ToArray(),
        Cast = ScenarioSetup.DefaultCast.Select(m => new CastSpec { Name = m.Name, ArchetypeId = m.ArchetypeId, Role = m.Role }).ToArray(),
        EpisodeTypeIds = episodes ?? ScenarioSetup.DefaultSeason,
        AirStartWeekIndex = air,
        CommissionId = c.Id,
        BudgetTier = tier ?? string.Empty,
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
            Assert.Equal(c.Clauses.Count, letter.Count(l => l.StartsWith("对赌") || l.StartsWith("加分") || l.StartsWith("底线")));
            Assert.Single(c.Clauses, k => k.Kind == CommissionKinds.Floor); // v0.27：每张都有交付底线
            Assert.Equal(900, c.TrackPermille); // 还没有作品 = 新工作室按 90% 报价
            Assert.Contains(letter, l => l.Contains("按贵社实绩报价 90%"));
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
        Commission c = Offer(s, airBy: 20, minTier: s.Data.Balance.Budget.PremiumRank);
        const string premium = "premium";
        Assert.Contains("12 话", CreateWorkCommand.Validate(s, Cmd(c, episodes: ScenarioSetup.ShortFilm, tier: premium)));
        Assert.Contains("开播", CreateWorkCommand.Validate(s, Cmd(c, air: 30, tier: premium)));
        Assert.Contains("预算档", CreateWorkCommand.Validate(s, Cmd(c)));
        CreateWorkCommand wrongElement = Cmd(c, tier: premium);
        wrongElement.ElementIds = wrongElement.ElementIds.Reverse().ToArray();
        Assert.Contains("主题材", CreateWorkCommand.Validate(s, wrongElement));
        CreateWorkCommand both = Cmd(c, tier: premium);
        both.RightsOfferId = 99;
        Assert.NotNull(CreateWorkCommand.Validate(s, both));
        Assert.Null(CreateWorkCommand.Validate(s, Cmd(c, tier: premium)));

        // 签约后（开工前）预算档也不能降到下限以下
        new Simulation(s).ApplyCommand(Cmd(c, tier: premium));
        AnimeWork work = s.Works.Last();
        Assert.Contains("委托", BudgetSystem.Validate(s, work, "standard"));
        Assert.Null(BudgetSystem.Validate(s, work, "theater"));

        // 普通委托：TV 委托不能做成泡面番，节约可以。
        Commission plain = Offer(s, airBy: 30);
        Assert.Contains("预算档", CreateWorkCommand.Validate(s, Cmd(plain, "泡面", tier: "instant")));
        Assert.Null(CreateWorkCommand.Validate(s, Cmd(plain, "节约", tier: "frugal")));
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

    /// <summary>v0.27：参股的单子按 sharePermille 分回授权、配信和完结收益；同一部作品，分成 = 自主出资收入 × ‰。</summary>
    [Fact]
    public void SharedCommission_EarnsShareOfRevenue()
    {
        (GameState s, AnimeWork work, Commission c) Run(int share)
        {
            GameState s = Std();
            Commission c = Offer(s, airBy: 40, minTier: 1);
            c.SharePermille = share;
            new Simulation(s).ApplyCommand(Cmd(c, air: 16));
            AnimeWork work = s.Works.Last();
            RunToEnd(s, work);
            return (s, work, c);
        }

        (_, AnimeWork plain, _) = Run(0);
        (GameState ss, AnimeWork shared, Commission sc) = Run(100);
        Assert.Equal(0, plain.LicenseRevenue);
        Assert.Equal(0, plain.CompletionRevenueTotal);
        Assert.True(shared.LicenseRevenue > 0);
        Assert.True(shared.StreamingRevenue > 0);
        Assert.True(shared.CompletionRevenueTotal > 0);
        Assert.Equal(sc.Paid + sc.ClauseNet, shared.CommissionRevenue); // 分成不算进制作费一栏
        Assert.Contains(CommissionSystem.Letter(ss, sc), l => l.Contains("参股 10%"));
    }

    /// <summary>v0.27：按实绩报价看最近 2 部完结作品的平均评价；没有作品 = 90%。</summary>
    [Fact]
    public void TrackRecord_PricesByRecentAverage()
    {
        GameState s = Std();
        Assert.Equal(900, CommissionSystem.TrackPermille(s));
        AnimeWork Done(string title, int evaluation)
        {
            AnimeWork w = ScenarioSetup.CreateSeason(s, title, 10);
            w.Evaluated = true;
            w.Evaluation = evaluation;
            return w;
        }

        // v0.27 第 6 批：实绩只在 ±5% 内浮动（主报价改按成本）。
        Done("一", 30);
        Assert.Equal(950, CommissionSystem.TrackPermille(s));  // < 40
        Done("二", 70);
        Assert.Equal(1020, CommissionSystem.TrackPermille(s)); // (30+70)/2 = 50
        Done("三", 64);
        Assert.Equal(1040, CommissionSystem.TrackPermille(s)); // 只看最近 2 部：(70+64)/2 = 67
        ScenarioSetup.CreateSeason(s, "四（还在做）", 10);
        Assert.Equal(1040, CommissionSystem.TrackPermille(s)); // 没完结的不算
    }

    /// <summary>v0.27：守约 = repGain + 每条达成的对赌 repPerKpi；底线没达到算没守约、扣钱。</summary>
    [Fact]
    public void Standing_RewardsRisk_AndFloorBinds()
    {
        GameState s = Std();
        CommissionBalanceDef def = s.Data.Balance.Commission;
        AnimeWork Settle(string title, int evaluation, bool floor, params CommissionClause[] clauses)
        {
            AnimeWork w = ScenarioSetup.CreateSeason(s, title, 10);
            Commission c = CommissionSystem.AttachSynthetic(s, w, 0, clauses);
            if (floor)
            {
                var f = new CommissionClause { Kind = CommissionKinds.Floor, Timing = CommissionKinds.Evaluation, Penalty = 100 };
                f.Conditions.Add(new Rules.ConditionDef { Type = "compare", Field = "work.evaluation", Op = ">=", Value = def.FloorEvaluation });
                c.Clauses.Add(f);
            }

            w.Evaluated = true;
            w.Evaluation = evaluation;
            CommissionSystem.OnWorkEvaluated(s, w);
            return w;
        }

        Settle("稳妥", 50, floor: true);
        Assert.Equal(def.RepGain, s.ContractStanding);
        Settle("对赌", 50, floor: true, CommissionSystem.Kpi("work.evaluation", 45, 0, 0));
        Assert.Equal(def.RepGain * 2 + def.RepPerKpi, s.ContractStanding);
        AnimeWork bad = Settle("烂尾", def.FloorEvaluation - 1, floor: true);
        Assert.Equal(Math.Max(0, def.RepGain * 2 + def.RepPerKpi - def.RepLoss), s.ContractStanding);
        Assert.Equal(-100, bad.Commission!.ClauseNet); // 底线扣钱
        Assert.Equal(bad.Commission.Paid + bad.Commission.ClauseNet, bad.CommissionRevenue);
    }

    /// <summary>v0.27：委托方持有的 IP 不给工作室评级加点（别人的读者不让你出名）；旧名气公式也不算它。</summary>
    [Fact]
    public void ClientOwnedIp_DoesNotBuildReputation()
    {
        GameState s = Std();
        AnimeWork w = ScenarioSetup.CreateSeason(s, "大 IP", 10);
        IpSystem.EnsureIps(s);
        IpRecord ip = s.GetIp(w.IpId)!;
        ip.Readers = 100_000_000; // 远超 IP 评级门槛
        int famous = TalentSystem.LegacyReputation(s);
        int before = s.StarLog.Count;
        StudioRatingSystem.OnWorkEvaluated(s, w);
        Assert.Contains(s.StarLog.Skip(before), g => g.Source.Contains("自家 IP"));

        ip.ClientOwned = true;
        Assert.True(TalentSystem.LegacyReputation(s) < famous);
        before = s.StarLog.Count;
        StudioRatingSystem.OnWorkEvaluated(s, w);
        Assert.DoesNotContain(s.StarLog.Skip(before), g => g.Source.Contains("自家 IP"));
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
            BudgetTier = c.MinTierRank > CommissionSystem.PlainMinTierRank ? "premium" : string.Empty,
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
