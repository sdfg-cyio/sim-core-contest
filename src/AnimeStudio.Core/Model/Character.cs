using System.Collections.Generic;
using Newtonsoft.Json;

namespace AnimeStudio.Core.Model;

/// <summary>演员定位（机制状态，决定非主角色话里的曝光）。</summary>
public enum CastRole
{
    /// <summary>主角。</summary>
    Lead,

    /// <summary>主要角色（核心角色，与主角一起受「没有角色回」软规则约束）。</summary>
    Main,

    /// <summary>配角。</summary>
    Support,
}

/// <summary>
/// 角色定位（v0.18，展示用：性别 + 戏份的直观说法）。立项时由定位推出默认戏份（CastRole），玩家可以覆盖。
/// Unspecified = v0.18 之前的角色（不写进快照）。
/// </summary>
public enum CharacterPosition
{
    Unspecified,
    MaleLead,
    FemaleLead,
    MaleSupport,
    FemaleSupport,
    Mascot,
    Villain,
}

/// <summary>
/// 角色（v0.8）：长期资产，跨作品保留（续作继承），所以存在 GameState.Characters 而不是作品里。
/// 人气 = 当前关注度（每周衰减）+ 长期喜爱（累积，不衰减）。
/// 人气来源 = 设定（原型魅力）× 表现机会（话型卡曝光）× 呈现质量（单话总质量），见 PopularitySystem。
/// </summary>
public sealed class Character
{
    /// <summary>全局唯一 Id，从 1 起（= 现有最大值 + 1）。</summary>
    public int Id { get; set; }

    public string Name { get; set; } = string.Empty;

    /// <summary>角色原型 ID（archetypes.json，带命名空间）。</summary>
    public string ArchetypeId { get; set; } = string.Empty;

    /// <summary>角色定位（v0.18）。Unspecified 不写进快照。</summary>
    [JsonProperty(DefaultValueHandling = DefaultValueHandling.Ignore)]
    public CharacterPosition Position { get; set; }

    /// <summary>角色标签（内容层：只定义能被怎么表现，不直接产出人气）。</summary>
    public List<string> Tags { get; set; } = new();

    /// <summary>当前关注度（点），每周按 attentionDecay 衰减。</summary>
    public int Attention { get; set; }

    /// <summary>长期喜爱基础（点），只增不衰减（事件效果可以扣）。</summary>
    public int Affection { get; set; }

    /// <summary>作为主角色（角色回 / 关系回）播出的话数。</summary>
    public int FeaturedEpisodes { get; set; }

    /// <summary>上一次给这个角色配音的声优（v0.16）：续作换人时粉丝反弹。null 不写进快照。</summary>
    [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
    public string? LastVoiceActorId { get; set; }

    /// <summary>所属 IP（v0.21）。0 = 还没归入（旧档迁移、测试直接建的角色）。</summary>
    [JsonProperty(DefaultValueHandling = DefaultValueHandling.Ignore)]
    public int IpId { get; set; }

    /// <summary>外部原作的原作角色（v0.21，改编时锁定，不能删、不能改戏份）。false 不写进快照。</summary>
    [JsonProperty(DefaultValueHandling = DefaultValueHandling.Ignore)]
    public bool FromSource { get; set; }

    /// <summary>人气 = Attention + Affection（派生值，不进快照）。</summary>
    [JsonIgnore]
    public int Popularity => Attention + Affection;
}

/// <summary>作品的一名演员：角色在这部作品里的定位（同一角色在外传里可以换定位）。</summary>
public sealed class CastMember
{
    public int CharacterId { get; set; }

    public CastRole Role { get; set; }

    /// <summary>为这名角色配音的声优（v0.16）。null = 没签声优（配音走外包默认质量，不付片酬）。不写进快照时为 null。</summary>
    [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
    public string? VoiceActorId { get; set; }

    /// <summary>签约片酬（万 / 话，签约时锁定）。0 不写进快照。</summary>
    [JsonProperty(DefaultValueHandling = DefaultValueHandling.Ignore)]
    public int ContractFee { get; set; }
}

/// <summary>两个角色之间的关系热度（CP 热度的前身）。A &lt; B，全局唯一。</summary>
public sealed class Relationship
{
    public int CharacterA { get; set; }

    public int CharacterB { get; set; }

    public int Heat { get; set; }
}

/// <summary>
/// 一条观众印象或期待（v0.8）：由 audience_notes.json 的规则在作品完结时生成。
/// 只存事实（规则 ID、角色、话、数值），文本在展示时由 AudienceSystem.Render 套模板生成。
/// </summary>
public sealed class AudienceNote
{
    /// <summary>audience_notes.json 中的规则 ID。</summary>
    public string NoteId { get; set; } = string.Empty;

    /// <summary>涉及的角色（无则 0）。</summary>
    public int CharacterId { get; set; }

    /// <summary>第二个角色（关系类，无则 0）。</summary>
    public int OtherCharacterId { get; set; }

    /// <summary>涉及的话（EpisodeId，无则 0）。</summary>
    public int EpisodeId { get; set; }

    /// <summary>触发时的数值（均值、差值、人气等）。</summary>
    public int Value { get; set; }
}
