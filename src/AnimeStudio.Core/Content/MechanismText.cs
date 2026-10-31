using AnimeStudio.Core.Data;
using AnimeStudio.Core.Model;
using AnimeStudio.Core.Sim;

namespace AnimeStudio.Core.Content;

/// <summary>机制组技法的文字（v0.37，企划页、消息、单话详情用）。</summary>
public static class MechanismText
{
    public static string ResultName(string result) => result switch
    {
        MechanismResults.Success => "成了",
        MechanismResults.SmallFail => "没太成",
        MechanismResults.BigFail => "砸了",
        MechanismResults.Running => "重复中",
        _ => "",
    };

    /// <summary>技法的机制说明（企划页技法下拉、已选技法一行）。</summary>
    public static string Describe(GameState state, SellingPointDef sp, AnimeWork? work)
    {
        MechanismBalanceDef b = MechanismSystem.Balance(state);
        return sp.Id switch
        {
            MechanismSystem.SoloKeyAnimator => "队里作画最好的原画扛全片：原画都按 Ta 的技能算、波动小，Ta 疲劳 ×2；累倒 / 休假 / 被解雇 → 画风断层、之后崩坏变多",
            MechanismSystem.SponsorPlacement => (work is null ? "立项时拿赞助费（按开播盘子和 IP 评级）" : $"立项时拿赞助费约 {MechanismSystem.SponsorFee(state, work)} 万")
                + $"，每话口碑 {b.SponsorWom}‰（题材对口 {b.SponsorFitWom}‰）",
            MechanismSystem.TracePlagiarism => $"作画工作量 {ScoreText.Pct(b.TraceWorkloadPermille)}、作画 {ScoreText.Pct(b.TracePercentPermille)}；每播一话可能被扒（观众越多、名气越大越容易），被扒就是丑闻",
            MechanismSystem.EdDance => $"每话作画工作量 {ScoreText.Pct(b.EdDanceWorkloadPermille)}（不加正片分），每话热度小涨",
            MechanismSystem.TimeLoop => "手牌多出循环回、破局回：循环越多越有话题，太多变重复疲劳；没放破局回 = 烂尾",
            "core:unreliable-narrator" => "手牌多出揭穿回（只能放后半）：前面角色 / 事件回越多越容易成，成了口碑大涨，砸了觉得被骗",
            "core:foreshadow-payoff" => "手牌多出回收回（只能放后半）：前半事件 / 转折越多越容易成，离得越远完结长尾越多",
            "core:episode3-twist" => "第 3 话固定成反转回：前两话越平静冲击越大，砸了之后每话还掉观众",
            "core:stream-ending" => "最终话固定成意识流终话：前面有高潮回像升华；成败都出梗，影响 BD / 周边和完结长尾",
            "core:op-callback" => "最终话固定成 OP 回收终话：前面燃过、这一话声音好就成；中途没有高潮回 = 尬燃",
            "core:malicious-repeat" => "手牌多出重复回（要 2～4 张连着放，几乎不花工作量）：前面口碑好就封神，否则崩",
            "core:parody" => "手牌多出致敬回：挨着高潮 / 事件回梗多；连着放容易惹版权",
            "core:fourth-wall" => "手牌多出第四面墙回：挨着日常回最好，挨着高潮回破坏沉浸",
            _ => "机制",
        };
    }

    /// <summary>单话详情一行（播出后）：「判定：成了（铺垫 2 张…）」。没有判定 = 空。</summary>
    public static string EpisodeLine(Episode episode) =>
        episode.MechanismResult.Length == 0 ? string.Empty
            : $"判定：{ResultName(episode.MechanismResult)}" + (episode.MechanismNote.Length > 0 ? $"（{episode.MechanismNote}）" : string.Empty);
}
