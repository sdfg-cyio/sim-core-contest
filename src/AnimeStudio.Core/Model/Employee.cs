using System.Collections.Generic;

namespace AnimeStudio.Core.Model;

/// <summary>
/// 员工（含社长）。朴素可变类：模拟状态本身频繁修改，且序列化最省事。
/// 职种（会什么，长期）与职位（在这部作品里担任什么，每项目重排）分开，职位安排存在 Episode/AnimeWork 侧。
/// </summary>
public sealed class Employee
{
    public int Id { get; set; }

    public string Name { get; set; } = string.Empty;

    /// <summary>职种 ID（jobs.json）。社长用 "president"。</summary>
    public string JobId { get; set; } = string.Empty;

    /// <summary>5 维技能，0～100。</summary>
    public SkillSet Skills { get; set; } = new();

    /// <summary>速度：单位时间产出系数，千分比（1000 = 1.0）。</summary>
    public int Speed { get; set; } = 1000;

    /// <summary>稳定性 0～1000（千分比）：发挥波动；低 = 可能神回也可能崩坏。W4 接入。</summary>
    public int Stability { get; set; } = 500;

    /// <summary>体力 0～1000（千分比）：能扛多久加班。W4 接入。</summary>
    public int Stamina { get; set; } = 1000;

    /// <summary>疲劳 0～maxFatigue（整数，快照无浮点累加状态）。
    /// 正常工时每周 +normalNetFatiguePerWeek、封顶 normalFatigueCap（可长期维持），
    /// 高于封顶时每周 -normalFatigueDeclinePerWeek 逐步回落；
    /// 加班每周 +overtimeNetFatiguePerWeek；空闲每周 -fatigueRecoveryPerIdleWeek。</summary>
    public int Fatigue { get; set; }

    /// <summary>士气 0～1000（千分比）。W4 接入。</summary>
    public int Morale { get; set; } = 500;

    /// <summary>忠诚 0～1000（千分比）。W4 接入。</summary>
    public int Loyalty { get; set; } = 500;

    /// <summary>加班开关（员工级；工序级加班见 GameState.OvertimeProcessIds）。</summary>
    public bool IsOvertime { get; set; }

    /// <summary>固定到某道工序（覆盖自动人员池）。空 = 参加人员池按 EDF 自动分配。</summary>
    public string OverrideProcessId { get; set; } = string.Empty;

    /// <summary>风格标签（萌系、动作、机甲……），与题材匹配用。有序、去重由加载/创建侧保证。</summary>
    public List<string> StyleTags { get; } = new();

    /// <summary>特质标签（1～2 个：完美主义、快枪手……），效果 W4+ 接入。</summary>
    public List<string> Traits { get; } = new();
}
