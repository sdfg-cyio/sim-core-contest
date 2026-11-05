using System.Linq;
using AnimeStudio.Core.Data;
using AnimeStudio.Core.Model;
using AnimeStudio.Core.Sim;
using Xunit;

namespace AnimeStudio.Core.Tests;

/// <summary>
/// v0.27.9 玩家霸权：季度交替时评上一季播完的作品，本社和对手统一比平均观众；本社拿到霸权加星级进度（补上 v0.27.2 漏掉的名气）。
/// </summary>
public class PlayerHegemonTests
{
    /// <summary>中等开局挪到第 12 周（第 1 季第 1 周 = 评第 0 季），清掉对手作品，放 5 部第 0 季播完的普通对手作品。</summary>
    private static GameState Season0Settling()
    {
        GameState s0 = NewGame.Create(TestEnv.LoadRealData(), 21, 2003, StartType.Mid);
        GameSnapshot snapshot = s0.Capture();
        snapshot.WeekIndex = RivalSystem.WeeksPerSeason;
        snapshot.Market!.LastHegemonSeason = -1;
        GameState s = GameState.Restore(snapshot, s0.Data);
        RivalMarket m = s.Market!;
        m.Works.Clear();
        for (int i = 0; i < 5; i++)
        {
            var w = new RivalWork { Id = 7000 + i, StudioId = m.Studios[i].Id, AirStartWeek = 0, Episodes = 12, Aired = true, Viewers = 200_000, Evaluation = 50, Title = $"对手{i}" };
            w.ElementIds.Add(ContentIds.Qualify("jk"));
            m.Works.Add(w);
        }

        return s;
    }

    /// <summary>一部第 0 季播完的本社作品：第 1 话 first 人，之后每话 +step。</summary>
    private static AnimeWork Mine(GameState s, long first, long step, int evaluation)
    {
        AnimeWork work = ScenarioSetup.CreateSeason(s, "本社作品", 1);
        int i = 0;
        foreach (Episode e in work.Episodes.Where(e => e.EpisodeNo > 0))
        {
            e.DeliveryStatus = DeliveryStatus.Aired;
            e.BroadcastWeekIndex = i;
            e.Viewers = first + step * i;
            i++;
        }

        work.Evaluated = true;
        work.Evaluation = evaluation;
        return work;
    }

    [Trait("Data", "Full")]
    [Fact]
    public void Player_WinsOnAverageViewers_AndGetsStarPoints()
    {
        GameState s = Season0Settling();
        // 首话 30 万（低于对手的 20 万 × 2.5 门槛），口碑涨到 140 万：按平均观众（85 万）比才赢。
        Mine(s, 300_000, 100_000, 82);
        int before = s.StarProgress;
        FashionSystem.SettleHegemon(s, new AnimeStudio.Core.Common.Rng(1, 1));

        Hegemon? h = FashionSystem.HegemonOf(s, 0);
        Assert.NotNull(h);
        Assert.True(h!.IsPlayer);
        Assert.Equal(before + s.Data.Balance.StudioRating.HegemonPoints, s.StarProgress);
        Assert.Contains(s.StarLog, g => g.Source.Contains("霸权"));
    }

    [Trait("Data", "Full")]
    [Fact]
    public void LowEvaluation_NoHegemon_EvenWithViewers()
    {
        GameState s = Season0Settling();
        Mine(s, 1_000_000, 0, s.Data.Rivals.Fashion.HegemonEvaluation - 1);
        FashionSystem.SettleHegemon(s, new AnimeStudio.Core.Common.Rng(1, 1));
        Assert.Null(FashionSystem.HegemonOf(s, 0));
    }

    [Trait("Data", "Full")]
    [Fact]
    public void OnlyWorksFinishedThisSeason_Compete()
    {
        GameState s = Season0Settling();
        AnimeWork late = Mine(s, 2_000_000, 0, 90);
        foreach (Episode e in late.Episodes.Where(e => e.EpisodeNo > 0))
        {
            e.BroadcastWeekIndex += RivalSystem.WeeksPerSeason; // 最后一话在第 1 季：下一季才参评
        }

        Assert.DoesNotContain(FashionSystem.Finished(s, 0), e => e.StudioId == 0);
        Assert.Contains(FashionSystem.Finished(s, 1), e => e.StudioId == 0);
    }
}
