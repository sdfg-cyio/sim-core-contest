using System.Collections.Generic;
using System.IO;
using System.Linq;
using AnimeStudio.Core.Model;
using AnimeStudio.Core.Sim;
using AnimeStudio.Core.Telemetry;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Xunit;

namespace AnimeStudio.Core.Tests;

/// <summary>
/// v0.27 试玩日志：每行是合法 JSON；开局 / 命令 / 每周 / 每话 / 完结都有记录；写日志不影响模拟结果。
/// </summary>
public class PlayLogTests
{
    private static (GameState, Simulation, AnimeWork) Season(ulong seed)
    {
        var s = new GameState(2003, seed, TestEnv.LoadRealData());
        ScenarioSetup.AddStandardTeam(s);
        AnimeWork work = ScenarioSetup.CreateSeason(s, "日志测试", 10);
        return (s, new Simulation(s), work);
    }

    /// <summary>推进到播完并结算；log 为 null 时不写日志（对照组）。</summary>
    private static void Play(GameState s, Simulation sim, AnimeWork work, PlayLog? log)
    {
        log?.Start(s, "new", new Dictionary<string, object?> { ["app"] = "test" });
        for (int i = 0; i < 140 && (work.Episodes.Exists(e => e.DeliveryStatus != DeliveryStatus.Aired) || work.Score == 0); i++)
        {
            while (s.PendingDecisions.Count > 0)
            {
                var cmd = new ResolveDeadlineCommand { DecisionId = s.PendingDecisions[0].Id, Option = DropOption.Delay };
                long before = s.Funds;
                string? error = sim.TryApplyCommand(cmd);
                log?.Command(s, cmd, error, before);
            }

            long fundsBefore = s.Funds;
            sim.AdvanceWeek();
            log?.Week(s, s.PendingEvents.ToList(), fundsBefore);
            s.PendingEvents.Clear();
        }
    }

    private static List<JObject> Lines(string text) =>
        text.Split('\n').Where(l => l.Length > 0).Select(JObject.Parse).ToList();

    [Fact]
    public void Log_CoversStartWeeksEpisodesAndWork()
    {
        (GameState s, Simulation sim, AnimeWork work) = Season(7UL);
        var writer = new StringWriter();
        Play(s, sim, work, new PlayLog(writer));
        List<JObject> lines = Lines(writer.ToString());

        Assert.Equal("start", (string?)lines[0]["t"]);
        Assert.Equal(s.Employees.Count, ((JArray)lines[0]["employees"]!).Count);
        Assert.DoesNotContain(lines, l => (string?)l["t"] == "log-error");

        List<JObject> weeks = lines.Where(l => (string?)l["t"] == "week").ToList();
        Assert.Equal(s.WeekIndex, (int)weeks.Last()["w"]!);
        Assert.All(weeks, w => Assert.NotNull(w["report"]));

        // 每一话播出都有一条单话记录，带评分因子和工序贡献
        List<JObject> episodes = lines.Where(l => (string?)l["t"] == "episode").ToList();
        Assert.Equal(work.Episodes.Count, episodes.Count);
        Assert.All(episodes, e => Assert.NotNull(e["episode"]!["ScoreFactors"]));
        Assert.All(episodes, e => Assert.NotNull(e["episode"]!["Processes"]));

        // 完结一条，带利润和当时的员工表
        JObject done = Assert.Single(lines, l => (string?)l["t"] == "work");
        Assert.Equal(work.Profit, (long)done["profit"]!);
        Assert.Equal(EconomySystem.ProjectedProfit(work), (long)done["projectedProfit"]!); // v0.27 F1：与界面同口径
        Assert.DoesNotContain(lines, l => l["s"] != null); // 没注入墙钟就不写
        Assert.Equal(work.Score, (int)done["work"]!["Score"]!);
        Assert.NotNull(done["employees"]);

        // 枚举写成字符串，方便直接读
        Assert.Contains("\"Working\"", writer.ToString());
    }

    [Fact]
    public void Log_RecordsCommandArgsAndRejection()
    {
        (GameState s, Simulation sim, _) = Season(7UL);
        var writer = new StringWriter();
        var log = new PlayLog(writer);
        log.Start(s, "new");
        var bad = new SetOvertimeCommand { Target = "999999", On = true };
        log.Command(s, bad, sim.TryApplyCommand(bad), s.Funds);
        log.Note(s, "speed", new { speed = 4 });

        JObject cmd = Lines(writer.ToString()).Single(l => (string?)l["t"] == "cmd");
        Assert.Equal("set-overtime", (string?)cmd["name"]);
        Assert.Equal("999999", (string?)cmd["args"]!["Target"]);
        Assert.Contains("999999", (string?)cmd["error"]);
        Assert.Contains(Lines(writer.ToString()), l => (string?)l["t"] == "note" && (int)l["detail"]!["speed"]! == 4);
    }

    [Fact]
    public void Log_DoesNotAffectSimulation()
    {
        (GameState a, Simulation simA, AnimeWork workA) = Season(11UL);
        (GameState b, Simulation simB, AnimeWork workB) = Season(11UL);
        Play(a, simA, workA, null);
        Play(b, simB, workB, new PlayLog(new StringWriter()));
        Assert.Equal(JsonConvert.SerializeObject(a.Capture()), JsonConvert.SerializeObject(b.Capture()));
    }
}
