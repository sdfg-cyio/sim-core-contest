namespace AnimeStudio.Core.Model;

/// <summary>工序生命周期状态（持久化在快照中，只有状态变化时才发事件）。</summary>
public enum ProcessPhase
{
    /// <summary>尚未评估（新建工序的初始状态）。</summary>
    NotStarted,

    /// <summary>上游未完成（正常情况，不是瓶颈）。</summary>
    Waiting,

    /// <summary>上游已完成，但本周没有得到任何产能（原因见 BlockReason）。</summary>
    Blocked,

    /// <summary>本周有产能投入（进行中）。</summary>
    InProgress,

    /// <summary>工作量达标。</summary>
    Completed,
}

/// <summary>Blocked 的原因（W11 瓶颈预警按原因区分处理方式）。</summary>
public enum BlockReason
{
    None,

    /// <summary>没人会做这道工序 → 招人或外包。</summary>
    NoStaff,

    /// <summary>有人会做，但产能被取整为 0（如高疲劳）→ 让员工休息。</summary>
    Exhausted,

    /// <summary>有人也有产能，但本周产能被更高优先级的话占用了 → 排队，不是瓶颈。</summary>
    Queued,
}

/// <summary>一话的交片/播出状态。</summary>
public enum DeliveryStatus
{
    /// <summary>生产中（未交片）。</summary>
    InProduction,

    /// <summary>已交片（正常 / 强行 / 未完成版），等待播出周。</summary>
    Delivered,

    /// <summary>已播出。</summary>
    Aired,
}

/// <summary>交片日完成度不足 70% 时的三选一（ResolveDeadlineCommand）。</summary>
public enum DropOption
{
    /// <summary>延期：本周改播特番，本话起全部播出周后移 1 周。</summary>
    Delay,

    /// <summary>总集篇：插入一话 recap，原话顺延。</summary>
    Recap,

    /// <summary>播出未完成版：打上 Unfinished 标记照常播出。</summary>
    Unfinished,
}
