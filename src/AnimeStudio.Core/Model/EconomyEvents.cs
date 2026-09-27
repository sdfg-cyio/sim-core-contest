using AnimeStudio.Core.Common;

namespace AnimeStudio.Core.Model;

/// <summary>每周收支（v0.9，万日元）。授权费另见 EpisodeIncomeEvent。</summary>
public sealed class WeeklyFinanceEvent : GameEvent
{
    public long Salaries { get; }

    public long Rent { get; }

    /// <summary>本周到账的完结收益。</summary>
    public long CompletionRevenue { get; }

    /// <summary>不属于任何作品的开销（待命员工、没有进行中作品的团队）。</summary>
    public long StudioOverhead { get; }

    public long FundsAfter { get; }

    /// <summary>本周外包费（v0.13，流水线结算时已从资金扣除，已计入作品成本）。</summary>
    public long Outsourcing { get; }

    public WeeklyFinanceEvent(
        int weekIndex, long salaries, long rent, long completionRevenue, long studioOverhead, long fundsAfter, long outsourcing = 0)
        : base(weekIndex)
    {
        Outsourcing = outsourcing;
        Salaries = salaries;
        Rent = rent;
        CompletionRevenue = completionRevenue;
        StudioOverhead = studioOverhead;
        FundsAfter = fundsAfter;
    }
}

/// <summary>一话正片播出的授权费与外包费（v0.9）。</summary>
public sealed class EpisodeIncomeEvent : GameEvent
{
    public string WorkTitle { get; }

    public int EpisodeId { get; }

    public int EpisodeNo { get; }

    public long LicenseFee { get; }

    public long OutsourceCost { get; }

    public EpisodeIncomeEvent(int weekIndex, string workTitle, int episodeId, int episodeNo, long licenseFee, long outsourceCost)
        : base(weekIndex)
    {
        WorkTitle = workTitle;
        EpisodeId = episodeId;
        EpisodeNo = episodeNo;
        LicenseFee = licenseFee;
        OutsourceCost = outsourceCost;
    }
}

/// <summary>工程包开工（v0.14）。</summary>
public sealed class PackageStartedEvent : GameEvent
{
    public int JobId { get; }

    public string PackageId { get; }

    public string PackageName { get; }

    public string DepartmentName { get; }

    public string WorkTitle { get; }

    public int Cost { get; }

    public int Weeks { get; }

    public PackageStartedEvent(int weekIndex, int jobId, string packageId, string packageName, string departmentName, string workTitle, int cost, int weeks)
        : base(weekIndex)
    {
        JobId = jobId;
        PackageId = packageId;
        PackageName = packageName;
        DepartmentName = departmentName;
        WorkTitle = workTitle;
        Cost = cost;
        Weeks = weeks;
    }
}

/// <summary>工程包完成（v0.14）。Power = 成功度‰；Applied = 实际生效的话数（收益类为 1 / 0，BD 修正为崩坏话数）。</summary>
public sealed class PackageCompletedEvent : GameEvent
{
    public int JobId { get; }

    public string PackageId { get; }

    public string PackageName { get; }

    public string DepartmentName { get; }

    public string WorkTitle { get; }

    public int Power { get; }

    public int Applied { get; }

    public PackageCompletedEvent(int weekIndex, int jobId, string packageId, string packageName, string departmentName, string workTitle, int power, int applied)
        : base(weekIndex)
    {
        JobId = jobId;
        PackageId = packageId;
        PackageName = packageName;
        DepartmentName = departmentName;
        WorkTitle = workTitle;
        Power = power;
        Applied = applied;
    }
}

/// <summary>资金从 ≥ 0 跌到 &lt; 0（v0.9）。允许继续经营，破产结局待定。</summary>
public sealed class FundsNegativeEvent : GameEvent
{
    public long Funds { get; }

    public FundsNegativeEvent(int weekIndex, long funds)
        : base(weekIndex)
    {
        Funds = funds;
    }
}
