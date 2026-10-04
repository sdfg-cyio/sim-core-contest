using System.Collections.Generic;
using System.Linq;
using AnimeStudio.Core.Content;
using AnimeStudio.Core.Data;
using AnimeStudio.Core.Model;
using AnimeStudio.Core.Rules;
using AnimeStudio.Core.Sim;
using Xunit;

namespace AnimeStudio.Core.Tests;

/// <summary>
/// v0.24.2 验收：年代过滤；条数随观众变；最贴合本话的句子保证出现；话位 / 年份 / 质量差 / 受众占比条件；
/// 句子少的模板不刷屏。全部只读，不影响模拟。
/// </summary>
public class CommentFeedTests
{
    private const ulong Seed = 20260926UL;

    [Fact]
    public void Years_FilterTemplatesByAirYear()
    {
        (GameState state, AnimeWork work) = RunSeason();
        CommentTemplateDef generic = state.Data.CommentTemplates.Find(t => t.Id == "core:d_generic")!;
        Episode ep = work.Episodes.Find(e => e.EpisodeNo == 2)!;
        Assert.Contains(Danmaku(state, work, ep), c => c.TemplateId == generic.Id);

        generic.Years.AddRange(new[] { 1980, 1985 });
        Assert.DoesNotContain(Danmaku(state, work, ep), c => c.TemplateId == generic.Id);
        int year = CommentGenerator.AirYear(state, work, ep);
        generic.Years.Clear();
        generic.Years.AddRange(new[] { year, year });
        Assert.Contains(Danmaku(state, work, ep), c => c.TemplateId == generic.Id);
    }

    [Fact]
    public void DanmakuCount_FollowsViewers_CappedByMaterial()
    {
        GameData data = TestEnv.LoadRealData();
        // 素材充足（1000 句）：冷门 15、30 万 24、100 万 40、爆款封顶 60
        Assert.Equal(15, CommentGenerator.DanmakuTarget(data, 0, 1000));
        Assert.Equal(24, CommentGenerator.DanmakuTarget(data, 30, 1000));
        Assert.Equal(40, CommentGenerator.DanmakuTarget(data, 100, 1000));
        Assert.Equal(60, CommentGenerator.DanmakuTarget(data, 900, 1000));
        // 素材少：封顶在可用句子的一半，但不少于旧口径 8 条
        Assert.Equal(20, CommentGenerator.DanmakuTarget(data, 900, 40));
        Assert.Equal(CommentGenerator.DanmakuCount, CommentGenerator.DanmakuTarget(data, 900, 6));

        (GameState state, AnimeWork work) = RunSeason();
        Episode ep = work.Episodes.Find(e => e.EpisodeNo == 5)!;
        Assert.True(CommentGenerator.ForEpisode(state, work, ep).Danmaku.Count >= CommentGenerator.DanmakuCount);
    }

    [Fact]
    public void MostSpecificLine_IsGuaranteed_AndPositionFlagsWork()
    {
        (GameState state, AnimeWork work) = RunSeason();
        // 把一条通用弹幕改成「首话专属」（具体度 2）：首话每次刷新都必须出现，第二话不出现
        CommentTemplateDef t = state.Data.CommentTemplates.Find(x => x.Id == "core:d_trivia")!;
        t.Conditions.Add(new ConditionDef { Type = "episodeFlag", Id = "first" });
        t.Conditions.Add(new ConditionDef { Type = "compare", Field = "studio.year", Op = ">=", Value = 1990 });
        Episode first = work.Episodes.Find(e => e.EpisodeNo == 1)!;
        Episode second = work.Episodes.Find(e => e.EpisodeNo == 2)!;
        for (int salt = 0; salt < 10; salt++)
        {
            Assert.Contains(CommentGenerator.ForEpisode(state, work, first, salt).Danmaku, c => c.TemplateId == t.Id);
            Assert.DoesNotContain(CommentGenerator.ForEpisode(state, work, second, salt).Danmaku, c => c.TemplateId == t.Id);
        }
    }

    [Fact]
    public void NewAtoms_LastEpisode_QualityDelta_AudienceShare()
    {
        (GameState state, AnimeWork work) = RunSeason();
        Episode last = work.Episodes.Where(e => e.EpisodeNo > 0).OrderBy(e => e.EpisodeNo).Last();
        Episode prev = work.Episodes.Find(e => e.EpisodeNo == last.EpisodeNo - 1)!;
        var ctx = new RuleContext(state) { Work = work, Episode = last };
        Assert.True(Holds(ctx, new ConditionDef { Type = "episodeFlag", Id = "last" }));
        Assert.False(Holds(new RuleContext(state) { Work = work, Episode = prev }, new ConditionDef { Type = "episodeFlag", Id = "last" }));
        Assert.True(Holds(new RuleContext(state) { Work = work, Episode = prev }, new ConditionDef { Type = "episodeFlag", Id = "penultimate" }));
        Assert.True(Holds(ctx, Cmp("work.totalEpisodes", "==", last.EpisodeNo)));
        Assert.True(Holds(ctx, Cmp("episode.qualityDelta", "==", last.OverallQuality - prev.OverallQuality)));
        Assert.True(Holds(ctx, Cmp("studio.year", "==", CommentGenerator.AirYear(state, work, last))));

        // 受众占比：各人群合计约 1000‰；JK × 恐龙里宅男占比高于海外
        List<string> groups = state.Data.Balance.Audience.Groups.Select(g => g.Id).ToList();
        int sum = 0;
        foreach (string g in groups)
        {
            int v = Enumerable.Range(0, 1001).First(x => !Holds(ctx, Cmp("audience." + g, ">", x)));
            sum += v;
        }

        Assert.InRange(sum, 1000 - groups.Count, 1000);
        Assert.True(Holds(ctx, Cmp("audience.otakuM", ">", 0)));
    }

    [Fact]
    public void Loader_RejectsBadYearsAndUnknownAudienceGroup()
    {
        GameData data = TestEnv.LoadRealData();
        var bad = new ConditionDef { Type = "compare", Field = "audience.martians", Op = ">", Value = 0 };
        var good = new ConditionDef { Type = "compare", Field = "audience.kids", Op = ">", Value = 0 };
        Assert.NotNull(RuleEngine.GetAtom("compare")!.Validate(bad, data));
        Assert.Null(RuleEngine.GetAtom("compare")!.Validate(good, data));
        Assert.False(new CommentTemplateDef { Years = { 2000, 2010 } }.InYear(1999));
        Assert.True(new CommentTemplateDef { Years = { 2000, 2010 } }.InYear(2010));
        Assert.True(new CommentTemplateDef().InYear(1900));
    }

    [Fact]
    public void FewLineTemplates_DoNotFloodTheSeason()
    {
        (GameState state, AnimeWork work) = RunSeason();
        var counts = new Dictionary<string, int>();
        int total = 0;
        foreach (Episode ep in work.Episodes.Where(e => e.EpisodeNo > 0))
        {
            foreach (Comment c in CommentGenerator.ForEpisode(state, work, ep).Danmaku)
            {
                counts[c.Text] = counts.TryGetValue(c.Text, out int n) ? n + 1 : 1;
                total++;
            }
        }

        int episodes = work.Episodes.Count(e => e.EpisodeNo > 0);
        // 同一句不能每话都出现（追番时最刺眼的重复）
        Assert.All(counts, kv => Assert.True(kv.Value < episodes, $"「{kv.Key}」出现 {kv.Value} 次 / {episodes} 话"));
        Assert.True(total >= episodes * CommentGenerator.DanmakuCount);
    }

    private static bool Holds(RuleContext ctx, ConditionDef c) => RuleEngine.Evaluate(ctx, new List<ConditionDef> { c });

    private static ConditionDef Cmp(string field, string op, int value) => new() { Type = "compare", Field = field, Op = op, Value = value };

    private static List<Comment> Danmaku(GameState state, AnimeWork work, Episode ep)
    {
        var all = new List<Comment>();
        for (int salt = 0; salt < 20; salt++)
        {
            all.AddRange(CommentGenerator.ForEpisode(state, work, ep, salt).Danmaku);
        }

        return all;
    }

    private static (GameState, AnimeWork) RunSeason()
    {
        var state = new GameState(2003, Seed, TestEnv.LoadRealData());
        ScenarioSetup.AddStandardTeam(state);
        AnimeWork work = ScenarioSetup.CreateSeason(state, "评论", ScenarioSetup.StandardPreweeks);
        var sim = new Simulation(state);
        for (int i = 0; i < 120 && !work.Evaluated; i++)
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
}
