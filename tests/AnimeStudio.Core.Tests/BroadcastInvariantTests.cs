using System.Collections.Generic;
using AnimeStudio.Core.Model;
using AnimeStudio.Core.Sim;
using Xunit;

namespace AnimeStudio.Core.Tests;

/// <summary>
/// v0.4.2 播出不变量：无论落下怎么处理（延期 / 总集篇 / 未完成版），整季播出必须满足
///   1. 同一作品内 AirSlot 唯一且从 1 连续；
///   2. 播出顺序 = AirSlot 升序，播出周严格递增（一周最多播一话）；
///   3. 每个 EpisodeId 恰好播出一次，每个正片（EpisodeNo &gt; 0）都播出。
/// 用 min 团队（必然落下）跑满整季，三种策略各跑一遍。
/// </summary>
public class BroadcastInvariantTests
{
    [Theory]
    [InlineData(DropOption.Delay)]
    [InlineData(DropOption.Recap)]
    [InlineData(DropOption.Unfinished)]
    public void FullSeason_BroadcastInvariantsHold(DropOption option)
    {
        var state = new GameState(2003, 20260926UL, TestEnv.LoadRealData());
        var sim = new Simulation(state);
        ScenarioSetup.AddMinimumTeam(state);
        AnimeWork work = ScenarioSetup.CreateSeason(state, "不变量", preweeks: 12);

        var aired = new List<(int EpisodeId, int Week)>();
        int drops = 0;
        for (int i = 0; i < 120 && !AllAired(work); i++)
        {
            sim.AdvanceWeek();
            Collect(state, aired);

            while (state.PendingDecisions.Count > 0)
            {
                drops++;
                sim.ApplyCommand(new ResolveDeadlineCommand
                {
                    DecisionId = state.PendingDecisions[0].Id,
                    Option = option,
                });
                Collect(state, aired);
            }
        }

        Assert.True(AllAired(work), "120 周内未播完");
        Assert.True(drops > 0, "min 团队应当触发落下，否则本测试没有覆盖到插入/延期路径");

        // 1. AirSlot 唯一且连续 1..N。
        var slots = new HashSet<int>();
        foreach (Episode episode in work.Episodes)
        {
            Assert.True(slots.Add(episode.AirSlot), $"AirSlot 重复：{episode.AirSlot}");
        }

        for (int slot = 1; slot <= work.Episodes.Count; slot++)
        {
            Assert.Contains(slot, slots);
        }

        // 2 + 3. 按播出事件顺序：AirSlot 与播出周都严格递增，每个 EpisodeId 只出现一次。
        var byId = new Dictionary<int, Episode>();
        foreach (Episode episode in work.Episodes)
        {
            byId.Add(episode.EpisodeId, episode);
        }

        var seen = new HashSet<int>();
        int lastSlot = 0;
        int lastWeek = 0;
        foreach ((int episodeId, int week) in aired)
        {
            Assert.True(seen.Add(episodeId), $"EpisodeId {episodeId} 播出了不止一次");
            Episode episode = byId[episodeId];
            Assert.True(episode.AirSlot > lastSlot, $"播出顺序与 AirSlot 不一致：槽 {episode.AirSlot} 在槽 {lastSlot} 之后播出");
            Assert.True(week > lastWeek, $"W{week} 播出了不止一话");
            lastSlot = episode.AirSlot;
            lastWeek = week;
        }

        Assert.Equal(work.Episodes.Count, seen.Count);
        foreach (Episode episode in work.Episodes)
        {
            Assert.Contains(episode.EpisodeId, seen);
        }
    }

    private static void Collect(GameState state, List<(int, int)> aired)
    {
        foreach (var e in state.PendingEvents)
        {
            if (e is EpisodeAiredEvent a)
            {
                aired.Add((a.EpisodeId, a.WeekIndex));
            }
        }

        state.PendingEvents.Clear();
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
