using System;
using System.Collections.Generic;
using System.Linq;
using AnimeStudio.Core.Common;
using AnimeStudio.Core.Model;
using AnimeStudio.Core.Sim;

namespace AnimeStudio.Core.Content;

/// <summary>消息等级（v0.17）：UI 用来着色、决定是否自动暂停。</summary>
public enum MessageLevel
{
    /// <summary>流水细节（工序开工 / 完工），默认折叠。</summary>
    Detail,

    /// <summary>普通消息。</summary>
    Info,

    /// <summary>好消息（神作画、谈判成功、外单完成）。</summary>
    Good,

    /// <summary>警告（临近交片、堵塞、资金为负）。</summary>
    Warning,

    /// <summary>需要玩家处理（事件、落下三选一）：「播到有事」在这里停。</summary>
    Alert,
}

/// <summary>一条消息：等级 + 文本。</summary>
public readonly struct MessageLine
{
    public MessageLine(MessageLevel level, string text)
    {
        Level = level;
        Text = text;
    }

    public MessageLevel Level { get; }

    public string Text { get; }
}

/// <summary>
/// 事件 → 中文消息（v0.17）。Console 与 Unity 消息栏共用。纯显示，不读写随机流。
/// 不认识的事件返回 null（新事件忘了加文本时不会崩，只是不显示）。
/// </summary>
public static class EventText
{
    public static string Pct(int permille) => $"{permille / 10}%";

    /// <summary>
    /// v0.29 银行一行（顶栏 / 报表）：没开银行返回空串。
    /// 例：「银行 2★ · 额度 1,600万（资产 3,200万 × 50%）· 欠款 300万 · 年利率 6.5%」；超额时加「超额第 3 周，再 9 周破产」。
    /// </summary>
    public static string Bank(GameState state)
    {
        if (!BankSystem.Enabled(state))
        {
            return string.Empty;
        }

        long limit = BankSystem.Limit(state);
        string text = $"银行 {StudioRatingSystem.Stars(state)}★ · 额度 {limit:N0}万（资产 {BankSystem.Assets(state):N0}万 × {Pct(BankSystem.LimitPermille(state))}）" +
            $" · 欠款 {BankSystem.Debt(state):N0}万 · 年利率 {BankSystem.InterestPermille(state) / 10}.{BankSystem.InterestPermille(state) % 10}%";
        if (state.Bankrupt)
        {
            return text + " · 已破产";
        }

        int weeks = state.Data.Balance.Bank.BankruptWeeks;
        return BankSystem.OverLimit(state)
            ? text + $" · 超额第 {state.OverLimitWeeks} 周" + (weeks > 0 ? $"，再 {Math.Max(0, weeks - state.OverLimitWeeks)} 周破产" : string.Empty)
            : text;
    }

    public static MessageLine? Describe(GameState state, GameEvent e)
    {
        switch (e)
        {
            case WeekPassedEvent:
                return null;
            case ProcessStartedEvent started:
                return Line(MessageLevel.Detail, $"[{started.ProcessName}] 开工（第{started.EpisodeNo}话）");
            case ProcessCompletedEvent completed:
                return Line(MessageLevel.Detail, $"[{completed.ProcessName}] 完工（第{completed.EpisodeNo}话）");
            case ProcessWaitingEvent waiting:
                return Line(MessageLevel.Detail, $"[{waiting.ProcessName}] 等待上游（第{waiting.EpisodeNo}话）");
            case ProcessBlockedEvent blocked:
                return Line(MessageLevel.Warning, $"[{blocked.ProcessName}] 堵塞：{ReasonName(blocked.Reason)}（第{blocked.EpisodeNo}话）");
            case EpisodeCompletedEvent done:
                return Line(MessageLevel.Info, $"《{done.WorkTitle}》第{done.EpisodeNo}话全部完成");
            case DeadlineApproachingEvent approaching:
                return Line(MessageLevel.Warning, $"第{approaching.EpisodeNo}话临近交片（W{approaching.DeadlineWeek}，完成度 {Pct(approaching.Completion)}）");
            case EpisodeForcedDeliveryEvent forced:
                return Line(MessageLevel.Warning, $"第{forced.EpisodeNo}话强行交片（完成度 {Pct(forced.Completion)}）" + forced.ShortfallNote());
            case EpisodeAiredEvent aired:
                return Line(MessageLevel.Info, $"【播出】《{aired.WorkTitle}》第{aired.EpisodeNo}话播出" +
                    (aired.Forced ? "（强行交片）" : aired.Unfinished ? "（未完成版）" : string.Empty));
            case EpisodeQualitySettledEvent quality:
                return Line(quality.Breakdown ? MessageLevel.Warning : quality.GodAnimation ? MessageLevel.Good : MessageLevel.Info,
                    $"第{quality.EpisodeNo}话质量 {quality.OverallQuality}（剧/演/画/景/音 {string.Join("/", quality.Quality)}）" +
                    (quality.Breakdown ? " 作画崩坏" : quality.GodAnimation ? " ★神作画" : string.Empty) + (quality.GodSong ? " ♪神曲" : string.Empty));
            case SpecialBroadcastEvent special:
                return Line(MessageLevel.Info, $"【播出】特番播出（《{special.WorkTitle}》延期空出的档期）");
            case WorkEvaluatedEvent evaluated:
                return Line(MessageLevel.Good, $"【完结】《{evaluated.WorkTitle}》完结：综合评价 {Grade(evaluated.Evaluation)}（{evaluated.Evaluation}）");
            case IncidentTriggeredEvent triggered:
                return Line(MessageLevel.Alert, $"【事件】{triggered.IncidentName}：{triggered.Reason}");
            case IncidentResolvedEvent resolved:
                return Line(MessageLevel.Info, $"事件处理为「{resolved.ChoiceName}」" + (resolved.AutoResolved ? "（未处理，按默认）" : string.Empty));
            case PopularityChangedEvent popularity:
                PopularityEntry? top = popularity.Entries.FirstOrDefault();
                return top is null ? null : Line(MessageLevel.Detail, $"人气第一：{top.Name} {top.Popularity}（+{top.Gain}）");
            case EpisodeCardSwappedEvent swapped:
                return Line(MessageLevel.Info, $"【换卡】第{swapped.EpisodeNo}话换卡：{TypeName(state, swapped.OldTypeId)} → {TypeName(state, swapped.NewTypeId)}");
            case AudienceReactionEvent reaction:
                return Line(MessageLevel.Info, $"观众印象：{string.Join("；", reaction.Impressions.Select(n => AudienceSystem.Render(state, n)))}");
            case EpisodeIncomeEvent income:
                return Line(MessageLevel.Detail, (income.CommissionFee > 0 ? $"第{income.EpisodeNo}话制作费 +{income.CommissionFee}万" : $"第{income.EpisodeNo}话授权费 +{income.LicenseFee}万") +
                    (income.OutsourceCost > 0 ? $"（配音外包 −{income.OutsourceCost}万）" : string.Empty));
            case WeeklyFinanceEvent:
                return null; // 顶栏直接显示资金，不刷屏
            case BankInterestEvent interest: // v0.29
                return Line(MessageLevel.Detail, $"【银行】利息 −{interest.Interest}万（欠款 {interest.Debt}万 / 额度 {interest.Limit}万）");
            case OverLimitEvent over:
                return Line(MessageLevel.Alert, over.WeeksLeft > 0
                    ? $"【银行】欠款 {over.Debt}万超出额度 {over.Limit}万：不能立项、招人、下单；再超 {over.WeeksLeft} 周就破产"
                    : $"【银行】欠款 {over.Debt}万超出额度 {over.Limit}万：不能立项、招人、下单");
            case BankruptEvent bankrupt:
                return Line(MessageLevel.Alert, $"【破产】欠款 {bankrupt.Debt}万，连续超出银行额度 {bankrupt.Limit}万。工作室倒闭了，游戏结束");
            case FundsNegativeEvent negative:
                return Line(MessageLevel.Warning, state.BankEnabled
                    ? $"【资金】资金跌破 0（{negative.Funds}万），开始向银行透支（额度 {BankSystem.Limit(state)}万）"
                    : $"【资金】资金跌破 0（{negative.Funds}万）");
            case VoiceNegotiationEvent voice:
                return Line(voice.Success ? MessageLevel.Good : MessageLevel.Info, voice.Success
                    ? $"【声优】{voice.VoiceActorName} 接下了角色（{voice.Fee}万/话）"
                    : $"【声优】{voice.VoiceActorName} 婉拒了" + (voice.CounterFee > 0 ? $"，事务所还价 {voice.CounterFee}万/话（本周有效）" : string.Empty));
            case VoiceRecastEvent recast:
                return Line(MessageLevel.Warning, $"【声优】{recast.CharacterName} 换了声优，粉丝不满（人气 −{recast.Loss}）");
            case SigningFeeEvent signing:
                return Line(MessageLevel.Info, $"签约金：{signing.EmployeeName} −{signing.Fee}万");
            case ExternalOfferEvent offer:
                return Line(MessageLevel.Info, $"【外单】{offer.DepartmentName} 收到外单「{offer.PackageName}」{offer.Payout}万 / {offer.Weeks}周" +
                    (offer.BusySeason ? "（旺季）" : string.Empty));
            case ExternalContractCompletedEvent contract:
                return contract.Rejected
                    ? Line(MessageLevel.Warning, $"{contract.DepartmentName} 的外单「{contract.PackageName}」做砸了，被拒收（这种外单一段时间不会再来）")
                    : Line(MessageLevel.Good, $"{contract.DepartmentName} 交付外单「{contract.PackageName}」+{contract.Paid}万");
            case PackageStartedEvent package:
                return Line(MessageLevel.Info, $"{package.DepartmentName} 开始「{package.PackageName}」（{package.Cost}万，{package.Weeks}周）");
            case PackageCompletedEvent package:
                return Line(MessageLevel.Good, $"{package.DepartmentName} 完成「{package.PackageName}」" + (package.WorkTitle.Length > 0 ? $"（《{package.WorkTitle}》）" : string.Empty));
            case PackageReminderEvent reminder: // v0.39 防漏单
                return Line(MessageLevel.Warning, $"【部门】《{reminder.WorkTitle}》{reminder.WeeksToAir} 周后开播，还没下过任何工程包（精修、重点话、插入曲……）");
            case PackageStoppedEvent stopped:
                return Line(MessageLevel.Info, $"【部门】「{stopped.PackageName}」停了：{stopped.Reason}");
            // v0.24 人才市场
            case TalentRefreshedEvent talent:
                return Line(MessageLevel.Info, talent.Spring ? $"【人才市场】新卒季：{talent.Count} 人在找工作" : $"【人才市场】这一季有 {talent.Count} 人在找工作");
            case EmployeeHiredEvent hired:
                return Line(MessageLevel.Good, $"{hired.Name} 入职（{hired.Salary}万/周）");
            case EmployeeFiredEvent fired:
                return Line(MessageLevel.Warning, $"解雇了 {fired.Name}（遣散费 {fired.Severance}万），同组士气下降");
            // v0.24.1 成长
            case ResearchStartedEvent rs:
                return Line(MessageLevel.Info, $"【研究】开始研究「{rs.Name}」，付 {rs.Cost} 万日元");
            case ResearchCompletedEvent rc:
                return Line(MessageLevel.Good, rc.Pioneer ? $"【研究】「{rc.Name}」研究完成：业界还没人做过，我们是先驱" : $"【研究】「{rc.Name}」研究完成");
            // v0.37 机制组技法
            case MechanismEvent m:
                return m.Kind switch
                {
                    MechanismEvent.Judged => Line(m.Result == MechanismResults.Success ? MessageLevel.Good : MessageLevel.Warning,
                        $"《{m.WorkTitle}》第 {m.EpisodeNo} 话「{m.Name}」{MechanismText.ResultName(m.Result)}" + (m.Note.Length > 0 ? $"（{m.Note}）" : string.Empty)),
                    MechanismEvent.StyleBreak => Line(MessageLevel.Warning, $"《{m.WorkTitle}》一人原画的 {m.Name} {m.Note}，剩下的话由别人接手：画风要断层了"),
                    MechanismEvent.SoloStyle => Line(MessageLevel.Good, $"《{m.WorkTitle}》一人原画扛完全片，{m.Name} 出名了"),
                    MechanismEvent.Exposed => Line(MessageLevel.Alert, $"《{m.WorkTitle}》第 {m.EpisodeNo} 话播出后，作画被扒出是描别家的：外单信誉、评级进度、口碑一起受损"),
                    MechanismEvent.Sponsor => Line(MessageLevel.Good, $"《{m.WorkTitle}》拉到赞助商植入，赞助费 +{m.Amount}万"),
                    _ => null,
                };
            case TrainingFinishedEvent trained:
                return Line(MessageLevel.Good, trained.Course switch
                {
                    Sim.GrowthSystem.Refresher => $"【培训】{trained.Name} 进修结业",
                    Sim.CoverageSystem.PotentialCourse => $"【培训】{trained.Name} 潜力课结业：感觉还能再往上走一截", // v0.40：上限隐藏，不报数
                    _ => $"【培训】{trained.Name} 结业：{Sim.TalentSystem.DimensionName(trained.Course)} {trained.Before} → {trained.After}",
                } + (trained.Unassigned ? "（原团队满了，先待命）" : ""));
            case HeadhuntFoundEvent found:
                return Line(MessageLevel.Good, $"【猎头】找到了一名{Sim.TalentSystem.TierName(state, found.TierId)}{state.Data.GetJob(found.JobId)?.Name}：{found.Name}，只给我们留 {found.Weeks} 周，去人才市场看看");
            case QualityRepairEvent repair:
                return Line(MessageLevel.Good, $"【质量部】《{repair.WorkTitle}》修掉 {repair.Repaired} 处崩坏");
            // v0.41 周边（占位文本）
            case MerchLineOpenedEvent opened:
                return Line(MessageLevel.Info, $"【周边】「{opened.IpName}」开了一条线：{opened.LineName}，{opened.Quantity} 件、每件 {opened.Price} 日元，花了 {opened.Cost}万");
            case MerchSalesEvent sales:
                return Line(MessageLevel.Info, $"【周边】本周卖出 {sales.Units} 件，收入 {sales.Revenue}万");
            case MerchSoldOutEvent soldOut:
                return Line(MessageLevel.Good, $"【周边】「{soldOut.IpName}」{soldOut.LineName} 卖断货了" + (soldOut.Locked ? "（还在锁定期，补不了货）" : "，可以追加"));
            case MerchLineClosedEvent closed:
                return Line(closed.Profit >= 0 ? MessageLevel.Info : MessageLevel.Warning,
                    $"【周边】「{closed.IpName}」{closed.LineName} 关线" + (closed.Unsold > 0 ? $"，{closed.Unsold} 件没卖掉" : "") + $"，累计利润 {closed.Profit}万");
            case CollabOffersEvent offers:
                return Line(MessageLevel.Info, $"【版权合作】这一季来了 {offers.Count} 份合作邀约（周边页查看）");
            case CollabSignedEvent signed:
                return Line(signed.FansLost > 0 ? MessageLevel.Warning : MessageLevel.Info,
                    $"【版权合作】「{signed.IpName}」和{signed.Partner}签了{signed.KindName}，授权金 {signed.Fee}万到账" + (signed.FansLost > 0 ? $"；合作签太多，掉了 {signed.FansLost} 名粉丝" : ""));
            case CollabShareEvent share:
                return Line(MessageLevel.Info, $"【版权合作】{share.Deals} 份合约分成到账 {share.Revenue}万" + (share.FansGained > 0 ? $"；圣地巡礼带来 {share.FansGained} 名新粉丝" : ""));
            case CollabFlopEvent flop:
                return Line(MessageLevel.Warning, $"【版权合作】{flop.Partner}的{flop.KindName}翻车了，「{flop.IpName}」掉了 {flop.FansLost} 名粉丝，之后分成也少了");
            case CollabEndedEvent ended:
                return Line(MessageLevel.Info, $"【版权合作】「{ended.IpName}」和{ended.Partner}的{ended.KindName}到期，一共拿到 {ended.Revenue}万");
            case GrowthNoteEvent note:
                return note.Kind switch
                {
                    GrowthNoteEvent.Grew => Line(MessageLevel.Good, $"【成长】{note.Name} {Sim.TalentSystem.DimensionName(note.Dimension)} +{note.Delta}"),
                    GrowthNoteEvent.Plateau => Line(MessageLevel.Info, $"【成长】{note.Name}：最近好像遇到瓶颈了"),
                    _ => Line(MessageLevel.Warning, $"【成长】{note.Name}：新软件用不惯，手有点生了"),
                };
            // v0.25 制作规格
            case BigProductionEvent big:
                return big.Shrunk
                    ? Line(MessageLevel.Warning, $"《{big.WorkTitle}》被看出预算缩水了：「PV 和正片是两部番」，之后的口碑会受影响")
                    : Line(MessageLevel.Good, $"《{big.WorkTitle}》被当成本季大作：期待更高，前三话做砸了也会骂得更狠");
            case CommissionEvent commission:
                return commission.Stage switch
                {
                    "signed" => Line(MessageLevel.Good, $"【委托】接下「{commission.ClientName}」的《{commission.WorkTitle}》，预付制作费 +{commission.Amount}万"),
                    "clause" => Line(commission.Met ? MessageLevel.Good : MessageLevel.Warning,
                        $"【委托】《{commission.WorkTitle}》{(commission.Met ? "达成" : "没达成")}：{commission.Text}" +
                        (commission.Amount != 0 ? $"（{(commission.Amount > 0 ? "+" : "−")}{System.Math.Abs(commission.Amount)}万）" : string.Empty)),
                    _ => Line(commission.Met ? MessageLevel.Good : MessageLevel.Warning,
                        $"【委托】《{commission.WorkTitle}》结项，共收 {commission.Amount}万" +
                        (commission.Met ? $"，「{commission.ClientName}」很满意（外单信誉上升）" : $"，「{commission.ClientName}」不太满意（外单信誉下降）")),
                };
            case MoraleAcclaimEvent mood:
                return Line(mood.Delta > 0 ? MessageLevel.Good : MessageLevel.Warning,
                    mood.Delta > 0
                        ? $"【士气】《{mood.WorkTitle}》口碑好（评价 {mood.Evaluation}），负责团队 {mood.Employees} 人士气 +{mood.Delta}"
                        : $"【士气】《{mood.WorkTitle}》挨骂了（评价 {mood.Evaluation}），负责团队 {mood.Employees} 人士气 {mood.Delta}");
            case AnnualRaiseEvent raise:
                return Line(MessageLevel.Info, raise.Employees > 0
                    ? $"【工资】{raise.Year} 年定期涨薪 {raise.Permille / 10}.{raise.Permille % 10}%：{raise.Employees} 人周薪上调，合计每周多付 {raise.WeeklyTotal}万"
                    : $"【工资】{raise.Year} 年定期涨薪 {raise.Permille / 10}.{raise.Permille % 10}%：涨幅不到 1 万的先攒着，明年一起涨");
            case StudioStarEvent star:
                return Line(MessageLevel.Good, $"【评级】工作室升到 {star.Stars}★「{star.Name}」：更好的人才、更大的委托会找上门来");
            case ContractCompletedEvent done:
                return Line(done.Power >= 900 ? MessageLevel.Good : done.Power < 650 ? MessageLevel.Warning : MessageLevel.Info,
                    $"【外单】交付「{done.Client}」的整话外包 +{done.Pay}万" + (done.Power < 650 ? "（质量不行，只拿一半，口碑下降）" : done.Power >= 900 ? "（对方很满意）" : ""));
            default:
                return null;
        }
    }

    /// <summary>综合评价 0～100 → 等级（显示用）。</summary>
    public static string Grade(int evaluation) => evaluation switch
    {
        >= 90 => "S",
        >= 80 => "A",
        >= 70 => "B+",
        >= 60 => "B",
        >= 50 => "C+",
        >= 40 => "C",
        >= 30 => "D",
        _ => "F",
    };

    public static string ReasonName(BlockReason reason) => reason switch
    {
        BlockReason.NoStaff => "没人会做",
        BlockReason.Exhausted => "大家累垮了",
        BlockReason.Queued => "排队中",
        _ => "?",
    };

    public static string TypeName(GameState state, string typeId) => state.Data.GetEpisodeType(typeId)?.Name ?? typeId;

    public static List<MessageLine> DescribeAll(GameState state, IEnumerable<GameEvent> events)
    {
        var lines = new List<MessageLine>();
        foreach (GameEvent e in events)
        {
            MessageLine? line = Describe(state, e);
            if (line is not null)
            {
                lines.Add(line.Value);
            }
        }

        return lines;
    }

    private static MessageLine Line(MessageLevel level, string text) => new(level, text);
}
