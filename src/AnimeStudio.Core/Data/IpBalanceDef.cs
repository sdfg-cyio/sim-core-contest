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

    /// <summary>原作角色数 [min, max]（v0.38 收进 0～characters.castMax）。</summary>
    public int CharactersMin { get; set; } = 3;

    public int CharactersMax { get; set; } = 4;

    /// <summary>作品名模板：{a} = 主题材的词，{b} = 副题材的词。</summary>
    public List<string> TitleTemplates { get; set; } = new();

    /// <summary>题材 → 作品名用词（题材 ID 不带命名空间也行）。</summary>
    public Dictionary<string, List<string>> TitleWords { get; set; } = new();

    /// <summary>原作角色的姓（v0.38 名字分男 / 女 / 中性三池，在 balance.characters）。</summary>
    public List<string> Surnames { get; set; } = new();

    /// <summary>续作的首话观众（v0.27）：看过前作的人回来多少、没看过的新观众还剩多少。returnCurve 为空 = 旧口径。</summary>
    public SequelAudienceDef Sequel { get; set; } = new();
}

/// <summary>
/// 续作观众（v0.27）：首话观众 = 新观众 + 回流老观众，不再是「整个题材盘子 × 期待」。
///   新观众 = 题材盘子 × 期待（不含前作粉丝那一项）× newcomerBySeason[第几部续作]‰ —— 没看过第一季的人很少直接看第二季。
///   回流 = 前作最终观众 × returnCurve(前作评价)‰ × 期待（同上）—— 前作做得好，老观众才回来。
/// 只改观看人数，不改评分：作品评价、期待落差照旧按作品自己的期待算。
/// </summary>
public sealed class SequelAudienceDef
{
    /// <summary>第 1、2、3… 部续作的新观众比例‰（下标 0 = 第二季；超出取最后一项）。</summary>
    public List<int> NewcomerBySeason { get; set; } = new();

    /// <summary>前作评价 → 前作最终观众里回来看的比例‰。</summary>
    public List<CurvePoint> ReturnCurve { get; set; } = new();

    public bool Enabled => ReturnCurve.Count >= 2 && NewcomerBySeason.Count > 0;

    // ---- v0.27.3 续作落差：只罚「比上一季差」，不罚「是续作」（见 SequelSystem）。全 0 = 不启用。----

    /// <summary>容差（评价分）：比前作低这么多以内不算落差，也算「平稳落地」。</summary>
    public int LetdownTolerance { get; set; }

    /// <summary>整季落差：作品因子作用前的评价每比前作低 1 分（超出容差的部分），作品整体修正 −perPoint‰，最多 −max‰。</summary>
    public int LetdownPerPoint { get; set; }

    public int LetdownMax { get; set; }

    /// <summary>首话落差：第一话质量每比前作正片平均低 1 分（超出容差），下一话观众 −perPoint‰（一次），最多 −max‰。</summary>
    public int PremiereLetdownPerPoint { get; set; }

    public int PremiereLetdownMax { get; set; }

    /// <summary>平稳落地（评价不低于前作 − 容差）：核心粉丝 +steadyCoreFanPermille‰（老粉更铁，BD 周边、下一季回流都更多）。</summary>
    public int SteadyCoreFanPermille { get; set; }

    /// <summary>
    /// v0.29：回流老观众乘本作期待时，期待超出 1000‰ 的部分只算本项‰（老观众本来就是前作的期待和口碑带来的，
    /// 每季再乘满期待会复利滚雪球）。低于 1000‰ 照全额扣（竞品强、跳票照样流失老观众）。1000 = v0.28 口径。
    /// </summary>
    public int ReturnHypePermille { get; set; } = 1000;

    /// <summary>回流老观众用的期待‰。</summary>
    public int ReturnHype(int hype) => hype <= 1000 ? hype : 1000 + (int)((long)(hype - 1000) * ReturnHypePermille / 1000);

    /// <summary>第 sequelIndex 部续作（1 = 第二季）的新观众比例‰。</summary>
    public int Newcomer(int sequelIndex) => NewcomerBySeason.Count == 0
        ? 1000
        : NewcomerBySeason[System.Math.Max(0, System.Math.Min(NewcomerBySeason.Count - 1, sequelIndex - 1))];
}

/// <summary>原作读者档位：Weight 越大越常见；被别家买走前留 Weeks 周。</summary>
public sealed class ReaderBandDef
{
    public long Min { get; set; }

    public long Max { get; set; }

    public int Weight { get; set; }

    public int Weeks { get; set; }
}
