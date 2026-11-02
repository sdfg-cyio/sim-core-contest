using System;
using AnimeStudio.Core.Common;
using AnimeStudio.Core.Model;

namespace AnimeStudio.Core.Sim;

/// <summary>
/// 驱动一局模拟：按周推进 GameState，产生的所有事件进入 PendingEvents 队列。
/// 每周顺序：
/// 0 角色关注度衰减（PopularitySystem.DecayWeekly，v0.8）
/// 1 流水线推进（PipelineSystem：人员池 + EDF + 当场记贡献分 + 崩坏判定 + 状态机 + 自动精修 + 疲劳结算）
/// 2 档期结算（ScheduleSystem：截止预警、交片判定、播出 → 人气 + 授权费、特番、作品评价 → 观众印象 + 完结收益总额）
/// 2.5 每周收支（EconomySystem.RunWeek，v0.9：工资、房租、完结收益分期）
/// 3 事件检查（IncidentSystem：按 incidents.json 触发生产事件，进入 PendingIncidents）
/// 4 银行（BankSystem，v0.29：计息、超额、破产）
/// 存在 PendingDecision 时 AdvanceWeek 拒绝推进（玩家必须先三选一）；破产后也拒绝推进。
/// 未处理的 PendingIncident 不阻塞：推进前按各事件的默认选项自动结算。
/// Command 在 tick 之间通过 ApplyCommand 提交，立即应用并记入日志。
/// </summary>
public sealed class Simulation
{
    public GameState State { get; }

    private readonly PipelineSystem _pipeline;
    private readonly ScheduleSystem _schedule;
    private readonly IncidentSystem _incidents;

    public Simulation(GameState state)
    {
        State = state ?? throw new ArgumentNullException(nameof(state));
        _pipeline = new PipelineSystem(state);
        _schedule = new ScheduleSystem(state);
        _incidents = new IncidentSystem(state);
    }

    public void AdvanceWeek()
    {
        if (State.PendingDecisions.Count > 0)
        {
            throw new InvalidOperationException(
                $"第 {State.WeekIndex} 周存在 {State.PendingDecisions.Count} 项未决落下事项，必须先通过 ResolveDeadlineCommand 处理。");
        }

        if (State.Bankrupt)
        {
            throw new InvalidOperationException("工作室已经破产，游戏结束。");
        }

        _incidents.ResolvePendingWithDefaults();
        State.WeekIndex++;
        State.PendingEvents.Add(
            new WeekPassedEvent(State.WeekIndex, GameClock.GetDate(State.WeekIndex, State.StartYear)));
        var report = WeekReportBuilder.Begin(State, _schedule); // v0.27：本周报告（只读，不影响模拟）
        IpSystem.RunWeek(State); // v0.21：补 IP、版权池刷新 / 下架、IP 粉丝衰减（不消耗三路随机流）
        VoicePoolSystem.RunWeek(State); // v0.29：声优池年度更新（出道 / 名气回归 / 引退；本地 Rng，不消耗三路随机流）
        StudioRatingSystem.RunWeek(State); // v0.27：条满了、待够周数的升星（在公告板 / 人才市场刷新之前，新星数当周生效）
        CommissionSystem.RunWeek(State); // v0.26：委托公告板撤旧换新（本地 Rng，不消耗三路随机流）
        TalentSystem.RunWeek(State); // v0.24：人才市场刷新、外单（本地 Rng，不消耗三路随机流）
        PopularitySystem.DecayWeekly(State);
        TraitSystem.RunWeek(State); // v0.15：明星扎堆内耗（没人带这类特质时不做任何事）
        MoraleSystem.RunWeek(State); // v0.27：士气每周向基线 50 靠拢（内耗之后，流水线之前）
        GenreMasterySystem.RunWeek(State); // v0.27.2：在制作品给题材攒熟练度（流水线之前，本周升档本周生效）
        report.CaptureStaff();
        _pipeline.RunWeek();
        MechanismSystem.RunWeek(State); // v0.37：一人原画指定者倒下 → 画风断层（下周起生效；没选一人原画时什么都不做）
        _schedule.RunWeek();
        SalarySystem.RunWeek(State); // v0.27：跨年第一周定期涨薪（发工资之前，当周就按新周薪发）
        EconomySystem.RunWeek(State);
        ResearchSystem.RunWeek(State); // v0.34：研究部出研究点（发工资之后；不开研究的局什么都不做）
        GrowthSystem.RunWeek(State); // v0.24.1：边干边学、培养室、衰退（工程包结算之前，本周在做的包也算干活）
        CoverageSystem.RunWeek(State); // v0.40：质量部挂靠修崩坏、人力部猎头（本地 Rng；没有这两个部门时什么都不做）
        MerchSystem.RunWeek(State); // v0.41：周边商品线卖货（不抽随机数；没有在售线时什么都不做）
        CollabSystem.RunWeek(State); // v0.42：版权合作邀约刷新、翻车、分成、到期（本地 Rng，不消耗三路随机流）
        _incidents.RunWeek();
        // v0.14：工程包放在最后结算（下周的流水线与交片就能看到效果）；没有订单时不做任何事、不抽随机数。
        DepartmentSystem.RunWeek(State);
        TalentSystem.RunContracts(State); // v0.24：外单推进与结算
        RivalSystem.RunWeek(State); // v0.27：对手工作室模拟（本地 Rng，不消耗三路随机流；玩家数值不读它）
        BankSystem.RunWeek(State); // v0.29：欠款计息、超额计数、破产（本周所有收支之后）
        State.LastWeekReport = report.Finish();
    }

    /// <summary>立即应用命令并记入日志（含周序号）。校验失败抛异常，状态不受影响。</summary>
    public void ApplyCommand(Command command)
    {
        if (command is null)
        {
            throw new ArgumentNullException(nameof(command));
        }

        command.Apply(State);
        State.CommandLog.Add(new CommandLogEntry(State.WeekIndex, command));
    }

    /// <summary>
    /// UI 用（v0.17）：应用命令，被拒绝时返回原因而不是抛异常（null = 接受）。
    /// 各命令都在改状态前校验，拒绝的命令不进日志。
    /// </summary>
    public string? TryApplyCommand(Command command)
    {
        try
        {
            ApplyCommand(command);
            return null;
        }
        catch (ArgumentException e)
        {
            return e.Message;
        }
        catch (InvalidOperationException e)
        {
            return e.Message;
        }
    }

    /// <summary>本周推进是否被未决落下事项挡住（UI 据此禁用「下一周」并弹出三选一）。</summary>
    public bool CanAdvance => State.PendingDecisions.Count == 0 && !State.Bankrupt; // v0.29：破产后不能推进
}
