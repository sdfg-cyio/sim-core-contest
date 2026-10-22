using System.Linq;
using AnimeStudio.Core.Common;
using AnimeStudio.Core.Data;
using AnimeStudio.Core.Model;
using AnimeStudio.Core.Sim;
using Xunit;

namespace AnimeStudio.Core.Tests;

/// <summary>
/// v0.27.10 排行榜：每周榜（只读，对手逐话观众是画出来的走势）；季度榜（和霸权同时结算，前十 + 十名开外的本社作品，上榜拿星级进度）；
/// 同一家两次霸权至少隔 hegemonGapSeasons 季。
/// </summary>
public class ChartTests
{
    /// <summary>中等开局挪到 season+1 季第 1 周（= 评第 season 季），清掉对手作品，放 n 部这一季播完的对手作品（观众 100 万、95 万……）。</summary>
    private static GameState Settling(int season, int n, int evaluation = 50)
    {
        GameState s0 = NewGame.Create(TestEnv.LoadRealData(), 21, 2003, StartType.Mid);
        GameSnapshot snapshot = s0.Capture();
        snapshot.WeekIndex = (season + 1) * RivalSystem.WeeksPerSeason;
        snapshot.Market!.LastHegemonSeason = season - 1;
        GameState s = GameState.Restore(snapshot, s0.Data);
        RivalMarket m = s.Market!;
        m.Works.Clear();
        for (int i = 0; i < n; i++)
        {
            var w = new RivalWork
            {
                Id = 7000 + i, StudioId = m.Studios[i % m.Studios.Count].Id, AirStartWeek = season * RivalSystem.WeeksPerSeason, Episodes = 12,
                Aired = true, Viewers = 1_000_000 - 50_000 * i, Evaluation = evaluation, Title = $"对手{i}",
            };
            w.ElementIds.Add(ContentIds.Qualify("jk"));
            m.Works.Add(w);
        }

        return s;
    }

    /// <summary>一部这一季播完的本社作品，每话观众 viewers。</summary>
    private static AnimeWork Mine(GameState s, int season, long viewers, int evaluation)
    {
        AnimeWork work = ScenarioSetup.CreateSeason(s, "本社作品", 1);
        int i = 0;
        foreach (Episode e in work.Episodes.Where(e => e.EpisodeNo > 0))
        {
            e.DeliveryStatus = DeliveryStatus.Aired;
            e.BroadcastWeekIndex = season * RivalSystem.WeeksPerSeason + i;
            e.Viewers = viewers;
            i++;
        }

        work.Evaluated = true;
        work.Evaluation = evaluation;
        return work;
    }

    private static void Settle(GameState s) => FashionSystem.SettleHegemon(s, new Rng(1, 1));

    [Fact]
    public void SeasonChart_TopTen_PlusPlayerOutside_NoPoints()
    {
        GameState s = Settling(0, 12);
        Mine(s, 0, 10_000, 60);
        int before = s.StarProgress;
        Settle(s);

        SeasonChart chart = FashionSystem.ChartOf(s, 0)!;
        Assert.Equal(13, chart.Count);
        Assert.Equal(11, chart.Entries.Count);
        Assert.Equal(Enumerable.Range(1, 10), chart.Entries.Take(10).Select(e => e.Rank));
        ChartEntry mine = chart.Entries[10];
        Assert.True(mine.IsPlayer);
        Assert.Equal(13, mine.Rank);
        Assert.Equal(0, mine.Points);
        Assert.Equal(before, s.StarProgress);
    }

    [Fact]
    public void SeasonChart_PlayerSecond_GetsPodiumPoints()
    {
        GameState s = Settling(0, 6);
        Mine(s, 0, 980_000, 60);
        int before = s.StarProgress;
        Settle(s);

        ChartEntry mine = FashionSystem.ChartOf(s, 0)!.Entries.Single(e => e.IsPlayer);
        Assert.Equal(2, mine.Rank);
        StudioRatingDef def = s.Data.Balance.StudioRating;
        Assert.Equal(def.ChartPoints[1] * StudioRatingSystem.ChartEvaluationPermille(def, 60) / 1000, mine.Points); // v0.27.13：按评价打折
        Assert.Equal(before + mine.Points, s.StarProgress);
        Assert.Contains(s.StarLog, g => g.Source.Contains("季度榜第 2 名"));
    }

    [Fact]
    public void SeasonChart_WeakTop_IsOnlySeasonFirst()
    {
        // 第一名评价不够：没有霸权，记「互啄」，本社第一拿季度第一的点数。
        GameState s = Settling(0, 6);
        Mine(s, 0, 5_000_000, s.Data.Rivals.Fashion.HegemonEvaluation - 1);
        int before = s.StarProgress;
        Settle(s);

        SeasonChart chart = FashionSystem.ChartOf(s, 0)!;
        Assert.Equal("weak", chart.Verdict);
        Assert.Null(FashionSystem.HegemonOf(s, 0));
        StudioRatingDef def = s.Data.Balance.StudioRating;
        int evaluation = s.Data.Rivals.Fashion.HegemonEvaluation - 1;
        Assert.Equal(before + def.ChartPoints[0] * StudioRatingSystem.ChartEvaluationPermille(def, evaluation) / 1000, s.StarProgress);
    }

    [Fact]
    public void Hegemon_SameStudio_NeedsTwoSeasonGap()
    {
        int gap = TestEnv.LoadRealData().Rivals.Fashion.HegemonGapSeasons;
        Assert.Equal(2, gap);

        // 本社第 0 季拿过霸权：第 2 季第一被挡住，第 3 季可以再拿。
        foreach ((int season, bool allowed) in new[] { (2, false), (3, true) })
        {
            GameState s = Settling(season, 6);
            s.Market!.Hegemons.Add(new Hegemon { Season = 0, StudioId = 0, Title = "上一部" });
            Mine(s, season, 5_000_000, 85);
            Settle(s);

            SeasonChart chart = FashionSystem.ChartOf(s, season)!;
            Assert.Equal(allowed ? "hegemon" : "gap", chart.Verdict);
            Assert.Equal(allowed, FashionSystem.HegemonOf(s, season) is not null);
            // 第 3 季已经够周数升星、进度条会清，看评级日志的最后一条。
            StudioRatingDef def = s.Data.Balance.StudioRating;
            Assert.Equal(allowed ? def.HegemonPoints : def.ChartPoints[0], s.StarLog[s.StarLog.Count - 1].Points);
            Assert.Equal(chart.Entries[0].Points, s.StarLog[s.StarLog.Count - 1].Points);
        }
    }

    [Fact]
    public void Hegemon_Commissioned_LogsTheCut()
    {
        // 承包作品拿霸权：点数 × commissionedPermille，日志写明（和业界页格子「承包60%」对上）。
        GameState s = Settling(0, 6);
        AnimeWork work = Mine(s, 0, 5_000_000, 85);
        work.Commission = new Commission();
        Settle(s);

        StudioRatingDef def = s.Data.Balance.StudioRating;
        Assert.Equal("hegemon", FashionSystem.ChartOf(s, 0)!.Verdict);
        StarGain last = s.StarLog[s.StarLog.Count - 1];
        Assert.Equal(def.HegemonPoints * def.CommissionedPermille / 1000, last.Points);
        Assert.Contains($"承包作品 × {def.CommissionedPermille / 10}%", last.Source);
    }

    [Fact]
    public void Hegemon_Contenders_CountsEveryoneOverTheGate()
    {
        // 两部都远超中位数、评价都过线：高手如云（过门槛 2 部），只有第一名是霸权。
        GameState s = Settling(0, 6, evaluation: 40);
        Mine(s, 0, 5_000_000, 85);
        RivalWork strong = s.Market!.Works[5];
        strong.Viewers = 4_000_000;
        strong.Evaluation = 80;
        Settle(s);

        SeasonChart chart = FashionSystem.ChartOf(s, 0)!;
        Assert.Equal("hegemon", chart.Verdict);
        Assert.Equal(2, chart.Contenders);
    }

    [Fact]
    public void RivalCurve_AveragesToViewers_AndFollowsEvaluation()
    {
        foreach (int evaluation in new[] { 30, 50, 85 })
        {
            var w = new RivalWork { Id = 42, Episodes = 12, Viewers = 500_000, Evaluation = evaluation };
            long[] eps = Enumerable.Range(1, 12).Select(k => ChartSystem.RivalEpisodeViewers(w, k)).ToArray();
            Assert.InRange(eps.Average(), 500_000 * 0.97, 500_000 * 1.03);
            if (evaluation > 50)
            {
                Assert.True(eps[11] > eps[0]);
            }
            else if (evaluation < 50)
            {
                Assert.True(eps[11] < eps[0]);
            }
        }
    }

    [Fact]
    public void Weekly_ListsAiringWorks_DropsFinished_TracksMovement()
    {
        GameState s = Settling(0, 3);
        RivalMarket m = s.Market!;
        m.Works[2].Episodes = 4; // 第 0～3 周播完
        AnimeWork mine = Mine(s, 0, 2_000_000, 70);

        var week3 = ChartSystem.Weekly(s, 3);
        Assert.Equal(4, week3.Count);
        Assert.True(week3[0].IsPlayer);
        Assert.Equal(4, week3.Single(r => r.WorkId == m.Works[0].Id).EpisodeNo);
        Assert.True(week3.Single(r => r.WorkId == m.Works[2].Id).Final);

        var week4 = ChartSystem.Weekly(s, 4);
        Assert.Equal(3, week4.Count);
        Assert.DoesNotContain(week4, r => r.WorkId == m.Works[2].Id && !r.IsPlayer);
        Assert.All(week4, r => Assert.True(r.LastRank > 0));
        Assert.Equal(mine.Id, week4.Single(r => r.IsPlayer).WorkId);
        Assert.Equal(0, ChartSystem.Weekly(s, 0).Single(r => r.IsPlayer).LastRank);
    }
}
