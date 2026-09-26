using System;
using System.Collections.Generic;
using AnimeStudio.Core.Data;
using AnimeStudio.Core.Model;

namespace AnimeStudio.Core.Sim;

/// <summary>
/// 生产设置：从话型卡生成一话的工序状态（工作量 = workloadPerEpisode × 话型负担倍率，取整）。
/// W3 起不再做固定排班——人员由 PipelineSystem 的人员池 + EDF 每周自动分配，
/// ReassignStaffCommand 提供按人固定的覆盖。
/// </summary>
public static class ProductionSetup
{
    /// <summary>
    /// 创建作品并为每话初始化工序状态。
    /// 第 i 话播出周 = broadcastStartWeekIndex + (i − 1)；交片周由 ScheduleSystem 按 deliveryLeadWeeks 推算。
    /// broadcastStartWeekIndex 传 0 表示未定档（不参与档期结算）。
    /// </summary>
    public static AnimeWork CreateWork(
        GameState state, string title, int broadcastStartWeekIndex, params string[] episodeTypeIds)
    {
        if (episodeTypeIds is null || episodeTypeIds.Length == 0)
        {
            throw new ArgumentException("至少需要一话。", nameof(episodeTypeIds));
        }

        var work = new AnimeWork { Id = NextWorkId(state), Title = title, AirStartWeekIndex = broadcastStartWeekIndex };
        for (int i = 0; i < episodeTypeIds.Length; i++)
        {
            EpisodeTypeDef? type = state.Data.GetEpisodeType(episodeTypeIds[i]);
            if (type is null)
            {
                throw new ArgumentException($"话型卡不存在：{episodeTypeIds[i]}", nameof(episodeTypeIds));
            }

            Episode episode = CreateEpisode(state, type, broadcastStartWeekIndex + i);
            episode.Index = i + 1;
            episode.AirSlot = i + 1;
            work.Episodes.Add(episode);
        }

        state.Works.Add(work);
        return work;
    }

    /// <summary>按话型卡生成一话（总集篇等立即完成的卡由调用方处理状态）。</summary>
    public static Episode CreateEpisode(GameState state, EpisodeTypeDef type, int broadcastWeekIndex)
    {
        var episode = new Episode
        {
            EpisodeTypeId = type.Id,
            BroadcastWeekIndex = broadcastWeekIndex,
        };

        foreach (ProcessDef process in state.Data.Processes)
        {
            int multiplier = state.Data.Balance.LoadMultipliers[type.Load];
            int workload = (int)((long)process.WorkloadPerEpisode * multiplier / 1000);
            episode.Processes.Add(new ProcessState
            {
                ProcessId = process.Id,
                WorkloadTotal = workload,
            });
        }

        return episode;
    }

    /// <summary>生成一话「立即完成」的替换品（总集篇）：全部工序 Completed，不发事件。
    /// Index = 0（不占制作编号）；AirSlot 由调用方（ScheduleSystem.ResolveDrop）指派。</summary>
    public static Episode CreateCompletedEpisode(GameState state, EpisodeTypeDef type, int broadcastWeekIndex)
    {
        Episode episode = CreateEpisode(state, type, broadcastWeekIndex);
        episode.Index = 0;
        episode.CompletedNotified = true;
        episode.DeadlineWarningNotified = true;
        foreach (ProcessState process in episode.Processes)
        {
            process.WorkloadDone = process.WorkloadTotal;
            process.Phase = ProcessPhase.Completed;
        }

        return episode;
    }

    private static int NextWorkId(GameState state)
    {
        int max = 0;
        foreach (AnimeWork work in state.Works)
        {
            if (work.Id > max)
            {
                max = work.Id;
            }
        }

        return max + 1;
    }
}
