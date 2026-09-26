using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;
using AnimeStudio.Core.Model;
using AnimeStudio.Core.Sim;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Xunit;

namespace AnimeStudio.Core.Tests;

/// <summary>
/// v0.4.2 黄金指纹：固定种子 + 固定场景（min 团队、前置 12 周、落下选 Delay）跑完整季，
/// 与 Console `--fingerprint` 同算法的三层 sha256 必须等于记录值。
/// 任何改动了数值结果的提交都会在这里红——这是预期：确认改动有意后，
/// 用 Console `--team min --preweeks 12 --fingerprint` 重新取值并更新下方常量，
/// 同时在版本文档里写明「指纹变更」及原因。
/// 分层用途：rng 不同 → 随机数/推进层；curves 不同 → 曲线插值；只有 snapshot 不同 → 其余逻辑。
/// </summary>
public class GoldenFingerprintTests
{
    private const string ExpectedRng = "fe73c762e6339c8a8bf37b7273cc062515306c2dd574f2420c712ca14528493e";
    private const string ExpectedCurves = "4e31451967fc35ffa18da5ce840599b5573f1ca3440ebfebc85553e458d47caa";
    // v0.5：快照新增 Teams / TeamId 字段导致变更（模拟结果不变，见 StrippedOfTeamFields 测试）。
    private const string ExpectedSnapshot = "eb6b43e619da87acc304acdd364878ff79dcce1278118cae189719e00cb31165";

    [Fact]
    public void MinTeamSeason_MatchesGoldenFingerprints()
    {
        GameState state = RunGoldenScenario();

        Assert.Equal(ExpectedCurves, CurveFingerprint(state));
        Assert.Equal(ExpectedRng, RngFingerprint(state));
        Assert.Equal(ExpectedSnapshot, Sha256(JsonConvert.SerializeObject(state.Capture())));
    }

    /// <summary>
    /// v0.5 按团队分池不得改变单团队结果：去掉 v3 新增字段（Teams、Employee/AnimeWork.TeamId）、
    /// 版本号改回 2 后，快照必须与 v0.4.2 指纹逐字节一致。
    /// </summary>
    [Fact]
    public void MinTeamSeason_StrippedOfTeamFields_MatchesV042Fingerprint()
    {
        const string v042Snapshot = "1017d6a16a4e1b29157c5865b880d444c7ca661d7524f9b137553fc2ef87ec47";
        GameState state = RunGoldenScenario();
        JObject json = JObject.FromObject(state.Capture());
        json["SchemaVersion"] = 2;
        json.Remove("Teams");
        foreach (JToken employee in json["Employees"]!)
        {
            ((JObject)employee).Remove("TeamId");
        }

        foreach (JToken work in json["Works"]!)
        {
            ((JObject)work).Remove("TeamId");
        }

        Assert.Equal(v042Snapshot, Sha256(json.ToString(Formatting.None)));
    }

    /// <summary>与 Console 主循环一致：每周推进后按 Delay 决断全部待决，全部播完即停。</summary>
    private static GameState RunGoldenScenario()
    {
        const int preweeks = 12;
        var state = new GameState(2003, 20260926UL, TestEnv.LoadRealData());
        var sim = new Simulation(state);
        ScenarioSetup.AddMinimumTeam(state);
        AnimeWork work = ScenarioSetup.CreateSeason(state, "放学后，霸王龙在天台等我", preweeks);

        for (int i = 0; i < preweeks + 80; i++)
        {
            sim.AdvanceWeek();
            state.PendingEvents.Clear();
            while (state.PendingDecisions.Count > 0)
            {
                sim.ApplyCommand(new ResolveDeadlineCommand
                {
                    DecisionId = state.PendingDecisions[0].Id,
                    Option = DropOption.Delay,
                });
            }

            if (AllAired(work))
            {
                break;
            }
        }

        return state;
    }

    private static string RngFingerprint(GameState state) => Sha256(JsonConvert.SerializeObject(new
    {
        pipeline = state.PipelineRng.Capture(),
        events = state.EventRng.Capture(),
        content = state.ContentRng.Capture(),
    }));

    private static string CurveFingerprint(GameState state)
    {
        var probes = new List<int>();
        for (int x = 0; x <= 1600; x += 100)
        {
            probes.Add(Capacity.Interpolate(state.Data.Balance.SpeedCurve, x));
        }

        for (int x = 0; x <= 1000; x += 100)
        {
            probes.Add(Capacity.Interpolate(state.Data.Balance.FatigueCurve, x));
        }

        return Sha256(string.Join(",", probes));
    }

    private static bool AllAired(AnimeWork work)
    {
        foreach (Episode episode in work.Episodes)
        {
            if (episode.DeliveryStatus != DeliveryStatus.Aired)
            {
                return false;
            }
        }

        return work.Episodes.Count > 0;
    }

    private static string Sha256(string text)
    {
        using SHA256 sha = SHA256.Create();
        byte[] hash = sha.ComputeHash(Encoding.UTF8.GetBytes(text));
        var builder = new StringBuilder(hash.Length * 2);
        foreach (byte b in hash)
        {
            builder.Append(b.ToString("x2"));
        }

        return builder.ToString();
    }
}
