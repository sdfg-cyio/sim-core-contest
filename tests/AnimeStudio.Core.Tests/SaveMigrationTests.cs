using System;
using System.Collections.Generic;
using System.IO;
using AnimeStudio.Core.Model;
using AnimeStudio.Core.Sim;
using Newtonsoft.Json;
using Xunit;

namespace AnimeStudio.Core.Tests;

/// <summary>
/// 存档迁移链守护：tests/fixtures/saves/v{n}.json 是各 SchemaVersion 的真实快照，
/// 永久保留（每升版新增一份，旧的永不删、永不重写）。任何破坏旧档可读性的改动都会在这里先红。
/// </summary>
public class SaveMigrationTests
{
    [Fact]
    public void FixtureV1_Loads_Migrates_AndContinuesRunning()
    {
        GameSnapshot snapshot = LoadFixture("v1.json");
        Assert.Equal(1, snapshot.SchemaVersion);

        SnapshotMigrations.Migrate(snapshot);
        Assert.Equal(SnapshotMigrations.CurrentVersion, snapshot.SchemaVersion);

        // v1→v2：EpisodeId 全局唯一且非 0；旧 Index 平移为 EpisodeNo（正片 1..N 各一次，总集篇为 0）。
        var ids = new HashSet<int>();
        foreach (AnimeWork work in snapshot.Works)
        {
            var nos = new HashSet<int>();
            foreach (Episode episode in work.Episodes)
            {
                Assert.NotEqual(0, episode.EpisodeId);
                Assert.True(ids.Add(episode.EpisodeId), $"EpisodeId 重复：{episode.EpisodeId}");
                if (episode.EpisodeNo > 0)
                {
                    Assert.True(nos.Add(episode.EpisodeNo), $"EpisodeNo 重复：{episode.EpisodeNo}");
                }
            }

            Assert.Contains(1, nos);
        }

        // 待决事项已改为 EpisodeId 引用且能解析到正片。
        foreach (PendingDecision decision in snapshot.PendingDecisions)
        {
            Assert.Contains(decision.EpisodeId, ids);
        }

        AssertSingleDefaultTeam(snapshot);
        ContinueRunning(snapshot, 4);
    }

    [Fact]
    public void FixtureV2_Loads_AndContinuesRunning()
    {
        GameSnapshot snapshot = LoadFixture("v2.json");
        Assert.Equal(2, snapshot.SchemaVersion);

        SnapshotMigrations.Migrate(snapshot);
        Assert.Equal(SnapshotMigrations.CurrentVersion, snapshot.SchemaVersion);

        AssertSingleDefaultTeam(snapshot);
        ContinueRunning(snapshot, 4);
    }

    [Fact]
    public void FixtureV3_Loads_AndContinuesRunning()
    {
        GameSnapshot snapshot = LoadFixture("v3.json");
        Assert.Equal(3, snapshot.SchemaVersion);

        SnapshotMigrations.Migrate(snapshot);
        Assert.Equal(SnapshotMigrations.CurrentVersion, snapshot.SchemaVersion);

        AssertSingleDefaultTeam(snapshot);
        AssertQualityBackfilled(snapshot);
        ContinueRunning(snapshot, 4);
    }

    [Fact]
    public void FixtureV4_Loads_AndContinuesRunning()
    {
        GameSnapshot snapshot = LoadFixture("v4.json");
        Assert.Equal(4, snapshot.SchemaVersion);

        SnapshotMigrations.Migrate(snapshot);
        Assert.Equal(SnapshotMigrations.CurrentVersion, snapshot.SchemaVersion);

        AssertSingleDefaultTeam(snapshot);
        ContinueRunning(snapshot, 4);
    }

    [Fact]
    public void FixtureV5_Loads_AndContinuesRunning()
    {
        GameSnapshot snapshot = LoadFixture("v5.json");
        Assert.Equal(5, snapshot.SchemaVersion);

        SnapshotMigrations.Migrate(snapshot);
        Assert.Equal(SnapshotMigrations.CurrentVersion, snapshot.SchemaVersion);

        // v5：事件日志随档保存，每条都带追溯码。
        Assert.NotEmpty(snapshot.IncidentLog);
        Assert.All(snapshot.IncidentLog, i => Assert.False(string.IsNullOrEmpty(i.Cause)));
        AssertSingleDefaultTeam(snapshot);
        ContinueRunning(snapshot, 4);
    }

    /// <summary>v3→v4：员工有非零技能；已交片/已播出的话标记已结算；在制话已完工工序有回填质量。</summary>
    private static void AssertQualityBackfilled(GameSnapshot snapshot)
    {
        Assert.All(snapshot.Employees, e => Assert.True(
            e.Skills.Script + e.Skills.Direction + e.Skills.Animation + e.Skills.Visual + e.Skills.Sound > 0));
        foreach (AnimeWork work in snapshot.Works)
        {
            foreach (Episode episode in work.Episodes)
            {
                if (episode.DeliveryStatus != DeliveryStatus.InProduction)
                {
                    Assert.True(episode.QualitySettled);
                }
                else
                {
                    Assert.All(episode.Processes, p =>
                        Assert.True(p.Phase != ProcessPhase.Completed || p.Quality > 0));
                }
            }
        }
    }

    /// <summary>v2→v3：补建团队 1，全体员工与作品归属团队 1，房间装得下全部员工。</summary>
    private static void AssertSingleDefaultTeam(GameSnapshot snapshot)
    {
        Team team = Assert.Single(snapshot.Teams);
        Assert.Equal(Team.StartingTeamId, team.Id);
        Assert.Equal(0, team.LeaderId);
        Assert.True(team.RoomCapacity >= snapshot.Employees.Count);
        Assert.All(snapshot.Employees, e => Assert.Equal(Team.StartingTeamId, e.TeamId));
        Assert.All(snapshot.Works, w => Assert.Equal(Team.StartingTeamId, w.TeamId));
    }

    /// <summary>
    /// 生成器：min 团队 + 12 周前置季跑到第 20 周，中途经历落下待决（Delay）与强行交片。
    /// 输出 v{CurrentVersion}.json；已存在的 fixture 拒绝覆盖（已发布快照永不重写）。
    /// </summary>
    [Fact(Skip = "fixture 已生成；升 SchemaVersion 后临时移除 Skip 生成新版本快照")]
    public void GenerateFixtureForCurrentVersion()
    {
        string path = Path.Combine(TestEnv.FixturePath("saves"), $"v{SnapshotMigrations.CurrentVersion}.json");
        if (File.Exists(path))
        {
            throw new InvalidOperationException($"fixture 已存在，拒绝覆盖：{path}");
        }

        var state = new GameState(2003, 20260926UL, TestEnv.LoadRealData());
        ScenarioSetup.AddMinimumTeam(state);
        ScenarioSetup.CreateSeason(state, $"v{SnapshotMigrations.CurrentVersion} 存档", preweeks: 12);
        var sim = new Simulation(state);
        while (state.WeekIndex < 20)
        {
            try
            {
                sim.AdvanceWeek();
            }
            catch (InvalidOperationException) when (state.PendingDecisions.Count > 0)
            {
                sim.ApplyCommand(new ResolveDeadlineCommand
                {
                    DecisionId = state.PendingDecisions[0].Id,
                    Option = DropOption.Delay,
                });
            }

            state.PendingEvents.Clear();
        }

        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, JsonConvert.SerializeObject(state.Capture(), Formatting.Indented));
    }

    private static GameSnapshot LoadFixture(string name)
    {
        string path = TestEnv.FixturePath(Path.Combine("saves", name));
        Assert.True(File.Exists(path), $"缺少存档 fixture：{path}");
        return JsonConvert.DeserializeObject<GameSnapshot>(File.ReadAllText(path))!;
    }

    /// <summary>读档后能继续运行 N 周（含落下待决的自动处理路径），且快照仍无浮点。</summary>
    private static void ContinueRunning(GameSnapshot snapshot, int weeks)
    {
        var state = GameState.Restore(snapshot, TestEnv.LoadRealData());
        var sim = new Simulation(state);
        int startWeek = state.WeekIndex;
        for (int i = 0; i < weeks; i++)
        {
            try
            {
                sim.AdvanceWeek();
            }
            catch (InvalidOperationException) when (state.PendingDecisions.Count > 0)
            {
                sim.ApplyCommand(new ResolveDeadlineCommand
                {
                    DecisionId = state.PendingDecisions[0].Id,
                    Option = DropOption.Delay,
                });
                sim.AdvanceWeek();
            }

            state.PendingEvents.Clear();
        }

        Assert.Equal(startWeek + weeks, state.WeekIndex);

        string json = JsonConvert.SerializeObject(state.Capture(), Formatting.Indented);
        Assert.DoesNotMatch(@"\d+\.\d", json);
    }
}
