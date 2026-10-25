using System;
using System.IO;
using AnimeStudio.Core.Data;
using Xunit;

namespace AnimeStudio.Core.Tests;

/// <summary>测试共享工具：定位仓库根、加载真实 data/。</summary>
public static class TestEnv
{
    public static GameData LoadRealData()
    {
        DataLoadResult result = DataLoader.Load(Path.Combine(FindRepoRoot(), "data"));
        Assert.True(result.Ok, string.Join("\n", result.Errors));
        return result.Data!;
    }

    /// <summary>
    /// 真实数据 + 事件机制测试包（tests/fixtures/incidents-test，命名空间 test），并去掉正式事件（core:*）。
    /// 验证事件系统本身的测试用这个：只有测试包里那几个确定的事件，正式事件调数值不会牵动这些测试。
    /// </summary>
    public static GameData LoadWithTestIncidents()
    {
        DataLoadResult result = DataLoader.Load(Path.Combine(FindRepoRoot(), "data"), FixturePath("incidents-test"));
        Assert.True(result.Ok, string.Join("\n", result.Errors));
        result.Data!.Incidents.RemoveAll(i => !i.Id.StartsWith("test:", StringComparison.Ordinal));
        result.Data.Balance.Incidents.PerWeek = 99; // 机制测试不受每周名额限制（名额本身在 IncidentPaceTests 里测）
        return result.Data!;
    }

    /// <summary>真实数据但关掉 v0.19 分数体系（旧口径：质量 = 技能加权平均 0～100）。验证 v0.6～v0.18 机制本身的测试用。</summary>
    public static GameData LoadLegacyScoreData()
    {
        GameData data = LoadRealData();
        data.Balance.Score = new ScoreBalanceDef();
        return data;
    }

    public static string FixturePath(string name) => Path.Combine(FindRepoRoot(), "tests", "fixtures", name);

    /// <summary>从测试程序集目录向上找仓库根（含 AnimeStudio.sln 的目录）。</summary>
    public static string FindRepoRoot()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir, "AnimeStudio.sln")))
            {
                return dir;
            }

            dir = Path.GetDirectoryName(dir);
        }

        throw new InvalidOperationException("未找到仓库根目录（AnimeStudio.sln）。");
    }
}
