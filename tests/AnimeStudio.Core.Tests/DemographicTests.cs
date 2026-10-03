using System.Collections.Generic;
using System.Linq;
using AnimeStudio.Core.Data;
using AnimeStudio.Core.Model;
using AnimeStudio.Core.Rules;
using AnimeStudio.Core.Sim;
using Xunit;

namespace AnimeStudio.Core.Tests;

/// <summary>
/// v0.22 受众：人群盘子（题材 × 时段 × 年份）、关系 / 调性暗中判定、尺度打码、时段门槛、关闭时与 v0.21 一致。
/// </summary>
public class DemographicTests
{
    private const ulong Seed = 20261010UL;

    private static GameState NewState(int year = 2003) => new(year, Seed, TestEnv.LoadRealData());

    private static AnimeWork Season(GameState state, string title, params string[] elements)
    {
        AnimeWork work = ScenarioSetup.CreateSeason(state, title, ScenarioSetup.StandardPreweeks);
        if (elements.Length > 0)
        {
            work.ElementIds.Clear();
            work.ElementIds.AddRange(elements);
        }

        return work;
    }

    [Fact]
    public void Pool_DependsOnGenreSlotAndYear()
    {
        GameState state = NewState();
        AnimeWork jk = Season(state, "JK", "core:jk", "core:dinosaur");
        long night = DemographicSystem.PoolOf(state, jk, revealed: false);
        Assert.InRange(night, 230_000, 340_000); // 标定点：JK 深夜番 ≈ v0.20 的 30 万（× 期待）

        jk.SlotId = "daytime";
        Assert.True(DemographicSystem.PoolOf(state, jk, false) > night, "全日档人多");
        Assert.True(DemographicSystem.SpendPermille(state, jk) < 800, "全日档观众以儿童、大众为主，付费意愿低");
        jk.SlotId = string.Empty;
        Assert.True(DemographicSystem.SpendPermille(state, jk) > 900, "深夜档以宅群为主");

        // 儿童题材放深夜档盘子小，放全日档大得多。
        AnimeWork dino = Season(state, "恐龙", "core:dinosaur");
        long dinoNight = DemographicSystem.PoolOf(state, dino, false);
        dino.SlotId = "daytime";
        Assert.True(DemographicSystem.PoolOf(state, dino, false) > dinoNight * 3);

        // 年份：2020 年的同一部番盘子更大（人口主要在增长），海外占比明显上升。
        GameState later = NewState(2020);
        AnimeWork jk2020 = Season(later, "JK", "core:jk", "core:dinosaur");
        Assert.True(DemographicSystem.PoolOf(later, jk2020, false) > night * 115 / 100);
        long Overseas(GameState s, AnimeWork w) => DemographicSystem.Composition(s, w).First(c => c.Group.Id == "overseas").People;
        Assert.True(Overseas(later, jk2020) > Overseas(state, jk) * 5);
    }

    [Fact]
    public void Relation_IsJudgedFromCastAndAiredRelationshipEpisodes()
    {
        GameState state = NewState();

        // 默认演员：两名女主（纪子、学姐）+ 关系回 → 百合；关系回没播之前是群像。
        AnimeWork yuri = Season(state, "百合");
        Assert.Equal(RelationIds.Ensemble, DemographicSystem.RelationOf(state, yuri));
        AirAll(yuri);
        Assert.Equal(RelationIds.Yuri, DemographicSystem.RelationOf(state, yuri));

        // 一男主 + 三女主，男主和其中两人都有关系回 → 后宫。
        AnimeWork harem = Custom(state, "后宫", CharacterPosition.MaleLead,
            new[] { CharacterPosition.FemaleLead, CharacterPosition.FemaleLead, CharacterPosition.FemaleLead });
        Pair(state, harem, 0, 1, 0, 2);
        Assert.Equal(RelationIds.Harem, DemographicSystem.RelationOf(state, harem));

        // 一男一女，关系回只给这一对 → 恋爱。
        AnimeWork romance = Custom(state, "恋爱", CharacterPosition.MaleLead, new[] { CharacterPosition.FemaleLead, CharacterPosition.MaleSupport });
        Pair(state, romance, 0, 1, 0, 1);
        Assert.Equal(RelationIds.Romance, DemographicSystem.RelationOf(state, romance));

        // 男男 → BL。
        AnimeWork bl = Custom(state, "BL", CharacterPosition.MaleLead, new[] { CharacterPosition.MaleLead });
        Pair(state, bl, 0, 1, 0, 1);
        Assert.Equal(RelationIds.Bl, DemographicSystem.RelationOf(state, bl));
    }

    [Fact]
    public void Mood_FollowsCards_AndShiftsOnlyWhenPushingAMinorDirection()
    {
        GameState state = NewState();
        AnimeWork healing = Season(state, "治愈", "core:cooking");
        for (int i = 1; i < healing.Episodes.Count - 1; i++)
        {
            healing.Episodes[i].EpisodeTypeId = EpisodeTypeIds.Daily;
        }

        AirAll(healing);
        Assert.Equal(MoodIds.Healing, DemographicSystem.MoodOf(state, healing));

        // 美食番塞满转折 → 观众眼中变沉重，第一次转折算突变，之后不再算。
        AnimeWork heavy = Season(state, "胃痛", "core:cooking");
        for (int i = 1; i < heavy.Episodes.Count - 1; i++)
        {
            heavy.Episodes[i].EpisodeTypeId = EpisodeTypeIds.Turning;
        }

        foreach (Episode e in heavy.Episodes)
        {
            Air(state, heavy, e);
        }

        Assert.Equal(MoodIds.Heavy, heavy.Mood);
        Assert.Equal(1, heavy.MoodShifts);
        Assert.True(heavy.Episodes[1].MoodShift);
    }

    [Fact]
    public void Intensity_AboveSlotLimit_IsCensored()
    {
        GameState state = NewState();
        AnimeWork day = Season(state, "全日");
        day.SlotId = "daytime";
        AnimeWork night = Season(state, "深夜");
        Episode swimDay = day.Episodes.First(e => e.EpisodeTypeId == EpisodeTypeIds.Swimsuit);
        Episode swimNight = night.Episodes.First(e => e.EpisodeTypeId == EpisodeTypeIds.Swimsuit);
        Air(state, day, swimDay);
        Air(state, night, swimNight);
        Assert.True(swimDay.Censored);
        Assert.False(swimNight.Censored);
    }

    [Fact]
    public void DaytimeSlot_NeedsAGoodPastWork()
    {
        GameState state = NewState();
        var sim = new Simulation(state);
        CreateWorkCommand Command(string title) => new()
        {
            Title = title,
            ElementIds = new[] { "core:dinosaur" },
            Cast = new[] { new CastSpec { Name = "主角", ArchetypeId = "core:genki", Role = CastRole.Lead, Position = CharacterPosition.MaleLead } },
            EpisodeTypeIds = ScenarioSetup.DefaultSeason,
            AirStartWeekIndex = 12,
            SlotId = "daytime",
        };

        Assert.Contains("全日档", sim.TryApplyCommand(Command("恐龙一")));
        AnimeWork past = Season(state, "旧作");
        past.Evaluated = true;
        past.Evaluation = 75;
        Assert.Null(sim.TryApplyCommand(Command("恐龙二")));
        Assert.Equal("daytime", state.Works.First(w => w.Title == "恐龙二").SlotId);

        CreateWorkCommand bad = Command("恐龙三");
        bad.SlotId = "nope";
        Assert.Contains("播出时段不存在", sim.TryApplyCommand(bad));
    }

    [Fact]
    public void RuleAtoms_ReadHiddenJudgement()
    {
        GameState state = NewState();
        AnimeWork work = Season(state, "规则");
        work.Relation = RelationIds.Yuri;
        work.Mood = MoodIds.Comedy;
        var ctx = new RuleContext(state) { Work = work };
        Assert.True(RuleEngine.Evaluate(ctx, new ConditionDef { Type = "relation", Id = "yuri" }));
        Assert.False(RuleEngine.Evaluate(ctx, new ConditionDef { Type = "relation", Id = "harem" }));
        Assert.True(RuleEngine.Evaluate(ctx, new ConditionDef { Type = "mood", Id = "comedy" }));
        Assert.True(RuleEngine.Evaluate(ctx, new ConditionDef { Type = "slot", Id = "late-night" }));

        var errors = new List<string>();
        RuleEngine.Validate(new[] { new ConditionDef { Type = "relation", Id = "nope" } }, state.Data, "t", errors);
        Assert.NotEmpty(errors);
    }

    /// <summary>audience 段关掉 = v0.21 口径（首话观众 = baseViewers × 期待）。</summary>
    [Fact]
    public void Disabled_FallsBackToBaseViewers()
    {
        GameState state = NewState();
        state.Data.Balance.Audience = new AudienceBalanceDef();
        AnimeWork work = Season(state, "关闭");
        Episode first = work.Episodes[0];
        first.Quality.Add(1);
        first.OverallQuality = 45;
        HeatSystem.OnEpisodeAired(state, work, first);
        Assert.Equal((long)state.Data.Balance.Heat.BaseViewers * work.Hype / 1000, work.PremiereViewers);
        Assert.Equal(0, work.PremierePool);
        Assert.Equal(string.Empty, work.Relation);
        Assert.Equal(1000, DemographicSystem.SpendPermille(state, work));
    }

    // ---- 工具 ----

    private static void Air(GameState state, AnimeWork work, Episode e)
    {
        e.DeliveryStatus = DeliveryStatus.Aired;
        e.Quality.Add(1);
        e.OverallQuality = 45;
        HeatSystem.OnEpisodeAired(state, work, e);
    }

    private static void AirAll(AnimeWork work)
    {
        foreach (Episode e in work.Episodes)
        {
            e.DeliveryStatus = DeliveryStatus.Aired;
        }
    }

    /// <summary>主角 + 若干主要角色，季构成全是日常（关系回由 Pair 指定）。</summary>
    private static AnimeWork Custom(GameState state, string title, CharacterPosition lead, CharacterPosition[] mains)
    {
        AnimeWork work = ProductionSetup.CreateWork(state, title, ScenarioSetup.StandardPreweeks + 1, ScenarioSetup.DefaultSeason.Select(_ => EpisodeTypeIds.Daily).ToArray());
        Character l = state.AddCharacter(title + "主角", "core:genki");
        l.Position = lead;
        ProductionSetup.AddToCast(state, work, l.Id, CastRole.Lead);
        for (int i = 0; i < mains.Length; i++)
        {
            Character c = state.AddCharacter(title + i, "core:kuudere");
            c.Position = mains[i];
            ProductionSetup.AddToCast(state, work, c.Id, CastRole.Main);
        }

        return work;
    }

    /// <summary>把第 2、3… 话改成关系回：参数两两一组是演员表下标。全部标为已播。</summary>
    private static void Pair(GameState state, AnimeWork work, params int[] castIndexes)
    {
        for (int k = 0; k * 2 + 1 < castIndexes.Length; k++)
        {
            Episode e = work.Episodes[k + 1];
            e.EpisodeTypeId = EpisodeTypeIds.Relationship;
            ProductionSetup.SetFeatured(state, work, e, work.Cast[castIndexes[k * 2]].CharacterId, work.Cast[castIndexes[k * 2 + 1]].CharacterId);
        }

        AirAll(work);
    }
}
