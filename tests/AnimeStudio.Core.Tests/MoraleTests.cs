using System.Linq;
using AnimeStudio.Core.Data;
using AnimeStudio.Core.Model;
using AnimeStudio.Core.Sim;
using Xunit;

namespace AnimeStudio.Core.Tests;

/// <summary>v0.27 士气：0～100、基线 50、每周慢慢回到基线；作品口碑好全组加、烂作挨骂扣；旧存档 ÷ 10。</summary>
public class MoraleTests
{
    private static GameState Fresh()
    {
        var s = new GameState(2003, 3UL, TestEnv.LoadRealData());
        ScenarioSetup.AddStandardTeam(s);
        return s;
    }

    [Fact]
    public void Morale_DriftsBackToBaseline_FromBothSides()
    {
        GameState s = Fresh();
        MoraleDef def = s.Data.Balance.Morale;
        Employee low = s.Employees[0];
        Employee high = s.Employees[1];
        Assert.Equal(def.Baseline, s.Employees[2].Morale); // 新员工就在基线
        low.Morale = def.Baseline - 5;
        high.Morale = def.Baseline + 3;

        for (int week = 1; week <= 4; week++)
        {
            MoraleSystem.RunWeek(s);
        }

        Assert.Equal(def.Baseline - 5 + 4 * def.DriftPerWeek, low.Morale);
        Assert.Equal(def.Baseline, high.Morale); // 回到基线就停，不会冲过头
        Assert.Equal(def.Baseline, s.Employees[2].Morale);
    }

    [Fact]
    public void Acclaim_GoodWorkRaisesTheTeam_FlopHurts_OtherTeamsUntouched()
    {
        GameState s = Fresh();
        MoraleDef def = s.Data.Balance.Morale;
        Employee outsider = s.Employees[0];
        outsider.TeamId = 0; // 待命，不属于作品团队
        AnimeWork work = ScenarioSetup.CreateSeason(s, "口碑", 10);

        work.Evaluation = 80;
        MoraleSystem.OnWorkEvaluated(s, work);
        int good = MoraleSystem.AcclaimDelta(def, 80);
        Assert.True(good > 0);
        Assert.All(s.Employees.Where(e => e.TeamId == work.TeamId), e => Assert.Equal(def.Baseline + good, e.Morale));
        Assert.Equal(def.Baseline, outsider.Morale);
        Assert.Single(s.PendingEvents.OfType<MoraleAcclaimEvent>());

        work.Evaluation = 20;
        MoraleSystem.OnWorkEvaluated(s, work);
        Assert.True(MoraleSystem.AcclaimDelta(def, 20) < 0);
        Assert.Equal(0, MoraleSystem.AcclaimDelta(def, 45)); // 普通作品不加不减
    }

    [Fact]
    public void Morale_IsClampedToMax()
    {
        GameState s = Fresh();
        Assert.Equal(s.Data.Balance.Morale.Max, MoraleSystem.Clamp(s, 10_000));
        Assert.Equal(0, MoraleSystem.Clamp(s, -5));
    }

    [Fact]
    public void LongCareer_WithoutEvents_KeepsMoraleNearBaseline()
    {
        // 第二轮大测试发现 A：以前士气只降不升，十年后 ≈ 10%。现在没人管也稳在基线附近。
        CareerRun run = CareerSimulation.Run(TestEnv.LoadRealData(), CareerSimulation.Strategies.First(x => x.Id == "self-std"), 1, works: 8);
        Assert.All(run.Works, w => Assert.InRange(w.AvgMorale, 40, 70));
    }

    [Fact]
    public void OldSaves_MoraleIsDividedByTen()
    {
        var snapshot = Newtonsoft.Json.JsonConvert.DeserializeObject<GameSnapshot>(
            System.IO.File.ReadAllText(TestEnv.FixturePath(System.IO.Path.Combine("saves", "v22.json"))))!;
        int[] before = snapshot.Employees.Select(e => e.Morale).ToArray();
        SnapshotMigrations.Migrate(snapshot);
        for (int i = 0; i < before.Length; i++)
        {
            Assert.Equal((before[i] + 5) / 10, snapshot.Employees[i].Morale);
        }

        Assert.Contains(snapshot.Employees, e => e.Morale == 50);
    }
}
