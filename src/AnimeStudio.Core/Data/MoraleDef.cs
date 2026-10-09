using System.Collections.Generic;

namespace AnimeStudio.Core.Data;

/// <summary>
/// 士气（v0.27，balance.morale）：员工士气 0～Max，平时每周向 Baseline 靠拢 DriftPerWeek 点（高了回落、低了回升），
/// 不再只降不升。作品完结时按评价给负责团队全员一次性加减（Acclaim，取「评价 ≥ minEvaluation」的最后一档）。
/// 事件、特质内耗、解雇的士气变化照旧是一次性的，之后同样慢慢回到基线。
/// </summary>
public sealed class MoraleDef
{
    public int Baseline { get; set; } = 50;

    public int Max { get; set; } = 100;

    /// <summary>每周向基线靠拢的点数（0 = 不回归）。</summary>
    public int DriftPerWeek { get; set; } = 1;

    /// <summary>作品口碑：按评价从低到高排，取满足的最后一档；没有满足的不变。</summary>
    public List<MoraleAcclaimDef> Acclaim { get; set; } = new();
}

/// <summary>
/// 播出判定（v0.27，balance.airing）：本话口碑带来的下一话观众变化（Episode.ViewerChange‰）
/// ≥ viralPermille → 口碑爆；≤ −flamePermille → 炎上。只决定画面要不要弹大卡，不影响数值。
/// </summary>
public sealed class AiringDef
{
    public int ViralPermille { get; set; } = 150;

    public int FlamePermille { get; set; } = 100;
}

public sealed class MoraleAcclaimDef
{
    public int MinEvaluation { get; set; }

    /// <summary>负责团队全员士气变化（可为负：烂作品挨骂也伤士气）。</summary>
    public int Morale { get; set; }
}
