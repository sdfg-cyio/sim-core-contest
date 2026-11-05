using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AnimeStudio.Core.Content;
using AnimeStudio.Core.Data;
using AnimeStudio.Core.Model;
using AnimeStudio.Core.Sim;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Xunit;

namespace AnimeStudio.Core.Tests;

/// <summary>
/// v0.10 验收：每条评论都能追溯到模拟事实；评论生成不影响模拟；同一输入同一评论，刷新会变；
/// 评论反映事实（神作画 / 崩坏 / 事件 / 总集篇）；碰撞模板同时取两个题材；播出类事件可追溯。
/// </summary>
public class CommentTests
{
    private const ulong Seed = 20260926UL;

    [Fact]
    public void AllComments_AreTraceable_AndGeneratingThemDoesNotTouchState()
    {
        (GameState state, AnimeWork work) = RunSeason(ScenarioSetup.AddStandardTeam, ScenarioSetup.StandardPreweeks, null);
        string before = JsonConvert.SerializeObject(state.Capture());
        int total = 0;

        foreach (Episode episode in work.Episodes)
        {
            for (int salt = 0; salt < 20; salt++)
            {
                foreach (Comment c in CommentGenerator.ForEpisode(state, work, episode, salt).All())
                {
                    total++;
                    AssertTraceable(state, c);
                }
            }
        }

        foreach (Comment c in CommentGenerator.ForWork(state, work).All())
        {
            AssertTraceable(state, c);
        }

        Assert.True(total > 1000);
        Assert.Equal(before, JsonConvert.SerializeObject(state.Capture())); // ContentRng 与其他状态都没动
    }

    [Fact]
    public void SameSalt_IsDeterministic_RefreshChangesComments_SceneIsStable()
    {
        (GameState state, AnimeWork work) = RunSeason(ScenarioSetup.AddStandardTeam, ScenarioSetup.StandardPreweeks, null);
        Episode ep = work.Episodes[3];

        string a = Texts(CommentGenerator.ForEpisode(state, work, ep, 7));
        string b = Texts(CommentGenerator.ForEpisode(ForecastSystem.Clone(state), work, ep, 7));
        string c = Texts(CommentGenerator.ForEpisode(state, work, ep, 8));

        Assert.Equal(a, b);
        Assert.NotEqual(a, c);
        Assert.Equal(CommentGenerator.ForEpisode(state, work, ep, 7).Scene, CommentGenerator.ForEpisode(state, work, ep, 8).Scene);
        Assert.Contains("纪子", CommentGenerator.SceneFor(state, work, ep)); // 第 4 话是纪子的角色回
    }

    [Trait("Data", "Full")]
    [Fact]
    public void Comments_ReflectEpisodeFacts()
    {
        (GameState state, AnimeWork work) = RunSeason(ScenarioSetup.AddStandardTeam, ScenarioSetup.StandardPreweeks, null);
        Episode ep = work.Episodes.Find(e => !e.GodAnimation && !e.Breakdown && e.EpisodeNo > 0)!;
        string[] breakdownTemplates = { "core:d_breakdown", "core:c_breakdown", "core:t_breakdown" };

        Assert.DoesNotContain(Templates(state, work, ep), id => breakdownTemplates.Contains(id));

        ep.Breakdown = true; // 只改内容层的输入：生成器按事实出评论
        List<string> broken = Templates(state, work, ep);
        Assert.Contains(broken, id => breakdownTemplates.Contains(id));

        ep.Breakdown = false;
        ep.GodAnimation = true;
        Comment god = AllComments(state, work, ep).First(c => c.TemplateId == "core:c_god_staff");
        Employee staff = state.Employees.Find(e => god.Facts.Contains($"employee:{e.Id}"))!;
        Assert.NotNull(staff);
        Assert.Contains(staff.Name, god.Text); // 神作画点名的是这话作画贡献最多的人
    }

    [Fact]
    public void CollisionTemplate_UsesBothElements_AndSingleElementNeverLeavesPlaceholders()
    {
        (GameState state, AnimeWork work) = RunSeason(ScenarioSetup.AddStandardTeam, ScenarioSetup.StandardPreweeks, null);
        Episode ep = work.Episodes[0];

        Comment collision = AllComments(state, work, ep).First(c => c.TemplateId == "core:c_collision");
        Assert.Contains("element:core:jk", collision.Facts);
        Assert.Contains("element:core:dinosaur", collision.Facts);

        work.ElementIds.RemoveAt(1);
        List<Comment> single = AllComments(state, work, ep);
        Assert.DoesNotContain(single, c => c.TemplateId == "core:c_collision");
        Assert.All(single, c => Assert.DoesNotContain("{", c.Text));

        work.ElementIds.Clear();
        Assert.All(AllComments(state, work, ep), c => Assert.DoesNotContain("{", c.Text));
        Assert.Equal(string.Empty, CommentGenerator.SceneFor(state, work, ep));
    }

    [Trait("Data", "Full")]
    [Fact]
    public void RecapEpisode_GetsRecapComments()
    {
        (GameState state, AnimeWork work) = RunSeason(ScenarioSetup.AddMinimumTeam, 12, null, DropOption.Recap);
        Episode recap = work.Episodes.Find(e => e.EpisodeNo == 0)!;
        Assert.NotNull(recap);

        List<string> ids = Templates(state, work, recap);
        Assert.Contains(ids, id => id is "core:d_recap" or "core:c_recap");
        Assert.DoesNotContain(ids, id => id == "core:d_featured");
    }

    [Trait("Data", "Full")]
    [Fact]
    public void OvertimeSeason_IncidentsReachTheCommentSection_AndAiredIncidentsAreTraceable()
    {
        (GameState state, AnimeWork work) = RunSeason(ScenarioSetup.AddStandardTeam, ScenarioSetup.StandardPreweeks,
            s => s.Employees.ForEach(e => e.IsOvertime = true));

        Comment? overwork = null;
        foreach (Episode ep in work.Episodes)
        {
            overwork ??= AllComments(state, work, ep).Find(c => c.TemplateId == "core:c_overwork");
        }

        Assert.NotNull(overwork);
        Assert.Contains(overwork!.Facts, f => f.StartsWith("incident:", StringComparison.Ordinal));
        int incidentId = int.Parse(overwork.Facts.First(f => f.StartsWith("incident:", StringComparison.Ordinal)).Substring(9));
        Assert.Equal("test:collapse_from_overwork", state.IncidentLog.Find(i => i.Id == incidentId)!.IncidentId);

        // 最终话播出那周触发的事件还在待处理列表里（下次推进才自动结算）。
        PendingIncident backlash = state.IncidentLog.Concat(state.PendingIncidents).First(i => i.IncidentId == "test:breakdown_backlash");
        Assert.NotNull(backlash);
        Episode broken = work.Episodes.Find(e => e.EpisodeId == backlash.EpisodeId)!;
        Assert.True(broken.Breakdown);
        Assert.Equal(broken.ForcedDelivery || broken.Unfinished ? "schedule" : "staffing", backlash.Cause);
    }

    /// <summary>v0.19：连播好评（平台推荐）要质量真的好——签了中坚声优的标准季会触发，追溯到人员配置。</summary>
    [Trait("Data", "Full")]
    [Fact]
    public void GoodSeason_TriggersPlatformPush()
    {
        (GameState state, AnimeWork _) = RunSeason(ScenarioSetup.AddStandardTeam, ScenarioSetup.StandardPreweeks,
            s => ScenarioSetup.CastVoices(s, s.Works[0], "mid", 1000));
        Assert.Contains(state.IncidentLog.Concat(state.PendingIncidents), i => i.IncidentId == "test:platform_push" && i.Cause == "staffing");
    }

    [Fact]
    public void WorkEffects_FundsGoToTheLedger_CastAttentionScales()
    {
        (GameState state, AnimeWork work) = RunSeason(ScenarioSetup.AddStandardTeam, ScenarioSetup.StandardPreweeks, null);
        long funds = state.Funds;
        long cost = work.Cost;
        Character lead = state.GetCharacter(work.Cast[0].CharacterId)!;
        int attention = lead.Attention;
        var incident = new PendingIncident
        {
            Id = 9000, IncidentId = "test:breakdown_backlash", WorkId = work.Id, TeamId = work.TeamId,
            EpisodeId = work.Episodes[0].EpisodeId, Cause = "staffing",
        };
        state.PendingIncidents.Add(incident);

        IncidentSystem.Resolve(state, incident, "apologize", autoResolved: false);

        Assert.Equal(funds - 120, state.Funds);
        Assert.Equal(cost + 120, work.Cost);
        Assert.Equal(attention - attention * 50 / 1000, lead.Attention);
    }

    [Fact]
    public void TextTable_QualifiesKeys_AndBadTemplatesAreRejected()
    {
        GameData data = TestEnv.LoadRealData();
        Assert.True(data.Text.Has("element.core:dinosaur.noun"));
        Assert.True(data.Text.Has("template.core:c_collision"));
        Assert.Equal("史前", data.Text.Name("element", "core:dinosaur", "?")); // v0.35 显示名按终版题材表

        string temp = Path.Combine(Path.GetTempPath(), "anime-comments-" + Guid.NewGuid().ToString("N"));
        CopyDir(Path.Combine(TestEnv.FindRepoRoot(), "data"), temp);
        try
        {
            string templatesPath = Path.Combine(temp, "comment_templates.json");
            var templates = JObject.Parse(File.ReadAllText(templatesPath));
            var list = (JArray)templates["commentTemplates"]!;
            list[0]!["channel"] = "radio";
            list[1]!["trigger"]!["type"] = "evaluation"; // episode 作用域不能用 work 的触发
            list.Add(new JObject { ["id"] = "no_text", ["channel"] = "comment", ["trigger"] = new JObject { ["type"] = "always" } });
            File.WriteAllText(templatesPath, templates.ToString());

            string langPath = Path.Combine(temp, "lang", "zh-CN.json");
            var lang = JObject.Parse(File.ReadAllText(langPath));
            lang["templates"]!["c_trivia"] = new JArray("{elemC.noun} 不存在");
            ((JObject)lang["elements"]!["band"]!).Remove("scene");
            File.WriteAllText(langPath, lang.ToString());

            DataLoadResult result = DataLoader.Load(temp);

            Assert.False(result.Ok);
            Assert.Contains(result.Errors, e => e.Contains("channel \"radio\""));
            Assert.Contains(result.Errors, e => e.Contains("\"evaluation\" 在 episode 作用域下不合法"));
            Assert.Contains(result.Errors, e => e.Contains("template.core:no_text"));
            Assert.Contains(result.Errors, e => e.Contains("{elemC.noun}"));
            Assert.Contains(result.Errors, e => e.Contains("element.core:band.scene"));
        }
        finally
        {
            Directory.Delete(temp, recursive: true);
        }
    }

    // ---- 工具 ----

    private static void AssertTraceable(GameState state, Comment c)
    {
        Assert.NotEmpty(c.Facts);
        Assert.All(c.Facts, f => Assert.True(CommentGenerator.IsResolvable(state, f), $"追溯失败：{f}（{c.TemplateId}：{c.Text}）"));
        Assert.False(string.IsNullOrWhiteSpace(c.Text));
        Assert.DoesNotContain("{", c.Text);
    }

    private static List<Comment> AllComments(GameState state, AnimeWork work, Episode ep)
    {
        var result = new List<Comment>();
        for (int salt = 0; salt < 30; salt++)
        {
            result.AddRange(CommentGenerator.ForEpisode(state, work, ep, salt).All());
        }

        return result;
    }

    private static List<string> Templates(GameState state, AnimeWork work, Episode ep) =>
        AllComments(state, work, ep).Select(c => c.TemplateId).Distinct().ToList();

    private static string Texts(CommentFeed feed) => string.Join("|", feed.All().Select(c => c.Text));

    private static (GameState, AnimeWork) RunSeason(
        Action<GameState> team, int preweeks, Action<GameState>? tweak, DropOption onDrop = DropOption.Delay)
    {
        GameData data = TestEnv.LoadWithTestIncidents();
        data.Rivals.Competition.Enabled = false; // 这里验证事件 → 评论的链路，固定住质量（不受同季竞品影响）
        var state = new GameState(2003, Seed, data);
        team(state);
        AnimeWork work = ScenarioSetup.CreateSeason(state, "评论", preweeks);
        tweak?.Invoke(state);
        var sim = new Simulation(state);
        for (int i = 0; i < 120 && !work.Evaluated; i++)
        {
            sim.AdvanceWeek();
            state.PendingEvents.Clear();
            while (state.PendingDecisions.Count > 0)
            {
                sim.ApplyCommand(new ResolveDeadlineCommand { DecisionId = state.PendingDecisions[0].Id, Option = onDrop });
            }
        }

        Assert.True(work.Evaluated);
        return (state, work);
    }

    private static void CopyDir(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (string file in Directory.GetFiles(from))
        {
            File.Copy(file, Path.Combine(to, Path.GetFileName(file)));
        }

        foreach (string dir in Directory.GetDirectories(from))
        {
            CopyDir(dir, Path.Combine(to, Path.GetFileName(dir)));
        }
    }
}
