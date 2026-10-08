using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AnimeStudio.Core.Data;
using AnimeStudio.Core.Model;
using AnimeStudio.Core.Sim;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Xunit;

namespace AnimeStudio.Core.Tests;

/// <summary>
/// v0.7 验收：排烂的系列构成能被识别；每个事件都能追溯到玩家的某个选择；
/// 事件不阻塞推进（默认结算）；定档预测不改真实状态且与实际一致。
/// </summary>
public class IncidentTests
{
    private const ulong Seed = 20260926UL;

    [Fact]
    public void BadSeriesComposition_HitsAllSoftRules()
    {
        // 高潮前无转折、第 3 话日常、连续 3 话日常、无角色回。
        string[] bad =
        {
            "intro", "daily", "daily", "daily", "event", "swimsuit",
            "event", "relationship", "climax", "daily", "event", "finale",
        };

        List<string> hits = WorkEvaluationSystem.SoftRules(bad);

        Assert.Equal(
            new[]
            {
                WorkEvaluationSystem.NoTurningBeforeClimax,
                WorkEvaluationSystem.Ep3Daily,
                WorkEvaluationSystem.ThreeDailiesInARow,
                WorkEvaluationSystem.NoCharacterEpisode,
            },
            hits);
        Assert.Empty(WorkEvaluationSystem.SoftRules(ScenarioSetup.DefaultSeason));
    }

    [Fact]
    public void BadSeriesComposition_IsFlaggedInWorkEvaluationAndForecast()
    {
        string[] bad =
        {
            "intro", "daily", "daily", "daily", "event", "swimsuit",
            "event", "relationship", "climax", "daily", "event", "finale",
        };
        var state = NewState();
        ScenarioSetup.AddStandardTeam(state);
        AnimeWork work = ScenarioSetup.CreateSeason(state, "烂构成", ScenarioSetup.StandardPreweeks, bad);

        ScheduleForecast forecast = ForecastSystem.Run(state, work.Id);
        RunToEnd(state, work, _ => null);

        Assert.True(work.Evaluated);
        Assert.Contains(WorkEvaluationSystem.ThreeDailiesInARow, work.SoftRuleIds);
        Assert.Equal(4, work.SoftRuleIds.Count);
        Assert.Equal(work.SoftRuleIds, forecast.SoftRuleIds);
    }

    [Fact]
    public void OvertimeScenario_CollapseTracesToOvertimeSwitch()
    {
        var state = NewState();
        ScenarioSetup.AddStandardTeam(state);
        AnimeWork work = ScenarioSetup.CreateSeason(state, "加班", ScenarioSetup.StandardPreweeks);
        foreach (Employee employee in state.Employees)
        {
            employee.IsOvertime = true;
        }

        RunToEnd(state, work, _ => null);
        new Simulation(state).AdvanceWeek(); // 把最后一周的待处理事件也结算进日志

        Assert.NotEmpty(state.IncidentLog);
        Assert.All(state.IncidentLog, AssertTraceable);
        Assert.Contains(state.IncidentLog, i => i.IncidentId == "example:collapse_from_overwork" && i.Cause == "overtime:employee");
    }

    [Fact]
    public void CrunchChoice_LaterIncidentTracesBackToThatChoice()
    {
        var state = NewState();
        ScenarioSetup.AddMinimumTeam(state);
        AnimeWork work = ScenarioSetup.CreateSeason(state, "冲刺", 12);

        // 交片告急一律选「全组加班冲刺」，其余默认。
        RunToEnd(state, work, incident => incident.IncidentId == "example:deadline_crunch" ? "crunch" : null);

        PendingIncident crunch = state.IncidentLog.Find(i => i.ChoiceId == "crunch")!;
        Assert.NotNull(crunch);
        Assert.False(crunch.AutoResolved);
        Assert.NotEmpty(crunch.AffectedEmployeeIds);

        var traced = new List<PendingIncident>(state.IncidentLog);
        traced.AddRange(state.PendingIncidents);
        Assert.All(traced, AssertTraceable);
        Assert.Contains(traced, i =>
            i.IncidentId == "example:collapse_from_overwork" && i.Cause.StartsWith("incident:", StringComparison.Ordinal));
    }

    [Fact]
    public void UnhandledIncident_IsAutoResolvedWithDefaultOnNextAdvance()
    {
        var state = NewState();
        var sim = new Simulation(state);
        ScenarioSetup.AddMinimumTeam(state);
        AnimeWork work = ScenarioSetup.CreateSeason(state, "默认", 12);

        PendingIncident incident = AdvanceUntilIncident(state, sim, work);
        int id = incident.Id;
        string expectedDefault = state.Data.GetIncident(incident.IncidentId)!.Default;
        int week = state.WeekIndex;

        sim.AdvanceWeek();

        Assert.DoesNotContain(state.PendingIncidents, i => i.Id == id);
        PendingIncident logged = state.IncidentLog.Find(i => i.Id == id)!;
        Assert.NotNull(logged);
        Assert.True(logged.AutoResolved);
        Assert.Equal(expectedDefault, logged.ChoiceId);
        Assert.Equal(week, logged.ResolvedWeek);
    }

    [Fact]
    public void ResolveIncidentCommand_AppliesChoice_AndRejectsInvalidInput()
    {
        var state = NewState();
        var sim = new Simulation(state);
        ScenarioSetup.AddMinimumTeam(state);
        AnimeWork work = ScenarioSetup.CreateSeason(state, "命令", 12);

        PendingIncident incident = AdvanceUntilIncident(state, sim, work);
        IncidentDef def = state.Data.GetIncident(incident.IncidentId)!;

        Assert.Throws<ArgumentException>(() =>
            sim.ApplyCommand(new ResolveIncidentCommand { IncidentId = incident.Id, ChoiceId = "no-such-choice" }));
        Assert.Throws<ArgumentException>(() =>
            sim.ApplyCommand(new ResolveIncidentCommand { IncidentId = 99999, ChoiceId = def.Default }));
        Assert.Contains(incident, state.PendingIncidents);

        string choice = def.Choices[0].Id;
        sim.ApplyCommand(new ResolveIncidentCommand { IncidentId = incident.Id, ChoiceId = choice });

        Assert.DoesNotContain(incident, state.PendingIncidents);
        Assert.Contains(incident, state.IncidentLog);
        Assert.Equal(choice, incident.ChoiceId);
        Assert.False(incident.AutoResolved);
    }

    [Fact]
    public void EmployeeOnLeave_IsSkippedByPipeline_AndLeaveCountsDown()
    {
        var state = NewState();
        var sim = new Simulation(state);
        ScenarioSetup.AddMinimumTeam(state);
        AnimeWork work = ScenarioSetup.CreateSeason(state, "休假", 12);
        Employee writer = state.Employees.Find(e => e.JobId == "screenwriter")!;
        writer.LeaveWeeks = 2;

        sim.AdvanceWeek();
        Assert.Equal(1, writer.LeaveWeeks);
        sim.AdvanceWeek();
        Assert.Equal(0, writer.LeaveWeeks);
        Assert.Equal(0, TotalDone(work, "script"));

        sim.AdvanceWeek();
        Assert.True(TotalDone(work, "script") > 0);
    }

    [Fact]
    public void RetakeChoice_RollsBackProgress_AndBonusAppliesOnCompletion()
    {
        var state = NewState();
        var sim = new Simulation(state);
        ScenarioSetup.AddStandardTeam(state);
        AnimeWork work = ScenarioSetup.CreateSeason(state, "返修", ScenarioSetup.StandardPreweeks);

        Episode? episode = null;
        ProcessState? animation = null;
        for (int i = 0; i < 40 && animation is null; i++)
        {
            sim.AdvanceWeek();
            ResolveDrops(state, sim);
            foreach (Episode ep in work.Episodes)
            {
                ProcessState? p = ep.Processes.Find(x => x.ProcessId == "animation");
                if (ep.DeliveryStatus == DeliveryStatus.InProduction && p is not null && p.IsCompleted)
                {
                    episode = ep;
                    animation = p;
                    break;
                }
            }
        }

        Assert.NotNull(animation);
        var retake = new PendingIncident
        {
            Id = 9000,
            WeekIndex = state.WeekIndex,
            IncidentId = "example:director_retake",
            TeamId = work.TeamId,
            WorkId = work.Id,
            EpisodeId = episode!.EpisodeId,
            ProcessId = "animation",
            TargetKey = $"ep:{episode.EpisodeId}:animation",
            Cause = "staffing",
        };
        state.PendingIncidents.Add(retake);
        int moraleBefore = state.Employees[0].Morale;

        sim.ApplyCommand(new ResolveIncidentCommand { IncidentId = retake.Id, ChoiceId = "retake" });

        Assert.Equal(animation!.WorkloadTotal - animation.WorkloadTotal * 400 / 1000, animation.WorkloadDone);
        Assert.False(animation.IsCompleted);
        Assert.Equal(0, animation.Quality);
        Assert.Equal(15, animation.PendingQualityBonus);
        Assert.Equal(moraleBefore - 3, state.Employees[0].Morale);

        for (int i = 0; i < 20 && !animation.IsCompleted; i++)
        {
            sim.AdvanceWeek();
            ResolveDrops(state, sim);
        }

        Assert.True(animation.IsCompleted);
        Assert.Equal(0, animation.PendingQualityBonus);
        Assert.True(animation.Quality > 0);
    }

    [Fact]
    public void ExampleIncidents_AreLoadedAndValid_RealDataHasNoneYet()
    {
        // v0.27：正式数据里的事件全部移除（等之后重写），示例包保留原来的 12 个，验证系统本身。
        Assert.Empty(TestEnv.LoadRealData().Incidents);
        GameData data = TestEnv.LoadWithExampleIncidents();

        Assert.Equal(12, data.Incidents.Count);
        foreach (IncidentDef def in data.Incidents)
        {
            Assert.StartsWith("example:", def.Id, StringComparison.Ordinal);
            Assert.Contains(def.Choices, c => c.Id == def.Default);
        }

        // 示例包覆盖全部触发类型（每种触发至少一个事件），以后照着写。
        foreach (string type in IncidentTriggers.All)
        {
            Assert.Contains(data.Incidents, d => d.Trigger.Type == type);
        }
    }

    [Fact]
    public void NoIncidents_SeasonRunsCleanly_AndUsesNoEventRng()
    {
        // 空事件表：整季照常推进，事件随机流一次都不抽。
        var state = new GameState(2003, Seed, TestEnv.LoadRealData());
        ScenarioSetup.AddMinimumTeam(state);
        AnimeWork work = ScenarioSetup.CreateSeason(state, "无事件", 12);
        var before = state.EventRng.Capture();
        RunToEnd(state, work, _ => null);

        Assert.True(work.Evaluated);
        Assert.Empty(state.IncidentLog);
        Assert.Equal(before, state.EventRng.Capture());
    }

    [Fact]
    public void BrokenIncidents_AreRejectedByDataLoader()
    {
        string temp = Path.Combine(Path.GetTempPath(), "anime-incidents-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temp);
        try
        {
            string dataDir = Path.Combine(TestEnv.FindRepoRoot(), "data");
            foreach (string file in Directory.GetFiles(dataDir, "*.json"))
            {
                File.Copy(file, Path.Combine(temp, Path.GetFileName(file)));
            }

            // 正式数据没有事件了：拿示例包的事件放进基础包再改坏（不带命名空间的引用会补成 core:，这里只测校验）。
            string path = Path.Combine(temp, "incidents.json");
            File.Copy(Path.Combine(TestEnv.FixturePath("incidents-example"), "incidents.json"), path, overwrite: true);
            var root = JObject.Parse(File.ReadAllText(path));
            var incidents = (JArray)root["incidents"]!;
            incidents[0]!["trigger"]!["type"] = "moonPhase";
            incidents[1]!["chance"] = 2000;
            incidents[2]!["default"] = "nothing";
            incidents[3]!["choices"]![0]!["effects"] = new JArray("process.explode:1");
            incidents[4]!["id"] = incidents[5]!["id"];
            File.WriteAllText(path, root.ToString());

            DataLoadResult result = DataLoader.Load(temp);

            Assert.False(result.Ok);
            Assert.Contains(result.Errors, e => e.Contains("moonPhase"));
            Assert.Contains(result.Errors, e => e.Contains("chance"));
            Assert.Contains(result.Errors, e => e.Contains("default \"nothing\""));
            Assert.Contains(result.Errors, e => e.Contains("process.explode:1"));
            Assert.Contains(result.Errors, e => e.Contains("事件 id 重复"));
        }
        finally
        {
            Directory.Delete(temp, recursive: true);
        }
    }

    [Fact]
    public void Forecast_DoesNotTouchRealState_IsRepeatable_AndMatchesActualRun()
    {
        var state = NewState();
        ScenarioSetup.AddMinimumTeam(state);
        AnimeWork work = ScenarioSetup.CreateSeason(state, "预测", 12);
        string before = JsonConvert.SerializeObject(state.Capture());

        ScheduleForecast first = ForecastSystem.Run(state, work.Id);
        ScheduleForecast second = ForecastSystem.Run(state, work.Id);

        Assert.Equal(before, JsonConvert.SerializeObject(state.Capture()));
        Assert.Equal(JsonConvert.SerializeObject(first), JsonConvert.SerializeObject(second));
        Assert.True(first.Completed);

        RunToEnd(state, work, _ => null);

        Assert.Equal(first.Evaluation, work.Evaluation);
        Assert.Equal(first.SoftRuleIds, work.SoftRuleIds);
        Assert.Equal(first.ForcedEpisodeNos, Collect(work, e => e.ForcedDelivery && !e.Unfinished));
        Assert.Equal(first.UnfinishedEpisodeNos, Collect(work, e => e.Unfinished));
    }

    [Fact]
    public void IncidentFields_SurviveSaveRoundTrip()
    {
        var state = NewState();
        ScenarioSetup.AddMinimumTeam(state);
        AnimeWork work = ScenarioSetup.CreateSeason(state, "存档", 12);
        RunToEnd(state, work, _ => null);
        Assert.NotEmpty(state.IncidentLog);

        GameState copy = ForecastSystem.Clone(state);

        Assert.Equal(JsonConvert.SerializeObject(state.Capture()), JsonConvert.SerializeObject(copy.Capture()));
        Assert.Equal(state.IncidentLog.Count, copy.IncidentLog.Count);
        Assert.Equal(state.IncidentCooldowns.Count, copy.IncidentCooldowns.Count);
        Assert.Equal(state.IncidentLog[0].Cause, copy.IncidentLog[0].Cause);
    }

    private static GameState NewState() => new(2003, Seed, TestEnv.LoadWithExampleIncidents());

    /// <summary>
    /// 与 Console 主循环一致：每周推进，落下一律 Delay。chooser 返回非 null 时立即以该选项处理事件，
    /// 返回 null 则留给下次推进走默认。
    /// </summary>
    private static void RunToEnd(GameState state, AnimeWork work, Func<PendingIncident, string?> chooser)
    {
        var sim = new Simulation(state);
        for (int i = 0; i < 100 && !work.Evaluated; i++)
        {
            sim.AdvanceWeek();
            state.PendingEvents.Clear();
            ResolveDrops(state, sim);
            foreach (PendingIncident incident in new List<PendingIncident>(state.PendingIncidents))
            {
                string? choice = chooser(incident);
                if (choice is not null)
                {
                    sim.ApplyCommand(new ResolveIncidentCommand { IncidentId = incident.Id, ChoiceId = choice });
                }
            }
        }

        Assert.True(work.Evaluated);
    }

    private static PendingIncident AdvanceUntilIncident(GameState state, Simulation sim, AnimeWork work)
    {
        for (int i = 0; i < 100 && !work.Evaluated; i++)
        {
            sim.AdvanceWeek();
            ResolveDrops(state, sim);
            if (state.PendingIncidents.Count > 0)
            {
                return state.PendingIncidents[0];
            }
        }

        throw new InvalidOperationException("场景跑完也没有触发事件。");
    }

    private static void ResolveDrops(GameState state, Simulation sim)
    {
        while (state.PendingDecisions.Count > 0)
        {
            sim.ApplyCommand(new ResolveDeadlineCommand { DecisionId = state.PendingDecisions[0].Id, Option = DropOption.Delay });
        }
    }

    private static void AssertTraceable(PendingIncident incident)
    {
        Assert.False(string.IsNullOrEmpty(incident.Cause), $"事件 #{incident.Id} {incident.IncidentId} 缺少追溯码");
        Assert.False(string.IsNullOrEmpty(incident.Reason));
        bool known = incident.Cause is "schedule" or "staffing" or "composition" or "initial" or "overtime:employee" or "overtime:history"
            || incident.Cause.StartsWith("overtime:process:", StringComparison.Ordinal)
            || incident.Cause.StartsWith("incident:", StringComparison.Ordinal);
        Assert.True(known, $"未知追溯码：{incident.Cause}");
    }

    private static int TotalDone(AnimeWork work, string processId)
    {
        int total = 0;
        foreach (Episode episode in work.Episodes)
        {
            ProcessState? p = episode.Processes.Find(x => x.ProcessId == processId);
            total += p?.WorkloadDone ?? 0;
        }

        return total;
    }

    private static List<int> Collect(AnimeWork work, Predicate<Episode> match)
    {
        var result = new List<int>();
        foreach (Episode episode in work.Episodes)
        {
            if (episode.DeliveryStatus == DeliveryStatus.Aired && match(episode))
            {
                result.Add(episode.EpisodeNo);
            }
        }

        return result;
    }
}
