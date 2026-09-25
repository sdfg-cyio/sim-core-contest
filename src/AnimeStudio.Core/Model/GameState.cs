using System.Collections.Generic;
using AnimeStudio.Core.Common;

namespace AnimeStudio.Core.Model;

/// <summary>
/// 一局游戏的全部可变状态（聚合根）。
/// 存档读档以 <see cref="Capture"/> 快照为权威数据；Command 日志仅用于调试回放，不承诺跨平台一致。
/// </summary>
public sealed class GameState
{
    public int StartYear { get; }

    /// <summary>已推进的周数。0 = 开局第一周开始前。</summary>
    public int WeekIndex { get; internal set; }

    /// <summary>本局唯一的随机数来源。所有系统从这里取随机数，禁止 new System.Random()。</summary>
    public Rng Rng { get; }

    /// <summary>本 tick 产生的事件。驱动层在 tick 结束后统一取走并清空。</summary>
    public List<GameEvent> PendingEvents { get; } = new();

    public GameState(int startYear, ulong seed)
    {
        StartYear = startYear;
        Rng = new Rng(seed);
    }

    public GameSnapshot Capture()
    {
        RngState rng = Rng.Capture();
        return new GameSnapshot
        {
            WeekIndex = WeekIndex,
            StartYear = StartYear,
            RngState = rng.State,
            RngIncrement = rng.Increment,
        };
    }
}
