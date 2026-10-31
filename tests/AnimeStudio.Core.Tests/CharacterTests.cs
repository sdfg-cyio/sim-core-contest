using System;
using System.Collections.Generic;
using AnimeStudio.Core.Data;
using AnimeStudio.Core.Model;
using AnimeStudio.Core.Sim;
using Xunit;

namespace AnimeStudio.Core.Tests;

/// <summary>
/// v0.8 验收：角色回能拉高对应角色（人气 = 设定 × 表现机会 × 呈现质量）；换卡有真实代价；
/// 粉丝呼声（fanDemand）从人气与系列构成中产生，可追溯；观众印象 / 期待清单能追溯到事实。
/// </summary>
public class CharacterTests
{
    private const ulong Seed = 20260926UL;

    [Fact]
    public void CharacterEpisode_RaisesThatCharactersPopularity()
    {
        // 同一季、同一团队，只把第 4 话角色回的主角色从纪子换成配角阿绫：质量序列完全相同（人气不碰 PipelineRng）。
        (GameState baseline, AnimeWork baseWork) = RunStandardSeason(null);
        (GameState swapped, AnimeWork swapWork) = RunStandardSeason((state, work) =>
            ProductionSetup.SetFeatured(state, work, work.Episodes[3], Named(state, "阿绫").Id));

        Assert.Equal(Qualities(baseWork), Qualities(swapWork));
        Character ayaBase = Named(baseline, "阿绫");
        Character ayaFeatured = Named(swapped, "阿绫");
        Assert.True(ayaFeatured.Popularity >= ayaBase.Popularity + 20,
            $"阿绫做了一集角色回，人气应明显上升：{ayaBase.Popularity} → {ayaFeatured.Popularity}");
        Assert.True(Named(swapped, "纪子").Popularity < Named(baseline, "纪子").Popularity);
        Assert.Equal(1, ayaFeatured.FeaturedEpisodes);
    }

    [Fact]
    public void PresentationQuality_ScalesTheGain()
    {
        GameState state = NewState();
        AnimeWork work = ProductionSetup.CreateWork(state, "呈现", 0, EpisodeTypeIds.Character, EpisodeTypeIds.Character);
        ScenarioSetup.AddDefaultCast(state, work);
        int lead = work.Cast[0].CharacterId;
        Episode low = work.Episodes[0];
        Episode high = work.Episodes[1];
        ProductionSetup.SetFeatured(state, work, low, lead);
        ProductionSetup.SetFeatured(state, work, high, lead);
        SettleManually(low, 15);
        SettleManually(high, 80);

        PopularitySystem.OnEpisodeAired(state, work, low);
        int lowGain = state.GetCharacter(lead)!.Attention;
        PopularitySystem.OnEpisodeAired(state, work, high);
        int highGain = state.GetCharacter(lead)!.Attention - lowGain;

        Assert.True(highGain > lowGain * 2, $"质量 80 的角色回应远高于质量 15：{lowGain} vs {highGain}");
    }

    [Fact]
    public void Attention_DecaysWeekly_AffectionStays()
    {
        GameState state = NewState();
        Character c = state.AddCharacter("测试", ScenarioSetup.Design("core:airhead", Gender.Female));
        c.Attention = 100;
        c.Affection = 40;

        new Simulation(state).AdvanceWeek();

        Assert.Equal(90, c.Attention);
        Assert.Equal(40, c.Affection);
        Assert.Equal(130, c.Popularity);
    }

    [Fact]
    public void Swap_BeforeAirStart_RecomputesWorkload_AndForecastShowsTheCost()
    {
        GameState state = NewState();
        ScenarioSetup.AddStandardTeam(state);
        AnimeWork work = ScenarioSetup.CreateSeason(state, "换卡", ScenarioSetup.StandardPreweeks);
        Episode finale = work.Episodes[11];
        int animationBefore = Process(finale, "animation").WorkloadTotal;
        ScheduleForecast before = ForecastSystem.Run(state, work.Id);

        new Simulation(state).ApplyCommand(new SwapEpisodeCardCommand { EpisodeId = finale.EpisodeId, EpisodeTypeId = "climax" });

        Assert.Equal(EpisodeTypeIds.Climax, finale.EpisodeTypeId);
        Assert.Equal(1, finale.CardSwaps);
        Assert.Equal(animationBefore * 1500 / 1000, Process(finale, "animation").WorkloadTotal);
        ScheduleForecast after = ForecastSystem.Run(state, work.Id);
        Assert.True(Late(after) > Late(before),
            $"最终话换成高潮回（负担 2→4），预测的赶工 / 落下应增加：{Late(before)} → {Late(after)}");
    }

    [Fact]
    public void Swap_IsRejected_WhenLockedOrInvalid()
    {
        GameState state = NewState();
        var sim = new Simulation(state);
        ScenarioSetup.AddStandardTeam(state);
        AnimeWork work = ScenarioSetup.CreateSeason(state, "锁卡", ScenarioSetup.StandardPreweeks);
        Episode first = work.Episodes[0];
        Episode last = work.Episodes[11];
        int lead = work.Cast[0].CharacterId;

        // 脚本开工不锁卡；分镜开工才锁（v0.8.1）。
        sim.AdvanceWeek();
        Assert.True(Process(first, "script").WorkloadDone > 0);
        Assert.False(CardSystem.IsLocked(state, first));
        for (int i = 0; i < 10 && Process(first, "storyboard").WorkloadDone == 0; i++)
        {
            sim.AdvanceWeek();
        }

        Assert.True(CardSystem.IsLocked(state, first));
        Assert.False(CardSystem.IsLocked(state, last));

        void Rejected(int episodeId, string type, params int[] characters) =>
            Assert.Throws<ArgumentException>(() => sim.ApplyCommand(
                new SwapEpisodeCardCommand { EpisodeId = episodeId, EpisodeTypeId = type, CharacterIds = characters }));

        Rejected(first.EpisodeId, "daily");                   // 分镜已开工
        Rejected(last.EpisodeId, "relationship", lead);       // 关系回要 2 人
        Rejected(last.EpisodeId, "character", 999);           // 不是本作演员
        Rejected(last.EpisodeId, "recap");                    // 总集篇不能主动换上
        Rejected(last.EpisodeId, "finale");                   // 与原卡相同
        Rejected(last.EpisodeId, "no-such-card");
        Rejected(99999, "daily");
        Assert.Equal(EpisodeTypeIds.Finale, last.EpisodeTypeId);
        Assert.Equal(0, last.CardSwaps);
    }

    [Fact]
    public void Swap_AfterScriptDone_DiscardsScriptProgress_AndItGetsRewritten()
    {
        GameState state = NewState();
        var sim = new Simulation(state);
        ScenarioSetup.AddStandardTeam(state);
        AnimeWork work = ScenarioSetup.CreateSeason(state, "改稿", ScenarioSetup.StandardPreweeks);
        Episode target = work.Episodes[11];
        ProcessState script = Process(target, "script");
        for (int i = 0; i < 30 && !script.IsCompleted; i++)
        {
            sim.AdvanceWeek();
        }

        Assert.True(script.IsCompleted);
        Assert.False(CardSystem.IsLocked(state, target));
        int done = script.WorkloadDone;
        state.PendingEvents.Clear();

        sim.ApplyCommand(new SwapEpisodeCardCommand { EpisodeId = target.EpisodeId, EpisodeTypeId = "daily" });

        Assert.Equal(0, script.WorkloadDone);
        Assert.Empty(script.Contributions);
        Assert.Equal(ProcessPhase.NotStarted, script.Phase);
        var swapped = (EpisodeCardSwappedEvent)state.PendingEvents.Find(e => e is EpisodeCardSwappedEvent)!;
        Assert.Equal(done, swapped.DiscardedWork);

        for (int i = 0; i < 10 && !script.IsCompleted; i++)
        {
            sim.AdvanceWeek();
        }

        Assert.True(script.IsCompleted, "改稿后脚本应重新写完");
        Assert.True(script.Quality > 0);
    }

    [Fact]
    public void Swap_AfterAirStart_DisappointsTheReplacedCharactersFans()
    {
        (GameState state, AnimeWork work, int lead, int senpai) = AiringState();
        Character senpaiChar = state.GetCharacter(senpai)!;
        senpaiChar.Attention = 200;
        Episode fourth = work.Episodes[3];

        CardSystem.Swap(state, work, fourth, EpisodeTypeIds.Daily, new int[0]);

        Assert.Equal(200 - 200 * 150 / 1000, senpaiChar.Attention);
        EpisodeCardSwappedEvent swapped = Assert.Single(state.PendingEvents.FindAll(e => e is EpisodeCardSwappedEvent))
            as EpisodeCardSwappedEvent ?? throw new InvalidOperationException();
        Assert.Equal(new[] { senpai }, swapped.DisappointedCharacterIds);
        Assert.Empty(fourth.CharacterIds);
        Assert.NotEqual(senpai, lead);
    }

    [Fact]
    public void FanDemand_TriggersForTopCharacterWithoutUpcomingEpisode_AndSwapChoiceRewritesTheCard()
    {
        (GameState state, AnimeWork work, int lead, int senpai) = AiringState();
        state.GetCharacter(lead)!.Attention = 300;
        state.GetCharacter(senpai)!.Attention = 100;

        new IncidentSystem(state).RunWeek();

        PendingIncident demand = Assert.Single(state.PendingIncidents.FindAll(i => i.IncidentId == "test:fan_demand"));
        Assert.Equal("composition", demand.Cause);
        Assert.Equal(lead, demand.CharacterId);
        Assert.Equal(work.Episodes[1].EpisodeId, demand.EpisodeId); // 第 2 话：第一个未锁卡、非结构性的正片
        Assert.Contains("纪子", demand.Reason);

        new Simulation(state).ApplyCommand(new ResolveIncidentCommand { IncidentId = demand.Id, ChoiceId = "swap" });

        Episode second = work.Episodes[1];
        Assert.Equal(EpisodeTypeIds.Character, second.EpisodeTypeId);
        Assert.Equal(new List<int> { lead }, second.CharacterIds);
        Assert.Equal(1, second.CardSwaps);
        Assert.True(state.GetCharacter(senpai)!.Attention < 100, "被撤下的学姐粉丝应失望");

        // 纪子之后有戏份了：不再触发（冷却清空也一样）。
        state.IncidentCooldowns.Clear();
        new IncidentSystem(state).RunWeek();
        Assert.DoesNotContain(state.PendingIncidents, i => i.IncidentId == "test:fan_demand");
    }

    [Fact]
    public void FanDemand_DefaultKeepsPlan_AndLockedOrProtectedEpisodesAreSkipped()
    {
        (GameState state, AnimeWork work, int lead, _) = AiringState();
        state.GetCharacter(lead)!.Attention = 300;
        Process(work.Episodes[1], "storyboard").WorkloadDone = 1; // 第 2 话分镜已开工 → 锁卡
        Process(work.Episodes[2], "script").WorkloadDone = 50;    // 第 3 话只有脚本进度 → 仍可换
        var incidents = new IncidentSystem(state);

        incidents.RunWeek();
        PendingIncident demand = Assert.Single(state.PendingIncidents.FindAll(i => i.IncidentId == "test:fan_demand"));
        Assert.Equal(work.Episodes[2].EpisodeId, demand.EpisodeId);

        incidents.ResolvePendingWithDefaults();
        Assert.Equal("keep", state.IncidentLog.Find(i => i.Id == demand.Id)!.ChoiceId);
        Assert.Equal(290, state.GetCharacter(lead)!.Attention);
        Assert.Equal(EpisodeTypeIds.Event, work.Episodes[2].EpisodeTypeId);

        // 剩下的正片全部锁卡：没有候选，不触发（冷却也挡住了重复）。
        (GameState locked, AnimeWork lockedWork, int lockedLead, _) = AiringState();
        locked.GetCharacter(lockedLead)!.Attention = 300;
        foreach (Episode episode in lockedWork.Episodes)
        {
            Process(episode, "storyboard").WorkloadDone = Math.Max(1, Process(episode, "storyboard").WorkloadDone);
        }

        new IncidentSystem(locked).RunWeek();
        Assert.DoesNotContain(locked.PendingIncidents, i => i.IncidentId == "test:fan_demand");
    }

    [Fact]
    public void CoreCharacterWithoutOwnEpisode_IsFlagged_AndNamedInAudienceNotes()
    {
        // 默认季第 11 话本是学姐的角色回，改给纪子：学姐只剩关系回，没有自己的一集。
        (GameState state, AnimeWork work) = RunStandardSeason((s, w) =>
            ProductionSetup.SetFeatured(s, w, w.Episodes[10], w.Cast[0].CharacterId));
        int senpai = Named(state, "黑羽学姐").Id;

        Assert.Contains(WorkEvaluationSystem.NoCharacterEpisode, work.SoftRuleIds);
        Assert.Contains(work.Impressions, n => n.NoteId == "core:background_character" && n.CharacterId == senpai);
        Assert.Contains(work.Expectations, n => n.NoteId == "core:give_them_an_episode" && n.CharacterId == senpai);
        Assert.Contains(work.Impressions, n => AudienceSystem.Render(state, n) == "黑羽学姐就是个背景板");

        (GameState _, AnimeWork normal) = RunStandardSeason(null);
        Assert.DoesNotContain(WorkEvaluationSystem.NoCharacterEpisode, normal.SoftRuleIds);
        Assert.DoesNotContain(normal.Impressions, n => n.NoteId == "core:background_character");
    }

    [Fact]
    public void AudienceNotes_TraceToFacts()
    {
        (GameState state, AnimeWork work) = RunStandardSeason((s, _) =>
        {
            foreach (Employee e in s.Employees)
            {
                foreach (string dimension in Dimensions.All)
                {
                    if (e.Skills.Get(dimension) > 0)
                    {
                        e.Skills.Set(dimension, 85);
                    }
                }
            }
        });

        Assert.Contains(work.Impressions, n => n.NoteId == "core:great_interaction");
        AudienceNote top = work.Expectations.Find(n => n.NoteId == "core:more_of_top_character")!;
        Assert.NotNull(top);
        Assert.Equal(PopularitySystem.RankCast(state, work)[0].Id, top.CharacterId);
        Assert.Equal(state.GetCharacter(top.CharacterId)!.Popularity, top.Value);

        AudienceNote ship = work.Expectations.Find(n => n.NoteId == "core:ship_payoff")!;
        Assert.NotNull(ship);
        Assert.Equal(state.GetRelationship(ship.CharacterId, ship.OtherCharacterId, create: false)!.Heat, ship.Value);
        foreach (AudienceNote note in work.Impressions)
        {
            Assert.False(string.IsNullOrWhiteSpace(AudienceSystem.Render(state, note)));
        }
    }

    [Fact]
    public void CharactersAndNotes_SurviveSaveRoundTrip()
    {
        (GameState state, AnimeWork work) = RunStandardSeason(null);
        GameState copy = ForecastSystem.Clone(state);

        Assert.Equal(state.Characters.Count, copy.Characters.Count);
        Assert.Equal(state.Characters[0].Popularity, copy.Characters[0].Popularity);
        Assert.Equal(state.Relationships[0].Heat, copy.Relationships[0].Heat);
        AnimeWork copied = copy.Works[0];
        Assert.Equal(work.Cast.Count, copied.Cast.Count);
        Assert.Equal(work.Cast[1].Role, copied.Cast[1].Role);
        Assert.Equal(work.Expectations.Count, copied.Expectations.Count);
    }

    // ---- 场景工具 ----

    private static GameState NewState() => new(2003, Seed, TestEnv.LoadWithTestIncidents());

    private static (GameState, AnimeWork) RunStandardSeason(Action<GameState, AnimeWork>? tweak)
    {
        GameState state = NewState();
        ScenarioSetup.AddStandardTeam(state);
        AnimeWork work = ScenarioSetup.CreateSeason(state, "人气", ScenarioSetup.StandardPreweeks);
        tweak?.Invoke(state, work);
        var sim = new Simulation(state);
        for (int i = 0; i < 100 && !work.Evaluated; i++)
        {
            sim.AdvanceWeek();
            state.PendingEvents.Clear();
            while (state.PendingDecisions.Count > 0)
            {
                sim.ApplyCommand(new ResolveDeadlineCommand { DecisionId = state.PendingDecisions[0].Id, Option = DropOption.Delay });
            }
        }

        Assert.True(work.Evaluated);
        return (state, work);
    }

    /// <summary>
    /// 手工构造的播出中状态：4 话（引入、角色回·学姐、事件、角色回·学姐），第 1 话已播出，第 2～4 话未开工。
    /// 主角纪子之后没有戏份——粉丝呼声的典型处境。
    /// </summary>
    private static (GameState State, AnimeWork Work, int Lead, int Senpai) AiringState()
    {
        GameState state = NewState();
        ScenarioSetup.AddMinimumTeam(state);
        AnimeWork work = ProductionSetup.CreateWork(state, "播出中", 3,
            EpisodeTypeIds.Intro, EpisodeTypeIds.Character, EpisodeTypeIds.Event, EpisodeTypeIds.Character);
        ScenarioSetup.AddDefaultCast(state, work);
        int lead = work.Cast[0].CharacterId;
        int senpai = work.Cast[1].CharacterId;
        ProductionSetup.SetFeatured(state, work, work.Episodes[1], senpai);
        ProductionSetup.SetFeatured(state, work, work.Episodes[3], senpai);

        Episode aired = work.Episodes[0];
        foreach (ProcessState process in aired.Processes)
        {
            process.WorkloadDone = process.WorkloadTotal;
            process.Phase = ProcessPhase.Completed;
        }

        SettleManually(aired, 60);
        aired.DeliveryStatus = DeliveryStatus.Aired;
        return (state, work, lead, senpai);
    }

    private static void SettleManually(Episode episode, int overall)
    {
        episode.Quality.Clear();
        foreach (string _ in Dimensions.All)
        {
            episode.Quality.Add(overall);
        }

        episode.OverallQuality = overall;
        episode.QualitySettled = true;
    }

    private static Character Named(GameState state, string name) => state.Characters.Find(c => c.Name == name)!;

    private static ProcessState Process(Episode episode, string processId) => episode.Processes.Find(p => p.ProcessId == processId)!;

    private static int Late(ScheduleForecast forecast) =>
        forecast.ForcedEpisodeNos.Count + forecast.UnfinishedEpisodeNos.Count + forecast.DroppedEpisodeNos.Count;

    private static List<int> Qualities(AnimeWork work)
    {
        var result = new List<int>();
        foreach (Episode episode in work.Episodes)
        {
            // v0.19：比较制作分（员工做出来的部分）。主角色换了，单话企划 / 表演因子会跟着变，这是设计内的。
            result.Add(episode.CraftScore);
        }

        return result;
    }
}
