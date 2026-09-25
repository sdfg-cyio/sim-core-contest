using System.Collections.Generic;

namespace AnimeStudio.Core.Data;

/// <summary>DataLoader 的结果：要么得到通过校验的 GameData，要么得到完整错误列表。</summary>
public sealed class DataLoadResult
{
    public GameData? Data { get; }

    /// <summary>结构校验产生的全部错误（含 JSON 解析失败）。空列表 = 通过。</summary>
    public List<string> Errors { get; } = new();

    public bool Ok => Errors.Count == 0;

    private DataLoadResult(GameData? data, List<string> errors)
    {
        Data = data;
        Errors = errors;
    }

    internal static DataLoadResult Success(GameData data) => new(data, new List<string>());

    internal static DataLoadResult Failure(List<string> errors) => new(null, errors);
}
