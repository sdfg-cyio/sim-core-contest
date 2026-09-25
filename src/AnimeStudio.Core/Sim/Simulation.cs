using System;
using AnimeStudio.Core.Common;
using AnimeStudio.Core.Model;

namespace AnimeStudio.Core.Sim;

/// <summary>
/// 驱动一局模拟：按周推进 GameState，产生的所有事件进入 PendingEvents 队列。
/// 每周顺序（开发.txt 1.4 的 W2 子集）：
/// 1 员工状态（疲劳结算，在流水线推进后按本周投入结算）
/// 2 各工序产能计算 → 推进进度（PipelineSystem）
/// W3 起：瓶颈与截止检查、播出结算、财务。
/// </summary>
public sealed class Simulation
{
    public GameState State { get; }

    private readonly PipelineSystem _pipeline;

    public Simulation(GameState state)
    {
        State = state ?? throw new ArgumentNullException(nameof(state));
        _pipeline = new PipelineSystem(state);
    }

    public void AdvanceWeek()
    {
        State.WeekIndex++;
        State.PendingEvents.Add(
            new WeekPassedEvent(State.WeekIndex, GameClock.GetDate(State.WeekIndex, State.StartYear)));
        _pipeline.RunWeek();
    }
}
