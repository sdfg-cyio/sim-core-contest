using System.Collections.Generic;
using Newtonsoft.Json;

namespace AnimeStudio.Core.Model;

/// <summary>
/// 叙事定位（v0.38 取代 v0.8 的主角 / 主要 / 配角三档和 v0.18 的 CharacterPosition）。本作字段，同一角色在外传里可以换。
/// 数值顺序保留旧三档（Lead = 0、旧 Main = 1 → 伙伴、Support = 2），旧档按数字读进来不用迁移。
/// 定位不进作品评分，只通过分量（曝光、人气增长、开播期待）、性格 × 定位适配、CP 定位档起作用。
/// </summary>
public enum CastRole
{
    /// <summary>主角（正好 1 名）。</summary>
    Lead = 0,

    /// <summary>伙伴。</summary>
    Companion = 1,

    /// <summary>配角。</summary>
    Support = 2,

    /// <summary>搭档（最多 1 名，和主角绑定）。</summary>
    Partner = 3,

    /// <summary>对手。</summary>
    Rival = 4,

    /// <summary>反派。</summary>
    Villain = 5,

    /// <summary>导师。</summary>
    Mentor = 6,

    /// <summary>吉祥物。</summary>
    Mascot = 7,
}

/// <summary>定位的分量档（沿用 v0.8 三档的曝光、声优期待权重）。</summary>
public enum CastWeight
{
    Lead,
    Main,
    Support,
}

/// <summary>叙事定位的 id、显示名、分量档（数据表 character_fit.json、规则条件 role 用 id）。</summary>
public static class CastRoles
{
    /// <summary>界面顺序。</summary>
    public static readonly CastRole[] All =
    {
        CastRole.Lead, CastRole.Partner, CastRole.Companion, CastRole.Rival, CastRole.Villain, CastRole.Mentor, CastRole.Mascot, CastRole.Support,
    };

    public static string Id(CastRole role) => role switch
    {
        CastRole.Lead => "lead",
        CastRole.Partner => "partner",
        CastRole.Companion => "companion",
        CastRole.Rival => "rival",
        CastRole.Villain => "villain",
        CastRole.Mentor => "mentor",
        CastRole.Mascot => "mascot",
        _ => "support",
    };

    public static string Name(CastRole role) => role switch
    {
        CastRole.Lead => "主角",
        CastRole.Partner => "搭档",
        CastRole.Companion => "伙伴",
        CastRole.Rival => "对手",
        CastRole.Villain => "反派",
        CastRole.Mentor => "导师",
        CastRole.Mascot => "吉祥物",
        _ => "配角",
    };

    /// <summary>id → 定位；认不出返回 null。</summary>
    public static CastRole? Parse(string id)
    {
        foreach (CastRole role in All)
        {
            if (Id(role) == id)
            {
                return role;
            }
        }

        return null;
    }

    /// <summary>分量：主角 Lead；搭档、伙伴、对手、反派 Main；导师、吉祥物、配角 Support（设计稿 §四）。</summary>
    public static CastWeight Weight(CastRole role) => role switch
    {
        CastRole.Lead => CastWeight.Lead,
        CastRole.Partner or CastRole.Companion or CastRole.Rival or CastRole.Villain => CastWeight.Main,
        _ => CastWeight.Support,
    };

    /// <summary>核心演员（分量 Lead / Main）：与主角一起受「没有角色回」软规则约束，默认轮到角色回。</summary>
    public static bool IsCore(CastRole role) => Weight(role) != CastWeight.Support;
}

/// <summary>角色性别（v0.38，从旧 CharacterPosition 里拆出来）。None / Unknown 在 CP 里是通配。</summary>
public enum Gender
{
    Female = 0,
    Male = 1,

    /// <summary>无（机器人、吉祥物式的角色）。</summary>
    None = 2,

    /// <summary>不明。</summary>
    Unknown = 3,
}

/// <summary>
/// 人物设定（v0.38，设计稿 §二 A 层）：性别、种族、性格、设定萌点、外貌、生日。播出过就锁定。
/// 角色本体、立项时的 CastSpec、原作角色模板共用这一份。标签 id 都带命名空间（character_tags.json）。
/// </summary>
public sealed class CharacterDesign
{
    [JsonProperty(DefaultValueHandling = DefaultValueHandling.Ignore)]
    public Gender Gender { get; set; }

    /// <summary>种族（kind = race）。</summary>
    public string RaceId { get; set; } = "core:human";

    /// <summary>性格（kind = personality，正好 1 个）。</summary>
    public string PersonalityId { get; set; } = string.Empty;

    /// <summary>设定萌点（kind = trait，0～2 个）。</summary>
    public List<string> TraitIds { get; set; } = new();

    /// <summary>
    /// 捏人部件（每个部件槽最多 1 个）。v0.38 美术部件还没出，暂时直接存外貌萌点 id（kind = look）；
    /// 部件出了以后改存部件 id，由部件表读出萌点，机制不变。
    /// </summary>
    public List<string> LookIds { get; set; } = new();

    /// <summary>生日 MMDD（0 = 没设）。只是可以选的日期，没有机制。</summary>
    [JsonProperty(DefaultValueHandling = DefaultValueHandling.Ignore)]
    public int Birthday { get; set; }

    public CharacterDesign Clone() => new()
    {
        Gender = Gender,
        RaceId = RaceId,
        PersonalityId = PersonalityId,
        TraitIds = new List<string>(TraitIds),
        LookIds = new List<string>(LookIds),
        Birthday = Birthday,
    };
}

/// <summary>
/// 角色（v0.8）：长期资产，跨作品保留（续作继承），所以存在 GameState.Characters 而不是作品里。
/// 人气 = 当前关注度（每周衰减）+ 长期喜爱（累积，不衰减）。
/// 人气来源 = 适配度 × 市场系数（v0.38，CharacterFitSystem）× 表现机会（话型卡曝光）× 呈现质量，见 PopularitySystem。
/// </summary>
public sealed class Character
{
    /// <summary>全局唯一 Id，从 1 起（= 现有最大值 + 1）。</summary>
    public int Id { get; set; }

    public string Name { get; set; } = string.Empty;

    /// <summary>人物设定（v0.38）。</summary>
    public CharacterDesign Design { get; set; } = new();

    /// <summary>旧档（v0.37 及以前）的原型：读档时换成性格（LegacyPersonality），不再写出。</summary>
    [JsonProperty("ArchetypeId")]
    private string LegacyArchetypeId
    {
        set => Design.PersonalityId = LegacyPersonality(value);
    }

    /// <summary>旧档的定位（v0.18 CharacterPosition：1/3 男、2/4 女、5 吉祥物、6 反派）：读档时换成性别，不再写出。</summary>
    [JsonProperty("Position")]
    private int LegacyPosition
    {
        set => Design.Gender = LegacyGender(value, Design.Gender);
    }

    public static Gender LegacyGender(int position, Gender current) =>
        position switch { 1 or 3 => Gender.Male, 2 or 4 => Gender.Female, 5 or 6 => Gender.Unknown, _ => current };

    /// <summary>v0.8 原型 → v0.38 性格（设计稿 §四：天然呆 / 三无 / 傲娇 / 元气保留，可靠前辈 → 包容；吉祥物、劲敌不再是性格，按最近的取）。</summary>
    public static string LegacyPersonality(string archetypeId) => archetypeId switch
    {
        "core:senpai" => "core:tolerant",
        "core:mascot" => "core:airhead",
        "core:rival" => "core:domineering",
        _ => archetypeId,
    };

    /// <summary>派生标签（v0.38：性格、种族、设定萌点、外貌萌点，不进快照；旧档的 Tags 字段读档时忽略）。</summary>
    [JsonIgnore]
    public List<string> Tags => Sim.CharacterFitSystem.TagsOf(Design);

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

    /// <summary>v0.41 角色歌对周边的那一半（工程包效果 merchRecord）：底本作品演员表里有这个角色时，唱片线吸引力 +N‰。0 不写。</summary>
    [JsonProperty(DefaultValueHandling = DefaultValueHandling.Ignore)]
    public int RecordBonus { get; set; }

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
