using System.Collections.Generic;

namespace AnimeStudio.Core.Data;

/// <summary>
/// 热度与收入渠道（v0.20，balance.json 的 heat 段）。观众单位：人（界面显示「万人」）。
///
/// 开播前期待（第 1 话播出时定下）：期待‰ = 1000 + 期待因子之和（钳制到 [expectMin, expectMax]）；
///   因子：题材新鲜度（稀有 + / 饱和 −）、声优名气（凸曲线，只有大牌拉得动）、同季竞品（竞品强 → 期待低）。
///   首话观众 = baseViewers × 期待‰ ÷ 1000。
/// 播出中（每话正片播出后，作用到下一话）：
///   变化‰ = 口碑(本话质量) × (前 3 话放大) − 自然流失，钳制到 [stepMin, stepMax]；
///   涨的部分再按 (1 − 当前 ÷ 软上限) 衰减（S 曲线，单部作品不会无限复利）；总集篇只有流失。
/// 收入：
///   授权费（每话）= licenseFeeBase × 质量曲线 × 期待曲线（电视台 / 平台按开播前预期付钱）；
///   配信（每话）= 本话观众 × streamingPerViewer ÷ 10000 ÷ 1000，完结后长尾 = 最终观众 × streamingTailEpisodes 话；
///   完结（BD、商品化）= 核心粉丝 × aftermarketPerFan ÷ 10000 ÷ 1000 + 角色周边；核心粉丝 = 最终观众 × coreFanCurve(评价)‰。
/// 作品评价：期待落差因子（作品整体修正层）——高期待做砸了扣，低期待做好了小加。
/// baseViewers ≤ 0 = 不启用（旧口径，测试 fixture 用）。
/// </summary>
public sealed class HeatBalanceDef
{
    /// <summary>期待 1000‰ 时的首话观众（人）。</summary>
    public int BaseViewers { get; set; }

    public bool Enabled => BaseViewers > 0;

    public int ExpectMin { get; set; } = 400;

    public int ExpectMax { get; set; } = 3000;

    /// <summary>主题材稀有 +N‰ / 饱和 −N‰；副题材减半。</summary>
    public int NoveltyRare { get; set; } = 150;

    public int NoveltySaturated { get; set; } = 100;

    /// <summary>声优名气 → 期待 +‰（凸：低名气 ≈ 0）。按演员定位加权后相加。</summary>
    public List<CurvePoint> VoiceFameCurve { get; set; } = new();

    /// <summary>演员定位权重‰：主角 / 主要 / 配角。</summary>
    public int VoiceLeadWeight { get; set; } = 1000;

    public int VoiceMainWeight { get; set; } = 600;

    public int VoiceSupportWeight { get; set; } = 200;

    /// <summary>同季竞品：竞品强度每 +1‰（基准浮动），期待 −N‰ ÷ 1000。</summary>
    public int RivalExpectScale { get; set; } = 1000;

    /// <summary>口碑曲线：单话质量 0～100 → 观众变化‰（中位附近 0）。</summary>
    public List<CurvePoint> WordOfMouthCurve { get; set; } = new();

    /// <summary>每话自然流失‰。</summary>
    public int Churn { get; set; } = 20;

    /// <summary>前 earlyEpisodes 话口碑 × earlyMultiplier‰（三话定律）。</summary>
    public int EarlyEpisodes { get; set; } = 3;

    public int EarlyMultiplier { get; set; } = 1500;

    /// <summary>神作画那一话口碑再 +N‰。</summary>
    public int GodAnimationBuzz { get; set; } = 60;

    public int StepMin { get; set; } = -250;

    public int StepMax { get; set; } = 300;

    /// <summary>单部作品观众软上限 = baseViewers × N‰。</summary>
    public int SoftCap { get; set; } = 8000;

    /// <summary>评价 → 核心粉丝占最终观众的比例‰。</summary>
    public List<CurvePoint> CoreFanCurve { get; set; } = new();

    /// <summary>期待 → 授权费倍率‰。为空时恒 1000。</summary>
    public List<CurvePoint> LicenseExpectCurve { get; set; } = new();

    /// <summary>配信：每万人观众每话 N‰ 万（÷ 1000）。</summary>
    public int StreamingPerViewer { get; set; }

    /// <summary>完结后配信长尾：按最终观众折算 N 话（随完结收益分期到账）。</summary>
    public int StreamingTailEpisodes { get; set; }

    /// <summary>完结（BD、商品化）：每万核心粉丝 N‰ 万（÷ 1000）。</summary>
    public int AftermarketPerFan { get; set; }

    /// <summary>期待落差：期待 1000‰ 时观众默认的「该有」质量；期待每高 1000‰，该有质量 + expectedQualityPerHype。</summary>
    public int ExpectedQualityBase { get; set; } = 45;

    public int ExpectedQualityPerHype { get; set; } = 20;

    /// <summary>「该有」质量上限（v0.21：大 IP 期待很高，但观众也不会要求 100 分）。</summary>
    public int ExpectedQualityMax { get; set; } = 80;

    /// <summary>实际评价比「该有」低：每点 −N‰；只有期待 &gt; 1000‰ 时才罚（没人期待就没人失望）。</summary>
    public int DisappointPerPoint { get; set; } = 6;

    /// <summary>实际评价比「该有」高：每点 +N‰；只有期待 ≤ 1000‰ 时才奖（黑马）。</summary>
    public int DarkHorsePerPoint { get; set; } = 3;

    /// <summary>期待落差因子上下限（‰）。</summary>
    public int GapMax { get; set; } = 100;

    // ---- v0.27.7 工作室名气（全 0 = 旧口径）----

    /// <summary>工作室每比 1★ 多一星，开播期待 +N‰（hype 层 studio-fame）：名气大，首话来的人多，做砸了掉得也狠。</summary>
    public int StudioFamePerStar { get; set; }

    /// <summary>
    /// 老观众按这家工作室的近作要求：「该有」质量至少 = 近 studioTrackWorks 部自家作品（不含续作本身的标准）平均评价 × studioTrackPermille‰，
    /// 星数 ≥ studioTrackMinStars 才算（小作坊没人盯）；仍不超过 expectedQualityMax。0 = 不启用。
    /// </summary>
    public int StudioTrackWorks { get; set; }

    public int StudioTrackPermille { get; set; }

    public int StudioTrackMinStars { get; set; }
}
