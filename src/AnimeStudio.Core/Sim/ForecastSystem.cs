using System;
using System.Collections.Generic;
using AnimeStudio.Core.Model;
using Newtonsoft.Json;

namespace AnimeStudio.Core.Sim;

/// <summary>定档预测结果（v0.7）：在快照副本上按默认策略试跑到作品全部播出。</summary>
public sealed class ScheduleForecast
{
    public int WorkId { get; set; }

    /// <summary>试跑推进的周数。</summary>
    public int WeeksSimulated { get; set; }

    /// <summary>是否在周数上限内全部播出。</summary>
    public bool Completed { get; set; }

    /// <summary>开播那周已完成的话数（存稿）；预测开始时已过开播周则为 -1。</summary>
    public int BankedAtAirStart { get; set; } = -1;

    /// <summary>预计在交片周完成度 &lt; 70% 而落下的话（EpisodeNo，可能重复：同一话多次延期）。</summary>
    public List<int> DroppedEpisodeNos { get; } = new();

    /// <summary>预计强行交片的话。</summary>
    public List<int> ForcedEpisodeNos { get; } = new();

    /// <summary>预计以未完成版播出的话。</summary>
    public List<int> UnfinishedEpisodeNos { get; } = new();

    /// <summary>预计综合评价（未全部播出为 0）。</summary>
    public int Evaluation { get; set; }

    /// <summary>预计命中的软规则。</summary>
    public List<string> SoftRuleIds { get; } = new();

    /// <summary>预计本作成本（万日元，v0.9）：到全部播出为止。</summary>
    public long Cost { get; set; }

    /// <summary>预计利润（含尚未到账的完结收益）。</summary>
    public long ProjectedProfit { get; set; }

    /// <summary>试跑期间资金最低点（&lt; 0 = 会出现资金缺口）。</summary>
    public long LowestFunds { get; set; }

    /// <summary>v0.41 立项时的首话观众预估区间（人；市场部覆盖率越高越窄，见 MarketSystem.PremiereRange）。没开热度 = 0。</summary>
    public long PremiereMin { get; set; }

    public long PremiereMax { get; set; }
}

/// <summary>
/// 定档预测：Capture → JSON 往返 → Restore 得到完全独立的副本，在副本上新建 Simulation 试跑。
/// 真实状态（含三路 RNG）不被触碰；同一状态多次预测结果一致。
/// 试跑策略：生产事件一律走默认选项；落下待决一律选 onDrop。
/// </summary>
public static class ForecastSystem
{
    /// <summary>v0.25：24 话 + 40 周前置也能跑完（原 80）。</summary>
    public const int DefaultMaxWeeks = 104;

    public static ScheduleForecast Run(GameState state, int workId, DropOption onDrop = DropOption.Delay, int maxWeeks = DefaultMaxWeeks)
    {
        if (state is null)
        {
            throw new ArgumentNullException(nameof(state));
        }

        GameState copy = Clone(state);
        copy.NoBankruptcy = true; // v0.29：试跑不破产（预估只看排期和钱）
        AnimeWork work = copy.Works.Find(w => w.Id == workId)
            ?? throw new ArgumentException($"作品不存在：{workId}");
        var sim = new Simulation(copy);
        var forecast = new ScheduleForecast { WorkId = workId };
        (forecast.PremiereMin, forecast.PremiereMax) = MarketSystem.PremiereRange(copy, work); // 按现在的状态（宣传、声优还没做）估

        ResolveDecisions(sim, copy, work, onDrop, forecast);
        if (copy.WeekIndex == work.AirStartWeekIndex)
        {
            forecast.BankedAtAirStart = CountCompleted(work);
        }

        long lowestFunds = copy.Funds;
        for (int i = 0; i < maxWeeks && !AllAired(work); i++)
        {
            sim.AdvanceWeek();
            copy.PendingEvents.Clear();
            lowestFunds = Math.Min(lowestFunds, copy.Funds);
            forecast.WeeksSimulated++;
            if (copy.WeekIndex == work.AirStartWeekIndex)
            {
                forecast.BankedAtAirStart = CountCompleted(work);
            }

            ResolveDecisions(sim, copy, work, onDrop, forecast);
        }

        forecast.Completed = AllAired(work);
        foreach (Episode episode in work.Episodes)
        {
            if (episode.DeliveryStatus != DeliveryStatus.Aired)
            {
                continue;
            }

            if (episode.Unfinished)
            {
                forecast.UnfinishedEpisodeNos.Add(episode.EpisodeNo);
            }
            else if (episode.ForcedDelivery)
            {
                forecast.ForcedEpisodeNos.Add(episode.EpisodeNo);
            }
        }

        if (work.Evaluated)
        {
            forecast.Evaluation = work.Evaluation;
            forecast.SoftRuleIds.AddRange(work.SoftRuleIds);
        }

        forecast.Cost = work.Cost;
        forecast.ProjectedProfit = EconomySystem.ProjectedProfit(work);
        forecast.LowestFunds = lowestFunds;
        return forecast;
    }

    /// <summary>通过 JSON 往返深拷贝：与存读档同一路径，保证副本与真实状态零共享引用。</summary>
    public static GameState Clone(GameState state)
    {
        string json = JsonConvert.SerializeObject(state.Capture());
        GameSnapshot snapshot = JsonConvert.DeserializeObject<GameSnapshot>(json)
            ?? throw new InvalidOperationException("快照反序列化失败。");
        return GameState.Restore(snapshot, state.Data);
    }

    private static void ResolveDecisions(Simulation sim, GameState copy, AnimeWork work, DropOption onDrop, ScheduleForecast forecast)
    {
        while (copy.PendingDecisions.Count > 0)
        {
            PendingDecision decision = copy.PendingDecisions[0];
            Episode? episode = work.Episodes.Find(e => e.EpisodeId == decision.EpisodeId);
            if (episode is not null)
            {
                forecast.DroppedEpisodeNos.Add(episode.EpisodeNo);
            }

            sim.ApplyCommand(new ResolveDeadlineCommand { DecisionId = decision.Id, Option = onDrop });
        }
    }

    private static int CountCompleted(AnimeWork work)
    {
        int count = 0;
        foreach (Episode episode in work.Episodes)
        {
            if (episode.CompletedNotified)
            {
                count++;
            }
        }

        return count;
    }

    private static bool AllAired(AnimeWork work)
    {
        foreach (Episode episode in work.Episodes)
        {
            if (episode.DeliveryStatus != DeliveryStatus.Aired)
            {
                return false;
            }
        }

        return work.Episodes.Count > 0;
    }
}
