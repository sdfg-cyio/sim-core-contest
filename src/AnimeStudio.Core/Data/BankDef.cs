using System.Collections.Generic;

namespace AnimeStudio.Core.Data;

/// <summary>
/// 银行信用（v0.29，balance.json 的 bank 段；limitPermille 为空 = 不启用，资金为负没有后果，同 v0.28）。
/// 资金不够时自动透支（资金为负 = 欠款）；额度 = 资产 × 星级比例；欠款按周计息；连续超额 bankruptWeeks 周破产。
/// 金额单位万日元，按 2003 年物价的部分运行时乘年代成本。
/// </summary>
public sealed class BankDef
{
    /// <summary>可透支额度 = 资产 × 本项‰，按工作室星级取（下标 = 星数，超出取最后一项）。</summary>
    public List<int> LimitPermille { get; set; } = new();

    /// <summary>年利率‰，按星级取（同上）。每周利息 = 欠款 × 年利率 ÷ 48，有欠款时至少 1 万。</summary>
    public List<int> InterestPermille { get; set; } = new();

    /// <summary>在制作品（未评价）的已投入成本按本项‰计入资产。</summary>
    public int WipPermille { get; set; } = 500;

    /// <summary>每个座位的估值（万，2003 年物价）。部门 / 培养室 / 特殊房间另按建造费计。</summary>
    public int SeatValue { get; set; }

    /// <summary>不管资产多少，额度至少这么多（万，2003 年物价）。</summary>
    public int MinLimit { get; set; }

    /// <summary>
    /// 额度按最近 peakWeeks 周（含本周）资产的最高值算（v0.29）：作品完结那周在制投入移出资产、额度不至于一下塌掉，
    /// 之后几周慢慢回到实际资产。0 = 只看当前资产。
    /// </summary>
    public int PeakWeeks { get; set; }

    /// <summary>连续超额这么多周 → 破产（0 = 不破产，只限制花钱）。</summary>
    public int BankruptWeeks { get; set; }

    public bool Enabled => LimitPermille.Count > 0;
}

/// <summary>
/// 声优池（v0.29，balance.json 的 voice.pool 段；targetSize = 0 = 不启用，声优只有 voice_actors.json 那几个、名气只涨不降）。
/// 每年 refreshMonth 月第 1 周：名气向「演技对应的名气」回归、年轻声优演技自然成长、老人引退、按缺口出新人。
/// 第一次运行（开局 / 读旧档）时先把开局那年已经超龄的初始声优算作引退，再补到 targetSize。全部用本地 Rng（WorldSeed × 年），不消耗三路随机流。
/// </summary>
public sealed class VoicePoolDef
{
    public int TargetSize { get; set; }

    public int RefreshMonth { get; set; } = 4;

    /// <summary>每年至少 / 至多出道几人。</summary>
    public int DebutMin { get; set; } = 2;

    public int DebutMax { get; set; } = 6;

    public int DebutAgeMin { get; set; } = 19;

    public int DebutAgeMax { get; set; } = 25;

    public int DebutActingMin { get; set; } = 40;

    public int DebutActingMax { get; set; } = 62;

    public int DebutFameMin { get; set; } = 10;

    public int DebutFameMax { get; set; } = 120;

    /// <summary>话题新人：概率‰，演技 / 名气上浮。</summary>
    public int BuzzDebutPermille { get; set; }

    public int BuzzActing { get; set; } = 10;

    public int BuzzFame { get; set; } = 250;

    /// <summary>演技 → 长期名气（业界自然地位）。每年名气向它靠拢 driftPermille‰（高于时降，低于时升）。</summary>
    public List<CurvePoint> FameByActing { get; set; } = new();

    public int DriftPermille { get; set; } = 200;

    /// <summary>年轻声优（&lt; voice.growthAge 岁）每年演技自然 +本项（封顶 voice.growthCap）。</summary>
    public int YearlyGrowth { get; set; } = 1;

    /// <summary>
    /// ≥ retireAge 岁每年引退概率‰；≥ fadeAge 岁还没红起来（名气 &lt; fadeFame）的每年转幕后概率‰（新人里大多数熬不出头）；≥ hardRetireAge 一定引退。
    /// </summary>
    public int RetireAge { get; set; } = 55;

    public int RetirePermille { get; set; } = 250;

    public int FadeAge { get; set; } = 40;

    public int FadeFame { get; set; } = 150;

    public int FadePermille { get; set; } = 200;

    public int HardRetireAge { get; set; } = 68;

    /// <summary>名气 ≥ 本项的声优（一线）别家多占的档期‰：booked = slots × (roll + 名气 + 本项) ÷ 1600。</summary>
    public int TopBusyBonus { get; set; }

    public int TopFame { get; set; } = 600;

    /// <summary>一线谈判额外罚分‰（越红越难按标准价请到）。</summary>
    public int TopNegotiationPenalty { get; set; }

    /// <summary>一线的还价窗口‰（替代 voice.counterMargin：一线更常回「要加钱」）。</summary>
    public int TopCounterMargin { get; set; }

    /// <summary>新声优的事务所（随机挑；为空时用初始声优里出现过的）。</summary>
    public List<string> Agencies { get; set; } = new();

    /// <summary>新声优的姓 / 名（为空时用 talent.familyNames / givenNames）。</summary>
    public List<string> FamilyNames { get; set; } = new();

    public List<string> GivenNames { get; set; } = new();
}
