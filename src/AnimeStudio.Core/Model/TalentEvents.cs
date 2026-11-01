using AnimeStudio.Core.Common;

namespace AnimeStudio.Core.Model;

/// <summary>人才市场刷新（v0.24）。</summary>
public sealed class TalentRefreshedEvent : GameEvent
{
    public int Count { get; }

    public bool Spring { get; }

    public TalentRefreshedEvent(int weekIndex, int count, bool spring) : base(weekIndex)
    {
        Count = count;
        Spring = spring;
    }
}

/// <summary>招聘（v0.24）。</summary>
public sealed class EmployeeHiredEvent : GameEvent
{
    public int EmployeeId { get; }

    public string Name { get; }

    public int Salary { get; }

    public EmployeeHiredEvent(int weekIndex, int employeeId, string name, int salary) : base(weekIndex)
    {
        EmployeeId = employeeId;
        Name = name;
        Salary = salary;
    }
}

/// <summary>解雇（v0.24）。</summary>
public sealed class EmployeeFiredEvent : GameEvent
{
    public string Name { get; }

    public long Severance { get; }

    public EmployeeFiredEvent(int weekIndex, string name, long severance) : base(weekIndex)
    {
        Name = name;
        Severance = severance;
    }
}

/// <summary>培养室结业（v0.24.1）：只报「作画 41 → 52」，不说还能涨多少。</summary>
public sealed class TrainingFinishedEvent : GameEvent
{
    public int EmployeeId { get; }

    public string Name { get; }

    public string Course { get; }

    public int Before { get; }

    public int After { get; }

    /// <summary>原团队满了 / 没了，结业后待命。</summary>
    public bool Unassigned { get; }

    public TrainingFinishedEvent(int weekIndex, int employeeId, string name, string course, int before, int after, bool unassigned) : base(weekIndex)
    {
        EmployeeId = employeeId;
        Name = name;
        Course = course;
        Before = before;
        After = after;
        Unassigned = unassigned;
    }
}

/// <summary>成长提示（v0.24.1）：季度成长、瓶颈、衰退。</summary>
public sealed class GrowthNoteEvent : GameEvent
{
    public const string Grew = "grew";
    public const string Plateau = "plateau";
    public const string Declined = "declined";

    public int EmployeeId { get; }

    public string Name { get; }

    public string Kind { get; }

    public string Dimension { get; }

    public int Delta { get; }

    public GrowthNoteEvent(int weekIndex, int employeeId, string name, string kind, string dimension, int delta) : base(weekIndex)
    {
        EmployeeId = employeeId;
        Name = name;
        Kind = kind;
        Dimension = dimension;
        Delta = delta;
    }
}

/// <summary>猎头找到人了（v0.40）：人才市场多一名只给本工作室的候选人。</summary>
public sealed class HeadhuntFoundEvent : GameEvent
{
    public int CandidateId { get; }

    public string Name { get; }

    public string JobId { get; }

    public string TierId { get; }

    public int Weeks { get; }

    public HeadhuntFoundEvent(int weekIndex, int candidateId, string name, string jobId, string tierId, int weeks) : base(weekIndex)
    {
        CandidateId = candidateId;
        Name = name;
        JobId = jobId;
        TierId = tierId;
        Weeks = weeks;
    }
}

/// <summary>质量部挂靠修崩坏（v0.40）：这周在挂靠作品上修掉了几处。</summary>
public sealed class QualityRepairEvent : GameEvent
{
    public int TeamId { get; }

    public int WorkId { get; }

    public string WorkTitle { get; }

    public int Repaired { get; }

    public QualityRepairEvent(int weekIndex, int teamId, int workId, string workTitle, int repaired) : base(weekIndex)
    {
        TeamId = teamId;
        WorkId = workId;
        WorkTitle = workTitle;
        Repaired = repaired;
    }
}

/// <summary>外单做完结算（v0.24）。</summary>
public sealed class ContractCompletedEvent : GameEvent
{
    public string Client { get; }

    public int Power { get; }

    public int Pay { get; }

    public ContractCompletedEvent(int weekIndex, string client, int power, int pay) : base(weekIndex)
    {
        Client = client;
        Power = power;
        Pay = pay;
    }
}
