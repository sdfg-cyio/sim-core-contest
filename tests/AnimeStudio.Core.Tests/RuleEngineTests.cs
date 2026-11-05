using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AnimeStudio.Core.Common;
using AnimeStudio.Core.Content;
using AnimeStudio.Core.Data;
using AnimeStudio.Core.Model;
using AnimeStudio.Core.Rules;
using AnimeStudio.Core.Sim;
using Newtonsoft.Json.Linq;
using Xunit;

namespace AnimeStudio.Core.Tests;

/// <summary>
/// v0.11 规则引擎：原子条件、all / any / not、具体度、调试说明、校验；
/// 评论 / 事件 / 观众印象三处接入；条件不成立时事件不消耗随机数。只用构造状态和少量场景，不做批量模拟。
/// </summary>
public class RuleEngineTests
{
    private const ulong Seed = 20260926UL;

    [Fact]
    public void Atoms_And_Combinators_Evaluate()
    {
        (GameState state, AnimeWork work) = Setup();
        Episode ep = work.Episodes[3]; // 角色回·纪子
        var ctx = new RuleContext(state) { Work = work, Episode = ep, Character = state.GetCharacter(work.Cast[0].CharacterId) };

        Assert.True(Eval(ctx, Atom("element", "core:dinosaur")));
        Assert.False(Eval(ctx, Atom("element", "core:mecha")));
        Assert.True(Eval(ctx, new ConditionDef { Type = "castPersonality", Id = "core:airhead", Role = "lead" }));
        Assert.False(Eval(ctx, new ConditionDef { Type = "castPersonality", Id = "core:kuudere", Role = "lead" }));
        Assert.True(Eval(ctx, new ConditionDef { Type = "castPersonality", Id = "core:kuudere", Role = "core" }));
        Assert.True(Eval(ctx, new ConditionDef { Type = "castPersonality", Id = "core:kuudere", Role = "partner" }));
        Assert.True(Eval(ctx, Atom("featuredPersonality", "core:airhead")));
        Assert.True(Eval(ctx, Atom("characterPersonality", "core:airhead")));
        Assert.True(Eval(ctx, new ConditionDef { Type = "castRole", Role = "mascot" }));
        Assert.False(Eval(ctx, new ConditionDef { Type = "castRole", Role = "villain" }));
        Assert.True(Eval(ctx, new ConditionDef { Type = "characterRole", Role = "lead" }));
        Assert.True(Eval(ctx, Atom("episodeType", EpisodeTypeIds.Character)));
        Assert.True(Eval(ctx, new ConditionDef { Type = "episodeTag", Tag = "character-focus" }));
        Assert.True(Eval(ctx, Atom("episodeFlag", "featured")));
        Assert.False(Eval(ctx, Atom("episodeFlag", "pair")));
        Assert.True(Eval(ctx, new ConditionDef { Type = "compare", Field = "episode.no", Op = "==", Value = 4 }));
        Assert.True(Eval(ctx, new ConditionDef { Type = "compare", Field = "studio.funds", Op = ">", Value = 0 }));

        // 缺少对象：依赖员工的条件不成立，not 包住成立。
        Assert.False(Eval(ctx, Atom("employeeTrait", "perfectionist")));
        Assert.True(Eval(ctx, new ConditionDef { Not = Atom("employeeTrait", "perfectionist") }));

        var combo = new ConditionDef
        {
            All = new List<ConditionDef>
            {
                Atom("element", "core:jk"),
                new() { Any = new List<ConditionDef> { Atom("element", "core:mecha"), Atom("featuredPersonality", "core:airhead") } },
                new() { Not = Atom("episodeFlag", "breakdown") },
            },
        };
        Assert.True(Eval(ctx, combo));
        Assert.Equal(3, RuleEngine.Specificity(new[] { combo })); // any 按最不具体的分支算 1
        Assert.Equal(new[] { "core:jk" }, RuleEngine.RequiredElements(new[] { combo }));

        List<string> explain = RuleEngine.Explain(ctx, new[] { combo });
        Assert.Contains(explain, l => l.Contains("✓ element id=core:jk"));
        Assert.Contains(explain, l => l.Contains("✗ element id=core:mecha"));
    }

    [Trait("Data", "Full")]
    [Fact]
    public void Loader_QualifiesConditionIds_AndRejectsBadConditions()
    {
        GameData data = TestEnv.LoadRealData();
        CommentTemplateDef combo = data.CommentTemplates.Find(t => t.Id == "core:x_jk_dino_airhead_rushed")!;
        Assert.Contains(combo.Conditions, c => c.Type == "element" && c.Id == "core:dinosaur");
        Assert.Contains(combo.Conditions, c => c.Type == "castPersonality" && c.Id == "core:airhead");
        // 特质 id 不是内容 ID，不补命名空间（事件在示例包里）。
        Assert.Contains(TestEnv.LoadWithTestIncidents().GetIncident("test:perfectionist_redo")!.Conditions,
            c => c.Type == "employeeTrait" && c.Id == "perfectionist");

        string temp = Path.Combine(Path.GetTempPath(), "anime-rules-" + Guid.NewGuid().ToString("N"));
        CopyDir(Path.Combine(TestEnv.FindRepoRoot(), "data"), temp);
        try
        {
            string path = Path.Combine(temp, "comment_templates.json");
            var root = JObject.Parse(File.ReadAllText(path));
            var list = (JArray)root["commentTemplates"]!;
            list[0]!["conditions"] = new JArray(
                new JObject { ["type"] = "moonPhase" },
                new JObject { ["type"] = "element", ["id"] = "atlantis" },
                new JObject { ["type"] = "compare", ["field"] = "work.vibes", ["op"] = ">=", ["value"] = 1 },
                new JObject { ["type"] = "element", ["id"] = "jk", ["all"] = new JArray() });
            File.WriteAllText(path, root.ToString());
            string langPath = Path.Combine(temp, "lang", "zh-CN.json");
            var lang = JObject.Parse(File.ReadAllText(langPath));
            lang["templates"]!["c_trivia"] = new JArray("{elem:atlantis.noun}", "{elem:dinosaur.smell}");
            File.WriteAllText(langPath, lang.ToString());

            DataLoadResult result = DataLoader.Load(temp);

            Assert.False(result.Ok);
            Assert.Contains(result.Errors, e => e.Contains("未知条件类型 \"moonPhase\""));
            Assert.Contains(result.Errors, e => e.Contains("题材元素不存在：core:atlantis"));
            Assert.Contains(result.Errors, e => e.Contains("未知字段 work.vibes"));
            Assert.Contains(result.Errors, e => e.Contains("恰好是 all / any / not / type 之一"));
            Assert.Contains(result.Errors, e => e.Contains("不存在的题材 core:atlantis"));
            Assert.Contains(result.Errors, e => e.Contains("{elem:dinosaur.smell}") && e.Contains("字段不合法"));
        }
        finally
        {
            Directory.Delete(temp, recursive: true);
        }
    }

    [Trait("Data", "Full")]
    [Fact]
    public void ComboComment_AppearsOnlyForItsExactCombination()
    {
        const string combo = "core:x_jk_dino_airhead_rushed";
        (GameState state, AnimeWork work) = Setup();
        Episode ep = work.Episodes[2];
        SettleManually(ep, 55, forced: true);

        List<Comment> hits = Comments(state, work, ep).FindAll(c => c.TemplateId == combo);
        Assert.NotEmpty(hits);
        Assert.Contains(hits, c => c.Text.Contains("纪子") && c.Facts.Contains($"character:{work.Cast[0].CharacterId}"));
        Comment hit = hits[0];
        Assert.Contains("element:core:dinosaur", hit.Facts);
        Assert.All(hit.Facts, f => Assert.True(CommentGenerator.IsResolvable(state, f), f));

        ep.ForcedDelivery = false; // 不是赶工
        Assert.DoesNotContain(Comments(state, work, ep), c => c.TemplateId == combo);

        ep.ForcedDelivery = true;
        work.ElementIds.Remove("core:dinosaur"); // 没有恐龙
        Assert.DoesNotContain(Comments(state, work, ep), c => c.TemplateId == combo);

        work.ElementIds.Add("core:dinosaur");
        state.GetCharacter(work.Cast[0].CharacterId)!.Design.PersonalityId = "core:genki"; // 女主不是天然呆
        Assert.DoesNotContain(Comments(state, work, ep), c => c.TemplateId == combo);
    }

    [Trait("Data", "Full")]
    [Fact]
    public void MoreSpecificTemplates_ArePickedMoreOften()
    {
        (GameState state, AnimeWork work) = Setup();
        Episode ep = work.Episodes[2];
        SettleManually(ep, 55, forced: true);
        CommentTemplateDef combo = state.Data.CommentTemplates.Find(t => t.Id == "core:x_jk_dino_airhead_rushed")!;
        CommentTemplateDef generic = state.Data.CommentTemplates.Find(t => t.Id == "core:c_forced")!;
        Assert.Equal(20, combo.Weight);
        Assert.Equal(12, generic.Weight);

        int comboCount = Comments(state, work, ep).Count(c => c.TemplateId == combo.Id);
        int genericCount = Comments(state, work, ep).Count(c => c.TemplateId == generic.Id);
        Assert.True(comboCount > genericCount, $"条件 3 个的专属评论（权重 ×4）应比通用赶工评论更常见：{comboCount} vs {genericCount}");
    }

    [Trait("Data", "Full")]
    [Fact]
    public void TemplateIndex_OnlyReturnsTemplatesForTheWorksElements()
    {
        GameData data = TestEnv.LoadRealData();
        int mecha = data.CommentTemplates.FindIndex(t => t.Id == "core:x_mecha_breakdown");
        int dino = data.CommentTemplates.FindIndex(t => t.Id == "core:x_dino_sakuga");
        int generic = data.CommentTemplates.FindIndex(t => t.Id == "core:c_collision");

        List<int> jkDino = data.CommentTemplateCandidates(new[] { "core:jk", "core:dinosaur" });
        Assert.Contains(dino, jkDino);
        Assert.Contains(generic, jkDino);
        Assert.DoesNotContain(mecha, jkDino);
        Assert.Contains(mecha, data.CommentTemplateCandidates(new[] { "core:mecha" }));
        Assert.Equal(jkDino.OrderBy(i => i), jkDino); // 保持文件顺序
    }

    [Fact]
    public void IncidentConditions_GateTrigger_AndDoNotConsumeRngWhenFalse()
    {
        // 没有特质：条件不成立，不触发，EventRng 与没有这个事件时完全相同。
        (GameState plain, RngState plainRng) = SoloClimax(trait: null, removeIncident: false);
        (GameState without, RngState withoutRng) = SoloClimax(trait: null, removeIncident: true);
        Assert.DoesNotContain(plain.PendingIncidents, i => i.IncidentId == "test:perfectionist_redo");
        Assert.Equal(withoutRng.State, plainRng.State);
        Assert.NotNull(without);

        // 有完美主义特质、画的是高潮回：触发，追溯到人员配置。
        (GameState perfectionist, _) = SoloClimax(trait: "perfectionist", removeIncident: false);
        PendingIncident redo = perfectionist.PendingIncidents.Single(i => i.IncidentId == "test:perfectionist_redo");
        Assert.Equal("staffing", redo.Cause);
        Assert.Contains("perfectionist", perfectionist.Employees.Single(e => e.Id == redo.EmployeeId).Traits);

        // 选「再画一周」：作画进度回退 20%，完工时 +12 质量。
        ProcessState animation = Process(perfectionist, redo.EpisodeId, "animation");
        IncidentSystem.Resolve(perfectionist, redo, "redo", autoResolved: false);
        Assert.False(animation.IsCompleted);
        Assert.Equal(12, animation.BonusPoints);
    }

    [Fact]
    public void AudienceNoteConditions_ComposeWithElementsAndNumbers()
    {
        (GameState state, AnimeWork work) = Setup();
        foreach (Episode e in work.Episodes)
        {
            SettleManually(e, 60, forced: false);
            e.DeliveryStatus = DeliveryStatus.Aired;
        }

        WorkEvaluationSystem.Evaluate(state, work);
        AudienceSystem.Generate(state, work);
        Assert.True(work.Evaluation >= 50);
        Assert.Contains(work.Impressions, n => n.NoteId == "core:dino_fans_approve");

        work.ElementIds.Remove("core:dinosaur");
        AudienceSystem.Generate(state, work);
        Assert.DoesNotContain(work.Impressions, n => n.NoteId == "core:dino_fans_approve");
    }

    // ---- 工具 ----

    private static ConditionDef Atom(string type, string id) => new() { Type = type, Id = id };

    private static bool Eval(RuleContext ctx, ConditionDef def) => RuleEngine.Evaluate(ctx, def);

    private static (GameState, AnimeWork) Setup()
    {
        var state = new GameState(2003, Seed, TestEnv.LoadWithTestIncidents());
        ScenarioSetup.AddStandardTeam(state);
        AnimeWork work = ScenarioSetup.CreateSeason(state, "规则", ScenarioSetup.StandardPreweeks);
        return (state, work);
    }

    private static void SettleManually(Episode episode, int overall, bool forced)
    {
        episode.Quality.Clear();
        foreach (string _ in Dimensions.All)
        {
            episode.Quality.Add(overall);
        }

        episode.OverallQuality = overall;
        episode.Score = overall * 20; // v0.19：作品评价读单话分；×20 ≈ 质量 overall 对应的分数（基准约 600～700）
        episode.ForcedDelivery = forced;
        episode.QualitySettled = true;
    }

    private static List<Comment> Comments(GameState state, AnimeWork work, Episode ep)
    {
        var all = new List<Comment>();
        for (int salt = 0; salt < 40; salt++)
        {
            all.AddRange(CommentGenerator.ForEpisode(state, work, ep, salt).All());
        }

        return all;
    }

    /// <summary>
    /// 一名原画独自画一话高潮回（单人占比 100%），推进到作画完工那周为止。
    /// trait = null 时这名原画没有特质；removeIncident = true 时从数据中删掉完美主义事件（随机数对照组）。
    /// </summary>
    private static (GameState, RngState) SoloClimax(string? trait, bool removeIncident)
    {
        GameData data = TestEnv.LoadWithTestIncidents();
        if (removeIncident)
        {
            data.Incidents.RemoveAll(i => i.Id == "test:perfectionist_redo");
        }

        var state = new GameState(2003, Seed, data);
        int id = 1;
        foreach (string job in new[] { "screenwriter", "director", "key-animator", "compositor" })
        {
            Employee e = ScenarioSetup.CreateEmployee(state, id++, job, job);
            if (job == "key-animator" && trait is not null)
            {
                e.Traits.Add(trait);
            }

            state.AddEmployee(e);
        }

        AnimeWork work = ProductionSetup.CreateWork(state, "一人原画", 60, EpisodeTypeIds.Climax);
        var sim = new Simulation(state);
        ProcessState animation = work.Episodes[0].Processes.Find(p => p.ProcessId == "animation")!;
        for (int i = 0; i < 40 && !animation.IsCompleted; i++)
        {
            sim.AdvanceWeek();
        }

        Assert.True(animation.IsCompleted);
        return (state, state.EventRng.Capture());
    }

    private static ProcessState Process(GameState state, int episodeId, string processId)
    {
        CardSystem.TryFind(state, episodeId, out _, out Episode episode);
        return episode.Processes.Find(p => p.ProcessId == processId)!;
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
