using AnimeStudio.Core.Common;

namespace AnimeStudio.Core.Model;

/// <summary>周边开线（v0.41）：Cost = 开线费 + 数量 × 单件成本（万，已扣）。</summary>
public sealed class MerchLineOpenedEvent : GameEvent
{
    public int LineId { get; }

    public string IpName { get; }

    public string LineName { get; }

    public int Quantity { get; }

    public int Price { get; }

    public long Cost { get; }

    public MerchLineOpenedEvent(int weekIndex, int lineId, string ipName, string lineName, int quantity, int price, long cost) : base(weekIndex)
    {
        LineId = lineId;
        IpName = ipName;
        LineName = lineName;
        Quantity = quantity;
        Price = price;
        Cost = cost;
    }
}

/// <summary>周边本周销售（v0.41，每周一条，所有在售线合计）：Revenue 万（已到账）。</summary>
public sealed class MerchSalesEvent : GameEvent
{
    public int Units { get; }

    public long Revenue { get; }

    public int Lines { get; }

    public MerchSalesEvent(int weekIndex, int units, long revenue, int lines) : base(weekIndex)
    {
        Units = units;
        Revenue = revenue;
        Lines = lines;
    }
}

/// <summary>周边卖断货（v0.41）：这条线库存卖光了（锁定期内只能等，过了可以追加）。</summary>
public sealed class MerchSoldOutEvent : GameEvent
{
    public int LineId { get; }

    public string IpName { get; }

    public string LineName { get; }

    public bool Locked { get; }

    public MerchSoldOutEvent(int weekIndex, int lineId, string ipName, string lineName, bool locked) : base(weekIndex)
    {
        LineId = lineId;
        IpName = ipName;
        LineName = lineName;
        Locked = locked;
    }
}

/// <summary>周边关线（v0.41）：Unsold = 没卖掉的件数（成本已亏掉）。</summary>
public sealed class MerchLineClosedEvent : GameEvent
{
    public int LineId { get; }

    public string IpName { get; }

    public string LineName { get; }

    public int Unsold { get; }

    public long Profit { get; }

    public MerchLineClosedEvent(int weekIndex, int lineId, string ipName, string lineName, int unsold, long profit) : base(weekIndex)
    {
        LineId = lineId;
        IpName = ipName;
        LineName = lineName;
        Unsold = unsold;
        Profit = profit;
    }
}
