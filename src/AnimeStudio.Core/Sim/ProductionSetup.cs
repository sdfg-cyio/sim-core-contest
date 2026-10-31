using System;
using System.Collections.Generic;
using AnimeStudio.Core.Data;
using AnimeStudio.Core.Model;

namespace AnimeStudio.Core.Sim;

/// <summary>
/// 生产设置：从话型卡生成一话的工序状态（工作量 = workloadPerEpisode × 话型负担倍率，取整）。
/// W3 起不再做固定排班——人员由 PipelineSystem 的人员池 + EDF 每周自动分配（v0.4.2 起无按人覆盖）。
/// 每话创建时分配全局唯一 EpisodeId（含总集篇）。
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

        // v0.27.8：立项那年的年代工作量冻结在作品上（1000 不写，旧口径不变）。
        int era = EraSystem.WorkloadFactor(state);
        var work = new AnimeWork { Id = NextWorkId(state), Title = title, AirStartWeekIndex = broadcastStartWeekIndex, EraWorkload = era == 1000 ? 0 : era };
        for (int i = 0; i < episodeTypeIds.Length; i++)
        {
            EpisodeTypeDef? type = state.Data.GetEpisodeType(episodeTypeIds[i]);
            if (type is null)
            {
                throw new ArgumentException($"话型卡不存在：{episodeTypeIds[i]}", nameof(episodeTypeIds));
            }

            Episode episode = CreateEpisode(state, type, broadcastStartWeekIndex + i, work.EraWorkloadPermille);
            episode.EpisodeId = NextEpisodeId(state, work);
            episode.EpisodeNo = i + 1;
            episode.AirSlot = i + 1;
            work.Episodes.Add(episode);
        }

        state.Works.Add(work);
        return work;
    }

    /// <summary>按话型卡生成一话（总集篇等立即完成的卡由调用方处理状态）。era = 年代工作量‰（0 = 按当年）。</summary>
    public static Episode CreateEpisode(GameState state, EpisodeTypeDef type, int broadcastWeekIndex, int era = 0)
    {
        var episode = new Episode
        {
            EpisodeTypeId = type.Id,
            BroadcastWeekIndex = broadcastWeekIndex,
        };

        foreach (ProcessDef process in state.Data.Processes)
        {
            int load = Workload(state, process, type, era);
            episode.Processes.Add(new ProcessState
            {
                ProcessId = process.Id,
                WorkloadTotal = load,
                BenchmarkLoad = load, // v0.31：标准档的基准工作量 = 标准工作量；定档时 BudgetSystem.ApplyTier 再按档位缩放
            });
        }

        return episode;
    }

    /// <summary>
    /// 一话某工序的工作量 = workloadPerEpisode × loadMultipliers[话型负担] ÷ 1000（向下取整）。
    /// v0.24：再 × 年代工作量倍率（基准年 = 1000，之后每年 +workloadYearGrowth‰；配置为 0 时与以前相同）。
    /// v0.27.8：era = 作品冻结的年代倍率（AnimeWork.EraWorkloadPermille）；0 = 按当年。
    /// </summary>
    public static int Workload(GameState state, ProcessDef process, EpisodeTypeDef type, int era = 0)
    {
        int multiplier = state.Data.Balance.LoadMultipliers[type.Load];
        long load = (long)process.WorkloadPerEpisode * multiplier / 1000;
        return (int)(load * (era > 0 ? era : EraSystem.WorkloadFactor(state)) / 1000);
    }

    /// <summary>v0.25：再 × 作品预算档的工作量‰（标准档 = 1000，与上面相同）；v0.36 再 × 技法工作量‰。换卡按新卡重算时用。</summary>
    public static int Workload(GameState state, ProcessDef process, EpisodeTypeDef type, AnimeWork work)
    {
        int permille = BudgetSystem.WorkloadPermille(BudgetSystem.TierOf(state, work), process.Id);
        int load = Workload(state, process, type, work.EraWorkloadPermille);
        load = permille == 1000 ? load : Math.Max(1, (int)((long)load * permille / 1000));
        // v0.36：再 × 技法工作量‰（换分、豪华、省工、挪量；和立项时 SellingPointSystem.Apply 同一顺序：先档位再技法）。
        int technique = SellingPointSystem.WorkloadPermille(state, work, process.Id);
        return technique == 1000 ? load : Math.Max(1, (int)((long)load * technique / 1000));
    }

    /// <summary>v0.31：基准工作量 = 标准工作量 × 作品预算档的基准‰。换卡按新卡重算时用。</summary>
    public static int BenchmarkLoad(GameState state, ProcessDef process, EpisodeTypeDef type, AnimeWork work)
    {
        int permille = BudgetSystem.BenchmarkPermille(BudgetSystem.TierOf(state, work), process.Id);
        int load = Workload(state, process, type, work.EraWorkloadPermille);
        load = permille == 1000 ? load : Math.Max(1, (int)((long)load * permille / 1000));
        // v0.37：ED 舞蹈加的作画量也进基准（只花时间、不加正片分；和立项时 MechanismSystem.Apply 同一顺序）。
        int mechanism = MechanismSystem.BenchmarkPermille(state, work, process.Id);
        return mechanism == 1000 ? load : Math.Max(1, (int)((long)load * mechanism / 1000));
    }

    /// <summary>把角色加入作品演员表（v0.8）。角色必须存在，同一角色不能重复加入。</summary>
    public static void AddToCast(GameState state, AnimeWork work, int characterId, CastRole role)
    {
        if (state.GetCharacter(characterId) is null)
        {
            throw new ArgumentException($"角色不存在：{characterId}");
        }

        if (work.Cast.Exists(m => m.CharacterId == characterId))
        {
            throw new ArgumentException($"角色 {characterId} 已在《{work.Title}》的演员表中。");
        }

        work.Cast.Add(new CastMember { CharacterId = characterId, Role = role });
    }

    /// <summary>
    /// 立项时指定某话主角色（v0.8，不算换卡）。人数必须等于话型卡 requiredCharacters，且都是本作演员；
    /// 播出期改主角色请用 SwapEpisodeCardCommand。
    /// </summary>
    public static void SetFeatured(GameState state, AnimeWork work, Episode episode, params int[] characterIds)
    {
        EpisodeTypeDef type = state.Data.GetEpisodeType(episode.EpisodeTypeId)
            ?? throw new InvalidOperationException($"话型卡不存在：{episode.EpisodeTypeId}");
        string? error = CardSystem.ValidateCharacters(work, type, characterIds);
        if (error is not null)
        {
            throw new ArgumentException(error);
        }

        episode.CharacterIds.Clear();
        episode.CharacterIds.AddRange(characterIds);
    }

    /// <summary>生成一话「立即完成」的替换品（总集篇）：全部工序 Completed，不发事件。
    /// EpisodeNo = 0（不占制作编号），分配新的 EpisodeId；AirSlot 由调用方（ScheduleSystem.ResolveDrop）指派。
    /// 调用方须在插入 work.Episodes 前调用（ID 取全局最大值 + 1）。</summary>
    public static Episode CreateCompletedEpisode(GameState state, EpisodeTypeDef type, int broadcastWeekIndex)
    {
        Episode episode = CreateEpisode(state, type, broadcastWeekIndex);
        episode.EpisodeId = NextEpisodeId(state, null);
        episode.EpisodeNo = 0;
        episode.CompletedNotified = true;
        episode.DeadlineWarningNotified = true;
        episode.QualitySettled = type.NoQuality;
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

    /// <summary>全局下一个 EpisodeId = 所有作品（含尚未加入 state.Works 的 pending 作品）中最大 ID + 1。
    /// 从状态推导、不另存计数器：快照无需新增字段，读档后结果一致。</summary>
    private static int NextEpisodeId(GameState state, AnimeWork? pending)
    {
        int max = 0;
        foreach (AnimeWork work in state.Works)
        {
            max = MaxEpisodeId(work, max);
        }

        if (pending is not null)
        {
            max = MaxEpisodeId(pending, max);
        }

        return max + 1;
    }

    private static int MaxEpisodeId(AnimeWork work, int max)
    {
        foreach (Episode episode in work.Episodes)
        {
            if (episode.EpisodeId > max)
            {
                max = episode.EpisodeId;
            }
        }

        return max;
    }
}
