using System;
using System.IO;
using System.Linq;
using AnimeStudio.Core.Data;
using AnimeStudio.Core.Model;
using AnimeStudio.Core.Rules;
using AnimeStudio.Core.Sim;
using Newtonsoft.Json;
using Xunit;

namespace AnimeStudio.Core.Tests;

/// <summary>v0.33 职种重修（职种重修.md）：摄影·CG 年代系数、八项属性、班长两部分、专业职种、迁移。</summary>
public class JobRevisionTests
{
    private static GameState NewState(int year = 2003) => new(year, 42, TestEnv.LoadRealData());

    private static Employee Add(GameState state, int id, string job, string dim, int skill, int teamId = Team.StartingTeamId)
    {
        var e = new Employee { Id = id, Name = $"员工{id}", JobId = job, TeamId = teamId, Stability = 1000 };
        e.Skills.Set(dim, skill);
        state.AddEmployee(e);
        return e;
    }

    private static ProcessState Process(AnimeWork work, string id) => work.Episodes[0].Processes.Single(p => p.ProcessId == id);

    private static ProcessDef Def(GameState state, string id) => state.Data.GetProcess(id)!;

    // ---- 摄影·CG 年代系数 ----

    [Theory]
    [InlineData(2003, 400)]
    [InlineData(1995, 400)]
    [InlineData(2020, 1000)]
    [InlineData(2030, 1000)]
    public void Compositor_EraCurve_LinearFrom2003To2020(int year, int expected)
    {
        Assert.Equal(expected, QualitySystem.JobEraPermille(NewState(year), "compositor"));
        Assert.Equal(1000, QualitySystem.JobEraPermille(NewState(year), "artist"));
    }

    [Fact]
    public void Compositor_EraCurve_Midpoint()
    {
        // 2003 → 2020 共 17 年，每年 +600 ÷ 17 ≈ 35‰；2011 年 = 400 + 8 × 600 ÷ 17 ≈ 682‰。
        int mid = QualitySystem.JobEraPermille(NewState(2011), "compositor");
        Assert.InRange(mid, 670, 695);
    }

    [Fact]
    public void Compositor_ScoresAtEraPermille_ArtistFull()
    {
        GameState state = NewState();
        Employee artist = Add(state, 1, "artist", Dimensions.Visual, 60);
        Employee comp = Add(state, 2, "compositor", Dimensions.Visual, 60);
        AnimeWork work = ProductionSetup.CreateWork(state, "作品", 0, "climax");
        ProcessState visual = Process(work, "visual");

        QualitySystem.Contribute(state, work, visual, Def(state, "visual"), artist, 100);
        int artistScore = visual.Contributions.Single(c => c.EmployeeId == 1).Score;
        QualitySystem.Contribute(state, work, visual, Def(state, "visual"), comp, 100);
        int compScore = visual.Contributions.Single(c => c.EmployeeId == 2).Score;

        Assert.Equal(artistScore * 400 / 1000, compScore);
    }

    [Fact]
    public void FinisherAndCg_AreGone_CompositorDoesVisual()
    {
        GameData data = TestEnv.LoadRealData();
        Assert.Null(data.GetJob("finisher"));
        Assert.Null(data.GetJob("cg-artist"));
        Assert.Contains("compositor", data.GetProcess("visual")!.AllowedJobs);
        Assert.Contains(data.Balance.Talent.JobChanges, r => r.From == "compositor" && r.To == "artist" && r.Min == 60);
    }

    // ---- 班长 ----

    [Fact]
    public void Leader_OnlyPullsUp_NeverDown()
    {
        GameState state = NewState();
        Employee strong = Add(state, 1, "key-animator", Dimensions.Animation, 80);
        Employee leader = Add(state, 2, "director", Dimensions.Direction, 55);
        var sim = new Simulation(state);
        sim.ApplyCommand(new SetTeamLeaderCommand { TeamId = Team.StartingTeamId, EmployeeId = leader.Id });
        AnimeWork work = ProductionSetup.CreateWork(state, "作品", 0, "climax");
        ProcessState anim = Process(work, "animation");

        QualitySystem.Contribute(state, work, anim, Def(state, "animation"), strong, 100);

        // 班长 55 < 组员 80：不往下拽；八项都没超 60，没有加分。
        Assert.Equal(0, QualitySystem.LeaderBonus(state.Data.Balance, leader));
        Assert.Equal(QualitySystem.ScoreOf(state.Data.Balance, 100, 80), anim.Score);
    }

    [Fact]
    public void LeaderBonus_SumsEveryAttributeOverThreshold_Capped()
    {
        BalanceDef b = TestEnv.LoadRealData().Balance;
        var e = new Employee();
        e.Skills.Animation = 75;
        Assert.Equal(75, QualitySystem.LeaderBonus(b, e)); // 15 点 × 5‰
        e.Skills.Management = 70;
        Assert.Equal(125, QualitySystem.LeaderBonus(b, e)); // (15 + 10) × 5‰
        e.Skills.Social = 90;
        e.Skills.Research = 90;
        Assert.Equal(b.LeaderBonusCap, QualitySystem.LeaderBonus(b, e)); // 85 点 × 5 = 425‰ → 封顶 200‰
    }

    [Fact]
    public void LeaderLevel_UsesAllEightAttributes()
    {
        var e = new Employee();
        e.Skills.Direction = 60;
        e.Skills.Management = 78;
        Assert.Equal(78, QualitySystem.LeaderLevel(e));
    }

    [Fact]
    public void LeaderBonus_HalvedForOutsourced()
    {
        GameState state = NewState();
        Employee leader = Add(state, 1, "director", Dimensions.Direction, 80); // 超 20 点 → 100‰
        var sim = new Simulation(state);
        sim.ApplyCommand(new SetTeamLeaderCommand { TeamId = Team.StartingTeamId, EmployeeId = leader.Id });
        AnimeWork work = ProductionSetup.CreateWork(state, "作品", 0, "climax");
        Assert.Equal(100, QualitySystem.LeaderBonusFor(state, work));

        // 外包水平 90 ≥ 班长 80：不拉；稳定 1000：没有波动。外包分 = 基础分 × (1000 + 100 ÷ 2)‰。
        var firm = new OutsourcerDef { Id = "test-firm", Quality = 90, Stability = 1000 };
        ProcessState anim = Process(work, "animation");
        QualitySystem.ContributeOutsourced(state, work, anim, firm, 100);
        Assert.Equal(QualitySystem.ScoreOf(state.Data.Balance, 100, 90) * 1050 / 1000, anim.Contributions.Single().Score);
    }

    // ---- 专业职种 ----

    [Fact]
    public void Specialist_CannotJoinProductionTeam_ButCanJoinPromoDept()
    {
        GameState state = NewState();
        int promo = ScenarioSetup.AddPromotionDepartment(state);
        Employee p = state.Employees.First(e => e.JobId == "promoter");
        var sim = new Simulation(state);
        Assert.True(TalentSystem.IsSpecialist(state, "promoter"));
        Assert.False(TalentSystem.IsSpecialist(state, "compositor"));
        Assert.Throws<ArgumentException>(() => sim.ApplyCommand(new MoveEmployeeToTeamCommand { EmployeeId = p.Id, TeamId = Team.StartingTeamId }));
        sim.ApplyCommand(new MoveEmployeeToTeamCommand { EmployeeId = p.Id, TeamId = Team.NoTeam });
        sim.ApplyCommand(new MoveEmployeeToTeamCommand { EmployeeId = p.Id, TeamId = promo });
        Assert.Equal(promo, p.TeamId);
    }

    [Fact]
    public void FutureSpecialists_DefinedButNotOnMarket_UntilTheirDepartmentExists()
    {
        GameData data = TestEnv.LoadRealData();
        // v0.34 研究部上线后研究员上市场；检查 / 人事 / 市场等 v0.39～v0.40 才进 jobWeights。
        // 研究部什么职种都收（研究设计.md），所以它们已经「有部门」，挡住它们上市场的是 jobWeights。
        foreach (string job in new[] { "inspector", "hr", "marketer" })
        {
            Assert.True(data.GetJob(job)!.IsSpecialist);
            Assert.False(data.Balance.Talent.JobWeights.ContainsKey(job));
        }

        Assert.True(TalentSystem.HasDepartmentFor(data, "promoter"));
        Assert.True(TalentSystem.HasDepartmentFor(data, "researcher"));
        Assert.True(data.Balance.Talent.JobWeights.ContainsKey("researcher"));
    }

    [Fact]
    public void Market_AlwaysHasAPromoter_WithHighSocialAndNearZeroProduction()
    {
        GameState state = NewState();
        TalentSystem.Refresh(state);
        TalentCandidate c = state.Candidates.First(x => x.Employee.JobId == "promoter");
        Employee e = c.Employee;
        Assert.True(e.Skills.Social >= state.Data.Balance.Talent.Tiers.Find(t => t.Id == "regular")!.SkillMin);
        Assert.All(Dimensions.All, d => Assert.InRange(e.Skills.Get(d), 0, state.Data.Balance.Talent.SpecialistProductionMax));
        Assert.True(e.Skills.Management >= state.Data.Balance.Talent.OffSkillMin);
    }

    [Fact]
    public void Market_ProductionHire_HasAllEightAttributes()
    {
        GameState state = NewState();
        TalentSystem.Refresh(state);
        Employee e = state.Candidates.First(x => x.Employee.JobId == "key-animator").Employee;
        TalentBalanceDef t = state.Data.Balance.Talent;
        Assert.All(Dimensions.Attributes, d => Assert.InRange(e.Skills.Get(d), t.OffSkillMin, t.OffSkillMax));
        Assert.All(Dimensions.AllEight, d => Assert.True(e.Potential.Get(d) >= e.Skills.Get(d)));
    }

    // ---- 部门读主 70% + 副 30% ----

    [Fact]
    public void PromoDept_ReadsSocial70_Management30()
    {
        GameState state = NewState();
        DepartmentDef promo = state.Data.GetDepartment("promo-dept")!;
        var e = new Employee();
        e.Skills.Social = 80;
        e.Skills.Management = 40;
        Assert.Equal(68, DepartmentSystem.MemberSkill(state, promo, e)); // 80 × 0.7 + 40 × 0.3
        DepartmentDef anim = state.Data.GetDepartment("animation-dept")!;
        e.Skills.Animation = 66;
        Assert.Equal(66, DepartmentSystem.MemberSkill(state, anim, e));
    }

    [Fact]
    public void Attributes_NotCappedAt70_ProductionIs()
    {
        TalentBalanceDef t = TestEnv.LoadRealData().Balance.Talent;
        Assert.Equal(t.GrowthCap, GrowthSystem.CapFor(t, Dimensions.Animation));
        Assert.Equal(int.MaxValue, GrowthSystem.CapFor(t, Dimensions.Social));
        Assert.Equal(int.MaxValue, GrowthSystem.CapFor(t, Dimensions.Research));
    }

    [Fact]
    public void Training_SocialCourse_Accepted()
    {
        GameState state = NewState();
        int room = ScenarioSetup.AddFreeDepartment(state, "training-room", "培养室", 4);
        GrowthSystem.SetCourse(state, room, Dimensions.Social);
        Assert.Equal(Dimensions.Social, state.GetTeam(room)!.Course);
        Assert.Throws<ArgumentException>(() => GrowthSystem.SetCourse(state, room, Dimensions.LegacyPromotion));
    }

    // ---- 标记 ----

    [Fact]
    public void Atoms_ExposeAttributesAndLeaderBonus()
    {
        GameState state = NewState();
        Employee leader = Add(state, 1, "director", Dimensions.Direction, 80);
        leader.Skills.Social = 44;
        var sim = new Simulation(state);
        sim.ApplyCommand(new SetTeamLeaderCommand { TeamId = Team.StartingTeamId, EmployeeId = leader.Id });
        var ctx = new RuleContext(state) { Employee = leader, TeamId = Team.StartingTeamId };

        bool Check(string field, int value) => RuleEngine.Evaluate(
            ctx, new ConditionDef { Type = "compare", Field = field, Op = "==", Value = value });

        Assert.True(Check("employee.social", 44));
        Assert.True(Check("employee.specialist", 0));
        Assert.True(Check("employee.leaderBonus", 100));
        Assert.True(Check("team.leaderBonus", 100));
        Assert.True(Check("team.leaderLevel", 80));
        Assert.True(Check("team.best.social", 44));
        Assert.Equal("班长加分‰", Content.IncidentCatalog.FieldName(state.Data, "team.leaderBonus"));
        Assert.Equal("队里最高交际技能", Content.IncidentCatalog.FieldName(state.Data, "team.best.social"));
    }

    // ---- 迁移 ----

    [Fact]
    public void V31Fixture_Migrates_JobsMerged_PromotionIntoSocial_AttributesSeeded()
    {
        string raw = File.ReadAllText(TestEnv.FixturePath(Path.Combine("saves", "v31.json")));
        GameSnapshot snapshot = JsonConvert.DeserializeObject<GameSnapshot>(raw)!;
        int oldCompositors = snapshot.Employees.Count(e => e.JobId is "finisher" or "cg-artist");
        SnapshotMigrations.Migrate(snapshot);

        Assert.Equal(SnapshotMigrations.CurrentVersion, snapshot.SchemaVersion);
        Assert.DoesNotContain(snapshot.Employees, e => e.JobId is "finisher" or "cg-artist");
        Assert.Equal(oldCompositors, snapshot.Employees.Count(e => e.JobId == "compositor"));
        Assert.All(snapshot.Employees, e => Assert.All(Dimensions.Attributes, d => Assert.True(e.Skills.Get(d) > 0)));
        Assert.DoesNotContain(snapshot.Candidates, c => c.Employee.JobId is "finisher" or "cg-artist");
        Employee promoter = snapshot.Candidates.Select(c => c.Employee).Single(e => e.JobId == "promoter"); // 人才市场上的宣传
        Assert.True(promoter.Skills.Social >= 50); // 旧宣传值并入交际
        Assert.DoesNotContain("\"Promotion\"", JsonConvert.SerializeObject(snapshot.Employees));
    }

    [Theory]
    [InlineData(40, 15)]
    [InlineData(60, 20)]
    [InlineData(75, 30)]
    [InlineData(90, 35)]
    public void Migration_AttributeStart_ByTier(int main, int expected)
    {
        var snapshot = new GameSnapshot { SchemaVersion = 31, StartYear = 2003 };
        var e = new Employee { Id = 1, JobId = "cg-artist" };
        e.Skills.Visual = main;
        snapshot.Employees.Add(e);
        snapshot.Teams.Add(new Team { Id = 9, Name = "培养室", DepartmentTypeId = "training-room", Course = "promotion" });
        SnapshotMigrations.Migrate(snapshot);
        Assert.Equal("compositor", e.JobId);
        Assert.Equal(expected, e.Skills.Research);
        Assert.Equal(expected, e.Skills.Management);
        Assert.Equal(expected, e.Skills.Social);
        Assert.Equal(Dimensions.Social, snapshot.Teams[0].Course);
    }
}
