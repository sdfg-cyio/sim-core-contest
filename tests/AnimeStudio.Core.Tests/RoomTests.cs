using System;
using AnimeStudio.Core.Model;
using AnimeStudio.Core.Sim;
using Newtonsoft.Json;
using Xunit;

namespace AnimeStudio.Core.Tests;

/// <summary>v0.27 5.5 特殊房间（录音棚）：建造扣钱、只能建一间、每周维护、配音外包费变少、声音维度加成、存档往返。</summary>
public class RoomTests
{
    private static (GameState, AnimeWork) Season()
    {
        var s = new GameState(2003, 20261011UL, TestEnv.LoadRealData());
        ScenarioSetup.AddStandardTeam(s);
        AnimeWork w = ScenarioSetup.CreateSeason(s, "录音棚", ScenarioSetup.StandardPreweeks);
        return (s, w);
    }

    [Fact]
    public void Build_PaysOnce_AndOnlyOnce()
    {
        (GameState s, _) = Season();
        long before = s.Funds;
        new BuildRoomCommand { RoomId = "recording-studio" }.Apply(s);
        Assert.True(RoomSystem.Has(s, "recording-studio"));
        Assert.Equal(before - s.Data.GetRoom("recording-studio")!.BuildCost, s.Funds);
        Assert.Throws<ArgumentException>(() => new BuildRoomCommand { RoomId = "recording-studio" }.Apply(s));
        Assert.Throws<ArgumentException>(() => new BuildRoomCommand { RoomId = "no-such-room" }.Apply(s));

        // 钱不够：建造费比现有资金高时校验不通过。
        (GameState poor, _) = Season();
        Assert.Null(RoomSystem.Validate(poor, "recording-studio"));
        poor.Data.GetRoom("recording-studio")!.BuildCost = (int)poor.Funds + 1;
        Assert.NotNull(RoomSystem.Validate(poor, "recording-studio"));
    }

    [Fact]
    public void Studio_CutsDubbingCost_ChargesUpkeep_AndRaisesSound()
    {
        (GameState plain, AnimeWork a) = Season();
        (GameState studio, AnimeWork b) = Season();
        new BuildRoomCommand { RoomId = "recording-studio" }.Apply(studio);

        Assert.Equal(1000, RoomSystem.OutsourceCostPermille(plain, "dubbing"));
        Assert.Equal(300, RoomSystem.OutsourceCostPermille(studio, "dubbing"));
        Assert.Equal(5, RoomSystem.WeeklyUpkeep(studio));

        // 没有音响部时，外包录音水平 + 加成的一半；有音响部时音響監督 + 全额（见 QualitySystem.PureOutsourcedLevel）。
        Assert.Equal(8, RoomSystem.SoundSkillBonus(studio));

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
    public void Rooms_SurviveSaveRoundTrip()
    {
        (GameState s, _) = Season();
        new BuildRoomCommand { RoomId = "recording-studio" }.Apply(s);
        GameSnapshot snapshot = JsonConvert.DeserializeObject<GameSnapshot>(JsonConvert.SerializeObject(s.Capture()))!;
        GameState restored = GameState.Restore(snapshot, TestEnv.LoadRealData());
        Assert.True(RoomSystem.Has(restored, "recording-studio"));
    }
}
