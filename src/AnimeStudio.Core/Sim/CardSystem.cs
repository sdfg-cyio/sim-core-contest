using System;
using System.Collections.Generic;
using AnimeStudio.Core.Data;
using AnimeStudio.Core.Model;

namespace AnimeStudio.Core.Sim;

/// <summary>
/// 话型卡滚动锁定与换卡（v0.8，设计 §7.2；v0.8.1 锁卡推迟到分镜开工）。
///   锁卡：balance.cardLockProcessId（默认数据为分镜）或其后的任何工序有进度即锁定；
///         已交片 / 已播出、总集篇也视为锁定。锁卡工序为空时退化为「任何工序有进度」。
///   换卡：未锁定的正片可以换话型卡和 / 或主角色。工作量按新卡重算；
///         锁卡工序之前已有的进度（脚本）作废：进度、贡献、质量清零，重新排班（改稿）。
///   代价（真实且可预见）：
///     1 截止周不变——换卡越晚，留给生产的时间越少，脚本还要重写；换成高负担卡可能直接导致强行交片 / 落下（定档预测可以看到）；
///     2 开播后换卡，被撤下的原主角色失去 swapAttentionPenalty‰ 当前关注度（粉丝失望）。
///   开播前换卡只是修改企划，不罚关注度（但脚本进度同样作废）。
/// </summary>
public static class CardSystem
{
    public static bool IsLocked(GameState state, Episode episode)
    {
        if (episode.EpisodeNo <= 0 || episode.DeliveryStatus != DeliveryStatus.InProduction)
        {
            return true;
        }

        int lockOrder = LockOrder(state);
        foreach (ProcessState process in episode.Processes)
        {
            if (process.WorkloadDone > 0 && Order(state, process) >= lockOrder)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>锁卡工序的 order；未配置时为 0（任何工序有进度都锁）。</summary>
    private static int LockOrder(GameState state)
    {
        string id = state.Data.Balance.CardLockProcessId;
        return string.IsNullOrEmpty(id) ? 0 : state.Data.GetProcess(id)?.Order ?? 0;
    }

    private static int Order(GameState state, ProcessState process) =>
        state.Data.GetProcess(process.ProcessId)?.Order ?? int.MaxValue;

    /// <summary>主角色校验：人数 = requiredCharacters，互不重复，都在本作演员表中。通过返回 null。</summary>
    public static string? ValidateCharacters(AnimeWork work, EpisodeTypeDef type, IReadOnlyList<int> characterIds)
    {
        if (characterIds.Count != type.RequiredCharacters)
        {
            return $"话型卡 {type.Name} 需要 {type.RequiredCharacters} 名主角色，当前 {characterIds.Count} 名。";
        }

        for (int i = 0; i < characterIds.Count; i++)
        {
            int id = characterIds[i];
            if (!work.Cast.Exists(m => m.CharacterId == id))
            {
                return $"角色 {id} 不是《{work.Title}》的演员。";
            }

            for (int j = 0; j < i; j++)
            {
                if (characterIds[j] == id)
                {
                    return $"主角色重复：{id}。";
                }
            }
        }

        return null;
    }

    /// <summary>换卡合法性。通过返回 null，否则返回原因。</summary>
    public static string? Validate(GameState state, AnimeWork work, Episode episode, string episodeTypeId, IReadOnlyList<int> characterIds)
    {
        if (episode.EpisodeNo <= 0)
        {
            return "总集篇不能换卡。";
        }

        if (IsLocked(state, episode))
        {
            return $"第 {episode.EpisodeNo} 话分镜已开工（或已交片），话型卡已锁定。";
        }

        EpisodeTypeDef? type = state.Data.GetEpisodeType(episodeTypeId);
        if (type is null)
        {
            return $"话型卡不存在：{episodeTypeId}";
        }

        if (type.NoQuality)
        {
            return $"{type.Name} 只能作为落下时的应急手段，不能主动换上。";
        }

        string? castError = ValidateCharacters(work, type, characterIds);
        if (castError is not null)
        {
            return castError;
        }

        // v0.37 专属卡：固定的嵌入卡不能换走；换完整季的摆放要合法（要先选技法、循环回之后、后半、连着放）。
        string? mechanismError = MechanismSystem.SwapError(state, work, episode, type.Id);
        if (mechanismError is not null)
        {
            return mechanismError;
        }

        if (type.Id == episode.EpisodeTypeId && SameIds(episode.CharacterIds, characterIds))
        {
            return "新卡与原卡相同。";
        }

        return null;
    }

    /// <summary>换卡；不合法抛 ArgumentException（状态不变）。</summary>
    public static void Swap(GameState state, AnimeWork work, Episode episode, string episodeTypeId, IReadOnlyList<int> characterIds)
    {
        string? error = Validate(state, work, episode, episodeTypeId, characterIds);
        if (error is not null)
        {
            throw new ArgumentException(error);
        }

        Apply(state, work, episode, state.Data.GetEpisodeType(episodeTypeId)!, characterIds);
    }

    /// <summary>事件效果用：不合法时不做任何事（事件处理那一刻状态可能已变，例如该话刚好开工）。</summary>
    public static bool TrySwap(GameState state, AnimeWork work, Episode episode, string episodeTypeId, IReadOnlyList<int> characterIds)
    {
        if (Validate(state, work, episode, episodeTypeId, characterIds) is not null)
        {
            return false;
        }

        Apply(state, work, episode, state.Data.GetEpisodeType(episodeTypeId)!, characterIds);
        return true;
    }

    /// <summary>作品是否已开播（至少一话已播出）。</summary>
    public static bool HasAired(AnimeWork work)
    {
        foreach (Episode episode in work.Episodes)
        {
            if (episode.DeliveryStatus == DeliveryStatus.Aired)
            {
                return true;
            }
        }

        return false;
    }

    private static void Apply(GameState state, AnimeWork work, Episode episode, EpisodeTypeDef type, IReadOnlyList<int> characterIds)
    {
        string oldType = episode.EpisodeTypeId;
        var oldCharacters = new List<int>(episode.CharacterIds);
        var newCharacters = new List<int>(characterIds);

        episode.EpisodeTypeId = type.Id;
        episode.CharacterIds.Clear();
        episode.CharacterIds.AddRange(newCharacters);
        int discarded = 0;
        foreach (ProcessState process in episode.Processes)
        {
            ProcessDef? def = state.Data.GetProcess(process.ProcessId);
            if (def is not null)
            {
                process.WorkloadTotal = ProductionSetup.Workload(state, def, type, work); // v0.25：保留作品的预算档；v0.27.8 立项那年的工作量
                process.BenchmarkLoad = ProductionSetup.BenchmarkLoad(state, def, type, work); // v0.31：换卡 = 重新立这一话，基准跟新卡走
            }

            // 锁卡工序之前的进度（脚本）作废重写；Phase 回到 NotStarted，下周由流水线重新判定并发事件。
            if (process.WorkloadDone > 0 || process.Phase != ProcessPhase.NotStarted)
            {
                discarded += process.WorkloadDone;
                process.WorkloadDone = 0;
                process.Contributions.Clear();
                QualitySystem.ResetProcess(process);
                process.Phase = ProcessPhase.NotStarted;
                process.BlockReason = BlockReason.None;
            }
        }

        episode.CompletedNotified = false;

        episode.CardSwaps++;

        var disappointed = new List<int>();
        if (HasAired(work))
        {
            foreach (int id in oldCharacters)
            {
                Character? character = state.GetCharacter(id);
                if (character is null || newCharacters.Contains(id))
                {
                    continue;
                }

                character.Attention -= (int)((long)character.Attention * state.Data.Balance.SwapAttentionPenalty / 1000);
                disappointed.Add(id);
            }
        }

        state.PendingEvents.Add(new EpisodeCardSwappedEvent(
            state.WeekIndex, work.Title, episode.EpisodeId, episode.EpisodeNo, oldType, type.Id,
            oldCharacters, newCharacters, disappointed, discarded));
    }

    private static bool SameIds(List<int> a, IReadOnlyList<int> b)
    {
        if (a.Count != b.Count)
        {
            return false;
        }

        for (int i = 0; i < a.Count; i++)
        {
            if (a[i] != b[i])
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>按 EpisodeId 找话及所属作品。</summary>
    public static bool TryFind(GameState state, int episodeId, out AnimeWork work, out Episode episode)
    {
        foreach (AnimeWork w in state.Works)
        {
            foreach (Episode ep in w.Episodes)
            {
                if (ep.EpisodeId == episodeId)
                {
                    work = w;
                    episode = ep;
                    return true;
                }
            }
        }

        work = null!;
        episode = null!;
        return false;
    }
}
