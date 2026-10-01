using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;
using AnimeStudio.Core.Data;
using AnimeStudio.Core.Model;
using Newtonsoft.Json;

namespace AnimeStudio.Core.Sim;

/// <summary>分层指纹（v0.17 从 Console / 测试抽出，供 Unity 冒烟复用同一算法）。</summary>
public sealed class Fingerprints
{
    public string Rng { get; set; } = string.Empty;

    public string Curves { get; set; } = string.Empty;

    public string Snapshot { get; set; } = string.Empty;
}

/// <summary>
/// 黄金场景：min 团队、前置 12 周、落下一律选 Delay，跑完整季。
/// Console `--fingerprint`、GoldenFingerprintTests、Unity 冒烟都调用这里，保证三处算法一致。
/// </summary>
public static class GoldenScenario
{
    public const ulong Seed = 20260926UL;

    public const int StartYear = 2003;

    public const int Preweeks = 12;

    public static GameState Run(GameData data)
    {
        var state = new GameState(StartYear, Seed, data);
        var sim = new Simulation(state);
        ScenarioSetup.AddMinimumTeam(state);
        AnimeWork work = ScenarioSetup.CreateSeason(state, "放学后，霸王龙在天台等我", Preweeks);

        for (int i = 0; i < Preweeks + 80; i++)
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

    public static Fingerprints Compute(GameState state) => new()
    {
        Rng = RngFingerprint(state),
        Curves = CurveFingerprint(state),
        Snapshot = Sha256(JsonConvert.SerializeObject(state.Capture())),
    };

    /// <summary>三路 RNG 流状态指纹：不一致 → 差异在随机数/推进层。</summary>
    public static string RngFingerprint(GameState state) => Sha256(JsonConvert.SerializeObject(new
    {
        pipeline = state.PipelineRng.Capture(),
        events = state.EventRng.Capture(),
        content = state.ContentRng.Capture(),
    }));

    /// <summary>曲线整数插值指纹：对两条曲线做固定探针插值。不一致 → 差异在插值/数值层。</summary>
    public static string CurveFingerprint(GameState state)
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

    public static bool AllAired(AnimeWork work)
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

    public static string Sha256(string text)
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
