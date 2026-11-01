using System;
using System.Collections.Generic;
using AnimeStudio.Core.Common;
using AnimeStudio.Core.Model;

namespace AnimeStudio.Core.Model;

// 按类型分文件更清晰，但生产事件字段高度同构，集中放一处。

/// <summary>工序开工：第一次有产能投入时发出。</summary>
public sealed class ProcessStartedEvent : GameEvent
{
	public string WorkTitle { get; }

	/// <summary>全局唯一话 ID（引用键）。</summary>
	public int EpisodeId { get; }

	/// <summary>制作编号（展示用，总集篇为 0）。</summary>
	public int EpisodeNo { get; }

	public string ProcessId { get; }

	public string ProcessName { get; }

	public ProcessStartedEvent(int weekIndex, string workTitle, int episodeId, int episodeNo, string processId, string processName)
		: base(weekIndex)
	{
		WorkTitle = workTitle;
		EpisodeId = episodeId;
		EpisodeNo = episodeNo;
		ProcessId = processId;
		ProcessName = processName;
	}
}

/// <summary>工序完工。</summary>
public sealed class ProcessCompletedEvent : GameEvent
{
	public string WorkTitle { get; }

	/// <summary>全局唯一话 ID（引用键）。</summary>
	public int EpisodeId { get; }

	/// <summary>制作编号（展示用，总集篇为 0）。</summary>
	public int EpisodeNo { get; }

	public string ProcessId { get; }

	public string ProcessName { get; }

	public ProcessCompletedEvent(int weekIndex, string workTitle, int episodeId, int episodeNo, string processId, string processName)
		: base(weekIndex)
	{
		WorkTitle = workTitle;
		EpisodeId = episodeId;
		EpisodeNo = episodeNo;
		ProcessId = processId;
		ProcessName = processName;
	}
}

/// <summary>上游未完成，本工序等待中。属于正常情况，不是瓶颈。仅状态变化时发出。</summary>
public sealed class ProcessWaitingEvent : GameEvent
{
	public string WorkTitle { get; }

	/// <summary>全局唯一话 ID（引用键）。</summary>
	public int EpisodeId { get; }

	/// <summary>制作编号（展示用，总集篇为 0）。</summary>
	public int EpisodeNo { get; }

	public string ProcessId { get; }

	public string ProcessName { get; }

	public ProcessWaitingEvent(int weekIndex, string workTitle, int episodeId, int episodeNo, string processId, string processName)
		: base(weekIndex)
	{
		WorkTitle = workTitle;
		EpisodeId = episodeId;
		EpisodeNo = episodeNo;
		ProcessId = processId;
		ProcessName = processName;
	}
}

/// <summary>上游已完成但本周没有得到产能（瓶颈）。仅状态变化时发出；Blocked → InProgress → Blocked 会报两次。</summary>
public sealed class ProcessBlockedEvent : GameEvent
{
	public string WorkTitle { get; }

	/// <summary>全局唯一话 ID（引用键）。</summary>
	public int EpisodeId { get; }

	/// <summary>制作编号（展示用，总集篇为 0）。</summary>
	public int EpisodeNo { get; }

	public string ProcessId { get; }

	public string ProcessName { get; }

	/// <summary>NoStaff = 没人会做；Exhausted = 有人但产能为 0；Queued = 产能被更高优先级的话占用。</summary>
	public BlockReason Reason { get; }

	public ProcessBlockedEvent(int weekIndex, string workTitle, int episodeId, int episodeNo, string processId, string processName, BlockReason reason)
		: base(weekIndex)
	{
		WorkTitle = workTitle;
		EpisodeId = episodeId;
		EpisodeNo = episodeNo;
		ProcessId = processId;
		ProcessName = processName;
		Reason = reason;
	}
}

/// <summary>一话的全部工序完成。</summary>
public sealed class EpisodeCompletedEvent : GameEvent
{
	public string WorkTitle { get; }

	/// <summary>全局唯一话 ID（引用键）。</summary>
	public int EpisodeId { get; }

	/// <summary>制作编号（展示用，总集篇为 0）。</summary>
	public int EpisodeNo { get; }

	public EpisodeCompletedEvent(int weekIndex, string workTitle, int episodeId, int episodeNo)
		: base(weekIndex)
	{
		WorkTitle = workTitle;
		EpisodeId = episodeId;
		EpisodeNo = episodeNo;
	}
}

/// <summary>交片周临近（提前 deadlineWarningWeeks 周，一次）。</summary>
public sealed class DeadlineApproachingEvent : GameEvent
{
	public string WorkTitle { get; }

	/// <summary>全局唯一话 ID（引用键）。</summary>
	public int EpisodeId { get; }

	/// <summary>制作编号（展示用，总集篇为 0）。</summary>
	public int EpisodeNo { get; }

	public int DeadlineWeek { get; }

	/// <summary>当前加权完成度 0～1000（千分比）。</summary>
	public int Completion { get; }

	public DeadlineApproachingEvent(int weekIndex, string workTitle, int episodeId, int episodeNo, int deadlineWeek, int completion)
		: base(weekIndex)
	{
		WorkTitle = workTitle;
		EpisodeId = episodeId;
		EpisodeNo = episodeNo;
		DeadlineWeek = deadlineWeek;
		Completion = completion;
	}
}

/// <summary>交片周完成度 70～99%，强行交片（质量扣分，可能崩坏）。</summary>
public sealed class EpisodeForcedDeliveryEvent : GameEvent
{
	public string WorkTitle { get; }

	/// <summary>全局唯一话 ID（引用键）。</summary>
	public int EpisodeId { get; }

	/// <summary>制作编号（展示用，总集篇为 0）。</summary>
	public int EpisodeNo { get; }

	/// <summary>交片时加权完成度 0～1000（千分比）。</summary>
	public int Completion { get; }

	/// <summary>v0.27.12：交片时一点没做的工序名（这些工序对应的质量维度按 0 算）。</summary>
	public IReadOnlyList<string> NotStarted { get; }

	/// <summary>v0.27.13：开了工但只做了一点的工序（「美术（11%）」，质量按完成度打折）。</summary>
	public IReadOnlyList<string> BarelyStarted { get; }

	public EpisodeForcedDeliveryEvent(int weekIndex, string workTitle, int episodeId, int episodeNo, int completion,
		IReadOnlyList<string>? notStarted = null, IReadOnlyList<string>? barelyStarted = null)
		: base(weekIndex)
	{
		WorkTitle = workTitle;
		EpisodeId = episodeId;
		EpisodeNo = episodeNo;
		Completion = completion;
		NotStarted = notStarted ?? System.Array.Empty<string>();
		BarelyStarted = barelyStarted ?? System.Array.Empty<string>();
	}

	/// <summary>提示后缀（消息栏 / 控制台共用）：「，配音还没开工，对应的质量按 0 分算；美术（11%）只做了一点，质量按完成度打折」。</summary>
	public string ShortfallNote()
	{
		string note = string.Empty;
		if (NotStarted.Count > 0)
		{
			note += $"，{string.Join("、", NotStarted)}还没开工，{(NotStarted.Count > 1 ? "这几项" : "这一项")}质量是 0";
		}

		// v0.27.14：做了一半不到的分数远低于完成度（43% 可能只有十几分），不说「按完成度打折」免得以为是线性的。
		if (BarelyStarted.Count > 0)
		{
			note += $"{(note.Length > 0 ? "；" : "，")}{string.Join("、", BarelyStarted)}只做了一小半，{(BarelyStarted.Count > 1 ? "这几项" : "这一项")}质量会很低（分数比完成度低得多）";
		}

		return note;
	}
}

/// <summary>一话播出（正常 / 强行交片 / 未完成版）。</summary>
public sealed class EpisodeAiredEvent : GameEvent
{
	public string WorkTitle { get; }

	/// <summary>全局唯一话 ID（引用键）。</summary>
	public int EpisodeId { get; }

	/// <summary>制作编号（展示用，总集篇为 0）。</summary>
	public int EpisodeNo { get; }

	public bool Forced { get; }

	public bool Unfinished { get; }

	public EpisodeAiredEvent(int weekIndex, string workTitle, int episodeId, int episodeNo, bool forced, bool unfinished)
		: base(weekIndex)
	{
		WorkTitle = workTitle;
		EpisodeId = episodeId;
		EpisodeNo = episodeNo;
		Forced = forced;
		Unfinished = unfinished;
	}
}

/// <summary>交片时单话质量结算完成（v0.6）。总集篇不发。</summary>
public sealed class EpisodeQualitySettledEvent : GameEvent
{
	public string WorkTitle { get; }

	/// <summary>全局唯一话 ID（引用键）。</summary>
	public int EpisodeId { get; }

	/// <summary>制作编号（展示用）。</summary>
	public int EpisodeNo { get; }

	/// <summary>五维质量 0～100，按 Dimensions.All 顺序（副本）。</summary>
	public IReadOnlyList<int> Quality { get; }

	public int OverallQuality { get; }

	public bool Breakdown { get; }

	public bool GodAnimation { get; }

	/// <summary>v0.39 神曲。</summary>
	public bool GodSong { get; set; }

	public EpisodeQualitySettledEvent(
		int weekIndex, string workTitle, int episodeId, int episodeNo,
		IReadOnlyList<int> quality, int overallQuality, bool breakdown, bool godAnimation)
		: base(weekIndex)
	{
		WorkTitle = workTitle;
		EpisodeId = episodeId;
		EpisodeNo = episodeNo;
		Quality = new List<int>(quality);
		OverallQuality = overallQuality;
		Breakdown = breakdown;
		GodAnimation = godAnimation;
	}
}

/// <summary>延期后原播出周改播特番。</summary>
public sealed class SpecialBroadcastEvent : GameEvent
{
	public string WorkTitle { get; }

	public SpecialBroadcastEvent(int weekIndex, string workTitle)
		: base(weekIndex)
	{
		WorkTitle = workTitle;
	}
}

/// <summary>作品全部播出后结算综合评价（v0.7）。</summary>
public sealed class WorkEvaluatedEvent : GameEvent
{
	/// <summary>作品 Id（v0.9，事件 workAcclaim 用）。</summary>
	public int WorkId { get; }

	public string WorkTitle { get; }

	public int Evaluation { get; }

	public int AnimationStability { get; }

	public IReadOnlyList<string> SoftRuleIds { get; }

	public WorkEvaluatedEvent(int weekIndex, int workId, string workTitle, int evaluation, int animationStability, IReadOnlyList<string> softRuleIds)
		: base(weekIndex)
	{
		WorkId = workId;
		WorkTitle = workTitle;
		Evaluation = evaluation;
		AnimationStability = animationStability;
		SoftRuleIds = new List<string>(softRuleIds);
	}
}

/// <summary>事件触发（v0.7）。Reason 追溯到触发它的玩家决定。</summary>
public sealed class IncidentTriggeredEvent : GameEvent
{
	public int PendingId { get; }

	public string IncidentId { get; }

	public string IncidentName { get; }

	public string Reason { get; }

	public IncidentTriggeredEvent(int weekIndex, int pendingId, string incidentId, string incidentName, string reason)
		: base(weekIndex)
	{
		PendingId = pendingId;
		IncidentId = incidentId;
		IncidentName = incidentName;
		Reason = reason;
	}
}

/// <summary>事件已处理（v0.7）。AutoResolved = 推进时自动走 default。</summary>
public sealed class IncidentResolvedEvent : GameEvent
{
	public int PendingId { get; }

	public string IncidentId { get; }

	public string ChoiceId { get; }

	public string ChoiceName { get; }

	public bool AutoResolved { get; }

	public IncidentResolvedEvent(int weekIndex, int pendingId, string incidentId, string choiceId, string choiceName, bool autoResolved)
		: base(weekIndex)
	{
		PendingId = pendingId;
		IncidentId = incidentId;
		ChoiceId = choiceId;
		ChoiceName = choiceName;
		AutoResolved = autoResolved;
	}
}
