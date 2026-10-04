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
