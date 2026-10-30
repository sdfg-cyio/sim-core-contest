using System.Linq;
using AnimeStudio.Core.Model;
using AnimeStudio.Core.Sim;
using Newtonsoft.Json;
using Xunit;

namespace AnimeStudio.Core.Tests;

/// <summary>
/// v0.27.8 年代工作量：每话张数随年份涨（冻结在作品上），工序分和市场基准同比例涨——做得完的作品评价不变，
/// 变的是工期、成本、要的人。2003 年（基准年）全部不变。
/// </summary>
public class EraWorkloadTests
{
    private static GameState At(int year) => new(year, 20261013UL, TestEnv.LoadRealData());

    [Fact]
    public void AnchorYear_Unchanged()
    {
        GameState s = At(2003);
        AnimeWork work = ScenarioSetup.CreateSeason(s, "基准年", ScenarioSetup.StandardPreweeks);
        Assert.Equal(0, work.EraWorkload);
        Assert.Equal(1000, work.EraWorkloadPermille);
        Assert.Equal(19, CountAfterStandard(2003));
    }

    [Fact]
    public void LaterYear_MoreWork_SameRelativeBar()
    {
        GameState early = At(2003);
        GameState late = At(2020);
        int factor = EraSystem.WorkloadFactor(late);
        Assert.True(factor > 1000);

        AnimeWork a = ScenarioSetup.CreateSeason(early, "早", ScenarioSetup.StandardPreweeks);
        AnimeWork b = ScenarioSetup.CreateSeason(late, "晚", ScenarioSetup.StandardPreweeks);
        Assert.Equal(factor, b.EraWorkload);
        int loadA = a.Episodes[0].Processes.First(p => p.ProcessId == "animation").WorkloadTotal;
        int loadB = b.Episodes[0].Processes.First(p => p.ProcessId == "animation").WorkloadTotal;
        Assert.InRange(loadB, loadA * factor / 1000 - 1, loadA * factor / 1000 + 1);

        // v0.31：基准工作量同比例涨（工序基准分 = 基准工作量 × 基准技能分值），同样的人做满，相对质量不变。
        ProcessState pa = a.Episodes[0].Processes.First(p => p.ProcessId == "animation");
        ProcessState pb = b.Episodes[0].Processes.First(p => p.ProcessId == "animation");
        Assert.InRange(pb.BenchmarkLoad, pa.BenchmarkLoad * factor / 1000 - 1, pa.BenchmarkLoad * factor / 1000 + 1);
        long benchA = (long)QualitySystem.ProcessBenchmark(early, a, pa) * 1000 / QualitySystem.BenchmarkSkillValue(early, a);
        long benchB = (long)QualitySystem.ProcessBenchmark(late, b, pb) * 1000 / QualitySystem.BenchmarkSkillValue(late, b);
        Assert.True(benchB > benchA, $"{benchA} → {benchB}");
    }

    [Fact]
    public void FrozenOnWork_SurvivesSaveAndYearChange()
    {
        GameState late = At(2020);
        AnimeWork work = ScenarioSetup.CreateSeason(late, "跨年", ScenarioSetup.StandardPreweeks);
        int frozen = work.EraWorkload;
        string json = JsonConvert.SerializeObject(work);
        Assert.Equal(frozen, JsonConvert.DeserializeObject<AnimeWork>(json)!.EraWorkload);

        // 旧存档没有这个字段 = 1000。
        Assert.Equal(1000, JsonConvert.DeserializeObject<AnimeWork>("{}")!.EraWorkloadPermille);
    }

    [Fact]
    public void LateStart_PresetStaffScales_RivalsNeedMorePeople()
    {
        Assert.True(CountAfterStandard(2020) > 19, "2020 年开局的标准团队人更多");
        // 对手的人数含外包和分包，产能不变（只有每话预算涨）。
        Assert.Equal(RivalSystem.StaffPerWork(At(2003)), RivalSystem.StaffPerWork(At(2020)));
    }

    private static int CountAfterStandard(int year)
    {
        GameState s = At(year);
        ScenarioSetup.AddStandardTeam(s);
        return s.Employees.Count;
    }
}
