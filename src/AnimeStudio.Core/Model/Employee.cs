using System.Collections.Generic;
using Newtonsoft.Json;

namespace AnimeStudio.Core.Model;

/// <summary>
/// 员工（含社长）。朴素可变类：模拟状态本身频繁修改，且序列化最省事。
/// 职种（会什么，长期）决定能进哪些工序的人员池；v0.5 起人员池按团队划分（TeamId），
/// 按工序自动分配（不支持按人固定工序）。
/// </summary>
public sealed class Employee
{
    public int Id { get; set; }

    /// <summary>所属团队 ID（v0.5）。默认开局一号团队；0 = 待命（不参与排班）。
    /// v2 及以前的存档缺此字段，反序列化时取默认值（一号团队），与迁移创建的默认团队对应。</summary>
    public int TeamId { get; set; } = Team.StartingTeamId;

    public string Name { get; set; } = string.Empty;

    /// <summary>职种 ID（jobs.json）。社长用 "president"。</summary>
    public string JobId { get; set; } = string.Empty;

    /// <summary>5 维技能，0～100。</summary>
    public SkillSet Skills { get; set; } = new();

    /// <summary>速度：单位时间产出系数，千分比（1000 = 1.0）。</summary>
    public int Speed { get; set; } = 1000;

    /// <summary>稳定性 0～1000（千分比）：发挥波动；低 = 可能神回也可能崩坏。v0.6 起决定工序质量波动幅度。</summary>
    public int Stability { get; set; } = 500;

    /// <summary>体力 0～1000（千分比）：能扛多久加班。W4 接入。</summary>
    public int Stamina { get; set; } = 1000;

    /// <summary>疲劳 0～maxFatigue（整数，快照无浮点累加状态）。
    /// 正常工时每周 +normalNetFatiguePerWeek、封顶 normalFatigueCap（可长期维持），
    /// 高于封顶时每周 -normalFatigueDeclinePerWeek 逐步回落；
    /// 加班每周 +overtimeNetFatiguePerWeek；空闲每周 -fatigueRecoveryPerIdleWeek。</summary>
    public int Fatigue { get; set; }

    /// <summary>士气 0～100（v0.27 起；之前是 0～1000）。基线 50，每周慢慢回到基线（MoraleSystem）。</summary>
    public int Morale { get; set; } = 50;

    /// <summary>忠诚 0～1000（千分比）。W4 接入。</summary>
    public int Loyalty { get; set; } = 500;

    /// <summary>加班开关（员工级；工序级加班见 GameState.OvertimeProcessIds）。</summary>
    public bool IsOvertime { get; set; }

    /// <summary>剩余休假周数（v0.7 事件 leave）。&gt; 0 时不进任何工序人员池，按空闲恢复疲劳。</summary>
    public int LeaveWeeks { get; set; }

    /// <summary>疲劳 ≥ maxFatigue×90% 的连续周数（v0.7，fatigueStreak 触发用）。</summary>
    public int HighFatigueWeeks { get; set; }

    /// <summary>特质为空时不写进快照（v0.15；旧档与没有特质的员工结构不变）。</summary>
    public bool ShouldSerializeTraits() => Traits.Count > 0;

    public bool ShouldSerializeStyleTags() => StyleTags.Count > 0;

    /// <summary>
    /// 周薪（万日元，v0.9）。入职时按市价（EconomySystem.MarketSalary）确定，之后随事件（涨薪）、转职、每年定期涨薪（v0.27）变化。
    /// 0 = 尚未定薪（旧档 / 直接构造的员工）：第一次发薪时按市价补定。
    /// </summary>
    public int WeeklySalary { get; set; }

    /// <summary>v0.27 年度涨薪攒下的零头（千分之一万；满 1000 = 周薪 +1 万）。</summary>
    [JsonProperty(DefaultValueHandling = DefaultValueHandling.Ignore)]
    public int RaiseCarry { get; set; }

    /// <summary>风格标签（萌系、动作、机甲……），与题材匹配用。有序、去重由加载/创建侧保证。</summary>
    public List<string> StyleTags { get; } = new();

    /// <summary>特质标签（1～2 个：完美主义、快枪手……），效果 W4+ 接入。</summary>
    public List<string> Traits { get; } = new();

    /// <summary>
    /// 天赋上限（v0.24，每维一个，隐藏）：技能永远不超过这一维的上限（v0.24.1 成长用）。
    /// 全 0 = 没设过：入职时按「有技能的维度 = 当前 + 5，其余 45」补（场景员工、旧档）。
    /// </summary>
    public SkillSet Potential { get; set; } = new();

    /// <summary>知名员工（v0.24）：人才市场上技能准确显示、附履历。</summary>
    [JsonProperty(DefaultValueHandling = DefaultValueHandling.Ignore)]
    public bool Famous { get; set; }

    /// <summary>履历（「《某某》作画监督」）。</summary>
    public List<string> Credits { get; } = new();

    public bool ShouldSerializeCredits() => Credits.Count > 0;

    /// <summary>入行年份（v0.24；0 = 不知道，旧档迁移补）。v0.24.1 衰退用。</summary>
    [JsonProperty(DefaultValueHandling = DefaultValueHandling.Ignore)]
    public int CareerStartYear { get; set; }

    // ---- v0.24.1 成长（GrowthSystem），全部隐藏 ----

    /// <summary>每维经验（攒够一档技能 +1）。</summary>
    public SkillSet Experience { get; set; } = new();

    public bool ShouldSerializeExperience() => Experience.Top() > 0;

    /// <summary>上次定薪时的主技能（涨了 raiseGap 以上会要求加薪）。0 = 入职时补。</summary>
    [JsonProperty(DefaultValueHandling = DefaultValueHandling.Ignore)]
    public int SalarySkill { get; set; }

    /// <summary>培养室：从哪个团队来（结业回去）、已经学了几周、入室时的技能（结业报告用）。</summary>
    [JsonProperty(DefaultValueHandling = DefaultValueHandling.Ignore)]
    public int TrainingFrom { get; set; }

    [JsonProperty(DefaultValueHandling = DefaultValueHandling.Ignore)]
    public int TrainingWeeks { get; set; }

    [JsonProperty(DefaultValueHandling = DefaultValueHandling.Ignore)]
    public int TrainingStartSkill { get; set; }

    /// <summary>进修累计周数与抵消衰退的次数。</summary>
    [JsonProperty(DefaultValueHandling = DefaultValueHandling.Ignore)]
    public int RefresherWeeks { get; set; }

    [JsonProperty(DefaultValueHandling = DefaultValueHandling.Ignore)]
    public int DeclineShield { get; set; }

    /// <summary>上次季度成长报告时的主技能（报告「作画 +2」用）、是否已经提示过瓶颈。</summary>
    [JsonProperty(DefaultValueHandling = DefaultValueHandling.Ignore)]
    public int ReportedSkill { get; set; }

    [JsonProperty(DefaultValueHandling = DefaultValueHandling.Ignore)]
    public bool PlateauNoted { get; set; }

    /// <summary>上过几次潜力课（v0.40，每多上一次抬得越少）。</summary>
    [JsonProperty(DefaultValueHandling = DefaultValueHandling.Ignore)]
    public int PotentialClasses { get; set; }
}
