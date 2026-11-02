using AnimeStudio.Core.Common;

namespace AnimeStudio.Core.Model;

/// <summary>版权合作新邀约到了（v0.42，每季刷新时一条）。</summary>
public sealed class CollabOffersEvent : GameEvent
{
    public int Count { get; }

    public CollabOffersEvent(int weekIndex, int count) : base(weekIndex)
    {
        Count = count;
    }
}

/// <summary>签下版权合作（v0.42）：Fee 授权金（万，已到账）；FansLost = 签太多掉的粉丝（人）。</summary>
public sealed class CollabSignedEvent : GameEvent
{
    public int DealId { get; }

    public string IpName { get; }

    public string KindName { get; }

    public string Partner { get; }

    public long Fee { get; }

    public long FansLost { get; }

    public CollabSignedEvent(int weekIndex, int dealId, string ipName, string kindName, string partner, long fee, long fansLost) : base(weekIndex)
    {
        DealId = dealId;
        IpName = ipName;
        KindName = kindName;
        Partner = partner;
        Fee = fee;
        FansLost = fansLost;
    }
}

/// <summary>版权合作分成到账（v0.42，每周一条，所有到期结算的合约合计）：Revenue 万；FansGained = 地方旅游涨的粉丝（人）。</summary>
public sealed class CollabShareEvent : GameEvent
{
    public long Revenue { get; }

    public int Deals { get; }

    public long FansGained { get; }

    public CollabShareEvent(int weekIndex, long revenue, int deals, long fansGained) : base(weekIndex)
    {
        Revenue = revenue;
        Deals = deals;
        FansGained = fansGained;
    }
}

/// <summary>版权合作翻车（v0.42）：合作方做砸了，IP 掉粉、之后分成变少。</summary>
public sealed class CollabFlopEvent : GameEvent
{
    public int DealId { get; }

    public string IpName { get; }

    public string KindName { get; }

    public string Partner { get; }

    public long FansLost { get; }

    public CollabFlopEvent(int weekIndex, int dealId, string ipName, string kindName, string partner, long fansLost) : base(weekIndex)
    {
        DealId = dealId;
        IpName = ipName;
        KindName = kindName;
        Partner = partner;
        FansLost = fansLost;
    }
}

/// <summary>版权合作到期（v0.42）：Revenue = 授权金 + 累计分成（万）。</summary>
public sealed class CollabEndedEvent : GameEvent
{
    public int DealId { get; }

    public string IpName { get; }

    public string KindName { get; }

    public string Partner { get; }

    public long Revenue { get; }

    public CollabEndedEvent(int weekIndex, int dealId, string ipName, string kindName, string partner, long revenue) : base(weekIndex)
    {
        DealId = dealId;
        IpName = ipName;
        KindName = kindName;
        Partner = partner;
        Revenue = revenue;
    }
}
