using System.Collections.Generic;

namespace AnimeStudio.Core.Data;

/// <summary>
/// 研究项（research.json，v0.34，设计 `研究设计.md`）。研究点投进进度条，满了就完成；开始研究时一次付清费用。
/// </summary>
public sealed class ResearchDef
{
    public string Id { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    /// <summary>组：survey（调研：题材 / 内核）/ develop（研发：技法 / 工艺 / 工程）/ department（部门）。界面按组分三栏。</summary>
    public string Group { get; set; } = string.Empty;

    /// <summary>类：genre / craft / project / department / theme（内核，v0.36）/ technique（技法，v0.36）。</summary>
    public string Kind { get; set; } = string.Empty;

    /// <summary>解锁目标 id：题材 = elements.json 的 id；工艺 = 工序 id（配 Generation）；内核 / 技法 = selling_points.json 的 id；工程 / 部门 = 以后版本接的 id。</summary>
    public string Target { get; set; } = string.Empty;

    /// <summary>工艺代（2～4；第 1 代开局自带，不是研究项）。</summary>
    public int Generation { get; set; }

    /// <summary>门槛：hard（年份前不出现、不能研究）/ soft（首次年份前 softGateYears 年进列表，可以提前做先驱）/ always（一直在列表里）。</summary>
    public string Gate { get; set; } = ResearchGates.Always;

    /// <summary>门槛年份：hard = 出现年；soft = 首次（现实里第一部）。</summary>
    public int Year { get; set; }

    /// <summary>题材：流行年（跟风判定、标记用；0 = 不确定）。</summary>
    public int PopularYear { get; set; }

    /// <summary>题材：常识年（开局年 ≥ 它 = 开局自带；0 = 不是人人知道，一律要研究）。</summary>
    public int CommonYear { get; set; }

    /// <summary>最早进研究栏的年份（0 = 按门槛算）。网游、仙侠这种现实里到某年才可能有的题材用。</summary>
    public int MinYear { get; set; }

    /// <summary>前代 id（工艺后一代先要前一代）。只看前代，不做科技树。</summary>
    public string Previous { get; set; } = string.Empty;

    /// <summary>要不要研究部。题材：首次年份已过 = 基础项（false），先驱另判（ResearchSystem.NeedsDepartment）。</summary>
    public bool NeedsDepartment { get; set; }

    /// <summary>进度条长度（研究点）。题材会按跟风缩短，最多一半。</summary>
    public int Points { get; set; }

    /// <summary>费用（万日元，固定，开始研究时一次付清，换项目不退）。</summary>
    public int Cost { get; set; }

    /// <summary>效果在哪个版本接（工程 / 部门项先上表，研究完暂时没有效果；空 = 已生效）。界面显示「效果 v0.xx 接入」。</summary>
    public string EffectVersion { get; set; } = string.Empty;

    public string Note { get; set; } = string.Empty;
}

public static class ResearchGates
{
    public const string Hard = "hard";
    public const string Soft = "soft";
    public const string Always = "always";
}

public static class ResearchGroups
{
    public const string Survey = "survey";
    public const string Develop = "develop";
    public const string Department = "department";

    public static readonly IReadOnlyList<string> All = new[] { Survey, Develop, Department };
}

public static class ResearchKinds
{
    public const string Genre = "genre";
    public const string Craft = "craft";
    public const string Project = "project";
    public const string Department = "department";

    /// <summary>v0.36 内核（调研组；一直在列表，常识年 ≤ 开局年自带，另随机送）。</summary>
    public const string Theme = "theme";

    /// <summary>v0.36 技法（研发组；常年自带、技术硬门槛、创意软门槛）。</summary>
    public const string Technique = "technique";

    /// <summary>解锁的是看点（内核 / 技法）。</summary>
    public static bool IsSellingPoint(string kind) => kind == Theme || kind == Technique;
}

/// <summary>balance.research 段（v0.34）。</summary>
public sealed class ResearchBalanceDef
{
    /// <summary>工艺代 → 每点工作量的分 ‰（下标 = 代 − 1）。业界当年那一代同样乘进市场基准。空 = 工艺不起作用。</summary>
    public List<int> CraftPermille { get; set; } = new();

    /// <summary>工艺各代的业界年份（下标 = 代 − 1；第 1 代填 0）：现实年份 ≥ 它 = 业界到这一代。</summary>
    public List<int> CraftYears { get; set; } = new();

    /// <summary>研究部成员每周研究点 = 部门水平（研究 70% + 管理 30%）× 速度 × 疲劳 × 士气 × 本值‰。</summary>
    public int PointsPerSkillPermille { get; set; } = 1000;

    /// <summary>软门槛：首次年份前几年进列表（先驱）。</summary>
    public int SoftGateYears { get; set; } = 5;

    /// <summary>跟风缩短上限‰（最多缩一半 = 500）。</summary>
    public int FollowCutMax { get; set; } = 500;

    /// <summary>最近 followSeasons 季开播、用了这个题材的作品（对手 + 玩家，主副都算），每部缩 followPerWork‰。</summary>
    public int FollowPerWork { get; set; } = 40;

    public int FollowSeasons { get; set; } = 8;

    /// <summary>当前潮流强度（‰，见 FashionSystem.TrendStrength）× 本值 ÷ 1000 再缩这么多。</summary>
    public int FollowTrendPermille { get; set; } = 150;

    /// <summary>开局随机多送几个要研究的题材（只从已经在研究栏里、不是先驱的里抽）。</summary>
    public int StartGiftMin { get; set; } = 2;

    public int StartGiftMax { get; set; } = 3;

    /// <summary>v0.36：开局另送几个没到常识年的内核（研究设计.md §三：随机 1～2 个）。</summary>
    public int StartThemeGiftMin { get; set; } = 1;

    public int StartThemeGiftMax { get; set; } = 2;

    /// <summary>
    /// v0.36 技法跟风（对手不记技法，读年份曲线）：首次年份前不缩；之后每年 followCutMax ÷ techniqueFollowYears，
    /// techniqueFollowYears 年后缩满。CSV 只有首次（代表作）年份，没有流行年。
    /// </summary>
    public int TechniqueFollowYears { get; set; } = 10;
}
