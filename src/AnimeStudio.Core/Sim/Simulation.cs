using System;
using AnimeStudio.Core.Common;
using AnimeStudio.Core.Model;

namespace AnimeStudio.Core.Sim;

/// <summary>
/// 驱动一局模拟：按周推进 GameState，产生的所有事件进入 PendingEvents 队列。
/// 当前为 W1 骨架，只推进周数。W2 起按开发.txt 1.4 的顺序把各系统挂进 AdvanceWeek：
/// 1 员工状态 → 2 产能与进度 → 3 质量累积 → 4 瓶颈与截止 → 5 事件 → 6 播出结算 → 7 财务。
/// </summary>
public sealed class Simulation
{
    public GameState State { get; }

    public Simulation(GameState state)
    {
        State = state ?? throw new ArgumentNullException(nameof(state));
    }

    public void AdvanceWeek()
    {
        State.WeekIndex++;
        State.PendingEvents.Add(
            new WeekPassedEvent(State.WeekIndex, GameClock.GetDate(State.WeekIndex, State.StartYear)));
    }
}
