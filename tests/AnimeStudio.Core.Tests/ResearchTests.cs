using System;
using System.Linq;
using AnimeStudio.Core.Data;
using AnimeStudio.Core.Model;
using AnimeStudio.Core.Rules;
using AnimeStudio.Core.Sim;
using Xunit;

namespace AnimeStudio.Core.Tests;

/// <summary>v0.34 研究（研究设计.md）：开局自带、门槛、先驱、跟风、进度、队列、工艺、标记、旧档。</summary>
public class ResearchTests
{
    private static GameState NewGameState(int year = 2003, ulong seed = 7UL) =>
        NewGame.Create(TestEnv.LoadRealData(), seed, year, StartType.Standard);

    private static string G(string slug) => "core:genre-" + slug;

    private static Employee AddResearcher(GameState state, int teamId, int id, int research, int management)
    {
        var e = new Employee { Id = id, Name = $"研究员{id}", JobId = "researcher", TeamId = teamId, Stability = 800 };
        e.Skills.Research = research;
        e.Skills.Management = management;
        TalentSystem.DefaultPotential(e);
        state.AddEmployee(e);
        return e;
    }

    private static int AddResearchDept(GameState state) => ScenarioSetup.AddFreeDepartment(state, "research-dept", "研究部", 6);

    // ---- 开局 ----

    [Trait("Data", "Full")]
    [Fact]
    public void StartNew_2003_OwnsCommonGenres_ResearchesTheRest()
    {
        GameState state = NewGameState();
        Assert.True(ResearchSystem.Active(state));
        // v0.35：2003 年常识题材 15 个（原 10 个 + 篮球、格斗、机器人与AI、战争、家庭）。
        string[] common = { "baseball", "football", "mecha", "space", "magical_girl", "yokai", "mystery", "cooking", "monster_taming", "jk",
            "basketball", "fighting", "robot_ai", "war", "family" };
        foreach (string owned in common)
        {
            Assert.True(ResearchSystem.GenreAvailable(state, owned), owned);
        }

        // 其余题材要研究：随机送 2～3 个。
        int gifted = state.Data.Elements.Count(e => !common.Contains(e.Id.Substring(5)) && ResearchSystem.GenreAvailable(state, e.Id));
        Assert.InRange(gifted, state.Data.Balance.Research.StartGiftMin, state.Data.Balance.Research.StartGiftMax);
        Assert.Equal(15 + gifted, ResearchSystem.GenresKnown(state));
        Assert.False(ResearchSystem.GenreAvailable(state, "xianxia")); // 2005 年前不进研究栏，送不到
        Assert.False(ResearchSystem.GenreAvailable(state, "band")); // 首次 2004：2003 年是先驱，不送
    }

    [Fact]
    public void StartNew_Gift_IsDeterministicPerSeed()
    {
        string Owned(GameState s) => string.Join(",", s.Research!.Done);
        Assert.Equal(Owned(NewGameState(seed: 11)), Owned(NewGameState(seed: 11)));
    }

    [Fact]
    public void StartNew_SpecialtyGenre_GivenDirectly()
    {
        GameState state = NewGame.Create(TestEnv.LoadRealData(), 7UL, 2003, StartType.Standard, "core:dinosaur");
        Assert.True(ResearchSystem.GenreAvailable(state, "dinosaur"));
    }

    [Fact]
    public void StartNew_2020_OwnsCraftUnlockedBeforeStart()
    {
        GameState state = NewGameState(2020);
        Assert.True(ResearchSystem.IsDone(state, "core:craft-animation-2"));
        Assert.True(ResearchSystem.IsDone(state, "core:craft-dubbing-3"));
        Assert.False(ResearchSystem.IsDone(state, "core:craft-visual-4"));
        Assert.Equal(3, ResearchSystem.LowestCraft(state));
        Assert.True(ResearchSystem.GenreAvailable(state, "idol")); // 常识年 2016
    }

    [Fact]
    public void ScenarioStates_DoNotResearch_AllGenresAvailable()
    {
        var state = new GameState(2003, 1, TestEnv.LoadRealData());
        Assert.False(ResearchSystem.Active(state));
        Assert.All(state.Data.Elements, e => Assert.True(ResearchSystem.GenreAvailable(state, e.Id)));
        Assert.Equal(1000, ResearchSystem.ContributionCraftPermille(state, new AnimeWork(), "animation", false));
    }

    // ---- 门槛 ----

    [Trait("Data", "Full")]
    [Fact]
    public void Gates_Hard_Soft_MinYear()
    {
        GameData data = TestEnv.LoadRealData();
        ResearchBalanceDef b = data.Balance.Research;
        ResearchDef craft = data.GetResearch("craft-animation-2")!;
        Assert.False(ResearchSystem.Listed(b, craft, 2011));
        Assert.True(ResearchSystem.Listed(b, craft, 2012));
        ResearchDef band = data.GetResearch("genre-band")!; // 首次 2004，提前 5 年进列表
        Assert.False(ResearchSystem.Listed(b, band, 1998));
        Assert.True(ResearchSystem.Listed(b, band, 1999));
        ResearchDef virtualWorld = data.GetResearch("genre-virtual-world")!; // 首次 2002，但 1997 年前没有网游
        Assert.False(ResearchSystem.Listed(b, virtualWorld, 1996));
        Assert.True(ResearchSystem.Listed(b, virtualWorld, 1997));
        ResearchDef xianxia = data.GetResearch("genre-xianxia")!;
        Assert.False(ResearchSystem.Listed(b, xianxia, 2004));
        Assert.True(ResearchSystem.Listed(b, xianxia, 2011));
        Assert.True(ResearchSystem.Listed(b, data.GetResearch("project-sfx-library")!, 1995));
    }

    [Fact]
    public void Pioneer_NeedsDepartment_BasicGenreDoesNot()
    {
        GameState state = NewGameState();
        Assert.Contains("先驱", ResearchSystem.CanResearch(state, "genre-band"));
        state.Research!.Done.Remove(G("dinosaur"));
        Assert.Null(ResearchSystem.CanResearch(state, "genre-dinosaur")); // 普通题材不要研究部
        Assert.Contains("研究部", ResearchSystem.CanResearch(state, "project-sfx-library"));
        AddResearchDept(state);
        Assert.Null(ResearchSystem.CanResearch(state, "genre-band"));
        Assert.Contains("2012", ResearchSystem.CanResearch(state, "craft-animation-2"));
    }

    [Fact]
    public void Craft_NeedsPreviousGeneration()
    {
        GameState state = NewGameState(2020);
        AddResearchDept(state);
        state.Research!.Done.RemoveAll(id => id.StartsWith("core:craft-animation-"));
        Assert.Contains("全数位无纸作画", ResearchSystem.CanResearch(state, "craft-animation-3"));
        state.Research.Done.Add("core:craft-animation-2");
        Assert.Null(ResearchSystem.CanResearch(state, "craft-animation-3"));
    }

    // ---- 跟风 ----

    [Fact]
    public void FollowCut_FromIndustryWorks_CappedAtHalf_PioneerNone()
    {
        GameState state = NewGameState();
        ResearchDef dino = state.Data.GetResearch("genre-dinosaur")!;
        int before = ResearchSystem.Length(state, dino);
        for (int i = 0; i < 20; i++)
        {
            state.Market!.Works.Add(new RivalWork { Id = 9000 + i, AirStartWeek = state.WeekIndex, ElementIds = { "core:dinosaur" } });
        }

        Assert.True(ResearchSystem.Length(state, dino) < before);
        Assert.Equal(dino.Points / 2, ResearchSystem.Length(state, dino)); // 封顶缩一半
        ResearchDef band = state.Data.GetResearch("genre-band")!;
        state.Market!.Works.Add(new RivalWork { Id = 9999, AirStartWeek = state.WeekIndex, ElementIds = { "core:band" } });
        Assert.Equal(band.Points, ResearchSystem.Length(state, band)); // 先驱不缩
        Assert.Equal(state.Data.GetResearch("project-sfx-library")!.Points, ResearchSystem.Length(state, state.Data.GetResearch("project-sfx-library")!));
    }

    // ---- 进度 ----

    [Fact]
    public void ResearchDept_Points_ResearchAndManagement_7_3()
    {
        GameState state = NewGameState();
        int dept = AddResearchDept(state);
        Employee e = AddResearcher(state, dept, 900, 60, 40);
        e.Morale = 50;
        e.Fatigue = 0;
        Assert.Equal(54, ResearchSystem.WeeklyPoints(state)); // 60 × 0.7 + 40 × 0.3
    }

    [Fact]
    public void RunWeek_PaysOnce_Completes_UnlocksGenre()
    {
        GameState state = NewGameState();
        state.Research!.Done.Remove(G("dinosaur"));
        int dept = AddResearchDept(state);
        AddResearcher(state, dept, 900, 80, 80);
        var sim = new Simulation(state);
        sim.ApplyCommand(new StartResearchCommand { ResearchId = "genre-dinosaur" });
        long before = state.Funds;
        ResearchSystem.RunWeek(state);
        long cost = ResearchSystem.Cost(state, state.Data.GetResearch("genre-dinosaur")!);
        Assert.Equal(before - cost, state.Funds);
        Assert.Contains(state.PendingEvents, x => x is ResearchStartedEvent);
        for (int i = 0; i < 10 && !ResearchSystem.GenreAvailable(state, "dinosaur"); i++)
        {
            ResearchSystem.RunWeek(state);
        }

        Assert.True(ResearchSystem.GenreAvailable(state, "dinosaur"));
        Assert.Equal(before - cost, state.Funds); // 只付一次
        Assert.Contains(state.PendingEvents, x => x is ResearchCompletedEvent c && c.ResearchId == G("dinosaur"));
        Assert.Empty(state.Research.Queue);
    }

    [Fact]
    public void Switching_KeepsProgress_NoRefund()
    {
        GameState state = NewGameState();
        state.Research!.Done.Remove(G("dinosaur"));
        state.Research.Done.Remove(G("horror"));
        int dept = AddResearchDept(state);
        AddResearcher(state, dept, 900, 60, 40);
        var sim = new Simulation(state);
        sim.ApplyCommand(new StartResearchCommand { ResearchId = "genre-dinosaur" });
        ResearchSystem.RunWeek(state);
        int progress = ResearchSystem.PointsOf(state, G("dinosaur"));
        Assert.True(progress > 0);
        long funds = state.Funds;
        sim.ApplyCommand(new StartResearchCommand { ResearchId = "genre-horror" });
        Assert.Equal(G("horror"), state.Research.Queue[0]);
        Assert.Equal(funds, state.Funds); // 换项目不退钱
        sim.ApplyCommand(new RemoveResearchCommand { ResearchId = "genre-dinosaur" });
        Assert.Equal(progress, ResearchSystem.PointsOf(state, G("dinosaur")));
        sim.ApplyCommand(new QueueResearchCommand { ResearchId = "genre-dinosaur" });
        Assert.Equal(new[] { G("horror"), G("dinosaur") }, state.Research.Queue);
    }

    [Fact]
    public void AutoNext_PicksShortestAvailable()
    {
        GameState state = NewGameState();
        int dept = AddResearchDept(state);
        AddResearcher(state, dept, 900, 60, 40);
        var sim = new Simulation(state);
        sim.ApplyCommand(new SetResearchAutoCommand { On = true });
        ResearchSystem.RunWeek(state);
        string picked = Assert.Single(state.Research!.Queue);
        int length = ResearchSystem.Length(state, state.Data.GetResearch(picked)!);
        Assert.All(state.Data.Research.Where(r => ResearchSystem.CanResearch(state, r.Id) is null),
            r => Assert.True(ResearchSystem.Length(state, r) - ResearchSystem.PointsOf(state, r.Id) >= length - ResearchSystem.PointsOf(state, picked)));
    }

    [Fact]
    public void NotEnoughFunds_DoesNotAdvance()
    {
        GameState state = NewGameState();
        state.Research!.Done.Remove(G("dinosaur"));
        int dept = AddResearchDept(state);
        AddResearcher(state, dept, 900, 60, 40);
        new Simulation(state).ApplyCommand(new StartResearchCommand { ResearchId = "genre-dinosaur" });
        GameSnapshot snapshot = state.Capture();
        snapshot.Funds = 0; // Funds 只能由系统改：快照往返
        state = GameState.Restore(snapshot, state.Data);
        ResearchSystem.RunWeek(state);
        Assert.Equal(0, ResearchSystem.PointsOf(state, G("dinosaur")));
        Assert.Equal(0, state.Funds);
    }

    [Fact]
    public void Researchers_GrowResearchAndManagement()
    {
        GameState state = NewGameState();
        state.Research!.Done.Remove(G("dinosaur"));
        int dept = AddResearchDept(state);
        Employee e = AddResearcher(state, dept, 900, 40, 30);
        e.Potential.Research = 80;
        e.Potential.Management = 80;
        var sim = new Simulation(state);
        sim.ApplyCommand(new SetResearchAutoCommand { On = true });
        for (int i = 0; i < 30; i++)
        {
            sim.AdvanceWeek();
            state.PendingEvents.Clear();
            state.PendingIncidents.Clear();
        }

        Assert.True(e.Skills.Research > 40);
        Assert.True(e.Skills.Management >= 30);
    }

    // ---- 立项 ----

    [Fact]
    public void CreateWork_Original_RejectsUnresearchedGenre()
    {
        GameState state = NewGameState();
        state.Research!.Done.Remove(G("dinosaur"));
        Assert.False(ResearchSystem.GenreAvailable(state, "dinosaur"));
        var command = new CreateWorkCommand
        {
            Title = "恐龙",
            ElementIds = new[] { "core:jk", "core:dinosaur" },
            Cast = ScenarioSetup.DefaultCastSpecs(),
            EpisodeTypeIds = ScenarioSetup.DefaultSeason,
            AirStartWeekIndex = 11,
        };
        Assert.Contains("还没研究", CreateWorkCommand.Validate(state, command));
        command.ElementIds = ScenarioSetup.NewGameElements;
        Assert.Null(CreateWorkCommand.Validate(state, command));
    }

    [Trait("Data", "Full")]
    [Fact]
    public void Rivals_UseGenresByRealYear()
    {
        GameState state = NewGameState(2003);
        Assert.False(ResearchSystem.RealWorldAvailable(state, "band"));
        Assert.True(ResearchSystem.RealWorldAvailable(state, "virtual_world"));
        Assert.False(ResearchSystem.RealWorldAvailable(state, "xianxia"));
        Assert.DoesNotContain(state.Market!.Works, w => w.ElementIds.Contains("core:band") || w.ElementIds.Contains("core:xianxia"));
    }

    // ---- 工艺 ----

    [Fact]
    public void Craft_IndustryGeneration_ByYear()
    {
        GameState s = NewGameState();
        Assert.Equal(1, ResearchSystem.IndustryCraft(s, 2011));
        Assert.Equal(2, ResearchSystem.IndustryCraft(s, 2012));
        Assert.Equal(3, ResearchSystem.IndustryCraft(s, 2019));
        Assert.Equal(4, ResearchSystem.IndustryCraft(s, 2030));
        Assert.False(ResearchSystem.HasCraft(s.Data, "script"));
        Assert.True(ResearchSystem.HasCraft(s.Data, "dubbing"));
    }

    [Fact]
    public void Craft_BehindIndustry_BenchmarkUp_ContributionNot_UntilResearched()
    {
        GameState state = NewGameState(2013);
        state.Research!.Done.RemoveAll(id => id.StartsWith("core:craft-")); // 开局自带的第 2 代拿掉，模拟落后
        AnimeWork work = ProductionSetup.CreateWork(state, "工艺", 20, "climax");
        work.ElementIds.Add("core:jk");
        ResearchSystem.MarkWork(state, work);
        Assert.Equal(2, work.CraftEra);
        Assert.True(work.BehindCraft);
        Assert.Equal(1150, ResearchSystem.BenchmarkCraftPermille(state, work, "animation"));
        Assert.Equal(1000, ResearchSystem.BenchmarkCraftPermille(state, work, "script"));
        Assert.Equal(1000, ResearchSystem.ContributionCraftPermille(state, work, "animation", outsourced: false));
        Assert.Equal(1150, ResearchSystem.ContributionCraftPermille(state, work, "animation", outsourced: true)); // 外包按业界
        state.Research.Done.Add("core:craft-animation-2");
        Assert.Equal(1150, ResearchSystem.ContributionCraftPermille(state, work, "animation", outsourced: false));
        Assert.Equal(1, ResearchSystem.LowestCraft(state)); // 其他三道还是第 1 代
    }

    [Fact]
    public void Craft_FeedsContributionScore()
    {
        GameState state = NewGameState(2013);
        state.Research!.Done.RemoveAll(id => id.StartsWith("core:craft-"));
        AnimeWork work = ProductionSetup.CreateWork(state, "工艺", 20, "climax");
        ResearchSystem.MarkWork(state, work);
        Employee e = ScenarioSetup.CreateEmployee(state, 900, "原画", "key-animator");
        int gen1 = QualitySystem.StaffScorePermille(state, work, e, "animation");
        state.Research.Done.Add("core:craft-animation-2");
        Assert.Equal(gen1 * 1150 / 1000, QualitySystem.StaffScorePermille(state, work, e, "animation"));
    }

    // ---- 标记 ----

    [Fact]
    public void WorkFlags_PioneerTrendBehind_AndStudioFields()
    {
        GameState state = NewGameState();
        var work = new AnimeWork { Id = 1 };
        work.ElementIds.Add("core:band"); // 首次 2004
        ResearchSystem.MarkWork(state, work);
        Assert.True(work.Pioneer);
        var ctx = new RuleContext(state) { Work = work };
        Assert.True(RuleEngine.Evaluate(ctx, new ConditionDef { Type = "workFlag", Id = "pioneer" }));
        Assert.False(RuleEngine.Evaluate(ctx, new ConditionDef { Type = "workFlag", Id = "behindCraft" }));
        Assert.True(RuleEngine.Evaluate(ctx, new ConditionDef { Type = "compare", Field = "studio.craftIndustry", Op = "==", Value = 1 }));
        Assert.True(RuleEngine.Evaluate(ctx, new ConditionDef { Type = "compare", Field = "studio.genresKnown", Op = ">=", Value = 12 }));
        Assert.Equal("已研究的题材数", Content.IncidentCatalog.FieldName(state.Data, "studio.genresKnown"));
    }

    // ---- 数据 ----

    [Trait("Data", "Full")]
    [Fact]
    public void Data_EveryElementHasOneGenreItem()
    {
        GameData data = TestEnv.LoadRealData();
        Assert.Equal(83 + 12 + 5 + 3 + 42 + 56, data.Research.Count); // v0.35：83 题材 + 12 工艺 + 5 工程 + 3 部门；v0.36：42 内核 + 技法（v0.37 去掉未完成画面播出，56）
        Assert.All(data.Elements, e => Assert.NotNull(ResearchSystem.GenreItem(data, e.Id)));
        Assert.Equal(12, data.Research.Count(r => r.Kind == ResearchKinds.Craft));
        // v0.39：解锁工程包的三项研究完有效果（packages.json 的 research 引用它）；其余工程 / 部门项还是「效果以后接」。
        var unlocks = data.Packages.Where(p => p.Research.Length > 0).Select(p => ContentIds.Qualify(p.Research)).ToHashSet();
        Assert.Equal(3, unlocks.Count);
        Assert.All(data.Research.Where(r => r.Kind is ResearchKinds.Project or ResearchKinds.Department),
            r => Assert.Equal(unlocks.Contains(r.Id), r.EffectVersion.Length == 0));
    }

    // ---- 旧档 ----

    [Fact]
    public void LegacyNewGame_SeededFromStartYearAndUsedGenres_ScenarioLegacyStaysOff()
    {
        GameState game = NewGameState();
        game.Research = null; // 模拟 v32 新局旧档（开了银行、没有研究）
        ScenarioSetup.AddFreeDepartment(game, "training-room", "培养室", 4);
        game.Works.Add(new AnimeWork { Id = 77, Title = "旧作" });
        game.Works[^1].ElementIds.Add("core:dinosaur");
        GameSnapshot snapshot = game.Capture();
        snapshot.SchemaVersion = 32;
        GameState restored = GameState.Restore(snapshot, TestEnv.LoadRealData());
        Assert.True(ResearchSystem.Active(restored));
        Assert.True(ResearchSystem.GenreAvailable(restored, "dinosaur")); // 用过的
        Assert.True(ResearchSystem.GenreAvailable(restored, "jk")); // 常识
        Assert.False(ResearchSystem.GenreAvailable(restored, "idol"));
        Assert.True(ResearchSystem.IsDone(restored, "core:dept-hr")); // 已建培养室
        Assert.False(ResearchSystem.IsDone(restored, "core:dept-quality"));

        var scenario = new GameState(2003, 1, TestEnv.LoadRealData());
        GameSnapshot s2 = scenario.Capture();
        s2.SchemaVersion = 32;
        Assert.Null(GameState.Restore(s2, TestEnv.LoadRealData()).Research);
    }
}
