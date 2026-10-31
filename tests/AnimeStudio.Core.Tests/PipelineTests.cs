using System;
using System.Collections.Generic;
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
/// W2/W3 流水线基础测试：下一周开工规则、Blocked 原因、数值锚点、确定性、RNG 流独立。
/// 数值锚点：真实 data/ 下，最小团队做一话标准负担（load 2）约 9～11 周。
/// </summary>
public class PipelineTests
{
    private static GameData LoadRealData() => TestEnv.LoadRealData();

    /// <summary>W2 数值锚点团队：1 编剧、1 演出、3 原画、2 动画、1 摄影·CG，配音外包。</summary>
    private static void AddMinimumTeam(GameState state, bool includeFinisher = true)
    {
        int id = 1;
        void Add(string name, string jobId) =>
            state.AddEmployee(new Employee { Id = id++, Name = name, JobId = jobId });

        Add("宫森", "screenwriter");
        Add("铃木", "director");
        Add("小林", "key-animator");
        Add("佐佐木", "key-animator");
        Add("田中", "key-animator");
        Add("山本", "inbetweener");
        Add("中村", "inbetweener");
        if (includeFinisher)
        {
            Add("井上", "compositor");
        }
    }

    private static (Simulation Sim, AnimeWork Work) StartSingleEpisode(
        GameState state, string episodeTypeId = "event", int broadcastStartWeekIndex = 0)
    {
        var sim = new Simulation(state);
        AnimeWork work = ProductionSetup.CreateWork(state, "测试作品", broadcastStartWeekIndex, episodeTypeId);
        return (sim, work);
    }

    [Fact]
    public void DownstreamProcess_StartsNextWeek_NotSameWeek()
    {
        // 必修 1：周是原子单位——上游周中完成后，下游从下一周开工，不存在同周串联。
        var state = new GameState(2003, 42, LoadRealData());
        AddMinimumTeam(state);
        (Simulation sim, AnimeWork work) = StartSingleEpisode(state);

        sim.AdvanceWeek();

        Episode episode = work.Episodes[0];
        Assert.True(episode.Processes.Single(p => p.ProcessId == "script").IsCompleted);   // 第 1 周脚本完成
        ProcessState storyboard = episode.Processes.Single(p => p.ProcessId == "storyboard");
        Assert.Equal(0, storyboard.WorkloadDone);                                          // 同周不得串联开工
        Assert.Equal(ProcessPhase.Waiting, storyboard.Phase);
        Assert.Contains(state.PendingEvents, e => e is ProcessWaitingEvent w && w.ProcessId == "storyboard");

        sim.AdvanceWeek();
        Assert.True(storyboard.IsCompleted);                                               // 第 2 周分镜完成
    }

    [Fact]
    public void FixtureEpisode_CompletesInExactWeeks()
    {
        // 锚点测试拆分（小修 2）：fixture 数值完全可控 → 断言精确周数。
        // data-valid：script 100（编剧 100/周，1 周）+ animation 350（原画 100/周，疲劳微降，4 周）→ 第 5 周完成。
        DataLoadResult load = DataLoader.Load(TestEnv.FixturePath("data-valid"));
        Assert.True(load.Ok, string.Join("\n", load.Errors));

        var state = new GameState(2003, 42, load.Data!);
        state.AddEmployee(new Employee { Id = 1, Name = "编剧", JobId = "screenwriter" });
        state.AddEmployee(new Employee { Id = 2, Name = "原画", JobId = "key-animator" });
        var sim = new Simulation(state);
        AnimeWork work = ProductionSetup.CreateWork(state, "测试作品", 0, "intro");

        int completionWeek = 0;
        for (int i = 0; i < 15 && completionWeek == 0; i++)
        {
            sim.AdvanceWeek();
            if (state.PendingEvents.Any(e => e is EpisodeCompletedEvent))
            {
                completionWeek = state.WeekIndex;
            }
        }

        Assert.Equal(5, completionWeek);
    }

    [Fact]
    public void MinimumTeam_CompletesStandardEpisodeInNineToElevenWeeks()
    {
        // 锚点测试拆分（小修 2）：真实数据 → 断言锚点区间。
        // 取消同周串联后：脚本 1 + 分镜 1 + 作画 4 + 画面 3 + 配音 1 ≈ 10 周（作画约占一半）。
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

        Assert.InRange(completionWeek, 9, 11);
    }

    [Fact]
    public void BlockedNoStaff_IsReportedOnceWithReason()
    {
        // 没有画面工序的人 → Blocked 原因 NoStaff（招人或外包才能解决）。
        var state = new GameState(2003, 42, LoadRealData());
        AddMinimumTeam(state, includeFinisher: false);
        (Simulation sim, AnimeWork work) = StartSingleEpisode(state);

        for (int i = 0; i < 20; i++)
        {
            sim.AdvanceWeek();
        }

        ProcessState visual = work.Episodes[0].Processes.Single(p => p.ProcessId == "visual");
        Assert.Equal(ProcessPhase.Blocked, visual.Phase);
        Assert.Equal(BlockReason.NoStaff, visual.BlockReason);
        Assert.Single(state.PendingEvents, e => e is ProcessBlockedEvent b && b.ProcessId == "visual");

        var blocked = (ProcessBlockedEvent)state.PendingEvents.Single(e => e is ProcessBlockedEvent);
        Assert.Equal(BlockReason.NoStaff, blocked.Reason);
    }

    [Fact]
    public void BlockedExhausted_WhenPoolOutputFloorsToZero()
    {
        // 有人会做，但产能取整为 0 → Blocked 原因 Exhausted（让员工休息）。
        // fixture：见习生基础产能 1、速度 0.5 → 1 × 0.6 → 取整 0。
        DataLoadResult load = DataLoader.Load(TestEnv.FixturePath("data-valid"));
        Assert.True(load.Ok, string.Join("\n", load.Errors));

        var state = new GameState(2003, 42, load.Data!);
        state.AddEmployee(new Employee { Id = 1, Name = "编剧", JobId = "screenwriter" });
        state.AddEmployee(new Employee { Id = 2, Name = "见习生", JobId = "trainee", Speed = 500 });
        var sim = new Simulation(state);
        AnimeWork work = ProductionSetup.CreateWork(state, "测试作品", 0, "intro");

        for (int i = 0; i < 5; i++)
        {
            sim.AdvanceWeek();
        }

        ProcessState animation = work.Episodes[0].Processes.Single(p => p.ProcessId == "animation");
        Assert.Equal(ProcessPhase.Blocked, animation.Phase);
        Assert.Equal(BlockReason.Exhausted, animation.BlockReason);
        Assert.Contains(state.PendingEvents, e => e is ProcessBlockedEvent b && b.Reason == BlockReason.Exhausted);
    }

    [Fact]
    public void Fatigue_Integers_AccumulateWhenWorking_RecoverWhenIdle()
    {
        var state = new GameState(2003, 42, LoadRealData());
        AddMinimumTeam(state);
        (Simulation sim, _) = StartSingleEpisode(state);

        Employee writer = state.Employees.Single(e => e.JobId == "screenwriter");
        sim.AdvanceWeek();

        // 第 1 周编剧工作 → 疲劳 +normalNetFatiguePerWeek（整数，无浮点累加）。
        Assert.Equal(state.Data.Balance.NormalNetFatiguePerWeek, writer.Fatigue);

        // 之后编剧空闲 → 每周 -fatigueRecoveryPerIdleWeek，触底为 0。
        sim.AdvanceWeek();
        sim.AdvanceWeek();
        Assert.Equal(0, writer.Fatigue);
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
        // v0.31 起流水线每周都抽波动（贡献分当场算），所以比较「消耗内容流」和「不消耗」两局：模拟流必须完全一样。
        (RngState Pipeline, RngState Events) Run(bool consumeContent)
        {
            var s = new GameState(2003, 42, LoadRealData());
            AddMinimumTeam(s);
            (Simulation run, _) = StartSingleEpisode(s);
            run.AdvanceWeek();
            run.AdvanceWeek();
            for (int i = 0; consumeContent && i < 100; i++)
            {
                _ = s.ContentRng.NextUInt32(); // 内容生成大量消耗随机数
            }

            run.AdvanceWeek();
            run.AdvanceWeek();
            run.AdvanceWeek();
            return (s.PipelineRng.Capture(), s.EventRng.Capture());
        }

        var plain = Run(consumeContent: false);
        var consumed = Run(consumeContent: true);
        Assert.Equal(plain.Pipeline, consumed.Pipeline);
        Assert.Equal(plain.Events, consumed.Events);
    }

    [Fact]
    public void AddEmployee_UnknownJob_Throws()
    {
        // 小修 1：员工的职种必须存在（员工统一走 AddEmployee 入口）。
        var state = new GameState(2003, 42, LoadRealData());
        Assert.Throws<ArgumentException>(() =>
            state.AddEmployee(new Employee { Id = 1, Name = "忍者", JobId = "ninja" }));
    }
}
