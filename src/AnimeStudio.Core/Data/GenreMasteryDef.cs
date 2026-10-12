using System.Collections.Generic;

namespace AnimeStudio.Core.Data;

/// <summary>
/// 题材熟练度（v0.27.2，balance.json 的 genreMastery 段）。三档 ★ / ★★ / ★★★，不掉档：
///   0 → 1：第一次立项这个题材（玩家开局选的擅长题材直接 1 档）；
///   之后按制作月份累积（制作中每周主题材 +2、副题材 +1 点 = 每月主 +1 月、副 +0.5 月），到 thresholds[i] 升到 i + 2 档。
/// 效果在生产端：做这个题材时自家员工的有效技能 + skillBonus[档 − 1]、个人波动 × noisePermille[档 − 1]‰；
///   主题材全额，副题材按 subEffectPermille‰。对手同一套：实力 + 技能加成。
/// </summary>
public sealed class GenreMasteryDef
{
    /// <summary>升 2 档、3 档要的累计点数（每周主题材 2 点、副题材 1 点；96 = 12 个月，336 = 再 30 个月）。</summary>
    public List<int> Thresholds { get; set; } = new();

    /// <summary>1～3 档的有效技能加成。</summary>
    public List<int> SkillBonus { get; set; } = new();

    /// <summary>1～3 档的个人波动倍率‰。</summary>
    public List<int> NoisePermille { get; set; } = new();

    /// <summary>副题材的效果比例‰（技能加成、波动收窄都按它打折）。</summary>
    public int SubEffectPermille { get; set; } = 500;

    /// <summary>每周点数：主题材 / 副题材。</summary>
    public int MainPointsPerWeek { get; set; } = 2;

    public int SubPointsPerWeek { get; set; } = 1;

    public bool Enabled => Thresholds.Count >= 2 && SkillBonus.Count >= 3 && NoisePermille.Count >= 3;
}
