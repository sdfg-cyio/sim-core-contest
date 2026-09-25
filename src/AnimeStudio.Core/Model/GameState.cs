using System.Collections.Generic;
using AnimeStudio.Core.Common;
using AnimeStudio.Core.Data;

namespace AnimeStudio.Core.Model;

/// <summary>
/// 一局游戏的全部可变状态（聚合根）。
/// 存档读档以 <see cref="Capture"/> 快照为权威数据；Command 日志仅用于调试回放，不承诺跨平台一致。
/// 配置（GameData）不属于可变状态，不进快照，读档时重新加载。
/// </summary>
public sealed class GameState
{
    /// <summary>RNG 流编号：模拟主流程（产能、稳定性波动）。</summary>
    public const ulong StreamPipeline = 1;

    /// <summary>RNG 流编号：事件触发。</summary>
    public const ulong StreamEvents = 2;

    /// <summary>RNG 流编号：内容生成（评论、名场面、作品名）。只读模拟状态，绝不影响模拟结果。</summary>
    public const ulong StreamContent = 3;

    public int StartYear { get; }

    /// <summary>已推进的周数。0 = 开局第一周开始前。</summary>
    public int WeekIndex { get; internal set; }

    /// <summary>模拟主流程随机流（产能、W4 稳定性波动）。</summary>
    public Rng PipelineRng { get; }

    /// <summary>事件触发随机流。</summary>
    public Rng EventRng { get; }

    /// <summary>内容生成随机流。原则：内容层的任何改动都不能改变模拟结果。</summary>
    public Rng ContentRng { get; }

    /// <summary>只读配置（话型卡、工序、职种、平衡数值）。</summary>
    public GameData Data { get; }

    /// <summary>本 tick 产生的事件。驱动层在 tick 结束后统一取走并清空。</summary>
    public List<GameEvent> PendingEvents { get; } = new();

    /// <summary>全部在职员工。</summary>
    public List<Employee> Employees { get; } = new();

    /// <summary>全部作品（含进行中与完结）。</summary>
    public List<AnimeWork> Works { get; } = new();

    public GameState(int startYear, ulong seed, GameData data)
    {
        StartYear = startYear;
        Data = data ?? throw new System.ArgumentNullException(nameof(data));
        PipelineRng = new Rng(seed, StreamPipeline);
        EventRng = new Rng(seed, StreamEvents);
        ContentRng = new Rng(seed, StreamContent);
    }

    public GameSnapshot Capture()
    {
        return new GameSnapshot
        {
            WeekIndex = WeekIndex,
            StartYear = StartYear,
            PipelineRng = PipelineRng.Capture(),
            EventRng = EventRng.Capture(),
            ContentRng = ContentRng.Capture(),
            Employees = Employees,
            Works = Works,
        };
    }
}
