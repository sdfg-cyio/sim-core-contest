using System.Collections.Generic;
using System.Linq;
using AnimeStudio.Core.Data;
using AnimeStudio.Core.Model;
using AnimeStudio.Core.Rules;
using AnimeStudio.Core.Sim;
using Xunit;

namespace AnimeStudio.Core.Tests;

/// <summary>v0.35 题材扩充：26 → 83 个题材、大类标记、对手覆盖、现实年份门槛进竞争 / 潮流 / 委托。</summary>
public class GenreExpansionTests
{
    [Trait("Data", "Full")]
    [Fact]
    public void Data_83Genres_EachHasCategory_Text_RivalAndResearch()
    {
        GameData data = TestEnv.LoadRealData();
        Assert.Equal(83, data.Elements.Count);
        foreach (ElementDef e in data.Elements)
        {
            Assert.True(ElementCategories.IsValid(e.Category), e.Id);
            Assert.True(data.Text.Has($"element.{e.Id}.noun") && data.Text.Has($"element.{e.Id}.scene"), e.Id);
            Assert.Equal(1000, e.Mood.Values.Sum());
            Assert.NotNull(ResearchSystem.GenreItem(data, e.Id));
            string bare = e.Id.Substring(e.Id.IndexOf(':') + 1);
            Assert.Contains(data.Rivals.Studios, s => s.Genres.ContainsKey(bare) || s.Genres.ContainsKey(e.Id)); // 每个题材至少一家对手偏好它
        }

        // 12 个大类都有题材
        Assert.All(ElementCategories.All, c => Assert.Contains(data.Elements, e => e.Category == c.Id));
    }

    [Trait("Data", "Full")]
    [Fact]
    public void ElementCategory_Atom_MatchesAnyGenreOfWork()
    {
        var state = new GameState(2003, 1, TestEnv.LoadRealData());
        var work = new AnimeWork { Id = 1 };
        work.ElementIds.Add("core:jk");
        work.ElementIds.Add("core:basketball");
        var ctx = new RuleContext(state) { Work = work };
        Assert.True(RuleEngine.Evaluate(ctx, new ConditionDef { Type = "elementCategory", Id = "sports" }));
        Assert.True(RuleEngine.Evaluate(ctx, new ConditionDef { Type = "elementCategory", Id = "life" }));
        Assert.False(RuleEngine.Evaluate(ctx, new ConditionDef { Type = "elementCategory", Id = "horror" }));
        Assert.Equal("题材属于运动类", Content.IncidentCatalog.Condition(state.Data, new ConditionDef { Type = "elementCategory", Id = "sports" }));
    }

    [Trait("Data", "Full")]
    [Fact]
    public void RealWorldCount_GrowsWithYear()
    {
        GameData data = TestEnv.LoadRealData();
        int Count(int year) => ResearchSystem.RealWorldCount(new GameState(year, 1, data));
        Assert.True(Count(2003) < Count(2020));
        Assert.Equal(83, Count(2030));
        Assert.Equal(83 - 19, Count(2003)); // 首次年份晚于 2003 的 19 个（新 14 个 + 乐队、萌宠、职场、武侠、仙侠）
    }

    [Fact]
    public void Fashion_And_Commissions_UseOnlyExistingGenres()
    {
        GameState state = NewGame.Create(TestEnv.LoadRealData(), 7UL, 2003, StartType.Standard);
        state.BankEnabled = false; // 只看业界，不立项，别破产
        var sim = new Simulation(state);
        var trends = new HashSet<string>();
        for (int i = 0; i < 60; i++)
        {
            sim.AdvanceWeek();
            state.PendingEvents.Clear();
            state.PendingIncidents.Clear();
            while (state.PendingDecisions.Count > 0)
            {
                sim.ApplyCommand(new ResolveDeadlineCommand { DecisionId = state.PendingDecisions[0].Id, Option = DropOption.Delay });
            }

            if (state.Market?.Fashion is { } f)
            {
                trends.Add(f.Explicit);
                trends.Add(f.Hidden);
                trends.Add(f.Cold);
            }

            foreach (Commission o in state.Commissions)
            {
                if (o.ElementId.Length > 0)
                {
                    Assert.True(ResearchSystem.RealWorldAvailable(state, o.ElementId), o.ElementId);
                }
            }

            Assert.All(state.Market!.Works.Where(w => w.GreenlitWeek == state.WeekIndex), w =>
                Assert.All(w.ElementIds, id => Assert.True(ResearchSystem.RealWorldAvailable(state, id), id)));
        }

        trends.Remove(string.Empty);
        Assert.NotEmpty(trends);
        Assert.DoesNotContain("core:zombie", trends);
        Assert.DoesNotContain("core:figure_skating", trends);
    }

    [Trait("Data", "Full")]
    [Fact]
    public void Rivals_SpreadAcrossManyGenres_NoGenreTakesOver()
    {
        GameState state = NewGame.Create(TestEnv.LoadRealData(), 11UL, 2003, StartType.Standard, research: false);
        state.BankEnabled = false;
        var sim = new Simulation(state);
        for (int i = 0; i < 48 * 5; i++)
        {
            sim.AdvanceWeek();
            state.PendingEvents.Clear();
            state.PendingIncidents.Clear();
            state.PendingDecisions.Clear();
        }

        var count = new Dictionary<string, int>();
        foreach (RivalWork w in state.Market!.Works)
        {
            if (w.ElementIds.Count > 0)
            {
                count[w.ElementIds[0]] = count.TryGetValue(w.ElementIds[0], out int c) ? c + 1 : 1;
            }
        }

        int total = count.Values.Sum();
        Assert.True(count.Count >= 40, $"5 年里对手主题材只用了 {count.Count} 种");
        Assert.True(count.Values.Max() * 1000 / total < 120, $"最多的题材占 {count.Values.Max() * 1000 / total}‰");
    }
}
