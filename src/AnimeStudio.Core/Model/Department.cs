using System.Collections.Generic;

namespace AnimeStudio.Core.Model;

/// <summary>
/// 一张工程包订单（v0.14）：某个部门为某部作品做一件具体的活。
/// 下单时已付清预算、锁定参与成员；WeeksLeft 归零那周结算成功度与效果，随后从进行中列表移除（记录保留在 Completed）。
/// </summary>
public sealed class DepartmentJob
{
    public int Id { get; set; }

    public string PackageId { get; set; } = string.Empty;

    /// <summary>执行的部门（Team.Id）。</summary>
    public int TeamId { get; set; }

    public int WorkId { get; set; }

    /// <summary>episodes 目标的话（EpisodeId）；work 目标为空。</summary>
    public List<int> EpisodeIds { get; set; } = new();

    /// <summary>参与成员（被占用，不能同时做别的包）。</summary>
    public List<int> StaffIds { get; set; } = new();

    public int StartWeek { get; set; }

    public int WeeksLeft { get; set; }

    /// <summary>实付预算（资产折扣后）。</summary>
    public int Cost { get; set; }

    /// <summary>成功度‰（完成时写入；进行中为 0）。</summary>
    public int Power { get; set; }

    public bool Completed { get; set; }
}

/// <summary>部门资产（v0.14）：「部门 × 工程包 × 题材」的等级。同题材再做这个包时预算打折（续作更省）。</summary>
public sealed class DepartmentAsset
{
    public int TeamId { get; set; }

    public string PackageId { get; set; } = string.Empty;

    public string ElementId { get; set; } = string.Empty;

    public int Level { get; set; }
}
