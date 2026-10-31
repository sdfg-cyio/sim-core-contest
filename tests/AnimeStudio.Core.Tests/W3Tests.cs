using System;
using System.Collections.Generic;
using System.Linq;
using AnimeStudio.Core.Common;
using AnimeStudio.Core.Data;
using AnimeStudio.Core.Model;
using AnimeStudio.Core.Sim;
using Newtonsoft.Json;
using Xunit;
using Xunit.Abstractions;

namespace AnimeStudio.Core.Tests;

/// <summary>
/// W3 守护测试（评审清单 10 条）：
/// 1 EDF 排序确定；2 剩余产能只在同一工序内结转；3 Blocked→InProgress→Blocked 发两次事件；
/// 4 快照读档不重复发事件；5 正常工时疲劳长期稳定；6 完成度 70～99% 强行交片；
/// 7 完成度 &lt;70% 产生待决并阻塞 Tick；8 三种落下选项的播出周变化；9 命令回放 == 直接运行；
/// 10 季锚点：最小团队做不完，标准团队刚好做得完。
/// v0.4.1 追加：11 疲劳高于平衡点逐步回落（不瞬间清空）；12 加班盈亏平衡（短期收益/长期吃亏）。
/// </summary>
public class W3Tests
{
    private readonly ITestOutputHelper _output;

    public W3Tests(ITestOutputHelper output)
    {
        _output = output;
    }

    private static GameData Data() => TestEnv.LoadRealData();

    private static GameState NewState() => new(2003, 42, Data());

    /// <summary>把作品全部话改为未定档（不参与档期结算，隔离测试排班逻辑）。</summary>
    private static void Unschedule(AnimeWork work)
    {
        foreach (Episode episode in work.Episodes)
        {
            episode.BroadcastWeekIndex = 0;
        }
    }

    /// <summary>
    /// 推进到第 weeks 周；存在落下待决时按策略自动决断（模拟 --on-drop）；
    /// plan 中的命令在对应周序号应用（当周推进后）。返回全部事件。
    /// </summary>
    private static List<GameEvent> RunWeeks(
        Simulation sim, GameState state, int weeks, DropOption policy = DropOption.Delay,
        List<(int Week, Command Command)>? plan = null)
    {
        var events = new List<GameEvent>();
        while (state.WeekIndex < weeks)
        {
            if (plan is not null)
            {
                foreach ((int week, Command command) in plan)
                {
                    if (week == state.WeekIndex)
                    {
                        sim.ApplyCommand(command);
                    }
                }
            }

            try
            {
                sim.AdvanceWeek();
            }
            catch (InvalidOperationException) when (state.PendingDecisions.Count > 0)
            {
                sim.ApplyCommand(new ResolveDeadlineCommand
                {
                    DecisionId = state.PendingDecisions[0].Id,
                    Option = policy,
                });
            }

            events.AddRange(state.PendingEvents);
            state.PendingEvents.Clear();
        }

        return events;
    }

    // ── 1. EDF 排序完全确定 ─────────────────────────────────────────────

    [Fact]
    public void EDF_EarliestDeadlineFirst_TieBreakByAirSlot()
    {
        // 两话同型：编剧周产能 100 恰好一话脚本，先到的需求吃完全部产能。
        var state = NewState();
        ScenarioSetup.AddMinimumTeam(state);
        var sim = new Simulation(state);
        AnimeWork work = ProductionSetup.CreateWork(state, "EDF", 20, "event", "event");

        sim.AdvanceWeek();

        // ep1 播出 20 / ep2 播出 21 → ep1 截止更早，先得产能。
        Assert.True(work.Episodes[0].Processes.Single(p => p.ProcessId == "script").IsCompleted);
        Assert.Equal(0, work.Episodes[1].Processes.Single(p => p.ProcessId == "script").WorkloadDone);

        // 同截止周 → 按话数：ep1 仍先（排序不依赖字典遍历顺序）。
        var tied = NewState();
        ScenarioSetup.AddMinimumTeam(tied);
        var tiedSim = new Simulation(tied);
        AnimeWork tiedWork = ProductionSetup.CreateWork(tied, "EDF", 20, "event", "event");
        tiedWork.Episodes[1].BroadcastWeekIndex = tiedWork.Episodes[0].BroadcastWeekIndex;

        tiedSim.AdvanceWeek();

        Assert.True(tiedWork.Episodes[0].Processes.Single(p => p.ProcessId == "script").IsCompleted);
        Assert.Equal(0, tiedWork.Episodes[1].Processes.Single(p => p.ProcessId == "script").WorkloadDone);
    }

    // ── 2. 剩余产能只在同一工序内结转 ──────────────────────────────────

    [Fact]
    public void Carryover_WithinSameProcess_NotAcrossProcesses()
    {
        // 两话总集篇负担（各 15 点脚本）：编剧 100 产能一周连做两话脚本（同工序结转）；
        // 分镜依赖脚本，周初未完成 → 同周不得开工（不跨工序结转）。
        var state = NewState();
        state.AddEmployee(new Employee { Id = 1, Name = "编剧", JobId = "screenwriter" });
        var sim = new Simulation(state);
        AnimeWork work = ProductionSetup.CreateWork(state, "结转", 0, "recap", "recap");
        Unschedule(work);

        sim.AdvanceWeek();

        foreach (Episode episode in work.Episodes)
        {
            Assert.True(episode.Processes.Single(p => p.ProcessId == "script").IsCompleted);
            Assert.Equal(0, episode.Processes.Single(p => p.ProcessId == "storyboard").WorkloadDone);
        }

        // 按人记录贡献：ep2 的脚本完全来自编剧的结转产能（15 点）。
        ProcessState script2 = work.Episodes[1].Processes.Single(p => p.ProcessId == "script");
        Contribution contribution = Assert.Single(script2.Contributions);
        Assert.Equal(1, contribution.EmployeeId);
        Assert.Equal(15, contribution.Points);
    }

    // ── 3. Blocked → InProgress → Blocked 发两次事件 ────────────────────

    [Fact]
    public void BlockedInProgressBlocked_EmitsBlockedEventTwice()
    {
        // 单话事件回 + 摄影·CG 暂离（从员工表移出）：
        // visual Blocked(NoStaff) → 摄影·CG 回来后 InProgress →
        // 进行中再次离开 → 第二次 Blocked。同一工序实例共两次 Blocked 事件。
        // （v0.4.2 下线 ReassignStaff；团队实体 v0.5 引入前用增删员工制造"没人会做"。）
        var state = NewState();
        ScenarioSetup.AddMinimumTeam(state);
        Employee finisher = state.Employees.Single(e => e.JobId == "compositor");
        state.Employees.Remove(finisher);
        var sim = new Simulation(state);
        AnimeWork work = ProductionSetup.CreateWork(state, "再堵塞", 0, "event");
        Unschedule(work);

        var events = new List<GameEvent>();
        void Drain()
        {
            events.AddRange(state.PendingEvents);
            state.PendingEvents.Clear();
        }

        // 阶段 1：跑到 visual 首次 Blocked(NoStaff)。
        int guard = 0;
        while (!events.Any(e => e is ProcessBlockedEvent b
            && b.ProcessId == "visual" && b.Reason == BlockReason.NoStaff))
        {
            sim.AdvanceWeek();
            Drain();
            Assert.True(++guard < 30, "30 周内未出现 visual Blocked(NoStaff)。");
        }

        // 阶段 2：摄影·CG 回岗 → visual InProgress（Started 事件出现，尚未完成）。
        state.Employees.Add(finisher);
        while (!events.Any(e => e is ProcessStartedEvent s && s.ProcessId == "visual"))
        {
            sim.AdvanceWeek();
            Drain();
            Assert.True(++guard < 30, "回岗后 visual 未开工。");
        }

        // 阶段 3：进行中再次待命 → 下一周 visual 第二次 Blocked。
        state.Employees.Remove(finisher);
        sim.AdvanceWeek();
        Drain();

        ProcessState visual = work.Episodes[0].Processes.Single(p => p.ProcessId == "visual");
        Assert.Equal(ProcessPhase.Blocked, visual.Phase);
        Assert.Equal(2, events.Count(e => e is ProcessBlockedEvent b
            && b.ProcessId == "visual"
            && b.EpisodeId == work.Episodes[0].EpisodeId));
    }

    // ── 4. 快照读档不重复发事件 ────────────────────────────────────────

    [Fact]
    public void RestoreFromSnapshot_DoesNotRepeatEvents_AndMatchesDirectRun()
    {
        // 参照：直接跑到第 4 周，只保留第 4 周的事件。
        var reference = NewState();
        ScenarioSetup.AddMinimumTeam(reference);
        Unschedule(ProductionSetup.CreateWork(reference, "读档", 0, "event"));
        var referenceSim = new Simulation(reference);
        for (int i = 0; i < 3; i++)
        {
            referenceSim.AdvanceWeek();
            reference.PendingEvents.Clear();
        }

        referenceSim.AdvanceWeek();
        var referenceEvents = new List<GameEvent>(reference.PendingEvents);

        string expectedSnapshot = JsonConvert.SerializeObject(reference.Capture());

        // 跑 3 周存档 → JSON 往返 → 读档 → 跑第 4 周。
        var loaded = NewState();
        ScenarioSetup.AddMinimumTeam(loaded);
        Unschedule(ProductionSetup.CreateWork(loaded, "读档", 0, "event"));
        var loadedSim = new Simulation(loaded);
        for (int i = 0; i < 3; i++)
        {
            loadedSim.AdvanceWeek();
            loaded.PendingEvents.Clear();
        }

        GameSnapshot snapshot = JsonConvert.DeserializeObject<GameSnapshot>(
            JsonConvert.SerializeObject(loaded.Capture()))!;
        var restored = GameState.Restore(snapshot, Data());
        var restoredSim = new Simulation(restored);
        var restoredEvents = new List<GameEvent>();
        restoredSim.AdvanceWeek();
        restoredEvents.AddRange(restored.PendingEvents);
        restored.PendingEvents.Clear();

        // 第 4 周事件序列与直接运行完全一致（无重复的 Waiting/Blocked）。
        Assert.Equal(
            JsonConvert.SerializeObject(referenceEvents),
            JsonConvert.SerializeObject(restoredEvents));
        // 且最终快照逐字节一致。
        Assert.Equal(expectedSnapshot, JsonConvert.SerializeObject(restored.Capture()));
    }

    // ── 5. 正常工时疲劳长期稳定在平衡点以下 ────────────────────────────

    [Fact]
    public void NormalHours_FatigueStaysAtBalancePoint_LongTerm()
    {
        var state = NewState();
        ScenarioSetup.AddMinimumTeam(state);
        ScenarioSetup.CreateSeason(state, "疲劳季", preweeks: 12);
        var sim = new Simulation(state);

        RunWeeks(sim, state, 30); // 正常工时连续运转 30 周（季中最忙时段）

        foreach (Employee employee in state.Employees)
        {
            Assert.True(
                employee.Fatigue <= state.Data.Balance.NormalFatigueCap,
                $"{employee.Name} 疲劳 {employee.Fatigue} 超过正常工时平衡点 {state.Data.Balance.NormalFatigueCap}。");
        }
    }

    // ── 11. 疲劳高于平衡点：逐步回落，不瞬间清空（v0.4.1 修复） ────────

    [Fact]
    public void FatigueAboveCap_DeclinesGradually_NotInstantJump()
    {
        // 长期加班后恢复正常工时：疲劳 400 高于平衡点 300 → 每周 −decline 逐步回落。
        // v0.4 的问题是直接把疲劳当 0 处理（瞬间跳回平衡点），丢失"恢复期"过程。
        var state = NewState();
        state.AddEmployee(new Employee { Id = 1, Name = "编剧", JobId = "screenwriter" });
        var sim = new Simulation(state);
        var types = new string[20];
        Array.Fill(types, "event"); // 20 话 × 100 点脚本，足够支撑多周连续工作
        AnimeWork work = ProductionSetup.CreateWork(state, "回落", 0, types);
        Unschedule(work);

        Employee writer = state.Employees[0];
        writer.Fatigue = 400;
        int cap = state.Data.Balance.NormalFatigueCap;
        int decline = state.Data.Balance.NormalFatigueDeclinePerWeek;

        sim.AdvanceWeek();
        state.PendingEvents.Clear();
        Assert.Equal(400 - decline, writer.Fatigue); // 单周只回落 decline，不跳变

        // 连续正常工作逐周回落，到平衡点后稳定。
        int guard = 0;
        while (writer.Fatigue > cap)
        {
            sim.AdvanceWeek();
            state.PendingEvents.Clear();
            Assert.True(++guard < 30, "疲劳应在数周内回落到平衡点。");
        }

        Assert.Equal(cap, writer.Fatigue);
        sim.AdvanceWeek();
        state.PendingEvents.Clear();
        Assert.Equal(cap, writer.Fatigue); // 到平衡点后正常工时长期维持
    }

    // ── 12. 加班盈亏平衡：短期收益、长期吃亏 ──────────────────────────

    [Fact]
    public void OvertimeBalance_ShortTermGains_LongTermLoses()
    {
        // 盈亏模型（v0.4.2 数据：加班产能 ×1400、加班疲劳 +150/周、正常工时回落 50/周）：
        // 加班 K 周后转正常工时，直到疲劳回到 cap；与同样周数的纯正常工时比较总产出。
        // 恢复期计入成本 → K=2～4 净赚，K≥6 净亏（短期冲刺划算，长期加班吃亏）。
        for (int k = 2; k <= 4; k++)
        {
            (int horizon, int output) = OvertimeBurstOutput(k);
            Assert.True(output > NormalOutput(horizon), $"加班 {k} 周（含恢复期）应净赚。");
        }

        for (int k = 6; k <= 10; k++)
        {
            (int horizon, int output) = OvertimeBurstOutput(k);
            Assert.True(output < NormalOutput(horizon), $"加班 {k} 周（含恢复期）应净亏。");
        }
    }

    /// <summary>单编剧、60 话未定档脚本的产出台。</summary>
    private static (GameState State, Simulation Sim, AnimeWork Work) NewScriptBench()
    {
        var state = NewState();
        state.AddEmployee(new Employee { Id = 1, Name = "编剧", JobId = "screenwriter" });
        var sim = new Simulation(state);
        var types = new string[60];
        Array.Fill(types, "event");
        AnimeWork work = ProductionSetup.CreateWork(state, "盈亏平衡", 0, types);
        Unschedule(work);
        return (state, sim, work);
    }

    private static int ScriptOutput(AnimeWork work) =>
        work.Episodes.Sum(e => e.Processes.Single(p => p.ProcessId == "script").WorkloadDone);

    /// <summary>加班 K 周，再正常工时直到疲劳 ≤ cap；返回 (总周数, 总产出)。</summary>
    private static (int Horizon, int Output) OvertimeBurstOutput(int overtimeWeeks)
    {
        (GameState state, Simulation sim, AnimeWork work) = NewScriptBench();
        int cap = state.Data.Balance.NormalFatigueCap;
        sim.ApplyCommand(new SetOvertimeCommand { Target = "script", On = true });
        int weeks = 0;
        for (; weeks < overtimeWeeks; weeks++)
        {
            sim.AdvanceWeek();
            state.PendingEvents.Clear();
        }

        sim.ApplyCommand(new SetOvertimeCommand { Target = "script", On = false });
        while (state.Employees[0].Fatigue > cap)
        {
            sim.AdvanceWeek();
            state.PendingEvents.Clear();
            Assert.True(++weeks < 200, "疲劳应在有限周数内回到 cap。");
        }

        return (weeks, ScriptOutput(work));
    }

    private static int NormalOutput(int weeks)
    {
        (GameState state, Simulation sim, AnimeWork work) = NewScriptBench();
        for (int i = 0; i < weeks; i++)
        {
            sim.AdvanceWeek();
            state.PendingEvents.Clear();
        }

        return ScriptOutput(work);
    }

    // ── 6. 完成度 70～99%：强行交片 ────────────────────────────────────

    [Fact]
    public void DeadlineCompletion70to99_ForcesDelivery()
    {
        // 单话事件回，播出 10 / 交片 8：此时作画已完成、画面约 2/3 →
        // 加权完成度 ≈ (1 + 2 + 4 + 2×0.66) / 10 ≈ 83% ∈ [70%, 100%) → 强行交片。
        var state = NewState();
        ScenarioSetup.AddMinimumTeam(state);
        AnimeWork work = ProductionSetup.CreateWork(state, "强行", 10, "event");
        var sim = new Simulation(state);

        List<GameEvent> events = RunWeeks(sim, state, 10);

        Episode episode = work.Episodes[0];
        Assert.Contains(events, e => e is EpisodeForcedDeliveryEvent);
        Assert.True(episode.ForcedDelivery);
        Assert.Equal(DeliveryStatus.Aired, episode.DeliveryStatus);
        EpisodeAiredEvent aired = events.OfType<EpisodeAiredEvent>().Single();
        Assert.True(aired.Forced);
        Assert.False(aired.Unfinished);

        // v0.27.12：事件带上一点没做的工序（这一话里没开工的工序 = 事件 / 看板写出来的那几个）。
        EpisodeForcedDeliveryEvent forced = events.OfType<EpisodeForcedDeliveryEvent>().Single();
        List<string> expected = episode.Processes.Where(p => !p.IsCompleted && p.WorkloadDone <= 0 && p.WorkloadTotal > 0)
            .Select(p => ScheduleSystem.ProcessLabel(state.Data, p, string.Empty)).ToList();
        Assert.Contains("配音（声音）", expected); // v0.27.14：工序名带上质量那一行的维度名
        Assert.Equal(expected, forced.NotStarted);
        Assert.Equal(expected, ScheduleSystem.NotStartedProcesses(state.Data, episode));
        Assert.NotEmpty(expected); // 这个场景画面只做了 2/3，后面的工序还没开工
        string? text = AnimeStudio.Core.Content.EventText.Describe(state, forced)?.Text;
        Assert.Contains("还没开工", text);
        Assert.Contains(expected[0], text);
        Assert.Equal(ScheduleSystem.BarelyStartedProcesses(state.Data, episode), forced.BarelyStarted);
    }

    [Fact]
    public void ForcedDelivery_BarelyStartedProcess_IsListedWithPercent()
    {
        // v0.27.13：开了工但不到一半的工序也要提示（测试报告：第 3 话美术只做了 11% 也没写）。
        var state = NewState();
        AnimeWork work = ProductionSetup.CreateWork(state, "一点点", 10, "event");
        Episode episode = work.Episodes[0];
        ProcessState p = episode.Processes.First(x => x.WorkloadTotal > 0);
        p.WorkloadDone = Math.Max(1, p.WorkloadTotal / 9);
        string name = state.Data.GetProcess(p.ProcessId)?.Name ?? p.ProcessId;

        List<string> barely = ScheduleSystem.BarelyStartedProcesses(state.Data, episode);
        Assert.Contains(barely, b => b.StartsWith(name) && b.Contains($"{p.Completion / 10}%"));
        Assert.DoesNotContain(ScheduleSystem.NotStartedProcesses(state.Data, episode), n => n.StartsWith(name));

        var forced = new EpisodeForcedDeliveryEvent(0, work.Title, episode.EpisodeId, episode.EpisodeNo, 800, null, barely);
        Assert.Contains("只做了一小半", forced.ShortfallNote());
        Assert.Contains("质量会很低", forced.ShortfallNote());
        Assert.Contains(name, forced.ShortfallNote());
    }

    // ── 7. 完成度 &lt;70%：待决 + Tick 阻塞 + ResolveDeadline ───────────

    [Fact]
    public void DeadlineBelow70_CreatesPendingDecision_AndBlocksTick()
    {
        // 播出 6 / 交片 4：作画仅推进 2 周（约 65%）→ 加权完成度 ≈ 56% < 70% → 待决。
        var state = NewState();
        ScenarioSetup.AddMinimumTeam(state);
        AnimeWork work = ProductionSetup.CreateWork(state, "待决", 6, "event");
        var sim = new Simulation(state);

        for (int i = 0; i < 4; i++)
        {
            sim.AdvanceWeek();
            state.PendingEvents.Clear();
        }

        Episode episode = work.Episodes[0];
        PendingDecision decision = Assert.Single(state.PendingDecisions);
        Assert.Equal(DeliveryStatus.InProduction, episode.DeliveryStatus);

        // 存在待决事项时 Tick 拒绝推进。
        Assert.Throws<InvalidOperationException>(() => sim.AdvanceWeek());

        // 三选一之「播出未完成版」：打标记交片，照常播出。
        sim.ApplyCommand(new ResolveDeadlineCommand
        {
            DecisionId = decision.Id, Option = DropOption.Unfinished,
        });
        Assert.Empty(state.PendingDecisions);
        Assert.True(episode.Unfinished);
        Assert.Equal(DeliveryStatus.Delivered, episode.DeliveryStatus);

        sim.AdvanceWeek();
        sim.AdvanceWeek(); // 第 6 周 → 播出
        EpisodeAiredEvent aired = state.PendingEvents.OfType<EpisodeAiredEvent>().Single();
        Assert.True(aired.Unfinished);
        Assert.False(aired.Forced);
    }

    // ── 8. 三种落下选项的播出周变化 ────────────────────────────────────

    [Fact]
    public void DropOptions_DelayRecapUnfinished_ChangeScheduleCorrectly()
    {
        const int preweeks = 12;
        // 快照以 JSON 为权威交换格式：三个分支各自反序列化，互不共享对象引用。
        string snapshotJson = RunToFirstDecision(out int decisionEpisode, out int originalBroadcast);

        // Delay：本话起全部播出周 +1，原播出周改播特番。
        {
            var s = GameState.Restore(JsonConvert.DeserializeObject<GameSnapshot>(snapshotJson)!, Data());
            new Simulation(s).ApplyCommand(new ResolveDeadlineCommand { DecisionId = 1, Option = DropOption.Delay });
            AnimeWork work = s.Works[0];
            for (int i = 0; i < work.Episodes.Count; i++)
            {
                int expected = preweeks + 1 + i + (i + 1 >= decisionEpisode ? 1 : 0);
                Assert.Equal(expected, work.Episodes[i].BroadcastWeekIndex);
            }

            Assert.Contains(work.SpecialBroadcastWeeks, w => w == originalBroadcast);
        }

        // Recap：插入总集篇占原档。正片 EpisodeNo 不重编号（1..12 不变），总集篇 EpisodeNo = 0；
        // 播出槽位 AirSlot 由总集篇占位并整体顺延（1..13 连续）。
        {
            var s = GameState.Restore(JsonConvert.DeserializeObject<GameSnapshot>(snapshotJson)!, Data());
            new Simulation(s).ApplyCommand(new ResolveDeadlineCommand { DecisionId = 1, Option = DropOption.Recap });
            AnimeWork work = s.Works[0];
            Assert.Equal(13, work.Episodes.Count);
            for (int i = 0; i < work.Episodes.Count; i++)
            {
                Assert.Equal(i + 1, work.Episodes[i].AirSlot); // 播出槽 1..13 连续
            }

            // 正片编号保持 1..12（列表里去掉总集篇后仍按 EpisodeNo 升序且不重号）。
            var regularIndexes = new List<int>();
            foreach (Episode ep in work.Episodes)
            {
                if (ep.EpisodeNo > 0)
                {
                    regularIndexes.Add(ep.EpisodeNo);
                }
            }

            // EpisodeId 全局唯一（总集篇也有自己的 ID）。
            Assert.Equal(work.Episodes.Count, work.Episodes.Select(e => e.EpisodeId).Distinct().Count());

            Assert.Equal(new List<int> { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12 }, regularIndexes);

            Episode recap = work.Episodes[decisionEpisode - 1];
            Assert.Equal(EpisodeTypeIds.Recap, recap.EpisodeTypeId);
            Assert.Equal(0, recap.EpisodeNo); // 总集篇不占制作编号
            Assert.Equal(decisionEpisode, recap.AirSlot); // 但占用播出槽位
            Assert.All(recap.Processes, p => Assert.True(p.IsCompleted));

            Episode original = work.Episodes[decisionEpisode]; // 原话紧随总集篇
            Assert.Equal(decisionEpisode, original.EpisodeNo); // 编号不变
            Assert.Equal(decisionEpisode + 1, original.AirSlot); // 槽位 +1
            Assert.Equal(originalBroadcast + 1, original.BroadcastWeekIndex);
        }

        // Unfinished：话数不变，打标记交片。
        {
            var s = GameState.Restore(JsonConvert.DeserializeObject<GameSnapshot>(snapshotJson)!, Data());
            new Simulation(s).ApplyCommand(new ResolveDeadlineCommand { DecisionId = 1, Option = DropOption.Unfinished });
            AnimeWork work = s.Works[0];
            Assert.Equal(12, work.Episodes.Count);
            Episode episode = work.Episodes[decisionEpisode - 1];
            Assert.True(episode.Unfinished);
            Assert.Equal(DeliveryStatus.Delivered, episode.DeliveryStatus);
        }
    }

    /// <summary>最小团队 + 12 周前置跑到首次落下待决；返回快照 JSON 与待决话数、原播出周。</summary>
    private static string RunToFirstDecision(out int decisionEpisode, out int originalBroadcast)
    {
        var state = NewState();
        ScenarioSetup.AddMinimumTeam(state);
        ScenarioSetup.CreateSeason(state, "三选一", preweeks: 12);
        var sim = new Simulation(state);
        for (int i = 0; i < 40 && state.PendingDecisions.Count == 0; i++)
        {
            sim.AdvanceWeek();
            state.PendingEvents.Clear();
        }

        Assert.NotEmpty(state.PendingDecisions);
        int decisionId = state.PendingDecisions[0].EpisodeId;
        decisionEpisode = state.Works[0].Episodes.Single(e => e.EpisodeId == decisionId).EpisodeNo;
        originalBroadcast = state.Works[0].Episodes[decisionEpisode - 1].BroadcastWeekIndex;
        return JsonConvert.SerializeObject(state.Capture());
    }

    // ── 9. 命令回放 == 直接运行 ────────────────────────────────────────

    [Fact]
    public void CommandReplay_ProducesIdenticalSnapshot()
    {
        const int weeks = 25;

        // 直接运行：季场景 + 计划命令（含自动落下决断）。
        var direct = NewState();
        ScenarioSetup.AddMinimumTeam(direct);
        AnimeWork work = ProductionSetup.CreateWork(direct, "回放", 13, ScenarioSetup.DefaultSeason);
        var directSim = new Simulation(direct);
        var plan = new List<(int Week, Command Command)>
        {
            (1, new SetOvertimeCommand { Target = "animation", On = true }),
            (4, new SetOvertimeCommand { Target = "animation", On = false }),
            (6, new SetOvertimeCommand { Target = "8", On = true }), // 井上个人加班
            (14, new SetOvertimeCommand { Target = "8", On = false }),
        };
        RunWeeks(directSim, direct, weeks, DropOption.Delay, plan);

        // 重放：同种子重建状态，按命令日志逐周应用（命令在当周推进后生效），跑同样周数。
        var replay = NewState();
        ScenarioSetup.AddMinimumTeam(replay);
        ProductionSetup.CreateWork(replay, "回放", 13, ScenarioSetup.DefaultSeason);
        var replaySim = new Simulation(replay);
        List<CommandLogEntry> log = direct.CommandLog;
        while (replay.WeekIndex < weeks)
        {
            replaySim.AdvanceWeek();
            foreach (CommandLogEntry entry in log)
            {
                if (entry.WeekIndex == replay.WeekIndex)
                {
                    replaySim.ApplyCommand(entry.Command);
                }
            }
        }

        Assert.Equal(
            JsonConvert.SerializeObject(direct.Capture()),
            JsonConvert.SerializeObject(replay.Capture()));
    }

    // ── 10. 季锚点：最小团队做不完，标准团队刚好做得完 ─────────────────

    [Fact]
    public void Anchor_MinimumTeam_DropsAroundMidSeason()
    {
        var state = NewState();
        ScenarioSetup.AddMinimumTeam(state);
        ScenarioSetup.CreateSeason(state, "最小", preweeks: 12);
        var sim = new Simulation(state);

        int firstDropEpisode = 0;
        for (int i = 0; i < 40 && firstDropEpisode == 0; i++)
        {
            if (state.PendingDecisions.Count > 0)
            {
                int dropId = state.PendingDecisions[0].EpisodeId;
                firstDropEpisode = state.Works[0].Episodes.Single(e => e.EpisodeId == dropId).EpisodeNo;
                break;
            }

            sim.AdvanceWeek();
            state.PendingEvents.Clear();
        }

        // 必须落下（做不完），且首落在季中前期（第 3～6 话）。
        Assert.InRange(firstDropEpisode, 3, 6);
    }

    [Fact]
    public void Anchor_StandardTeam_DeliversAllWithAtMostOneForced()
    {
        // v0.4.2 校准：话型负担恢复后，19 人标准团队 + 10 周前置。
        // 开播存稿 2～5 话 + 最多 1 话强行 = "刚好做得完"的紧平衡。
        var state = NewState();
        ScenarioSetup.AddStandardTeam(state);
        AnimeWork work = ScenarioSetup.CreateSeason(state, "标准", ScenarioSetup.StandardPreweeks);
        var sim = new Simulation(state);

        // 开播周（AirStartWeekIndex）已完成的話数 = 存稿。
        while (state.WeekIndex < work.AirStartWeekIndex)
        {
            sim.AdvanceWeek();
            state.PendingEvents.Clear();
        }

        int banked = work.Episodes.Count(e => e.CompletedNotified);
        Assert.InRange(banked, 2, 5);

        RunWeeks(sim, state, 40); // 10 前置 + 12 话 + 播出缓冲

        Assert.All(work.Episodes, e => Assert.Equal(DeliveryStatus.Aired, e.DeliveryStatus));
        Assert.True(work.Episodes.Count(e => e.ForcedDelivery) <= 1, "标准团队最多 1 话强行交片。");
        Assert.Empty(state.PendingDecisions);
    }
}
