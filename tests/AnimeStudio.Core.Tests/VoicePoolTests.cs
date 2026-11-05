using System.Collections.Generic;
using System.Linq;
using AnimeStudio.Core.Common;
using AnimeStudio.Core.Data;
using AnimeStudio.Core.Model;
using AnimeStudio.Core.Sim;
using Xunit;

namespace AnimeStudio.Core.Tests;

/// <summary>
/// v0.29 声优池：保持约 30 人、每年出新人、老人引退、名气回归（中坚不会被涨空）、确定性且不碰三路随机流；
/// 声优加成：市场上的声优都比不请好；一线常忙（别家只留 1 档）、标准价难谈；各种价格随年代涨。
/// </summary>
public class VoicePoolTests
{
    private const ulong Seed = 20261102UL;

    private static GameState Mid(int year = 2003)
    {
        GameState s = NewGame.Create(TestEnv.LoadRealData(), Seed, year, StartType.Mid);
        s.BankEnabled = false; // 空转多年，只看声优池
        return s;
    }

    private static void RunYears(GameState s, int years)
    {
        var sim = new Simulation(s);
        for (int i = 0; i < years * GameClock.WeeksPerYear; i++)
        {
            sim.AdvanceWeek();
            s.PendingEvents.Clear();
        }
    }

    private static int Tier(GameState s, VoiceActorDef v) => VoiceSystem.Fame(s, v) switch { < 200 => 0, < 600 => 1, _ => 2 };

    [Trait("Data", "Full")]
    [Fact]
    public void Pool_StaysAroundTarget_AndEveryTierHasPeople_ForTenYears()
    {
        GameState s = Mid();
        int target = s.Data.Balance.Voice.Pool.TargetSize;
        Assert.Equal(target, VoicePoolSystem.Active(s).Count);
        for (int year = 1; year <= 10; year++)
        {
            RunYears(s, 1);
            List<VoiceActorDef> active = VoicePoolSystem.Active(s);
            Assert.InRange(active.Count, target - 4, target + s.Data.Balance.Voice.Pool.DebutMax);
            for (int tier = 0; tier < 3; tier++)
            {
                Assert.True(active.Count(v => Tier(s, v) == tier) >= 2, $"第 {year} 年 {tier} 档不到 2 人");
            }
        }

        Assert.NotEmpty(s.DebutVoiceActors);
        Assert.Contains(s.VoiceActors, v => v.RetiredYear > 0);

        // 声优池不碰三路随机流：关掉声优池跑同样的 10 年，三路流状态一样。
        GameState off = Mid();
        off.Data.Balance.Voice.Pool.TargetSize = 0;
        RunYears(off, 10);
        Assert.Equal(off.EventRng.Capture().State, s.EventRng.Capture().State);
        Assert.Equal(off.PipelineRng.Capture().State, s.PipelineRng.Capture().State);
        Assert.Equal(off.ContentRng.Capture().State, s.ContentRng.Capture().State);
    }

    [Fact]
    public void Pool_IsDeterministic_AndSurvivesSave()
    {
        GameState a = Mid();
        GameState b = Mid();
        RunYears(a, 3);
        RunYears(b, 3);
        Assert.Equal(a.DebutVoiceActors.Select(v => v.Id + v.Name + v.Acting), b.DebutVoiceActors.Select(v => v.Id + v.Name + v.Acting));

        GameState copy = ForecastSystem.Clone(a);
        RunYears(a, 1);
        RunYears(copy, 1);
        Assert.Equal(a.DebutVoiceActors.Count, copy.DebutVoiceActors.Count);
        Assert.Equal(VoicePoolSystem.Active(a).Select(v => v.Id), VoicePoolSystem.Active(copy).Select(v => v.Id));
    }

    [Trait("Data", "Full")]
    [Fact]
    public void LateStart_PoolHasEvolved_OldStarsRetired()
    {
        GameState late = Mid(2020);
        Assert.Equal(2020, late.VoicePoolYear);
        Assert.NotEmpty(late.DebutVoiceActors);
        Assert.True(VoiceSystem.GetState(late, "kurosaki-jin", create: false)!.RetiredYear > 0, "1958 年生的老一线到 2020 年应该退了");
        Assert.InRange(VoicePoolSystem.Active(late).Count, 26, 40);
    }

    [Trait("Data", "Full")]
    [Fact]
    public void Fame_DriftsTowardActing_SoBoostedMidsComeBack()
    {
        GameState s = Mid();
        VoiceActorState st = VoiceSystem.GetState(s, "hoshino-akari", create: true)!; // 演技 65 的中坚
        st.Fame = 900; // 被本社捧上去
        RunYears(s, 5);
        Assert.InRange(st.Fame, 200, 650); // 几年没被捧，回到中坚（&lt; 一线 600 附近）
    }

    [Trait("Data", "Full")]
    [Fact]
    public void Retired_AreNotInRoster_AndCannotBeNegotiated()
    {
        var s = new GameState(2003, Seed, TestEnv.LoadRealData());
        ScenarioSetup.AddStandardTeam(s);
        AnimeWork work = ScenarioSetup.CreateSeason(s, "引退", ScenarioSetup.StandardPreweeks);
        VoiceSystem.GetState(s, "amagi-makoto", create: true)!.RetiredYear = 2003;
        Assert.DoesNotContain(VoiceSystem.Roster(s, 0), v => v.Id == "core:amagi-makoto");
        Assert.NotNull(VoiceSystem.Validate(s, work.Id, work.Cast[0].CharacterId, "amagi-makoto", 999));
    }

    // ---- 声优加成（v0.29 开发者定：请谁都比不请好）----

    [Fact]
    public void EveryMarketVoice_BeatsNameless_OnPerformanceAndPopularity()
    {
        GameData data = TestEnv.LoadRealData();
        ScoreBalanceDef score = data.Balance.Score;
        int nameless = Capacity.Interpolate(score.PerformanceCurve, score.NamelessActing);
        Assert.Equal(score.PerformanceCurveOffset, nameless); // 不请 = 0
        foreach (VoiceActorDef v in data.VoiceActors)
        {
            Assert.True(Capacity.Interpolate(score.PerformanceCurve, v.Acting) > nameless, $"{v.Name} 演技 {v.Acting} 的表演分不高于不请");
            Assert.True(Capacity.Interpolate(data.Balance.Voice.ActingCurve, v.Acting) >= 1000, $"{v.Name} 让角色人气涨得比不请还慢");
            Assert.True(Capacity.Interpolate(data.Balance.Heat.VoiceFameCurve, v.Fame) > 1000, $"{v.Name} 不带开播期待");
        }

        Assert.True(data.Balance.Voice.Pool.DebutActingMin > score.NamelessActing);
    }

    [Trait("Data", "Full")]
    [Fact]
    public void TopVoices_AreBusy_ButNeverFullFromRivals_AndHardAtStandardPrice()
    {
        var s = new GameState(2003, Seed, TestEnv.LoadRealData());
        ScenarioSetup.AddStandardTeam(s);
        AnimeWork work = ScenarioSetup.CreateSeason(s, "一线", ScenarioSetup.StandardPreweeks);
        int lead = work.Cast[0].CharacterId;
        List<VoiceActorDef> tops = s.Data.VoiceActors.Where(v => VoiceSystem.IsTop(s, v)).ToList();
        Assert.True(tops.Count >= 5);
        int busy = 0, total = 0;
        for (int season = 0; season < 8; season++)
        {
            foreach (VoiceActorDef v in tops)
            {
                int booked = VoiceSystem.RivalBookings(s, v, season);
                Assert.True(booked < v.Slots, $"{v.Name} 第 {season} 季别家占满了"); // 别家永远不占满一线
                busy += booked == v.Slots - 1 ? 1 : 0;
                total++;
            }
        }

        Assert.True(busy * 10 >= total * 8, $"一线大多数季只剩 1 档（{busy}/{total}）");

        VoiceActorDef top = tops[0];
        VoiceActorDef mid = s.Data.GetVoiceActor("takamine-shion")!;
        int ask = VoiceSystem.Ask(s, top);
        int standard = VoiceSystem.Chance(s, work.Id, lead, top.Id, ask).Chance;
        int raised = VoiceSystem.Chance(s, work.Id, lead, top.Id, ask * 3 / 2).Chance;
        int midStandard = VoiceSystem.Chance(s, work.Id, lead, mid.Id, VoiceSystem.Ask(s, mid)).Chance;
        Assert.True(standard < 500, $"一线标准价同意概率 {standard}‰ 应低于一半");
        Assert.True(raised > standard + 150, "加价 50% 应明显好谈");
        Assert.True(midStandard > standard, "中坚标准价比一线好谈");
    }

    // ---- 价格随年代涨 ----

    [Trait("Data", "Full")]
    [Fact]
    public void Prices_FollowEraCost()
    {
        var early = new GameState(2003, Seed, TestEnv.LoadRealData());
        GameState late = Mid(2020);
        PackageDef pkg = early.Data.GetPackage("promo-tv-ad")!;
        Assert.Equal(pkg.Cost, DepartmentSystem.UnitCost(early, pkg));
        Assert.Equal(EraSystem.Cost(late, pkg.Cost), DepartmentSystem.UnitCost(late, pkg));
        Assert.True(DepartmentSystem.UnitCost(late, pkg) > pkg.Cost);

        VoiceActorDef va = early.Data.GetVoiceActor("sakurai-nanami")!;
        Assert.True(VoiceSystem.Ask(late, va) > VoiceSystem.Ask(early, va) || VoicePoolSystem.IsRetired(late, va));
        Assert.Equal("资金 -120万", Content.EffectText.ScaleMoney("资金 -120万", 1000));
        Assert.Equal("−150 万，观众不流失", Content.EffectText.ScaleMoney("−100 万，观众不流失", 1500));
    }

    [Fact]
    public void NewGame_HasNoFreePromotionDepartment_AndDepartmentsCostMoney()
    {
        GameState s = Mid();
        Assert.DoesNotContain(s.Teams, t => t.DepartmentTypeId == "core:promo-dept");
        Assert.All(s.Data.Departments, d => Assert.True(d.BuildCost > 0, $"{d.Name} 应有建造费"));
        long before = s.Funds;
        new CreateDepartmentCommand { DepartmentTypeId = "promo-dept", TeamName = "宣传部", RoomCapacity = 4 }.Apply(s);
        Assert.Equal(before - EraSystem.Cost(s, s.Data.GetDepartment("promo-dept")!.BuildCost), s.Funds);
    }
}
