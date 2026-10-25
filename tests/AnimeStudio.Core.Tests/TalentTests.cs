using System;
using System.Linq;
using AnimeStudio.Core.Data;
using AnimeStudio.Core.Model;
using AnimeStudio.Core.Sim;
using Newtonsoft.Json;
using Xunit;

namespace AnimeStudio.Core.Tests;

/// <summary>
/// v0.24 人才市场与开局：刷新确定且不动三路随机流、新卒季、档位与名气门槛、知名员工信息、招聘 / 解雇 / 扩建、
/// 外单（不进排班、按成功度结算、划算）、年代成本、开局类型。
/// </summary>
public class TalentTests
{
    private static GameState Mid(ulong seed = 1, int year = 2003) => NewGame.Create(TestEnv.LoadRealData(), seed, year, StartType.Mid);

    [Fact]
    public void Refresh_IsDeterministic_AndDoesNotTouchMainRngStreams()
    {
        GameState a = Mid(5);
        GameState b = Mid(5);
        Assert.NotEmpty(a.Candidates);
        Assert.Equal(JsonConvert.SerializeObject(a.Candidates), JsonConvert.SerializeObject(b.Candidates));

        var plain = new GameState(2003, 5UL, TestEnv.LoadRealData());
        ScenarioSetup.AddMidStudio(plain);
        ScenarioSetup.AddPromotionDepartment(plain);
        Assert.Equal(JsonConvert.SerializeObject(plain.PipelineRng.Capture()), JsonConvert.SerializeObject(a.PipelineRng.Capture()));
        Assert.Equal(JsonConvert.SerializeObject(plain.EventRng.Capture()), JsonConvert.SerializeObject(a.EventRng.Capture()));
        Assert.Equal(JsonConvert.SerializeObject(plain.ContentRng.Capture()), JsonConvert.SerializeObject(a.ContentRng.Capture()));
    }

    [Fact]
    public void Market_RefreshesEachQuarter_SpringHasRookies_OldBatchLeaves()
    {
        GameState s = Mid(3);
        int firstId = s.Candidates[0].Id;
        var sim = new Simulation(s);
        int rookiesSpring = 0;
        int refreshes = 0;
        for (int i = 0; i < GameClock.WeeksPerYear; i++)
        {
            int before = s.TalentPeriod;
            sim.AdvanceWeek();
            s.PendingEvents.Clear();
            if (s.TalentPeriod != before)
            {
                refreshes++;
                Assert.DoesNotContain(s.Candidates, c => c.Id == firstId);
                if (GameClock.GetDate(s.WeekIndex, s.StartYear).Month == 4)
                {
                    rookiesSpring = s.Candidates.Count(c => c.TierId == "rookie");
                }
            }
        }

        Assert.Equal(4, refreshes);
        Assert.InRange(rookiesSpring, 6, 12);
    }

    [Fact]
    public void Tiers_RespectSkillRanges_AcesAreRareAndFamous()
    {
        int aces = 0;
        int periods = 0;
        for (ulong seed = 1; seed <= 40; seed++)
        {
            GameState s = Mid(seed);
            periods++;
            foreach (TalentCandidate c in s.Candidates)
            {
                TalentTierDef tier = s.Data.Balance.Talent.Tiers.Find(t => t.Id == c.TierId)!;
                string dim = TalentSystem.MainDimension(s, c.Employee.JobId);
                Assert.InRange(c.Employee.Skills.Get(dim), tier.SkillMin, tier.SkillMax);
                Assert.True(c.Employee.Potential.Get(dim) >= c.Employee.Skills.Get(dim));
                if (c.TierId is "ace" or "legend")
                {
                    aces++;
                    Assert.True(c.Employee.Famous && c.Employee.Credits.Count > 0);
                    Assert.Equal(c.ShownMin, c.ShownMax); // 知名：技能准确
                }
                else if (!c.Employee.Famous)
                {
                    Assert.True(c.ShownMax > c.ShownMin); // 无名：只给区间
                }
            }
        }

        Assert.InRange(aces, 4, 22); // 每季约 30%（85～89 25% + 90+ 5%），40 季
    }

    [Fact]
    public void Potential_IsMostlyOrdinary_FewGeniuses()
    {
        int total = 0;
        int high = 0;
        int ordinary = 0;
        for (ulong seed = 1; seed <= 40; seed++)
        {
            foreach (TalentCandidate c in Mid(seed).Candidates.Where(c => c.TierId is "rookie" or "regular"))
            {
                int p = c.Employee.Potential.Top();
                total++;
                high += p >= 85 ? 1 : 0;
                ordinary += p <= 74 ? 1 : 0;
            }
        }

        Assert.True(high * 1000 / total < 80, $"天赋 85+ 太多：{high}/{total}");
        Assert.True(ordinary * 1000 / total > 650, $"普通人太少：{ordinary}/{total}");
    }

    [Fact]
    public void Reputation_GatesVeterans_PremiumOfferBendsOneStep()
    {
        GameState s = Mid(2);
        s.Teams[0].RoomCapacity = 40;
        Assert.Equal(0, TalentSystem.Reputation(s));
        var veteran = new TalentCandidate { Id = 900, TierId = "veteran", MinReputation = 1, AskSalary = 10, Employee = ScenarioSetup.CreateEmployee(s, 0, "骨干", "key-animator") };
        var ace = new TalentCandidate { Id = 901, TierId = "ace", MinReputation = 2, AskSalary = 20, Employee = ScenarioSetup.CreateEmployee(s, 0, "大佬", "key-animator") };
        s.Candidates.Add(veteran);
        s.Candidates.Add(ace);

        Assert.Contains("2 倍", TalentSystem.ValidateHire(s, 900, 1, premium: false));
        Assert.Null(TalentSystem.ValidateHire(s, 900, 1, premium: true));
        Assert.NotNull(TalentSystem.ValidateHire(s, 901, 1, premium: true)); // 差两档：加价也不来

        s.StudioStars = 3; // v0.27：名气 = 星数 − 1
        Assert.Null(TalentSystem.ValidateHire(s, 901, 1, premium: false));
        Employee hired = TalentSystem.Hire(s, 900, 1, premium: true);
        Assert.Equal(20, hired.WeeklySalary);
        Assert.DoesNotContain(s.Candidates, c => c.Id == 900);
    }

    [Fact]
    public void Hire_Fire_Expand()
    {
        GameState s = Mid(4);
        int heads = s.Employees.Count;
        TalentCandidate c = s.Candidates.First(x => x.MinReputation == 0 && s.Data.GetJob(x.Employee.JobId)!.Processes.Count > 0);
        new HireCommand { CandidateId = c.Id, TeamId = 1 }.Apply(s);
        Assert.Equal(heads + 1, s.Employees.Count);

        Employee victim = s.Employees.First(e => e.TeamId == 1);
        long funds = s.Funds;
        int peerMorale = s.Employees.First(e => e.TeamId == 1 && e.Id != victim.Id).Morale;
        new FireCommand { EmployeeId = victim.Id }.Apply(s);
        Assert.Equal(funds - (long)victim.WeeklySalary * s.Data.Balance.Talent.SeveranceWeeks, s.Funds);
        Assert.True(s.Employees.First(e => e.TeamId == 1).Morale < peerMorale);

        int room = s.Teams[0].RoomCapacity;
        new ExpandRoomCommand { TeamId = 1 }.Apply(s);
        Assert.Equal(room + s.Data.Balance.Talent.RoomExpandSeats, s.Teams[0].RoomCapacity);

        // 房间满了不能招
        s.Teams[0].RoomCapacity = s.CountMembers(1);
        TalentCandidate next = s.Candidates.First(x => x.MinReputation == 0);
        Assert.Contains("满", TalentSystem.ValidateHire(s, next.Id, 1, false));
    }

    [Fact]
    public void Contract_TakesStaffOutOfPipeline_AndPaysMoreThanTheirWages()
    {
        GameState s = Mid(6);
        s.ContractOffers.Add(new ContractOffer { Id = 77, Client = "测试社", Staff = 3, Weeks = 4, Pay = 3 * 4 * s.Data.Balance.Talent.ContractPayPerStaffWeek, ExpiresWeek = 10 });
        ContractJob job = TalentSystem.AcceptContract(s, 77, 1);
        Assert.Equal(3, job.StaffIds.Count);
        Assert.Contains(job.StaffIds[0], TalentSystem.ContractStaff(s));
        Assert.Contains("外单", TalentSystem.ValidateFire(s, job.StaffIds[0]));
        Assert.Throws<ArgumentException>(() => new MoveEmployeeToTeamCommand { EmployeeId = job.StaffIds[0], TeamId = Team.NoTeam }.Apply(s));

        long wages = job.StaffIds.Sum(id => (long)s.Employees.First(e => e.Id == id).WeeklySalary) * 4;
        int pay = 0;
        var sim = new Simulation(s);
        for (int i = 0; i < 4; i++)
        {
            sim.AdvanceWeek();
            pay += s.PendingEvents.OfType<ContractCompletedEvent>().Sum(e => e.Pay);
            s.PendingEvents.Clear();
        }

        Assert.Empty(s.Contracts);
        Assert.True(pay > wages, $"外单报酬 {pay} 应高于派去的人这几周的工资 {wages}（闲着也要发工资，接单是赚的）");
    }

    [Fact]
    public void Era_RaisesCosts_NotSkillsOrBenchmark()
    {
        GameState early = Mid(1, 2003);
        GameState late = Mid(1, 2020);
        Assert.Equal(1000, EraSystem.CostFactor(early));
        Assert.True(EraSystem.CostFactor(late) > 1150);
        Employee e = ScenarioSetup.CreateEmployee(early, 0, "x", "key-animator");
        Assert.True(EconomySystem.MarketSalary(late, e) > EconomySystem.MarketSalary(early, e));

        // 人才分布不随年份通胀：中坚还是 50～68。
        Assert.All(late.Candidates.Where(c => c.TierId == "regular"), c => Assert.InRange(c.Employee.Skills.Top(), 50, 68));
    }

    [Fact]
    public void StartTypes_MidRichVeteran()
    {
        GameData data = TestEnv.LoadRealData();
        GameState mid = NewGame.Create(data, 1, 2003, StartType.Mid);
        Assert.Equal(8, mid.Employees.Count); // v0.29：开局不再送 2 人宣传部
        Assert.DoesNotContain(mid.Teams, t => t.DepartmentTypeId == "core:promo-dept");
        Assert.True(mid.BankEnabled);
        Assert.Equal(ScenarioSetup.MidRoom, mid.Teams[0].RoomCapacity);
        Assert.Equal(0, TalentSystem.Reputation(mid));

        GameState rich = NewGame.Create(data, 1, 2003, StartType.Rich);
        Assert.Empty(rich.Employees);
        Assert.Equal(ScenarioSetup.RichFunds, rich.Funds);
        foreach (JobDef job in data.Jobs.Where(j => j.Processes.Count > 0))
        {
            Assert.Contains(rich.Candidates, c => c.Employee.JobId == job.Id && c.MinReputation == 0); // 每道工序都有人可招
        }

        GameState vet = NewGame.Create(data, 1, 2003, StartType.Standard);
        Assert.Equal(ScenarioSetup.VeteranReputation, TalentSystem.Reputation(vet));
    }

    [Fact]
    public void MarketState_SurvivesSaveRoundTrip()
    {
        GameState s = Mid(8);
        s.ContractOffers.Add(new ContractOffer { Id = 5, Client = "x", Staff = 3, Weeks = 3, Pay = 100, ExpiresWeek = 9 });
        TalentSystem.AcceptContract(s, 5, 1);
        GameState copy = ForecastSystem.Clone(s);
        Assert.Equal(JsonConvert.SerializeObject(s.Capture()), JsonConvert.SerializeObject(copy.Capture()));
        Assert.NotEmpty(copy.Candidates);
        Assert.Single(copy.Contracts);
    }
}
