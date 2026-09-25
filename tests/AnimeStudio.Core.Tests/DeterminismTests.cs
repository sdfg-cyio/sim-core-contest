using AnimeStudio.Core.Model;
using AnimeStudio.Core.Sim;
using Newtonsoft.Json;
using Xunit;

namespace AnimeStudio.Core.Tests;

/// <summary>
/// W1 第二条守护测试：同一种子 + 同一串操作 → 状态快照必须完全一致。
/// 这条测试守住的隐患：System.Random 跨运行时差异、string.GetHashCode 随机化、
/// Dictionary/HashSet 遍历顺序不稳定、浮点累积误差。任何一条被踩到，此测试会先红。
/// </summary>
public class DeterminismTests
{
    [Fact]
    public void SameSeedAndCommands_ProduceIdenticalSnapshots()
    {
        string first = RunWeeks(seed: 20260925, weeks: 60);
        string second = RunWeeks(seed: 20260925, weeks: 60);

        Assert.Equal(first, second);
    }

    [Fact]
    public void DifferentSeeds_ProduceDifferentSnapshots()
    {
        string a = RunWeeks(seed: 1, weeks: 60);
        string b = RunWeeks(seed: 2, weeks: 60);

        Assert.NotEqual(a, b);
    }

    private static string RunWeeks(ulong seed, int weeks)
    {
        var state = new GameState(2003, seed, TestEnv.LoadRealData());
        var sim = new Simulation(state);

        for (int i = 0; i < weeks; i++)
        {
            sim.AdvanceWeek();
            state.PendingEvents.Clear();
        }

        return JsonConvert.SerializeObject(state.Capture(), Formatting.Indented);
    }
}
