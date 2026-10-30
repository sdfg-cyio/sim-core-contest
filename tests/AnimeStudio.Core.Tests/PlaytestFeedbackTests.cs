using System.Collections.Generic;
using System.IO;
using System.Linq;
using AnimeStudio.Core.Content;
using AnimeStudio.Core.Data;
using AnimeStudio.Core.Model;
using AnimeStudio.Core.Sim;
using AnimeStudio.Core.Telemetry;
using Newtonsoft.Json.Linq;
using Xunit;

namespace AnimeStudio.Core.Tests;

/// <summary>
/// v0.27 第一次试玩反馈第 1 批：默认季构成不吃位置扣分（F2）、位置预览与「本话看」说明（F2）、
/// 宣传调性预测（F8）、试玩日志墙钟（R1）。都是只读的界面辅助，不改模拟。
/// </summary>
public class PlaytestFeedbackTests
{
    private static GameState NewState()
    {
        var s = new GameState(2003, 20261011UL, TestEnv.LoadRealData());
        ScenarioSetup.AddStandardTeam(s);
        return s;
    }

    [Fact]
    public void PlayerSeason_HasNoNegativeSlotFit_AndSameLoadAsDefault()
    {
        GameState s = NewState();
        string[] season = ScenarioSetup.PlayerSeason;
        for (int i = 0; i < season.Length; i++)
        {
            Assert.True(ScoreSystem.SlotFitPreview(s, season[i], i, season.Length) >= 0, $"第 {i + 1} 话 {season[i]} 吃位置扣分");
        }

        int Load(string[] types) => types.Sum(t => s.Data.GetEpisodeType(t)!.Load);
        Assert.Equal(Load(ScenarioSetup.DefaultSeason), Load(season));
        Assert.Empty(WorkEvaluationSystem.SoftRules(season));
    }

    [Fact]
    public void SlotFitPreview_MatchesAiredFactor()
    {
        // 默认季（数值锚点）第 9 话泳装回在后 1/3：预览与真实结算的 slot-fit 因子一致。
        GameState s = NewState();
        Assert.Equal(-60, ScoreSystem.SlotFitPreview(s, EpisodeTypeIds.Swimsuit, 8, 12));
        Assert.Equal(0, ScoreSystem.SlotFitPreview(s, EpisodeTypeIds.Swimsuit, 4, 12));
        AnimeWork work = ScenarioSetup.CreateSeason(s, "位置", ScenarioSetup.StandardPreweeks);
        Episode swim = work.Episodes.First(e => e.EpisodeTypeId == EpisodeTypeIds.Swimsuit);
        var factors = new List<ScoreFactor>();
        ScoreSystem.EpisodeFactors(s, work, swim, s.Data.GetEpisodeType(swim.EpisodeTypeId)!, factors);
        Assert.Equal(-60, factors.Where(f => f.Id == ScoreFactorIds.SlotFit).Sum(f => f.Value));
    }

    [Fact]
    public void Focus_ListsWeightedDimensions()
    {
        GameState s = NewState();
        Assert.Equal("本话偏重：作画×2 画面×1", ScoreText.Focus(s.Data.GetEpisodeType(EpisodeTypeIds.Swimsuit)));
        Assert.Equal(string.Empty, ScoreText.Focus(s.Data.GetEpisodeType(EpisodeTypeIds.Recap)));
    }

    [Fact]
    public void PredictJudgedMoods_FollowsSeasonComposition_AndIsReadOnly()
    {
        GameState s = NewState();
        AnimeWork work = ScenarioSetup.CreateSeason(s, "调性", ScenarioSetup.StandardPreweeks);
        string before = Newtonsoft.Json.JsonConvert.SerializeObject(s.Capture());
        List<string> normal = PromotionSystem.PredictJudgedMoods(s, work);
        Assert.Equal(2, normal.Count);
        Assert.Equal(before, Newtonsoft.Json.JsonConvert.SerializeObject(s.Capture()));

        // 前 6 话全换成转折（重推 heavy 600）：预测里一定有「沉重」。
        foreach (Episode e in work.Episodes.Where(e => e.EpisodeNo is > 0 and <= 6))
        {
            e.EpisodeTypeId = EpisodeTypeIds.Turning;
        }

        Assert.Contains(MoodIds.Heavy, PromotionSystem.PredictJudgedMoods(s, work));
        Assert.Equal(2, PromotionSystem.BaseMoodTop(s, work).Count);
    }

    /// <summary>第 2 批 F3 / F11：声音维度 = 自家音響監督（音响部最高声音技能）或外包 50；班长不拉动纯外包工序。</summary>
    [Fact]
    public void SoundDimension_FollowsSoundDepartment_NotLeader()
    {
        int SoundScore(bool department, int leaderSkill)
        {
            GameState s = NewState();
            Team team = s.GetTeam(Team.StartingTeamId)!;
            Employee leader = s.Employees.First(e => e.TeamId == team.Id);
            leader.Skills.Set(leader.Skills.Get(Dimensions.Script) > 0 ? Dimensions.Script : Dimensions.Animation, leaderSkill);
            team.LeaderId = leader.Id;
            if (department)
            {
                (_, _, int sound) = ScenarioSetup.AddStandardDepartments(s);
                s.Employees.First(e => e.TeamId == sound).Skills.Set(Dimensions.Sound, 80);
            }

            AnimeWork work = ScenarioSetup.CreateSeason(s, "音", ScenarioSetup.StandardPreweeks);
            ProcessState dubbing = work.Episodes.First(e => e.EpisodeNo == 1).Processes.First(p => p.ProcessId == "dubbing");
            return QualitySystem.Preview(s, work, dubbing)!.Value.Quality;
        }

        Assert.Equal(SoundScore(false, 60), SoundScore(false, 95)); // 编剧班长技能再高也不拉配音
        Assert.True(SoundScore(true, 60) > SoundScore(false, 60));   // 音响部技能 80 > 外包 50

        GameState none = NewState();
        Assert.Null(QualitySystem.SoundDirectorSkill(none));
        ScenarioSetup.AddStandardDepartments(none);
        Assert.Equal(ScenarioSetup.DefaultSkill, QualitySystem.SoundDirectorSkill(none));
    }

    [Fact]
    public void PlayLog_WritesWallClockWhenInjected()
    {
        GameState s = NewState();
        var writer = new StringWriter();
        var log = new PlayLog(writer) { Clock = () => 42 };
        log.Start(s, "new");
        JObject line = JObject.Parse(writer.ToString().Split('\n')[0]);
        Assert.Equal(42, (long)line["s"]!);
    }
}
