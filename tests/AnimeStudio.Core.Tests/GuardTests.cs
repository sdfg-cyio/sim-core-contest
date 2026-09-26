using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using AnimeStudio.Core.Model;
using AnimeStudio.Core.Sim;
using Newtonsoft.Json.Linq;
using Xunit;

namespace AnimeStudio.Core.Tests;

/// <summary>
/// v0.4.1 源码守护测试（评审要求，与 DeterminismTests 互补）：
/// 1 Sim/ 禁止浮点 token：IL2CPP→clang 可能融合 FMA（a*b+c 只舍入一次），
///   .NET / Mono / IL2CPP 逐位一致的前提是 Sim 根本不出现浮点。白名单：行含「允许浮点」。
/// 2 Sim/ 禁止字典遍历（.Keys/.Values）：Dictionary 遍历顺序跨运行时不稳定。白名单：「允许遍历」。
/// 3 快照 JSON 禁止小数字面量（\d+\.\d）：浮点状态进快照 = 确定性崩坏。
/// </summary>
public class GuardTests
{
    [Fact]
    public void SimSources_ContainNoFloatingPointTokens()
    {
        var violations = new List<string>();
        // v0.4.2 起扫描整个 Core（Model/Data/Common 的浮点同样会流入 Sim）。
        foreach (string file in CoreSourceFiles())
        {
            string[] lines = File.ReadAllLines(file);
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i];
                if (line.Contains("允许浮点"))
                {
                    continue;
                }

                // 只检查代码部分（截掉行内注释），文档注释里的 0.65 之类不算违规。
                string code = line.Split("//", 2)[0];
                if (Regex.IsMatch(code, @"\b(double|float|decimal|MathF)\b") || Regex.IsMatch(code, @"\d+\.\d"))
                {
                    violations.Add($"{Path.GetFileName(file)}:{i + 1}: {line.Trim()}");
                }
            }
        }

        Assert.True(
            violations.Count == 0,
            "Core 出现浮点 token（跨运行时 FMA 风险）：\n" + string.Join("\n", violations));
    }

    [Fact]
    public void SimSources_DoNotCallNextDouble()
    {
        // Rng.NextDouble 是白名单里唯一的浮点出口，只给表现层用。
        var violations = new List<string>();
        foreach (string file in SimSourceFiles())
        {
            string[] lines = File.ReadAllLines(file);
            for (int i = 0; i < lines.Length; i++)
            {
                if (lines[i].Split("//", 2)[0].Contains("NextDouble"))
                {
                    violations.Add($"{Path.GetFileName(file)}:{i + 1}: {lines[i].Trim()}");
                }
            }
        }

        Assert.True(violations.Count == 0, "Sim/ 调用了 NextDouble：\n" + string.Join("\n", violations));
    }

    [Fact]
    public void SimSources_DoNotEnumerateDictionaries()
    {
        var violations = new List<string>();
        foreach (string file in SimSourceFiles())
        {
            string[] lines = File.ReadAllLines(file);
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i];
                if (line.Contains("允许遍历"))
                {
                    continue;
                }

                string code = line.Split("//", 2)[0];
                if (Regex.IsMatch(code, @"\.Keys\b|\.Values\b"))
                {
                    violations.Add($"{Path.GetFileName(file)}:{i + 1}: {line.Trim()}");
                }
            }
        }

        Assert.True(
            violations.Count == 0,
            "Sim/ 出现字典遍历（.Keys/.Values，遍历顺序跨运行时不稳定）：\n" + string.Join("\n", violations));
    }

    [Fact]
    public void SnapshotJson_ContainsNoDecimalNumbers()
    {
        // 黄金场景跑 8 周（含产能、疲劳、贡献、RNG 状态）后序列化，任何小数都算违规。
        var state = new GameState(2003, 20260926UL, TestEnv.LoadRealData());
        ScenarioSetup.AddMinimumTeam(state);
        ScenarioSetup.CreateSeason(state, "守护", preweeks: 12);
        var sim = new Simulation(state);
        for (int i = 0; i < 8; i++)
        {
            sim.AdvanceWeek();
            state.PendingEvents.Clear();
        }

        // 按 token 类型判断（字符串字段里出现 "1.5" 之类不算违规）。
        JToken root = JToken.FromObject(state.Capture());
        var floats = root.SelectTokens("$..*").Where(t => t.Type == JTokenType.Float).Select(t => t.Path).ToList();
        Assert.True(floats.Count == 0, "快照含浮点字段：\n" + string.Join("\n", floats));
    }

    private static IEnumerable<string> SimSourceFiles()
    {
        string dir = Path.Combine(TestEnv.FindRepoRoot(), "src", "AnimeStudio.Core", "Sim");
        return Directory.GetFiles(dir, "*.cs", SearchOption.AllDirectories);
    }

    private static IEnumerable<string> CoreSourceFiles()
    {
        string dir = Path.Combine(TestEnv.FindRepoRoot(), "src", "AnimeStudio.Core");
        string sep = Path.DirectorySeparatorChar.ToString();
        return Directory.GetFiles(dir, "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains(sep + "obj" + sep) && !f.Contains(sep + "bin" + sep));
    }
}
