using System.Collections.Generic;

namespace AnimeStudio.Core.Data;

/// <summary>
/// IP 与版权池（v0.21，balance.json 的 ip 段）。见 IpSystem。fanTurnout ≤ 0 = 不启用（旧口径）。
/// </summary>
public sealed class IpBalanceDef
{
    /// <summary>评级门槛（粉丝总数，人，升序）：≥ 第 i 项 → 第 i + 1 档（E D C B A S，低于第一项为 E）。</summary>
    public List<long> RatingThresholds { get; set; } = new();

    /// <summary>开播前期待：动画粉丝每人带来 fanTurnout‰ 个首话观众；原作读者 readerTurnout‰。</summary>
    public int FanTurnout { get; set; }

    public int ReaderTurnout { get; set; }

    public bool Enabled => FanTurnout > 0;

    /// <summary>评价后动画粉丝：老粉留下 fanCarry‰，再并入本作核心粉丝。</summary>
    public int FanCarry { get; set; } = 500;

    /// <summary>动画化带动原作：原作读者 += 最终观众 × adaptationBoost‰（只对外部 IP）。</summary>
    public int AdaptationBoost { get; set; } = 50;

    /// <summary>每周衰减‰（这个 IP 有作品在制作 / 播出时不衰减）。</summary>
    public int FanDecay { get; set; } = 4;

    public int ReaderDecay { get; set; } = 1;

    /// <summary>版权费 = rightsBase[来源] + 粉丝总数 ÷ 1 万 × rightsPerTenThousand（万）。</summary>
    public Dictionary<string, int> RightsBase { get; set; } = new();

    public int RightsPerTenThousand { get; set; } = 10;

    /// <summary>每季刷新几部原作。</summary>
    public int RightsPerSeason { get; set; } = 5;

    /// <summary>原作读者档位（人，生成时在 [min, max] 里均匀取）与权重。</summary>
    public List<ReaderBandDef> ReaderBands { get; set; } = new();

    /// <summary>原作角色数 [min, max]。</summary>
    public int CharactersMin { get; set; } = 3;

    public int CharactersMax { get; set; } = 4;

    /// <summary>作品名模板：{a} = 主题材的词，{b} = 副题材的词。</summary>
    public List<string> TitleTemplates { get; set; } = new();

    /// <summary>题材 → 作品名用词（题材 ID 不带命名空间也行）。</summary>
    public Dictionary<string, List<string>> TitleWords { get; set; } = new();

    /// <summary>原作角色姓名表。</summary>
    public List<string> Surnames { get; set; } = new();

    public List<string> GivenNames { get; set; } = new();
}

/// <summary>原作读者档位：Weight 越大越常见；被别家买走前留 Weeks 周。</summary>
public sealed class ReaderBandDef
{
    public long Min { get; set; }

    public long Max { get; set; }

    public int Weight { get; set; }

    public int Weeks { get; set; }
}
