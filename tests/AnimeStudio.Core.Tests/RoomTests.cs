using System;
using System.Collections.Generic;
using AnimeStudio.Core.Model;
using AnimeStudio.Core.Sim;
using Newtonsoft.Json;
using Xunit;

namespace AnimeStudio.Core.Tests;

/// <summary>
/// v0.39 自建录音棚（v0.27 特殊房间并入音响部升级）：要先有音响部、只能建一次、扣钱、每周维护、配音外包费变少、
/// 只加给自家音響監督、存档往返、旧档迁移（有音响部记已建，没有就退建造费）。
/// </summary>
public class RoomTests
{
    private static (GameState, AnimeWork, int Sound) Season(bool sound = true)
    {
        var s = new GameState(2003, 20261011UL, TestEnv.LoadRealData());
        ScenarioSetup.AddStandardTeam(s);
        int team = 0;
        if (sound)
        {
            team = ScenarioSetup.AddStandardDepartments(s).Sound;
        }

        AnimeWork w = ScenarioSetup.CreateSeason(s, "录音棚", ScenarioSetup.StandardPreweeks);
        return (s, w, team);
    }

    [Fact]
    public void Build_NeedsSoundDept_PaysOnce_AndOnlyOnce()
    {
        (GameState s, _, int sound) = Season();
        long before = s.Funds;
        new BuildUpgradeCommand { TeamId = sound, UpgradeId = "recording-studio" }.Apply(s);
        Assert.True(DepartmentSystem.HasUpgrade(s, "recording-studio"));
        Assert.Equal(before - 600, s.Funds);
        Assert.Throws<ArgumentException>(() => new BuildUpgradeCommand { TeamId = sound, UpgradeId = "recording-studio" }.Apply(s));
        Assert.Throws<ArgumentException>(() => new BuildUpgradeCommand { TeamId = sound, UpgradeId = "no-such-room" }.Apply(s));
        Assert.Throws<ArgumentException>(() => new BuildUpgradeCommand { TeamId = 1, UpgradeId = "recording-studio" }.Apply(s)); // 制作班不是部门

        // 画面部没有这个升级。
        Team visual = s.Teams.Find(t => t.DepartmentTypeId == "core:visual-dept")!;
        Assert.NotNull(DepartmentSystem.ValidateUpgrade(s, visual.Id, "recording-studio"));
    }

    [Fact]
    public void Studio_CutsDubbingCost_ChargesUpkeep_AndRaisesSoundDirector()
    {
        (GameState plain, AnimeWork a, _) = Season();
        (GameState studio, AnimeWork b, int sound) = Season();
        new BuildUpgradeCommand { TeamId = sound, UpgradeId = "recording-studio" }.Apply(studio);

        Assert.Equal(1000, DepartmentSystem.OutsourceCostPermille(plain, "dubbing"));
        Assert.Equal(300, DepartmentSystem.OutsourceCostPermille(studio, "dubbing"));
        Assert.Equal(5, DepartmentSystem.UpgradeUpkeep(studio));
        Assert.Equal(8, DepartmentSystem.SoundSkillBonus(studio));

        var simA = new Simulation(plain);
        var simB = new Simulation(studio);
        for (int i = 0; i < 80 && !(a.Evaluated && b.Evaluated); i++)
        {
            foreach ((GameState st, Simulation sim) in new[] { (plain, simA), (studio, simB) })
            {
                while (st.PendingDecisions.Count > 0)
                {
                    sim.ApplyCommand(new ResolveDeadlineCommand { DecisionId = st.PendingDecisions[0].Id, Option = DropOption.Delay });
                }

                sim.AdvanceWeek();
                st.PendingEvents.Clear();
            }
        }

        Assert.True(a.Evaluated && b.Evaluated);
        Assert.True(b.Cost < a.Cost, $"录音棚省配音外包费：{a.Cost} vs {b.Cost}");
    }

    [Fact]
    public void Upgrade_SurvivesSaveRoundTrip_AndGoesAwayWithTheDepartment()
    {
        (GameState s, _, int sound) = Season();
        new BuildUpgradeCommand { TeamId = sound, UpgradeId = "recording-studio" }.Apply(s);
        GameSnapshot snapshot = JsonConvert.DeserializeObject<GameSnapshot>(JsonConvert.SerializeObject(s.Capture()))!;
        GameState restored = GameState.Restore(snapshot, TestEnv.LoadRealData());
        Assert.True(DepartmentSystem.HasUpgrade(restored, "recording-studio"));

        restored.Teams.RemoveAll(t => t.Id == sound);
        Assert.False(DepartmentSystem.HasUpgrade(restored, "recording-studio"));
        Assert.Equal(0, DepartmentSystem.UpgradeUpkeep(restored));
    }

    [Fact]
    public void LegacyRoom_BecomesUpgrade_OrIsRefunded()
    {
        (GameState withDept, _, int sound) = Season();
        DepartmentSystem.MigrateLegacy(withDept, new List<string> { "core:recording-studio" });
        Assert.Contains("recording-studio", withDept.GetTeam(sound)!.Upgrades);

        (GameState noDept, _, _) = Season(sound: false);
        long funds = noDept.Funds;
        DepartmentSystem.MigrateLegacy(noDept, new List<string> { "core:recording-studio" });
        Assert.False(DepartmentSystem.HasUpgrade(noDept, "recording-studio"));
        Assert.Equal(funds + 600, noDept.Funds); // 2003 年物价，年代成本 1000‰
    }
}
