using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using AnimeStudio.Core.Common;
using AnimeStudio.Core.Data;
using AnimeStudio.Core.Model;
using AnimeStudio.Core.Sim;
using Newtonsoft.Json;
using Xunit;

namespace AnimeStudio.Core.Tests;

/// <summary>
/// W2 流水线测试：依赖门禁、Waiting/Blocked 区分、数值锚点、确定性、RNG 流独立。
/// 场景数值取自真实 data/（最小团队锚点：load 2 的话约 10 周，作画约占一半）。
/// </summary>
public class PipelineTests
{
    private static GameData LoadRealData() => TestEnv.LoadRealData();

    /// <summary>W2 数值锚点团队：1 编剧、1 演出、3 原画、2 动画、1 仕上摄影，配音外包。</summary>
    private static void AddMinimumTeam(GameState state, bool includeFinisher = true)
    {
        int id = 1;
        void Add(string name, string jobId) =>
            state.Employees.Add(new Employee { Id = id++, Name = name, JobId = jobId });

        Add("宫森", "screenwriter");
        Add("铃木", "director");
        Add("小林", "key-animator");
        Add("佐佐木", "key-animator");
        Add("田中", "key-animator");
        Add("山本", "inbetweener");
        Add("中村", "inbetweener");
        if (includeFinisher)
        {
            Add("井上", "finisher");
        }
    }

    private static (Simulation Sim, AnimeWork Work) StartSingleEpisode(GameState state, string episodeTypeId = "event")
    {
        var sim = new Simulation(state);
        AnimeWork work = ProductionSetup.CreateWork(state, "测试作品", episodeTypeId);
        ProductionSetup.AutoAssignStaff(state, work);
        return (sim, work);
    }

    [Fact]
    public void DownstreamProcess_DoesNotStartBeforeUpstreamCompletes()
    {
        var state = new GameState(2003, 42, LoadRealData());
        AddMinimumTeam(state);
        (Simulation sim, AnimeWork work) = StartSingleEpisode(state);

        sim.AdvanceWeek();

        Episode episode = work.Episodes[0];
        ProcessState script = episode.Processes.Single(p => p.ProcessId == "script");
        ProcessState storyboard = episode.Processes.Single(p => p.ProcessId == "storyboard");
        ProcessState animation = episode.Processes.Single(p => p.ProcessId == "animation");

        Assert.True(script.IsCompleted);                              // 100 点 / 编剧 100 = 1 周
        Assert.Equal(100, storyboard.WorkloadDone);                   // 上游当周完成 → 同周串联开工
        Assert.Equal(0, animation.WorkloadDone);                      // storyboard 未完成，作画不开工
        Assert.Contains(state.PendingEvents, e => e is ProcessWaitingEvent);
    }

    [Fact]
    public void BlockedIsReported_WhenUpstreamDoneButNobodyAssigned()
    {
        var state = new GameState(2003, 42, LoadRealData());
        AddMinimumTeam(state, includeFinisher: false); // 没有画面工序的人
        (Simulation sim, AnimeWork work) = StartSingleEpisode(state);

        for (int i = 0; i < 20; i++)
        {
            sim.AdvanceWeek();
        }

        // visual 依赖完成但无人 → Blocked；同时它在上游未完成期间应报过 Waiting。
        Assert.Contains(state.PendingEvents, e => e is ProcessBlockedEvent b && b.ProcessId == "visual");
        // 事件只报一次
        Assert.Single(state.PendingEvents, e => e is ProcessBlockedEvent);
        Assert.Contains(state.PendingEvents, e => e is ProcessWaitingEvent w && w.ProcessId == "visual");
        // 话未完成
        Assert.False(work.Episodes[0].CompletedNotified);
    }

    [Fact]
    public void MinimumTeam_CompletesStandardEpisodeAroundTenWeeks()
    {
        var state = new GameState(2003, 42, LoadRealData());
        AddMinimumTeam(state);
        (Simulation sim, AnimeWork work) = StartSingleEpisode(state);

        int completionWeek = 0;
        for (int i = 0; i < 30 && completionWeek == 0; i++)
        {
            sim.AdvanceWeek();
            if (state.PendingEvents.Any(e => e is EpisodeCompletedEvent))
            {
                completionWeek = state.WeekIndex;
            }
        }

        // 数值锚点：load 2 标准话，最小团队 8～12 周完成（当前 balance 约 10 周，作画约占一半）。
        Assert.InRange(completionWeek, 8, 12);
    }

    [Fact]
    public void SameSeedSameCommands_IdenticalWeeklyEventsAndSnapshots()
    {
        (string eventsA, string snapshotA) = RunFifteenWeeks(7);
        (string eventsB, string snapshotB) = RunFifteenWeeks(7);

        Assert.Equal(eventsA, eventsB);
        Assert.Equal(snapshotA, snapshotB);

        static (string, string) RunFifteenWeeks(ulong seed)
        {
            var state = new GameState(2003, seed, LoadRealData());
            AddMinimumTeam(state);
            (Simulation sim, AnimeWork _) = StartSingleEpisode(state);

            var events = new StringBuilder();
            for (int i = 0; i < 15; i++)
            {
                sim.AdvanceWeek();
                events.AppendLine(JsonConvert.SerializeObject(state.PendingEvents));
                state.PendingEvents.Clear();
            }

            return (events.ToString(), JsonConvert.SerializeObject(state.Capture()));
        }
    }

    [Fact]
    public void ContentStream_DoesNotAdvanceSimulationStreams()
    {
        var state = new GameState(2003, 42, LoadRealData());
        AddMinimumTeam(state);
        (Simulation sim, _) = StartSingleEpisode(state);

        sim.AdvanceWeek();
        sim.AdvanceWeek();

        RngState pipelineBefore = state.PipelineRng.Capture();
        RngState eventsBefore = state.EventRng.Capture();

        // 内容生成大量消耗随机数
        for (int i = 0; i < 100; i++)
        {
            _ = state.ContentRng.NextUInt32();
        }

        sim.AdvanceWeek();
        sim.AdvanceWeek();
        sim.AdvanceWeek();

        // 模拟流只被模拟推进，内容流的消耗不影响它们
        Assert.Equal(pipelineBefore, state.PipelineRng.Capture());
        Assert.Equal(eventsBefore, state.EventRng.Capture());
    }

    [Fact]
    public void Fatigue_AccumulatesWhenWorking_RecoversWhenIdle()
    {
        var state = new GameState(2003, 42, LoadRealData());
        AddMinimumTeam(state);
        (Simulation sim, _) = StartSingleEpisode(state);

        Employee writer = state.Employees.Single(e => e.JobId == "screenwriter");
        sim.AdvanceWeek();

        // 第 1 周编剧工作 → 疲劳增加
        Assert.Equal(state.Data.Balance.FatiguePerWorkWeek, writer.Fatigue, 10);

        // 之后编剧空闲 → 疲劳恢复
        sim.AdvanceWeek();
        sim.AdvanceWeek();
        double expected = Math.Max(0, state.Data.Balance.FatiguePerWorkWeek - 2 * state.Data.Balance.FatigueRecoveryPerIdleWeek);
        Assert.Equal(expected, writer.Fatigue, 10);
    }
}
