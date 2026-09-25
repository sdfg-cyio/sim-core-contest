using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json;

namespace AnimeStudio.Core.Data;

/// <summary>
/// JSON 配置加载与结构校验。
/// 路径通过参数注入（Core 不硬编码路径；Console/Tools 从命令行取，Unity 从 StreamingAssets 取）。
/// 校验规则：ID 引用、数值范围、必填字段。Tools validate 复用本类，另附加开发专用检查。
/// 所有错误一次性收集返回，方便改一次 JSON 看全所有问题。
/// </summary>
public static class DataLoader
{
    public static DataLoadResult Load(string dataPath)
    {
        if (string.IsNullOrWhiteSpace(dataPath))
        {
            throw new ArgumentException("data 路径不能为空。", nameof(dataPath));
        }

        var errors = new List<string>();

        EpisodeTypesFile? episodeTypesFile = LoadFile<EpisodeTypesFile>(
            Path.Combine(dataPath, "episode_types.json"), "episode_types", errors);
        ProcessesFile? processesFile = LoadFile<ProcessesFile>(
            Path.Combine(dataPath, "processes.json"), "processes", errors);

        var data = new GameData();
        if (episodeTypesFile?.EpisodeTypes is not null)
        {
            data.EpisodeTypes.AddRange(episodeTypesFile.EpisodeTypes);
        }

        if (processesFile?.Processes is not null)
        {
            data.Processes.AddRange(processesFile.Processes);
        }

        ValidateEpisodeTypes(data.EpisodeTypes, errors);
        ValidateProcesses(data.Processes, errors);

        if (errors.Count > 0)
        {
            return DataLoadResult.Failure(errors);
        }

        data.BuildIndexes();
        return DataLoadResult.Success(data);
    }

    /// <summary>JSON 根对象：{"episodeTypes": [...]}</summary>
    private sealed class EpisodeTypesFile
    {
        public List<EpisodeTypeDef>? EpisodeTypes { get; set; }
    }

    /// <summary>JSON 根对象：{"processes": [...]}</summary>
    private sealed class ProcessesFile
    {
        public List<ProcessDef>? Processes { get; set; }
    }

    private static T? LoadFile<T>(string filePath, string displayName, List<string> errors)
        where T : class
    {
        if (!File.Exists(filePath))
        {
            errors.Add($"[{displayName}] 文件不存在：{filePath}");
            return null;
        }

        try
        {
            string json = File.ReadAllText(filePath);
            T? result = JsonConvert.DeserializeObject<T>(json);
            if (result is null)
            {
                errors.Add($"[{displayName}] 反序列化结果为 null（JSON 根不是对象/数组？）：{filePath}");
            }

            return result;
        }
        catch (JsonException ex)
        {
            errors.Add($"[{displayName}] JSON 解析失败：{ex.Message}");
            return null;
        }
        catch (IOException ex)
        {
            errors.Add($"[{displayName}] 读取失败：{ex.Message}");
            return null;
        }
    }

    private static void ValidateEpisodeTypes(List<EpisodeTypeDef> defs, List<string> errors)
    {
        if (defs.Count == 0)
        {
            errors.Add("[episode_types] 至少需要一张话型卡。");
            return;
        }

        var seenIds = new HashSet<string>();
        for (int i = 0; i < defs.Count; i++)
        {
            EpisodeTypeDef def = defs[i];
            string where = $"[episode_types[{i}]]";

            if (string.IsNullOrWhiteSpace(def.Id))
            {
                errors.Add($"{where} 缺少 id。");
            }
            else if (!seenIds.Add(def.Id))
            {
                errors.Add($"{where} 话型卡 id 重复：{def.Id}");
            }

            if (string.IsNullOrWhiteSpace(def.Name))
            {
                errors.Add($"{where}({def.Id}) 缺少 name。");
            }

            if (def.Load is < 0 or > 4)
            {
                errors.Add($"{where}({def.Id}) load 必须在 0～4，当前 {def.Load}。");
            }

            if (def.RequiredCharacters is < 0 or > 2)
            {
                errors.Add($"{where}({def.Id}) requiredCharacters 必须在 0～2，当前 {def.RequiredCharacters}。");
            }

            foreach (KeyValuePair<string, int> weight in def.DimensionWeights)
            {
                if (!Dimensions.IsValid(weight.Key))
                {
                    errors.Add(
                        $"{where}({def.Id}) dimensionWeights 含未知维度键 \"{weight.Key}\"（合法：{string.Join("/", Dimensions.All)}）。");
                }

                if (weight.Value is < 0 or > 2)
                {
                    errors.Add($"{where}({def.Id}) dimensionWeights[{weight.Key}] 必须在 0～2，当前 {weight.Value}。");
                }
            }
        }
    }

    private static void ValidateProcesses(List<ProcessDef> defs, List<string> errors)
    {
        if (defs.Count == 0)
        {
            errors.Add("[processes] 至少需要一道工序。");
            return;
        }

        var seenIds = new HashSet<string>();
        for (int i = 0; i < defs.Count; i++)
        {
            ProcessDef def = defs[i];
            string where = $"[processes[{i}]]";

            if (string.IsNullOrWhiteSpace(def.Id))
            {
                errors.Add($"{where} 缺少 id。");
            }
            else if (!seenIds.Add(def.Id))
            {
                errors.Add($"{where} 工序 id 重复：{def.Id}");
            }

            if (string.IsNullOrWhiteSpace(def.Name))
            {
                errors.Add($"{where}({def.Id}) 缺少 name。");
            }

            if (!Dimensions.IsValid(def.SkillDimension))
            {
                errors.Add(
                    $"{where}({def.Id}) skillDimension \"{def.SkillDimension}\" 不合法（合法：{string.Join("/", Dimensions.All)}）。");
            }

            if (def.WorkloadPerEpisode <= 0)
            {
                errors.Add($"{where}({def.Id}) workloadPerEpisode 必须为正数，当前 {def.WorkloadPerEpisode}。");
            }
        }

        // order 必须从 1 连续编号（工序依赖按 order 串行推进）。
        for (int i = 0; i < defs.Count; i++)
        {
            if (defs[i].Order != i + 1)
            {
                errors.Add($"[processes[{i}]]({defs[i].Id}) order 必须从 1 连续编号，当前第 {i} 项 order = {defs[i].Order}。");
            }
        }
    }
}
