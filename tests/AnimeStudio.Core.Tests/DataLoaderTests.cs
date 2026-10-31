using System;
using System.IO;
using AnimeStudio.Core.Data;
using Xunit;
using Xunit.Abstractions;

namespace AnimeStudio.Core.Tests;

public class DataLoaderTests
{
    private readonly ITestOutputHelper _output;

    public DataLoaderTests(ITestOutputHelper output)
    {
        _output = output;
    }

    /// <summary>守护测试：仓库里的真实 data/ 必须始终通过结构校验。</summary>
    [Fact]
    public void RealData_PassesValidation()
    {
        DataLoadResult result = DataLoader.Load(Path.Combine(FindRepoRoot(), "data"));

        foreach (string error in result.Errors)
        {
            _output.WriteLine(error);
        }

        Assert.True(result.Ok);
        Assert.NotNull(result.Data);
        Assert.Equal(21, result.Data!.EpisodeTypes.Count); // v0.37：11 张普通卡 + 10 张技法专属卡
        Assert.Equal(5, result.Data.Processes.Count);
        Assert.Equal(12, result.Data.Jobs.Count); // v0.14 新增音响，v0.23 新增宣传，v0.27 删除制作进行，v0.33 仕上 + CG 并成摄影·CG、新增 4 个专业职种
        Assert.Equal(5, result.Data.Balance.LoadMultipliers.Count);

        // 总集篇必须显式 noQuality（权重全 0）。
        EpisodeTypeDef recap = result.Data.GetEpisodeType("recap")!;
        Assert.True(recap.NoQuality);

        // 工序按 order 有序。
        for (int i = 0; i < result.Data.Processes.Count; i++)
        {
            Assert.Equal(i + 1, result.Data.Processes[i].Order);
        }
    }

    [Fact]
    public void ValidFixtures_LoadAndIndex()
    {
        DataLoadResult result = DataLoader.Load(FixturePath("data-valid"));

        Assert.True(result.Ok);
        GameData data = result.Data!;
        Assert.Equal(2, data.EpisodeTypes.Count);
        Assert.Equal(2, data.Processes.Count);

        // 索引可用
        Assert.NotNull(data.GetEpisodeType("intro"));
        Assert.NotNull(data.GetProcess("script"));
        Assert.NotNull(data.GetJob("screenwriter"));
        Assert.Null(data.GetEpisodeType("nonexistent"));
        Assert.Null(data.GetProcess("nonexistent"));
        Assert.Null(data.GetJob("nonexistent"));
    }

    [Fact]
    public void BrokenFields_ReportAllErrors()
    {
        DataLoadResult result = DataLoader.Load(FixturePath("data-broken-fields"));

        Assert.False(result.Ok);
        Assert.Null(result.Data);
        // load 越界 + 未知维度键 + 权重越界 + requiredCharacters 越界
        Assert.Contains(result.Errors, e => e.Contains("load"));
        Assert.Contains(result.Errors, e => e.Contains("moe"));
        Assert.Contains(result.Errors, e => e.Contains("dimensionWeights[script]"));
        Assert.Contains(result.Errors, e => e.Contains("requiredCharacters"));
    }

    [Fact]
    public void DuplicateAndMissingIds_AreReported()
    {
        DataLoadResult result = DataLoader.Load(FixturePath("data-broken-ids"));

        Assert.False(result.Ok);
        Assert.Contains(result.Errors, e => e.Contains("重复"));
        Assert.Contains(result.Errors, e => e.Contains("缺少 id"));
    }

    [Fact]
    public void BrokenProcesses_OrderDimensionWorkloadAreReported()
    {
        DataLoadResult result = DataLoader.Load(FixturePath("data-broken-processes"));

        Assert.False(result.Ok);
        Assert.Contains(result.Errors, e => e.Contains("order"));
        Assert.Contains(result.Errors, e => e.Contains("painting"));
        Assert.Contains(result.Errors, e => e.Contains("workloadPerEpisode"));
    }

    [Fact]
    public void BrokenDeps_CycleMissingRefsAndZeroWeightsAreReported()
    {
        DataLoadResult result = DataLoader.Load(FixturePath("data-broken-deps"));

        Assert.False(result.Ok);
        Assert.Contains(result.Errors, e => e.Contains("成环"));
        Assert.Contains(result.Errors, e => e.Contains("ghost"));
        Assert.Contains(result.Errors, e => e.Contains("ninja"));
        Assert.Contains(result.Errors, e => e.Contains("全为 0"));
        Assert.Contains(result.Errors, e => e.Contains("outsourcedWeeklyCapacity"));
    }

    [Fact]
    public void BrokenBalance_ScheduleAndProcessWeightsAreReported()
    {
        // W3 小修：档期参数越界 + processWeights 缺工序 / 含未知工序 → 校验器必须拦截
        //（运行时未知职种静默返回 0 已改为抛异常，数据侧同样不允许漏配）。
        DataLoadResult result = DataLoader.Load(FixturePath("data-broken-balance"));

        Assert.False(result.Ok);
        Assert.Contains(result.Errors, e => e.Contains("deliveryLeadWeeks"));
        Assert.Contains(result.Errors, e => e.Contains("deadlineWarningWeeks"));
        Assert.Contains(result.Errors, e => e.Contains("forcedDeliveryThreshold"));
        Assert.Contains(result.Errors, e => e.Contains("processWeights 缺少工序"));
        Assert.Contains(result.Errors, e => e.Contains("processWeights 含未知工序 id"));
    }

    [Fact]
    public void MissingFiles_AreReported()
    {
        DataLoadResult result = DataLoader.Load(FixturePath("data-missing"));

        Assert.False(result.Ok);
        Assert.Contains(result.Errors, e => e.Contains("episode_types"));
        Assert.Contains(result.Errors, e => e.Contains("processes"));
        Assert.Contains(result.Errors, e => e.Contains("jobs"));
        Assert.Contains(result.Errors, e => e.Contains("balance"));
    }

    [Fact]
    public void DecimalInBalance_IsRejected()
    {
        // v0.4.2：配置数值必须是千分比整数，1.0 这类小数也拒绝（不交给 Newtonsoft 隐式截断）。
        string temp = Path.Combine(Path.GetTempPath(), "anime-decimal-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temp);
        try
        {
            foreach (string file in Directory.GetFiles(FixturePath("data-valid"), "*.json"))
            {
                File.Copy(file, Path.Combine(temp, Path.GetFileName(file)));
            }

            string balancePath = Path.Combine(temp, "balance.json");
            var balance = Newtonsoft.Json.Linq.JObject.Parse(File.ReadAllText(balancePath));
            balance["overtimeMultiplier"] = 1.4;
            File.WriteAllText(balancePath, balance.ToString());

            DataLoadResult result = DataLoader.Load(temp);

            Assert.False(result.Ok);
            Assert.Contains(result.Errors, e => e.Contains("不允许小数") && e.Contains("overtimeMultiplier"));
        }
        finally
        {
            Directory.Delete(temp, recursive: true);
        }
    }

    private static string FixturePath(string name) => Path.Combine(FindRepoRoot(), "tests", "fixtures", name);

    /// <summary>从测试程序集目录向上找仓库根（含 AnimeStudio.sln 的目录）。</summary>
    private static string FindRepoRoot()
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
