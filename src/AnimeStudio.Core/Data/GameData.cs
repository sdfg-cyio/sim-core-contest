using System.Collections.Generic;
using System.Linq;

namespace AnimeStudio.Core.Data;

/// <summary>
/// 加载完成并通过校验的全部配置。加载后只读。
/// 遍历一律用 List（Processes 保证按 Order 有序），不做字典遍历。
/// </summary>
public sealed class GameData
{
    public List<EpisodeTypeDef> EpisodeTypes { get; } = new();

    public List<ProcessDef> Processes { get; } = new();

    public List<JobDef> Jobs { get; } = new();

    /// <summary>平衡数值。校验通过的加载结果中必被 DataLoader 赋值。</summary>
    public BalanceDef Balance { get; internal set; } = new();

    private readonly Dictionary<string, EpisodeTypeDef> _episodeTypeById = new();
    private readonly Dictionary<string, ProcessDef> _processById = new();
    private readonly Dictionary<string, JobDef> _jobById = new();

    /// <summary>事件定义（v0.7，文件顺序即检查顺序）。incidents.json 缺失时为空。</summary>
    public List<IncidentDef> Incidents { get; } = new();

    private readonly Dictionary<string, IncidentDef> _incidentById = new();

    /// <summary>加载完成后由 DataLoader 调用，构建索引并保证工序按 Order 有序。重复 ID 在校验阶段已拦截。</summary>
    internal void BuildIndexes()
    {
        foreach (EpisodeTypeDef def in EpisodeTypes)
        {
            _episodeTypeById[def.Id] = def;
        }

        // 稳定排序：文件顺序即次序，Order 相同时不交换（校验已保证 Order 从 1 连续）。
        List<ProcessDef> ordered = Processes.OrderBy(p => p.Order).ToList();
        Processes.Clear();
        Processes.AddRange(ordered);
        foreach (ProcessDef def in Processes)
        {
            _processById[def.Id] = def;
        }

        foreach (JobDef def in Jobs)
        {
            _jobById[def.Id] = def;
        }

        foreach (IncidentDef def in Incidents)
        {
            _incidentById[def.Id] = def;
        }
    }

    public IncidentDef? GetIncident(string id) =>
        _incidentById.TryGetValue(id, out IncidentDef? def) ? def : null;

    public EpisodeTypeDef? GetEpisodeType(string id) =>
        _episodeTypeById.TryGetValue(id, out EpisodeTypeDef? def) ? def : null;

    public ProcessDef? GetProcess(string id) =>
        _processById.TryGetValue(id, out ProcessDef? def) ? def : null;

    public JobDef? GetJob(string id) =>
        _jobById.TryGetValue(id, out JobDef? def) ? def : null;
}
