using System;
using System.Collections.Generic;
using AnimeStudio.Core.Common;
using AnimeStudio.Core.Data;
using AnimeStudio.Core.Model;

namespace AnimeStudio.Core.Sim;

/// <summary>
/// 档期与截止系统：在流水线推进后结算本周的播出事务。
///   截止预警：交片周前 deadlineWarningWeeks 周，一次。
///   交片检查：到达交片周（播出周 − deliveryLeadWeeks）时按加权完成度判定——
///     100% 正常交片；forcedDeliveryThreshold～99% 强行交片（ForcedDelivery 标记）；
///     低于阈值创建 PendingDecision 并阻塞 Tick（三选一：延期/总集篇/未完成版）。
///   播出：到达播出周时发出 EpisodeAired（带强行/未完成标记）。
///   特番：延期空出的原播出周改播特番（SpecialBroadcastWeeks）。
/// </summary>
public sealed class ScheduleSystem
{
    private readonly GameState _state;

    public ScheduleSystem(GameState state)
    {
        _state = state ?? throw new ArgumentNullException(nameof(state));
    }

    public void RunWeek()
    {
        foreach (AnimeWork work in _state.Works)
        {
            RunWork(work);
        }
    }

    private void RunWork(AnimeWork work)
    {
        // 特番：延期空出的原播出周。
        for (int i = work.SpecialBroadcastWeeks.Count - 1; i >= 0; i--)
        {
            if (work.SpecialBroadcastWeeks[i] == _state.WeekIndex)
            {
                work.SpecialBroadcastWeeks.RemoveAt(i);
                Emit(new SpecialBroadcastEvent(_state.WeekIndex, work.Title));
            }
        }

        foreach (Episode episode in work.Episodes)
        {
            if (episode.BroadcastWeekIndex <= 0 || episode.DeliveryStatus == DeliveryStatus.Aired)
            {
                continue;
            }

            int deadline = episode.BroadcastWeekIndex - _state.Data.Balance.DeliveryLeadWeeks;

            if (episode.DeliveryStatus == DeliveryStatus.InProduction)
            {
                if (!episode.DeadlineWarningNotified && _state.WeekIndex >= deadline - _state.Data.Balance.DeadlineWarningWeeks)
                {
                    episode.DeadlineWarningNotified = true;
                    Emit(new DeadlineApproachingEvent(
                        _state.WeekIndex, work.Title, episode.Index, deadline, WeightedCompletion(episode)));
                }

                if (_state.WeekIndex >= deadline)
                {
                    CheckDeadline(work, episode);
                }
            }

            if (episode.DeliveryStatus == DeliveryStatus.Delivered && _state.WeekIndex >= episode.BroadcastWeekIndex)
            {
                episode.DeliveryStatus = DeliveryStatus.Aired;
                Emit(new EpisodeAiredEvent(
                    _state.WeekIndex, work.Title, episode.Index, episode.ForcedDelivery, episode.Unfinished));
            }
        }
    }

    private void CheckDeadline(AnimeWork work, Episode episode)
    {
        if (AllCompleted(episode))
        {
            episode.DeliveryStatus = DeliveryStatus.Delivered;
            return;
        }

        double completion = WeightedCompletion(episode);
        if (completion >= _state.Data.Balance.ForcedDeliveryThreshold)
        {
            episode.DeliveryStatus = DeliveryStatus.Delivered;
            episode.ForcedDelivery = true;
            Emit(new EpisodeForcedDeliveryEvent(_state.WeekIndex, work.Title, episode.Index, completion));
            return;
        }

        // 低于阈值：进入待决，阻塞 Tick（若已有同话待决则不重复创建）。
        foreach (PendingDecision existing in _state.PendingDecisions)
        {
            if (existing.WorkId == work.Id && existing.EpisodeIndex == episode.Index)
            {
                return;
            }
        }

        int nextId = 1;
        foreach (PendingDecision decision in _state.PendingDecisions)
        {
            if (decision.Id >= nextId)
            {
                nextId = decision.Id + 1;
            }
        }

        _state.PendingDecisions.Add(new PendingDecision
        {
            Id = nextId,
            WeekIndex = _state.WeekIndex,
            WorkId = work.Id,
            EpisodeIndex = episode.Index,
            Completion = completion,
        });
    }

    /// <summary>处理落下三选一（由 ResolveDeadlineCommand 调用）。</summary>
    public static void ResolveDrop(GameState state, PendingDecision decision, DropOption option)
    {
        AnimeWork work = null!;
        foreach (AnimeWork candidate in state.Works)
        {
            if (candidate.Id == decision.WorkId)
            {
                work = candidate;
                break;
            }
        }

        if (work is null)
        {
            throw new ArgumentException($"作品不存在：{decision.WorkId}");
        }

        Episode? episode = null;
        foreach (Episode candidate in work.Episodes)
        {
            if (candidate.Index == decision.EpisodeIndex)
            {
                episode = candidate;
                break;
            }
        }

        if (episode is null)
        {
            throw new ArgumentException($"作品 {work.Id} 不存在第 {decision.EpisodeIndex} 话。");
        }

        switch (option)
        {
            case DropOption.Delay:
                // 本话起全部播出周后移 1 周；原播出周改播特番。
                int originalBroadcast = episode.BroadcastWeekIndex;
                foreach (Episode ep in work.Episodes)
                {
                    if (ep.Index >= episode.Index)
                    {
                        ep.BroadcastWeekIndex++;
                    }
                }

                work.SpecialBroadcastWeeks.Add(originalBroadcast);
                break;

            case DropOption.Recap:
                // 插入一话总集篇占住原播出档，原话及后续顺延。
                EpisodeTypeDef? recapType = state.Data.GetEpisodeType("recap");
                if (recapType is null)
                {
                    throw new InvalidOperationException("缺少 recap 话型卡（episode_types.json）。");
                }

                Episode recap = ProductionSetup.CreateCompletedEpisode(state, recapType, episode.BroadcastWeekIndex);
                int position = work.Episodes.IndexOf(episode);
                work.Episodes.Insert(position, recap);
                for (int i = position; i < work.Episodes.Count; i++)
                {
                    work.Episodes[i].Index = i + 1;
                    if (i > position)
                    {
                        work.Episodes[i].BroadcastWeekIndex++;
                    }
                }

                break;

            case DropOption.Unfinished:
                episode.Unfinished = true;
                episode.DeliveryStatus = DeliveryStatus.Delivered;
                break;

            default:
                throw new ArgumentOutOfRangeException(nameof(option), option, "未知落下选项。");
        }

        state.PendingDecisions.Remove(decision);
    }

    /// <summary>工序加权完成度：Σ 权重×完成度 / Σ 权重（权重见 balance.processWeights）。</summary>
    public double WeightedCompletion(Episode episode)
    {
        double weightSum = 0;
        double weighted = 0;
        foreach (ProcessState process in episode.Processes)
        {
            double weight = _state.Data.Balance.ProcessWeights.TryGetValue(process.ProcessId, out double w) ? w : 0;
            weightSum += weight;
            weighted += weight * process.Completion;
        }

        return weightSum <= 0 ? 0 : weighted / weightSum;
    }

    private static bool AllCompleted(Episode episode)
    {
        foreach (ProcessState process in episode.Processes)
        {
            if (!process.IsCompleted)
            {
                return false;
            }
        }

        return episode.Processes.Count > 0;
    }

    private void Emit(GameEvent gameEvent) => _state.PendingEvents.Add(gameEvent);
}
