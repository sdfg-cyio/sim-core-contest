using System.Collections.Generic;
using AnimeStudio.Core.Common;

namespace AnimeStudio.Core.Model;

/// <summary>
/// GameState 的可序列化快照（存档权威数据）。
/// 序列化使用 Newtonsoft.Json；快照内只有有序 List（员工、作品、话、工序、待决事项），没有字典，
/// 序列化文本即规范化形式——双运行对比文本即可验证确定性（不用 GetHashCode）。
/// 字段只增不改语义，保证旧档可读。
/// </summary>
public sealed class GameSnapshot
{
    public int WeekIndex { get; set; }

    public int StartYear { get; set; }

    public RngState PipelineRng { get; set; }

    public RngState EventRng { get; set; }

    public RngState ContentRng { get; set; }

    public List<Employee> Employees { get; set; } = new();

    public List<AnimeWork> Works { get; set; } = new();

    public List<PendingDecision> PendingDecisions { get; set; } = new();

    public List<string> OvertimeProcessIds { get; set; } = new();
}
