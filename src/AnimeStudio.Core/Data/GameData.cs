using System.Collections.Generic;

namespace AnimeStudio.Core.Data;

/// <summary>
/// 加载完成并通过校验的全部配置。加载后只读。
/// 遍历一律用 List（保持 JSON 文件顺序），不做字典遍历。
/// </summary>
public sealed class GameData
{
    public List<EpisodeTypeDef> EpisodeTypes { get; } = new();

    public List<ProcessDef> Processes { get; } = new();

    private readonly Dictionary<string, EpisodeTypeDef> _episodeTypeById = new();
    private readonly Dictionary<string, ProcessDef> _processById = new();

    /// <summary>加载完成后由 DataLoader 调用，构建索引。重复 ID 在校验阶段已拦截。</summary>
    internal void BuildIndexes()
    {
        foreach (EpisodeTypeDef def in EpisodeTypes)
        {
            _episodeTypeById[def.Id] = def;
        }

        foreach (ProcessDef def in Processes)
        {
            _processById[def.Id] = def;
        }
    }

    public EpisodeTypeDef? GetEpisodeType(string id) =>
        _episodeTypeById.TryGetValue(id, out EpisodeTypeDef? def) ? def : null;

    public ProcessDef? GetProcess(string id) =>
        _processById.TryGetValue(id, out ProcessDef? def) ? def : null;
}
