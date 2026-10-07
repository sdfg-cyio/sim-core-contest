using System.Collections.Generic;
using Newtonsoft.Json;

namespace AnimeStudio.Core.Model;

/// <summary>IP 来源（v0.21）。原创 = 自家；其余是外部原作（要买版权）。</summary>
public enum IpSource
{
    Original = 0,
    Manga = 1,
    LightNovel = 2,
    Game = 3,
}

/// <summary>作品形式（v0.21 预留，目前只有 TV）。</summary>
public enum WorkFormat
{
    Tv = 0,
    Ova = 1,
    Film = 2,
}

/// <summary>
/// IP（v0.21）：长期资产。每部作品属于且只属于一个 IP（AnimeWork.IpId），角色也属于 IP（Character.IpId）。
/// 旗下作品、角色不在这里存列表，按 IpId 查（单一事实来源）。
/// 粉丝分两种：Readers = 外部原作的读者（原创为 0）；Fans = 看过我们动画、会回来看续作的人。见 IpSystem。
/// </summary>
public sealed class IpRecord
{
    public int Id { get; set; }

    public string Name { get; set; } = string.Empty;

    public IpSource Source { get; set; }

    /// <summary>主副题材（ElementIds[0] = 主题材）。续作 / 改编锁定为这些。</summary>
    public List<string> ElementIds { get; } = new();

    /// <summary>原作读者（人）。</summary>
    public long Readers { get; set; }

    /// <summary>动画粉丝（人）。</summary>
    public long Fans { get; set; }

    /// <summary>外部 IP：当前是否持有一部作品的改编权（买下后立项一次即用掉）。</summary>
    [JsonProperty(DefaultValueHandling = DefaultValueHandling.Ignore)]
    public bool RightsHeld { get; set; }

    /// <summary>委托方持有（v0.26 承包作品）：我们不能自己立续作，只能等委托方再来找。</summary>
    [JsonProperty(DefaultValueHandling = DefaultValueHandling.Ignore)]
    public bool ClientOwned { get; set; }

    /// <summary>粉丝总数（人，派生）。</summary>
    [JsonIgnore]
    public long TotalFans => Readers + Fans;

    [JsonIgnore]
    public bool IsExternal => Source != IpSource.Original;
}

/// <summary>版权池里的一条原作（v0.21）：买下后变成一个外部 IP（IpRecord + 原作角色）。</summary>
public sealed class RightsOffer
{
    public int Id { get; set; }

    public string Name { get; set; } = string.Empty;

    public IpSource Source { get; set; }

    public List<string> ElementIds { get; } = new();

    public long Readers { get; set; }

    /// <summary>版权费（万，按一部作品）。</summary>
    public int Price { get; set; }

    /// <summary>到这一周还没人买就被别家买走（下架）。</summary>
    public int ExpiresWeek { get; set; }

    /// <summary>原作角色模板（买下时生成角色，锁定原型、定位、戏份）。</summary>
    public List<RightsCharacter> Characters { get; } = new();
}

/// <summary>原作角色模板。</summary>
public sealed class RightsCharacter
{
    public string Name { get; set; } = string.Empty;

    public string ArchetypeId { get; set; } = string.Empty;

    public CharacterPosition Position { get; set; }

    public CastRole Role { get; set; }
}
