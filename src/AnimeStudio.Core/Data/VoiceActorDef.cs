using System.Collections.Generic;

namespace AnimeStudio.Core.Data;

/// <summary>
/// 声优（voice_actors.json，v0.16）：外部人才，不是员工。按作品签约、按话付片酬。
/// 这里只放初始值；名气、演技、合作关系等会变的部分在 Model.VoiceActorState（第一次接触时才建立）。
/// </summary>
public sealed class VoiceActorDef
{
    public string Id { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    /// <summary>所属事务所（内容层显示用）。</summary>
    public string Agency { get; set; } = string.Empty;

    public int BirthYear { get; set; }

    /// <summary>初始演技 0～100。</summary>
    public int Acting { get; set; }

    /// <summary>初始名气 0～1000。</summary>
    public int Fame { get; set; }

    /// <summary>性别（v0.38）。和角色性别不符也能签，界面给提示。</summary>
    [Newtonsoft.Json.JsonProperty(DefaultValueHandling = Newtonsoft.Json.DefaultValueHandling.Ignore)]
    public Model.Gender Gender { get; set; }

    /// <summary>擅长的性格（v0.38，1～3 个，带命名空间）。含角色性格时人气 × personalityMatch‰、演技 +personalityMatchActing。</summary>
    public List<string> Personalities { get; set; } = new();

    /// <summary>旧档里新人声优（DebutVoiceActors）的擅长原型：读档时换成性格，不再写出。</summary>
    [Newtonsoft.Json.JsonProperty("Archetypes")]
    private List<string> LegacyArchetypes
    {
        set => Personalities = value.ConvertAll(Model.Character.LegacyPersonality);
    }

    /// <summary>每季最多接几个角色（别家的番和本社的番合计）。</summary>
    public int Slots { get; set; } = 3;
}

/// <summary>声优相关平衡数值（balance.json 的 voice 段，v0.16）。曲线为空时视为恒 1000 / 0。</summary>
public sealed class VoiceBalanceDef
{
    /// <summary>名气 → 要价（万 / 话）。</summary>
    public List<CurvePoint> AskCurve { get; set; } = new();

    /// <summary>报价 / 要价（‰）→ 同意概率修正（‰，减去 500 后使用：曲线 y 必须为正）。</summary>
    public List<CurvePoint> PriceCurve { get; set; } = new();

    public int BaseChance { get; set; } = 500;

    public int PerCollaboration { get; set; } = 60;

    public int MaxCollaborationBonus { get; set; } = 300;

    /// <summary>资深声优（≥ veteranAge 岁）合作加成 × veteranRelationMultiplier‰。</summary>
    public int VeteranAge { get; set; } = 40;

    public int VeteranRelationMultiplier { get; set; } = 2000;

    /// <summary>本季已接 0 / 1 / 2 部及以上时的修正（‰）。</summary>
    public int IdleBonus { get; set; } = 200;

    public int OneBookingBonus { get; set; } = 50;

    public int BusyPenalty { get; set; } = 150;

    /// <summary>角色定位修正：主角 / 配角（主要角色为 0）。</summary>
    public int LeadBonus { get; set; } = 100;

    public int SupportPenalty { get; set; } = 100;

    /// <summary>名气 ≥ fameGapFame 的声优，对还没有一部评价 ≥ fameGapEvaluation 作品的工作室 −fameGapPenalty。</summary>
    public int FameGapFame { get; set; } = 600;

    public int FameGapEvaluation { get; set; } = 60;

    public int FameGapPenalty { get; set; } = 200;

    /// <summary>谈判失败后的冷却周数（某段时间只能谈一次）。</summary>
    public int CooldownWeeks { get; set; } = 8;

    /// <summary>报价 &lt; 要价 × lowballPermille‰ 且被拒：合作关系 −1（得罪了）。</summary>
    public int LowballPermille { get; set; } = 800;

    /// <summary>差一点（掷点只差 counterMargin‰ 以内）时，事务所还价：报价 × counterRaise‰（不低于要价）。</summary>
    public int CounterMargin { get; set; } = 100;

    public int CounterRaise { get; set; } = 1150;

    /// <summary>开播热度：开播那周，每名有声优的演员关注度 += 声优名气 × firstAirBuzz‰。</summary>
    public int FirstAirBuzz { get; set; } = 100;

    /// <summary>演技 → 人气呈现倍率‰（v0.29：35 = 无名声优 = 1000，市场上的声优都 ≥ 1000）。</summary>
    public List<CurvePoint> ActingCurve { get; set; } = new();

    /// <summary>声优擅长性格含角色性格：人气 × personalityMatch‰。</summary>
    public int PersonalityMatch { get; set; } = 1150;

    /// <summary>角色本话关注度增量的 fameShare‰ 转为声优名气。</summary>
    public int FameShare { get; set; } = 300;

    /// <summary>年轻声优（&lt; growthAge 岁）每部作品完结演技 +growthPerRole，封顶 growthCap。</summary>
    public int GrowthAge { get; set; } = 30;

    public int GrowthPerRole { get; set; } = 2;

    public int GrowthCap { get; set; } = 90;

    /// <summary>换声优（角色上一部作品由别的声优配）：开播时角色长期喜爱 −recastAffection‰、当前关注度 −recastAttention‰。</summary>
    public int RecastAffection { get; set; } = 200;

    public int RecastAttention { get; set; } = 300;

    /// <summary>名气低于 hiddenFame 的新人：没有音响部时演技只显示 ±hiddenRange 的区间。</summary>
    public int HiddenFame { get; set; } = 150;

    public int HiddenRange { get; set; } = 15;

    /// <summary>声优流量：每播一话正片，授权费 += 全体签约声优名气之和 × licensePerFame ÷ 1000（万）。大牌开播自带流量。</summary>
    public int LicensePerFame { get; set; }

    /// <summary>声优星级门槛（按演技，升序）。</summary>
    public List<int> StarThresholds { get; set; } = new();

    /// <summary>声优池（v0.29：新人出道、名气回归、引退；一线常忙）。</summary>
    public VoicePoolDef Pool { get; set; } = new();
}
