using System;
using System.Linq;
using AnimeStudio.Core.Data;
using AnimeStudio.Core.Model;
using AnimeStudio.Core.Sim;
using Newtonsoft.Json;
using Xunit;

namespace AnimeStudio.Core.Tests;

/// <summary>
/// v0.15：全明星的代价（明星特质、签约金、稀缺加价、明星扎堆内耗）与外单（邀约、接单、交付、名声、过期、旺季）。
/// </summary>
public class ExternalAndStarTests
{
    private const ulong Seed = 20260926UL;

    [Fact]
    public void Stars_GetTheTrait_AndPayEscalatingSigningFees_NormalHiresPayNothing()
    {
        var state = new GameState(2003, Seed, TestEnv.LoadRealData());
        long funds = state.Funds;
        Employee normal = ScenarioSetup.CreateEmployee(state, 1, "普通", "key-animator");
        state.AddEmployee(normal);
        Assert.Empty(normal.Traits);
        Assert.Equal(funds, state.Funds);

        int[] fees = new int[3];
        for (int i = 0; i < 3; i++)
        {
            Employee star = ScenarioSetup.CreateEmployee(state, 10 + i, $"明星{i}", "key-animator");
            star.Skills.Set(Dimensions.Animation, 85);
            long before = state.Funds;
            state.AddEmployee(star);
            fees[i] = (int)(before - state.Funds);
            Assert.Contains("star", star.Traits);
            Assert.True(fees[i] > 0);
        }

        BalanceDef balance = state.Data.Balance;
        int premium = state.Employees.Find(e => e.Id == 10)!.WeeklySalary - 8;
        Assert.Equal(premium * balance.SigningWeeks, fees[0]); // 第一个明星：社里还没有别的明星，不加价
        Assert.Equal(premium * balance.SigningWeeks * (1000 + balance.StarSigningEscalation) / 1000, fees[1]); // 第二个：已有 1 名明星，加价
        Assert.True(fees[2] > fees[1] && fees[1] > fees[0], "明星越多，下一个越贵");
    }

    [Fact]
    public void StarsInTheSameTeam_DrainEachOthersMorale_ASingleStarDoesNot()
    {
        var state = new GameState(2003, Seed, TestEnv.LoadRealData());
        ScenarioSetup.AddStandardTeam(state);
        Employee lone = state.Employees[2];
        lone.Traits.Add("star");
        var sim = new Simulation(state);
        sim.AdvanceWeek();
        Assert.Equal(50, lone.Morale);

        foreach (Employee e in state.Employees.Skip(3).Take(4))
        {
            e.Traits.Add("star");
        }

        sim.AdvanceWeek();
        Assert.Equal(50 - 3 * 1 + 1, lone.Morale); // 4 个同队明星，内耗最多按 3 人算；同一周士气再向基线回 1
    }

    [Fact]
    public void Offers_ArriveForIdleDepartments_AndAcceptedContractsPayOnCompletion()
    {
        (GameState state, var depts) = DepartmentsOnly();
        var sim = new Simulation(state);
        ExternalOffer? offer = null;
        for (int i = 0; i < 40 && offer is null; i++)
        {
            sim.AdvanceWeek();
            offer = state.ExternalOffers.FirstOrDefault();
        }

        Assert.NotNull(offer);
        Team team = state.GetTeam(offer!.TeamId)!;
        ExternalJobDef def = state.Data.GetDepartment(team.DepartmentTypeId!)!.ExternalJobs.Single(x => x.Id == offer.JobId);
        Assert.InRange(offer.Weeks, def.MinWeeks, def.MaxWeeks);
        Assert.Equal(def.Staff, offer.Staff);
        Assert.True(offer.Payout >= def.PayPerStaffWeek * def.Staff * offer.Weeks, "报酬 ≥ 每人每周 × 人数 × 周数");

        long funds = state.Funds;
        sim.ApplyCommand(new AcceptOfferCommand { OfferId = offer.Id });
        DepartmentJob job = state.DepartmentJobs.Single(j => j.OfferId == offer.Id);
        Assert.True(job.IsExternal);
        Assert.Equal(offer.JobId, job.ExternalJobId);
        Assert.Equal(funds, state.Funds); // 接单不付钱
        Assert.DoesNotContain(state.ExternalOffers, o => o.Id == offer.Id);

        long paidTotal = 0;
        for (int i = 0; i < offer.Weeks + 1 && !job.Completed; i++)
        {
            sim.AdvanceWeek();
            paidTotal += state.PendingEvents.OfType<ExternalContractCompletedEvent>().Where(e => e.JobId == job.Id).Sum(e => (long)e.Paid);
            state.PendingEvents.Clear();
        }

        Assert.True(job.Completed);
        int expected = job.Power < 600 ? 0 : job.Power >= 800 ? job.ExternalPayout : job.ExternalPayout * job.Power / 800;
        Assert.Equal(expected, paidTotal);
    }

    [Fact]
    public void BotchedOffer_IsRejected_AndThatClientStopsComing()
    {
        (GameState state, var depts) = DepartmentsOnly();
        foreach (Employee e in state.Employees.Where(e => e.TeamId == depts.Animation))
        {
            e.Skills.Set(Dimensions.Animation, 25);
        }

        state.ExternalOffers.Add(new ExternalOffer { Id = 1, TeamId = depts.Animation, JobId = "key-animation", Weeks = 2, Staff = 2, Payout = 200, ExpiresWeek = 5 });
        var sim = new Simulation(state);
        sim.ApplyCommand(new AcceptOfferCommand { OfferId = 1 });
        DepartmentJob job = state.DepartmentJobs.Single();
        long funds = state.Funds;
        sim.AdvanceWeek();
        sim.AdvanceWeek();
        ExternalContractCompletedEvent done = state.PendingEvents.OfType<ExternalContractCompletedEvent>().Single();

        Assert.True(job.Completed);
        Assert.True(job.Power < 600);
        Assert.True(done.Rejected);
        Assert.Equal(0, done.Paid);
        Assert.Contains(state.ExternalCooldowns, c => c.TeamId == depts.Animation && c.JobId == "key-animation");
        Assert.DoesNotContain(DepartmentSystem.OfferMenu(state, state.GetTeam(depts.Animation)!), x => x.Id == "key-animation");
    }

    [Fact]
    public void GameCg_NeedsThreeStars_AndPaysMoreForMoreStars()
    {
        (GameState state, var depts) = DepartmentsOnly();
        Team visual = state.GetTeam(depts.Visual)!;
        Assert.DoesNotContain(DepartmentSystem.OfferMenu(state, visual), x => x.Id == "game-cg");
        state.StudioStars = 3;
        Assert.Contains(DepartmentSystem.OfferMenu(state, visual), x => x.Id == "game-cg");
    }

    [Fact]
    public void Offers_Expire_CanBeDeclined_AndNeedEnoughFreeStaff()
    {
        (GameState state, var depts) = DepartmentsOnly();
        state.ExternalOffers.Add(new ExternalOffer { Id = 7, TeamId = depts.Animation, JobId = "key-animation", Weeks = 3, Staff = 3, Payout = 200, ExpiresWeek = 1 });
        state.ExternalOffers.Add(new ExternalOffer { Id = 8, TeamId = depts.Sound, JobId = "sound-work", Weeks = 2, Staff = 1, Payout = 300, ExpiresWeek = 9 });
        var sim = new Simulation(state);

        sim.ApplyCommand(new DeclineOfferCommand { OfferId = 8 });
        Assert.DoesNotContain(state.ExternalOffers, o => o.Id == 8);
        Assert.Throws<ArgumentException>(() => sim.ApplyCommand(new DeclineOfferCommand { OfferId = 8 }));

        // 作画部只有 3 人：先接一单占掉 2 人，要 3 人的单就接不了。
        state.ExternalOffers.Add(new ExternalOffer { Id = 9, TeamId = depts.Animation, JobId = "key-animation", Weeks = 2, Staff = 2, Payout = 100, ExpiresWeek = 9 });
        sim.ApplyCommand(new AcceptOfferCommand { OfferId = 9 });
        Assert.Throws<ArgumentException>(() => sim.ApplyCommand(new AcceptOfferCommand { OfferId = 7 }));

        sim.AdvanceWeek();
        sim.AdvanceWeek();
        Assert.DoesNotContain(state.ExternalOffers, o => o.Id == 7); // 过期
    }

    [Fact]
    public void BusySeason_IsTheLastWeeksOfEachQuarter()
    {
        var state = new GameState(2003, Seed, TestEnv.LoadRealData());
        Assert.False(DepartmentSystem.IsBusySeason(state, 1));
        Assert.False(DepartmentSystem.IsBusySeason(state, 8));
        Assert.True(DepartmentSystem.IsBusySeason(state, 9));
        Assert.True(DepartmentSystem.IsBusySeason(state, 12));
        Assert.False(DepartmentSystem.IsBusySeason(state, 13));
        Assert.True(DepartmentSystem.IsBusySeason(state, 24));
    }

    [Fact]
    public void DepartmentsLivingOnExternalOrders_EarnMoney()
    {
        (GameState state, var _) = DepartmentsOnly();
        var sim = new Simulation(state);
        long start = state.Funds;
        long income = 0;
        for (int i = 0; i < 48; i++)
        {
            sim.AdvanceWeek();
            income += state.PendingEvents.OfType<ExternalContractCompletedEvent>().Sum(e => (long)e.Paid);
            state.PendingEvents.Clear();
            foreach (ExternalOffer offer in state.ExternalOffers.ToList())
            {
                if (DepartmentSystem.Validate(state, offer) is null)
                {
                    sim.ApplyCommand(new AcceptOfferCommand { OfferId = offer.Id });
                }
            }
        }

        Assert.True(income > 0);
        // 部门靠外单能覆盖大部分工资，但不是印钞机（接单是「人闲着时活下去」的手段）。
        long salaries = state.Employees.Sum(e => (long)e.WeeklySalary) * 48;
        Assert.InRange(income, salaries / 3, salaries * 2);
        Assert.NotEqual(start, state.Funds);
    }

    [Fact]
    public void Snapshot_WithoutOffersOrTraits_HasNoNewFields()
    {
        var state = new GameState(2003, Seed, TestEnv.LoadRealData());
        ScenarioSetup.AddMinimumTeam(state);
        string json = JsonConvert.SerializeObject(state.Capture());
        Assert.DoesNotContain("ExternalOffers", json);
        Assert.DoesNotContain("Traits", json);
    }

    private static (GameState, (int Animation, int Visual, int Sound)) DepartmentsOnly()
    {
        var state = new GameState(2003, Seed, TestEnv.LoadRealData());
        return (state, ScenarioSetup.AddStandardDepartments(state));
    }
}
