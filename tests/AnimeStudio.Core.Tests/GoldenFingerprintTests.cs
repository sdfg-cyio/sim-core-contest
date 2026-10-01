using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;
using AnimeStudio.Core.Model;
using AnimeStudio.Core.Sim;
using Newtonsoft.Json;
using Xunit;

namespace AnimeStudio.Core.Tests;

/// <summary>
/// 黄金指纹（v0.4.2 引入）：固定种子 + 固定场景（min 团队、前置 12 周、落下选 Delay）跑完整季，
/// 与 Console `--fingerprint` 同算法的三层 sha256 必须等于记录值。
/// 任何改动了数值结果的提交都会在这里红——这是预期：确认改动有意后，
/// 用 Console `--team min --preweeks 12 --fingerprint` 重新取值并更新下方常量，
/// 同时在版本文档里写明「指纹变更」及原因。
/// 分层用途：rng 不同 → 随机数/推进层；curves 不同 → 曲线插值；只有 snapshot 不同 → 其余逻辑。
/// </summary>
public class GoldenFingerprintTests
{
    // v0.7：事件系统每周消耗 EventRng 抽触发、快照新增事件字段与作品评价 → Rng 与 Snapshot 变更；曲线不变。
    // v0.8：话型卡 ID 带命名空间、快照新增角色 / 演员表 / 观众印象 → 仅 Snapshot 变更；
    //       Rng 不变（人气不抽随机数；粉丝呼声在此场景没有候选，不抽 EventRng），曲线不变。
    private const string ExpectedRng = "dc3ec800b22b858005ff39421734a4e282a9fb01c36a5e78ace1e63455e90163";
    private const string ExpectedCurves = "4e31451967fc35ffa18da5ce840599b5573f1ca3440ebfebc85553e458d47caa";
    // v0.9：快照新增资金、周薪、作品收支、余裕打磨 → 仅 Snapshot 变更（此场景评价 45 < 50，不触发涨薪，不抽 EventRng；
    //       士气保持默认 500，产能不变）。
    // v0.10：快照新增作品题材 ElementIds → 仅 Snapshot 变更（评论不进快照、不推进 ContentRng；此场景没有播出类事件）。
    // v0.13：只有 SchemaVersion 8 → 9（外包字段为空时不写进快照，其余内容逐字节相同）。
    // v0.16：SchemaVersion 11 → 12、快照新增 WorldSeed；角色周边让完结收益变化（纪子 / 学姐 2 星）。
    //       rng、curves 不变（此场景不签声优，谈判以外不抽随机数）。
    private const string ExpectedSnapshot = "d0394f6768201aaea21de96f2d0bdcb5448272979c372214bfa3518f20db30ca";

    [Fact]
    public void MinTeamSeason_MatchesGoldenFingerprints()
    {
        GameState state = RunGoldenScenario();

        Assert.Equal(ExpectedCurves, CurveFingerprint(state));
        Assert.Equal(ExpectedRng, RngFingerprint(state));
        Assert.Equal(ExpectedSnapshot, Sha256(JsonConvert.SerializeObject(state.Capture())));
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
