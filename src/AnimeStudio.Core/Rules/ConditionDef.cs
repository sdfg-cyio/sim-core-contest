using System.Collections.Generic;

namespace AnimeStudio.Core.Rules;

/// <summary>
/// 可组合条件（v0.11 规则引擎）。JSON 形态：
///   { "all": [ … ] }   全部成立
///   { "any": [ … ] }   任一成立
///   { "not": { … } }   取反
///   { "type": "element", "id": "dinosaur" }   原子条件（见 BuiltInAtoms）
/// 原子条件的参数统一用这几个字段，含义随 type 变化：id / role / tag / field / op / value / where。
/// 评论模板、事件、观众印象都有可选的 conditions 字段（数组 = all）。
/// </summary>
public sealed class ConditionDef
{
    public List<ConditionDef>? All { get; set; }

    public List<ConditionDef>? Any { get; set; }

    public ConditionDef? Not { get; set; }

    public string Type { get; set; } = string.Empty;

    /// <summary>内容 ID（题材、原型、话型卡；加载时补命名空间）或特质 / 标记名。</summary>
    public string Id { get; set; } = string.Empty;

    /// <summary>演员定位：lead / main / support / core（主角 + 主要角色）/ any。</summary>
    public string Role { get; set; } = string.Empty;

    public string Tag { get; set; } = string.Empty;

    /// <summary>compare 用：字段路径，如 episode.quality、work.evaluation、employee.fatigue。</summary>
    public string Field { get; set; } = string.Empty;

    /// <summary>compare 用：&gt;= &gt; &lt;= &lt; == !=。</summary>
    public string Op { get; set; } = string.Empty;

    public int Value { get; set; }

    /// <summary>
    /// v0.43 子条件（数组 = all）：castCount / episodeCount 在每个角色 / 每话上求它，topCp 在头号 CP 对象上求它。
    /// 其他原子不读。null 不写进存档（旧档里的条款没有这个字段）。
    /// </summary>
    [Newtonsoft.Json.JsonProperty(NullValueHandling = Newtonsoft.Json.NullValueHandling.Ignore)]
    public List<ConditionDef>? Where { get; set; }

    /// <summary>v0.44 chronicleCount / incidentCount：work = 当前作品 / studio = 本社（默认）/ all（只 chronicleCount）。空不写进存档。</summary>
    public string Scope { get; set; } = string.Empty;

    public bool ShouldSerializeScope() => Scope.Length > 0;

    /// <summary>v0.44 chronicleCount / incidentCount：只数最近 N 周（含本周）；0 = 整局。0 不写。</summary>
    [Newtonsoft.Json.JsonProperty(DefaultValueHandling = Newtonsoft.Json.DefaultValueHandling.Ignore)]
    public int Weeks { get; set; }

    /// <summary>v0.44 incidentCount：只数选了这个选项的（已处理的）。空不写。</summary>
    public string Choice { get; set; } = string.Empty;

    public bool ShouldSerializeChoice() => Choice.Length > 0;
}
