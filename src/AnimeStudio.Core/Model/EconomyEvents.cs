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

    /// <summary>本话配信收入（v0.20，按本话观众）。</summary>
    public long Streaming { get; }

    /// <summary>本话观众（人，v0.20）。</summary>
    public long Viewers { get; }

    /// <summary>承包作品这一话的制作费（v0.26；自主出资为 0）。</summary>
    public long CommissionFee { get; set; }

    public EpisodeIncomeEvent(int weekIndex, string workTitle, int episodeId, int episodeNo, long licenseFee, long outsourceCost, long streaming = 0, long viewers = 0)
        : base(weekIndex)
    {
        Streaming = streaming;
        Viewers = viewers;
        WorkTitle = workTitle;
        EpisodeId = episodeId;
        EpisodeNo = episodeNo;
        LicenseFee = licenseFee;
        OutsourceCost = outsourceCost;
    }
}

/// <summary>声优谈判结果（v0.16）。CounterFee &gt; 0：差一点，事务所还价（当周有效）。</summary>
public sealed class VoiceNegotiationEvent : GameEvent
{
    public string VoiceActorId { get; }

    public string VoiceActorName { get; }

    public int CharacterId { get; }

    public bool Success { get; }

    public int Chance { get; }

    public int Fee { get; }

    public int CounterFee { get; }

    public VoiceNegotiationEvent(int weekIndex, string voiceActorId, string voiceActorName, int characterId, bool success, int chance, int fee, int counterFee)
        : base(weekIndex)
    {
        VoiceActorId = voiceActorId;
        VoiceActorName = voiceActorName;
        CharacterId = characterId;
        Success = success;
        Chance = chance;
        Fee = fee;
        CounterFee = counterFee;
    }
}

/// <summary>换声优（v0.16）：角色上一部由别的声优配，开播时粉丝反弹。Loss = 长期喜爱 + 当前关注度的损失。</summary>
public sealed class VoiceRecastEvent : GameEvent
{
    public string WorkTitle { get; }

    public int CharacterId { get; }

    public string CharacterName { get; }

    public string OldVoiceActorId { get; }

    public string? NewVoiceActorId { get; }

    public int Loss { get; }

    public VoiceRecastEvent(int weekIndex, string workTitle, int characterId, string characterName, string oldVoiceActorId, string? newVoiceActorId, int loss)
        : base(weekIndex)
    {
        WorkTitle = workTitle;
        CharacterId = characterId;
        CharacterName = characterName;
        OldVoiceActorId = oldVoiceActorId;
        NewVoiceActorId = newVoiceActorId;
        Loss = loss;
    }
}

/// <summary>签下高于市场基准的员工，付签约金（v0.15）。</summary>
public sealed class SigningFeeEvent : GameEvent
{
    public int EmployeeId { get; }

    public string EmployeeName { get; }

    public int Fee { get; }

    public SigningFeeEvent(int weekIndex, int employeeId, string employeeName, int fee)
        : base(weekIndex)
    {
        EmployeeId = employeeId;
        EmployeeName = employeeName;
        Fee = fee;
    }
}

/// <summary>外单邀约到达（v0.15）。</summary>
public sealed class ExternalOfferEvent : GameEvent
{
    public int OfferId { get; }

    public string DepartmentName { get; }

    public string PackageName { get; }

    public int Payout { get; }

    public int Weeks { get; }

    public bool BusySeason { get; }

    public ExternalOfferEvent(int weekIndex, int offerId, string departmentName, string packageName, int payout, int weeks, bool busySeason)
        : base(weekIndex)
    {
        OfferId = offerId;
        DepartmentName = departmentName;
        PackageName = packageName;
        Payout = payout;
        Weeks = weeks;
        BusySeason = busySeason;
    }
}

/// <summary>外单交付（v0.15）：Paid = 实得报酬；v0.39 Rejected = 做砸了被拒收（不给钱，这种外单一段时间不来）。</summary>
public sealed class ExternalContractCompletedEvent : GameEvent
{
    public int JobId { get; }

    public string DepartmentName { get; }

    public string PackageName { get; }

    public int Power { get; }

    public int Paid { get; }

    public bool Rejected { get; }

    public ExternalContractCompletedEvent(int weekIndex, int jobId, string departmentName, string packageName, int power, int paid, bool rejected)
        : base(weekIndex)
    {
        JobId = jobId;
        DepartmentName = departmentName;
        PackageName = packageName;
        Power = power;
        Paid = paid;
        Rejected = rejected;
    }
}

/// <summary>v0.39 防漏单：开播前 reminderWeeks 周，本作还没下过任何制作类工程包（只提醒，不代下单）。</summary>
public sealed class PackageReminderEvent : GameEvent
{
    public int WorkId { get; }

    public string WorkTitle { get; }

    public int WeeksToAir { get; }

    public PackageReminderEvent(int weekIndex, int workId, string workTitle, int weeksToAir)
        : base(weekIndex)
    {
        WorkId = workId;
        WorkTitle = workTitle;
        WeeksToAir = weeksToAir;
    }
}

/// <summary>v0.39 常驻工程包（粉丝社群运营）停了：玩家停掉、钱不够扣、或 IP 不在了。</summary>
public sealed class PackageStoppedEvent : GameEvent
{
    public int JobId { get; }

    public string PackageName { get; }

    public string Reason { get; }

    public PackageStoppedEvent(int weekIndex, int jobId, string packageName, string reason)
        : base(weekIndex)
    {
        JobId = jobId;
        PackageName = packageName;
        Reason = reason;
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

/// <summary>v0.29 银行：本周欠款利息（有欠款的每周一条）。</summary>
public sealed class BankInterestEvent : GameEvent
{
    public long Debt { get; }

    public long Interest { get; }

    public long Limit { get; }

    public BankInterestEvent(int weekIndex, long debt, long interest, long limit)
        : base(weekIndex)
    {
        Debt = debt;
        Interest = interest;
        Limit = limit;
    }
}

/// <summary>v0.29 银行：欠款超出额度（每周一条）。WeeksLeft = 再超几周就破产（0 = 不会破产）。</summary>
public sealed class OverLimitEvent : GameEvent
{
    public long Debt { get; }

    public long Limit { get; }

    public int WeeksLeft { get; }

    public OverLimitEvent(int weekIndex, long debt, long limit, int weeksLeft)
        : base(weekIndex)
    {
        Debt = debt;
        Limit = limit;
        WeeksLeft = weeksLeft;
    }
}

/// <summary>v0.29 银行：连续超额到期，破产（游戏结束）。</summary>
public sealed class BankruptEvent : GameEvent
{
    public long Debt { get; }

    public long Limit { get; }

    public BankruptEvent(int weekIndex, long debt, long limit)
        : base(weekIndex)
    {
        Debt = debt;
        Limit = limit;
    }
}

/// <summary>资金从 ≥ 0 跌到 &lt; 0（v0.9）。v0.29 起 = 开始透支（银行启用时按额度判定，见 BankSystem）。</summary>
public sealed class FundsNegativeEvent : GameEvent
{
    public long Funds { get; }

    public FundsNegativeEvent(int weekIndex, long funds)
        : base(weekIndex)
    {
        Funds = funds;
    }
}
