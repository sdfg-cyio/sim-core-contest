using System;
using System.IO;
using AnimeStudio.Core.Model;
using AnimeStudio.Core.Sim;
using Newtonsoft.Json;
using Xunit;

namespace AnimeStudio.Core.Tests;

/// <summary>
/// v0.4.1 存档迁移链守护：tests/fixtures/saves/v1.json 是 SchemaVersion=1 的真实快照，
/// 永久保留（以后每升版新增快照，旧的永不删）。任何破坏 v1 可读性的改动都会在这里先红。
/// </summary>
public class SaveMigrationTests
{
    [Fact]
    public void FixtureV1_Loads_Migrates_AndContinuesRunning()
    {
        string path = TestEnv.FixturePath(Path.Combine("saves", "v1.json"));
        Assert.True(File.Exists(path), $"缺少存档 fixture：{path}");

        GameSnapshot snapshot = JsonConvert.DeserializeObject<GameSnapshot>(File.ReadAllText(path))!;
        Assert.Equal(1, snapshot.SchemaVersion);

        // 已是当前版本 → 迁移链无操作（不重复盖版本号以外的任何字段）。
        SnapshotMigrations.Migrate(snapshot);
        Assert.Equal(SnapshotMigrations.CurrentVersion, snapshot.SchemaVersion);

        // 读档后能继续运行 4 周（含落下待决的自动处理路径）。
        var state = GameState.Restore(snapshot, TestEnv.LoadRealData());
        var sim = new Simulation(state);
        int startWeek = state.WeekIndex;
        for (int i = 0; i < 4; i++)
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

        Assert.Equal(startWeek + 4, state.WeekIndex);

        // 继续运行后的快照仍可序列化且无浮点（确定性不因读档破坏）。
        string json = JsonConvert.SerializeObject(state.Capture(), Formatting.Indented);
        Assert.DoesNotMatch(@"\d+\.\d", json);
    }

    /// <summary>
    /// 临时生成器（生成后删除本方法）：min 团队 + 12 周前置季跑到第 20 周，
    /// 中途经历落下待决（Delay）与强行交片，快照覆盖迁移链关心的全部状态。
    /// </summary>
    [Fact(Skip = "fixture 已生成；需要重新生成时临时移除 Skip")]
    public void GenerateFixtureV1()
    {
        var state = new GameState(2003, 20260926UL, TestEnv.LoadRealData());
        ScenarioSetup.AddMinimumTeam(state);
        ScenarioSetup.CreateSeason(state, "v1 存档", preweeks: 12);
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

        string dir = TestEnv.FixturePath("saves");
        Directory.CreateDirectory(dir);
        File.WriteAllText(
            Path.Combine(dir, "v1.json"),
            JsonConvert.SerializeObject(state.Capture(), Formatting.Indented));
    }
}
