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
