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
///   质量（v0.6）：正常交片 / 强行交片 / 未完成版三处交片点调用 QualitySystem.SettleEpisode 结算单话五维质量。
///   人气（v0.8）：每播出一话正片调用 PopularitySystem.OnEpisodeAired。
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
                        _state.WeekIndex, work.Title, episode.EpisodeId, episode.EpisodeNo, deadline, WeightedCompletion(episode)));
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
                    _state.WeekIndex, work.Title, episode.EpisodeId, episode.EpisodeNo, episode.ForcedDelivery, episode.Unfinished));
                VoiceSystem.OnEpisodeAired(_state, work, episode); // v0.16：开播热度 / 换声优反弹（没有声优时不做任何事）
                PopularitySystem.OnEpisodeAired(_state, work, episode);
                HeatSystem.OnEpisodeAired(_state, work, episode); // v0.20：观众（配信收入读本话观众，所以在经济之前）
                EconomySystem.OnEpisodeAired(_state, work, episode);
                ChronicleSystem.OnEpisodeAired(_state, work, episode); // v0.44 大事记（读上面各系统刚写好的标记）
            }
        }

        WorkEvaluationSystem.EvaluateIfFinished(_state, work);
    }

    private void CheckDeadline(AnimeWork work, Episode episode)
    {
        if (AllCompleted(episode))
        {
            episode.DeliveryStatus = DeliveryStatus.Delivered;
            QualitySystem.SettleEpisode(_state, work, episode);
            return;
        }

        (long weighted, long weightSum) = WeightedSums(episode);

        // 阈值判定用交叉相乘（全程整数，无除法边界）：
        //   Σ(权重 × 完成度‰) ≥ forcedDeliveryThreshold‰ × Σ权重 → 强行交片。
        if (weightSum > 0 && weighted >= (long)_state.Data.Balance.ForcedDeliveryThreshold * weightSum)
        {
            episode.DeliveryStatus = DeliveryStatus.Delivered;
            episode.ForcedDelivery = true;
            // v0.27.12：一点没做的工序（交片时那一维质量按 0 算），写进提示里，免得玩家看到 0 分以为出错了。
            Emit(new EpisodeForcedDeliveryEvent(_state.WeekIndex, work.Title, episode.EpisodeId, episode.EpisodeNo, (int)(weighted / weightSum),
                NotStartedProcesses(_state.Data, episode), BarelyStartedProcesses(_state.Data, episode)));
            QualitySystem.SettleEpisode(_state, work, episode);
            return;
        }

        // 低于阈值：进入待决，阻塞 Tick（若已有同话待决则不重复创建）。
        foreach (PendingDecision existing in _state.PendingDecisions)
        {
            if (existing.WorkId == work.Id && existing.EpisodeId == episode.EpisodeId)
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
            EpisodeId = episode.EpisodeId,
            Completion = weightSum <= 0 ? 0 : (int)(weighted / weightSum),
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
            if (candidate.EpisodeId == decision.EpisodeId)
            {
                episode = candidate;
                break;
            }
        }

        if (episode is null)
        {
            throw new ArgumentException($"作品 {work.Id} 不存在 EpisodeId = {decision.EpisodeId} 的话。");
        }

        switch (option)
        {
            case DropOption.Delay:
                // 本话起（按播出槽位）全部播出周后移 1 周；原播出周改播特番。
                // 槽位本身不变：被延的话仍是第 N 个播出，特番只填时间坑、不占槽。
                int originalBroadcast = episode.BroadcastWeekIndex;
                foreach (Episode ep in work.Episodes)
                {
                    if (ep.AirSlot >= episode.AirSlot)
                    {
                        ep.BroadcastWeekIndex++;
                    }
                }

                work.SpecialBroadcastWeeks.Add(originalBroadcast);
                PromotionSystem.OnDelayed(state, work); // v0.23：公告后开播前延期 = 跳票
                ChronicleSystem.Record(state, ChronicleTypes.Delay, work, episode.EpisodeNo); // v0.44：开播前后都记
                break;

            case DropOption.Recap:
                // 插入一话总集篇占住原播出档：总集篇占用原话的播出槽位，
                // 原话及后续（按播出槽位）槽位 +1、播出周 +1；正片制作编号（EpisodeNo）不变；总集篇分配新 EpisodeId。
                EpisodeTypeDef? recapType = state.Data.GetEpisodeType(EpisodeTypeIds.Recap);
                if (recapType is null)
                {
                    throw new InvalidOperationException("缺少 recap 话型卡（episode_types.json）。");
                }

                Episode recap = ProductionSetup.CreateCompletedEpisode(state, recapType, episode.BroadcastWeekIndex);
                recap.AirSlot = episode.AirSlot;
                int position = work.Episodes.IndexOf(episode);
                work.Episodes.Insert(position, recap);
                foreach (Episode ep in work.Episodes)
                {
                    if (ep.AirSlot >= recap.AirSlot && !ReferenceEquals(ep, recap))
                    {
                        ep.AirSlot++;
                        ep.BroadcastWeekIndex++;
                    }
                }

                ChronicleSystem.Record(state, ChronicleTypes.Recap, work, episode.EpisodeNo); // v0.44：被迫改播总集篇
                break;

            case DropOption.Unfinished:
                episode.Unfinished = true;
                episode.DeliveryStatus = DeliveryStatus.Delivered;
                QualitySystem.SettleEpisode(state, work, episode);
                break;

            default:
                throw new ArgumentOutOfRangeException(nameof(option), option, "未知落下选项。");
        }

        state.PendingDecisions.Remove(decision);
    }

    /// <summary>工序加权完成度（千分比整数）：Σ(权重 × 完成度‰) ÷ Σ权重（权重见 balance.processWeights）。</summary>
    public int WeightedCompletion(Episode episode)
    {
        (long weighted, long weightSum) = WeightedSums(episode);
        return weightSum <= 0 ? 0 : (int)(weighted / weightSum);
    }

    /// <summary>
    /// 加权完成度的整数原料：每道工序完成度‰ = done×1000÷total（向下取整），
    /// 返回 (Σ 权重×完成度‰, Σ 权重)。阈值判定用两者的交叉相乘，展示用相除。
    /// </summary>
    private (long Weighted, long WeightSum) WeightedSums(Episode episode)
    {
        long weightSum = 0;
        long weighted = 0;
        foreach (ProcessState process in episode.Processes)
        {
            int weight = _state.Data.Balance.ProcessWeights.TryGetValue(process.ProcessId, out int w) ? w : 0;
            weightSum += weight;
            if (weight > 0 && process.WorkloadTotal > 0)
            {
                weighted += (long)weight * (process.WorkloadDone * 1000 / process.WorkloadTotal);
            }
        }

        return (weighted, weightSum);
    }

    /// <summary>
    /// 一点没做的工序名（v0.27.12）：强行交片时这些工序对应的质量维度按 0 算（QualitySystem 没开工 = 0 分）。
    /// 事件提示和看板都写出来，免得玩家看到某一维 0 分以为出错了。
    /// </summary>
    public static List<string> NotStartedProcesses(GameData data, Episode episode)
    {
        var names = new List<string>();
        foreach (ProcessState process in episode.Processes)
        {
            if (!process.IsCompleted && process.WorkloadDone <= 0 && process.WorkloadTotal > 0)
            {
                names.Add(ProcessLabel(data, process, string.Empty));
            }
        }

        return names;
    }

    /// <summary>
    /// 工序名 + 对应的质量维度（v0.27.14）：工序名和质量那一行的维度名不一样时写成「画面（美术）」，
    /// extra 非空时并进括号：「画面（美术，43%）」。
    /// </summary>
    public static string ProcessLabel(GameData data, ProcessState process, string extra)
    {
        ProcessDef? def = data.GetProcess(process.ProcessId);
        string name = def?.Name ?? process.ProcessId;
        string dim = def is null || string.IsNullOrEmpty(def.SkillDimension) ? string.Empty : TalentSystem.DimensionName(def.SkillDimension);
        var inner = new List<string>();
        if (dim.Length > 0 && dim != name)
        {
            inner.Add(dim);
        }

        if (extra.Length > 0)
        {
            inner.Add(extra);
        }

        return inner.Count == 0 ? name : $"{name}（{string.Join("，", inner)}）";
    }

    /// <summary>v0.27.13 强行交片提示「只做了一点」的完成度上限‰（开了工但不到这个数）。</summary>
    public const int BarelyStartedPermille = 500;

    /// <summary>
    /// 开了工但只做了一点的工序（v0.27.13）：「美术（11%）」。没做完的工序质量按完成度打折，
    /// 做得太少时和没开工一样要提示（测试报告：第 3 话美术只做了 11% 也没提示）。
    /// </summary>
    public static List<string> BarelyStartedProcesses(GameData data, Episode episode)
    {
        var names = new List<string>();
        foreach (ProcessState process in episode.Processes)
        {
            if (!process.IsCompleted && process.WorkloadDone > 0 && process.WorkloadTotal > 0 && process.Completion < BarelyStartedPermille)
            {
                names.Add(ProcessLabel(data, process, $"{process.Completion / 10}%"));
            }
        }

        return names;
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
