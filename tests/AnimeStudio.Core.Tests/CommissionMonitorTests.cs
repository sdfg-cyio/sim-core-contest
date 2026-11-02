using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AnimeStudio.Core.Data;
using AnimeStudio.Core.Model;
using AnimeStudio.Core.Rules;
using AnimeStudio.Core.Sim;
using Newtonsoft.Json.Linq;
using Xunit;

namespace AnimeStudio.Core.Tests;

/// <summary>
/// v0.43 委托判定原子（docs/versions/v0.43-委托判定.md）：人物全字段 + castCount、episodeCount + 单话五维、头号 CP、
/// 改编还原、作品级小原子与字段、where 的校验 / 解释 / 命名空间、条款模板直接写条件、全部条款完结时判。
/// 默认作品：纪子（主角，天然呆，女）、黑羽学姐（搭档，三无 · 前辈 · 黑发）、小霸（吉祥物，龙人，性别不明）、阿绫（配角，元气，红发）。
/// </summary>
public class CommissionMonitorTests
{
    private static (GameState State, AnimeWork Work, RuleContext Ctx) Setup()
    {
        var state = new GameState(2003, 7UL, TestEnv.LoadRealData());
        ScenarioSetup.AddStandardTeam(state);
        AnimeWork work = ScenarioSetup.CreateSeason(state, "判定", 10);
        return (state, work, new RuleContext(state) { Work = work });
    }

    private static bool Eval(RuleContext ctx, ConditionDef def) => RuleEngine.Evaluate(ctx, new List<ConditionDef> { def });

    private static ConditionDef Cast(string op, int value, params ConditionDef[] where) =>
        new() { Type = BuiltInAtoms.CastCount, Op = op, Value = value, Where = where.ToList() };

    private static ConditionDef Eps(string op, int value, params ConditionDef[] where) =>
        new() { Type = BuiltInAtoms.EpisodeCount, Op = op, Value = value, Where = where.ToList() };

    private static ConditionDef A(string type, string id = "", string role = "") => new() { Type = type, Id = id, Role = role };

    private static ConditionDef Cmp(string field, string op, int value) => new() { Type = "compare", Field = field, Op = op, Value = value };

    private static Character CharacterIn(GameState s, AnimeWork w, CastRole role) =>
        s.GetCharacter(w.Cast.First(m => m.Role == role).CharacterId)!;

    [Fact]
    public void CastCount_CombinesCharacterFields_OnSameCharacter()
    {
        (GameState s, AnimeWork w, RuleContext ctx) = Setup();

        // 主角是女性、天然呆、茶发、人类。
        Assert.True(Eval(ctx, Cast(">=", 1, A("characterRole", role: "lead"), A("characterGender", "female"),
            A("characterPersonality", "core:airhead"), A("characterLook", "core:brown-hair"), A("characterRace", "core:human"))));

        // 天然呆有两个（纪子、小霸），龙人的天然呆只有小霸，而且小霸不是主角：条件要落在同一个人身上。
        Assert.True(Eval(ctx, Cast("==", 2, A("characterPersonality", "core:airhead"))));
        Assert.True(Eval(ctx, Cast("==", 1, A("characterPersonality", "core:airhead"), A("characterRace", "core:dragonkin"))));
        Assert.False(Eval(ctx, Cast(">=", 1, A("characterRole", role: "lead"), A("characterRace", "core:dragonkin"))));

        // 萌点、性别、人数上下限。
        Assert.True(Eval(ctx, Cast("==", 1, A("characterTrait", "core:senpai"))));
        Assert.True(Eval(ctx, Cast("==", 3, A("characterGender", "female"))));
        Assert.True(Eval(ctx, Cast("==", 1, A("characterGender", "unknown"))));
        Assert.True(Eval(ctx, Cast("<=", 6)));
        Assert.False(Eval(ctx, Cast("<=", 3)));

        // 名字：忽略大小写和首尾空格。
        Character lead = CharacterIn(s, w, CastRole.Lead);
        lead.Name = "Musk";
        lead.Design.Gender = Gender.Male;
        Assert.True(Eval(ctx, Cast(">=", 1, A("characterRole", role: "lead"), A("characterGender", "male"), A("characterName", " MUSK "))));
        Assert.False(Eval(ctx, Cast(">=", 1, A("characterName", "MUS"))));

        // 声优（本作）。
        VoiceActorDef voice = s.Data.VoiceActors[0];
        Assert.False(Eval(ctx, Cast(">=", 1, A("characterRole", role: "partner"), A("characterVoice", voice.Id))));
        w.Cast.First(m => m.Role == CastRole.Partner).VoiceActorId = voice.Id;
        Assert.True(Eval(ctx, Cast(">=", 1, A("characterRole", role: "partner"), A("characterVoice", voice.Id))));

        // 取反：没有反派。
        Assert.True(Eval(ctx, Cast("==", 0, A("characterRole", role: "villain"))));
    }

    [Fact]
    public void EpisodeCount_TypePositionAndQuality()
    {
        (GameState s, AnimeWork w, RuleContext ctx) = Setup();
        // 默认季第 9 话是泳装回，挪到第 6 话。
        Assert.True(Eval(ctx, Eps("==", 1, A("episodeType", "core:swimsuit"), Cmp("episode.no", "==", 9))));
        w.Episodes.First(e => e.EpisodeNo == 9).EpisodeTypeId = EpisodeTypeIds.Daily;
        w.Episodes.First(e => e.EpisodeNo == 6).EpisodeTypeId = EpisodeTypeIds.Swimsuit;

        Assert.True(Eval(ctx, Eps(">=", 1, A("episodeType", "core:swimsuit"))));
        Assert.True(Eval(ctx, Eps(">=", 1, A("episodeType", "core:swimsuit"), Cmp("episode.no", "==", 6))));
        Assert.False(Eval(ctx, Eps(">=", 1, A("episodeType", "core:swimsuit"), Cmp("episode.no", "==", 5))));
        Assert.True(Eval(ctx, Eps("==", 0, A("episodeType", "core:swimsuit"), new ConditionDef { Not = Cmp("episode.no", "==", 6) })));
        Assert.True(Eval(ctx, Eps("==", w.Episodes.Count(e => e.EpisodeNo > 0)))); // 空 where = 正片话数

        // 五维：作画 = 第 3 维。没结算时字段取不到（条件不成立）。
        Assert.False(Eval(ctx, Cmp("work.qualityMin.animation", ">=", 0)));
        int no = 0;
        foreach (Episode e in w.Episodes.Where(e => e.EpisodeNo > 0))
        {
            no++;
            e.Quality.Clear();
            e.Quality.AddRange(new[] { 50, 50, no == 2 ? 58 : 72, 50, 50 });
            e.OverallQuality = no == w.Episodes.Count(x => x.EpisodeNo > 0) ? 65 : 55;
        }

        Assert.True(Eval(ctx, Cmp("work.qualityMin.animation", "==", 58)));
        Assert.False(Eval(ctx, Cmp("work.qualityMin.animation", ">=", 60))); // 每话作画 ≥ 60：第 2 话没到
        Assert.True(Eval(ctx, Cmp("work.qualityAvg.animation", ">=", 70)));
        Assert.True(Eval(ctx, Eps("==", 1, Cmp("episode.q.animation", "<", 60))));

        // 不烂尾：最后一话 ≥ 60；评分里没有烂尾扣分。
        Assert.True(Eval(ctx, Eps(">=", 1, A("episodeFlag", "last"), Cmp("episode.quality", ">=", 60))));
        Assert.True(Eval(ctx, Cmp("work.badEnding", "==", 0)));
        w.ScoreFactors.Add(new ScoreFactor { Id = ScoreFactorIds.BadEnding, Layer = ScoreLayers.WorkAdjust, Value = -50 });
        Assert.True(Eval(ctx, Cmp("work.badEnding", "==", 1)));
    }

    [Fact]
    public void TopCp_UsesHeatShare_TieByLowerId()
    {
        (GameState s, AnimeWork w, RuleContext ctx) = Setup();
        Character lead = CharacterIn(s, w, CastRole.Lead), partner = CharacterIn(s, w, CastRole.Partner), support = CharacterIn(s, w, CastRole.Support);
        ConditionDef leadXPartner = Cast(">=", 1, A("characterRole", role: "lead"),
            new ConditionDef { Type = BuiltInAtoms.TopCp, Where = new List<ConditionDef> { A("characterRole", role: "partner") } });

        Assert.False(Eval(ctx, leadXPartner)); // 没有热度 = 不成立

        s.GetRelationship(lead.Id, support.Id, create: true)!.Heat = 300;
        s.GetRelationship(lead.Id, partner.Id, create: true)!.Heat = 200;
        Assert.False(Eval(ctx, leadXPartner));

        s.GetRelationship(lead.Id, partner.Id, create: false)!.Heat = 500;
        Assert.True(Eval(ctx, leadXPartner));

        // 同占比：取 Id 小的（学姐建得比阿绫早）。
        s.GetRelationship(lead.Id, support.Id, create: false)!.Heat = 500;
        Assert.True(partner.Id < support.Id);
        Assert.True(Eval(ctx, leadXPartner));

        List<string> explain = RuleEngine.Explain(ctx, new[] { leadXPartner });
        Assert.Contains(explain, l => l.Contains("头号 CP：" + partner.Name));
    }

    [Fact]
    public void Adaptation_SourceRoleRelationElements_OnlyForCommissionedSource()
    {
        (GameState s, AnimeWork w, RuleContext ctx) = Setup();
        Character lead = CharacterIn(s, w, CastRole.Lead), partner = CharacterIn(s, w, CastRole.Partner);
        ConditionDef noOriginals = Cast("==", 0, new ConditionDef { Not = A("characterFromSource") });
        ConditionDef rolesKept = Cast("==", 0, A("characterFromSource"), new ConditionDef { Not = A("characterSourceRole") });

        // 没有委托书原作：改编还原原子不成立。
        Assert.False(Eval(ctx, A("relationSameAsSource")));
        Assert.False(Eval(ctx, A("elementsSameAsSource")));
        Assert.False(Eval(ctx, noOriginals));

        var source = new RightsOffer { Name = "原作", Relation = RelationIds.Yuri };
        source.ElementIds.AddRange(w.ElementIds);
        source.Characters.Add(new RightsCharacter { Name = lead.Name, Role = CastRole.Lead });
        source.Characters.Add(new RightsCharacter { Name = partner.Name, Role = CastRole.Partner });
        w.Commission = new Commission { Source = source };
        lead.FromSource = true;
        partner.FromSource = true;

        Assert.True(Eval(ctx, A("relationSameAsSource")));
        Assert.True(Eval(ctx, A("elementsSameAsSource")));
        Assert.True(Eval(ctx, rolesKept));
        Assert.False(Eval(ctx, noOriginals)); // 小霸、阿绫是原创角色
        Assert.True(Eval(ctx, Cast("==", 2, new ConditionDef { Not = A("characterFromSource") })));

        // 改了定位、换了关系、加了原作没有的题材。
        w.Cast.First(m => m.CharacterId == partner.Id).Role = CastRole.Rival;
        Assert.False(Eval(ctx, rolesKept));
        w.Relation = RelationIds.Harem;
        Assert.False(Eval(ctx, A("relationSameAsSource")));
        w.ElementIds.Add("core:horror");
        Assert.False(Eval(ctx, A("elementsSameAsSource")));
    }

    [Fact]
    public void WorkLevelAtoms_AndFields()
    {
        (GameState s, AnimeWork w, RuleContext ctx) = Setup();
        Assert.True(Eval(ctx, A("mainElement", "core:jk")));
        Assert.False(Eval(ctx, A("mainElement", "core:dinosaur")));

        w.ThemeIds.Add("core:growth"); // 个人成长 · positive
        w.TechniqueIds.Add("core:episodic-arc"); // 剧本，适配题材含 horror
        Assert.True(Eval(ctx, A("themeDirection", "个人成长")));
        Assert.False(Eval(ctx, A("themeDirection", "人际情感")));
        Assert.True(Eval(ctx, A("themeTone", "positive")));
        Assert.True(Eval(ctx, A("techniqueDimension", "script")));
        Assert.False(Eval(ctx, A("techniqueFitsGenre")));
        w.ElementIds.Add("core:horror");
        Assert.True(Eval(ctx, A("techniqueFitsGenre")));

        w.Promotion = new PromotionPlan { ClaimRelation = RelationIds.Yuri, ClaimMood = MoodIds.Healing };
        w.Promotion.TargetGroups.Add("girls");
        Assert.True(Eval(ctx, A("promoTarget", "girls")));
        Assert.False(Eval(ctx, A("promoTarget", "boys")));
        Assert.True(Eval(ctx, A("promoClaimRelation", RelationIds.Yuri)));
        Assert.True(Eval(ctx, A("promoClaimMood", MoodIds.Healing)));
        Assert.True(Eval(ctx, Cmp("work.preview", "==", 0)));
        w.Promotion.Records.Add(new PromoRecord { Kind = "preview" });
        Assert.True(Eval(ctx, Cmp("work.preview", "==", 1)));

        w.Viewers = 123_000;
        w.PeakViewers = 456_000;
        w.SponsorFee = 80;
        w.MoodShifts = 2;
        Assert.True(Eval(ctx, Cmp("work.finalViewers", "==", 12)));
        Assert.True(Eval(ctx, Cmp("work.peakViewers", "==", 45)));
        Assert.True(Eval(ctx, Cmp("work.sponsorFee", "==", 80)));
        Assert.True(Eval(ctx, Cmp("work.moodShifts", "==", 2)));
        int month = GameClock.GetDate(w.AirStartWeekIndex, s.StartYear).Month;
        Assert.True(Eval(ctx, Cmp("work.airMonth", "==", month)));
    }

    [Fact]
    public void Where_ValidatesRecursively_AndOnlyOnCounters()
    {
        GameData data = TestEnv.LoadRealData();
        var errors = new List<string>();
        RuleEngine.Validate(new List<ConditionDef>
        {
            Cast(">=", 1, A("characterGender", "girl")), // where 里的错
            new() { Type = BuiltInAtoms.CastCount, Where = new List<ConditionDef>() }, // 计数器缺比较符
            new() { Type = "element", Id = "core:jk", Where = new List<ConditionDef>() }, // 非计数器写了 where
            new() { Type = BuiltInAtoms.TopCp }, // topCp 缺 where
            Cmp("work.qualityAvg.feel", ">=", 1), // 维度不存在
        }, data, "测试", errors);
        Assert.Equal(5, errors.Count);

        errors.Clear();
        RuleEngine.Validate(new List<ConditionDef>
        {
            Cast(">=", 1, A("characterLook", "core:silver-hair"), A("characterRole", role: "lead")),
            Eps(">=", 1, A("episodeType", "core:swimsuit"), Cmp("episode.q.visual", ">=", 60)),
            Cmp("work.qualityMin.animation", ">=", 60),
        }, data, "测试", errors);
        Assert.Empty(errors);

        // 具体度 = 1 + 子条件。
        Assert.Equal(3, RuleEngine.Specificity(new[] { Cast(">=", 1, A("characterGender", "female"), A("characterRole", role: "lead")) }));
    }

    [Fact]
    public void ClauseTemplate_Conditions_QualifiedValidated_AndSettledAtEnd()
    {
        string dir = Path.Combine(Path.GetTempPath(), "acgn-monitor-" + Guid.NewGuid().ToString("N"));
        try
        {
            CopyDir(Path.Combine(TestEnv.FindRepoRoot(), "data"), dir);
            string balancePath = Path.Combine(dir, "balance.json");
            JObject balance = JObject.Parse(File.ReadAllText(balancePath));
            var clauses = (JArray)balance["commission"]!["clauses"]!;
            clauses.Add(JObject.Parse("""
                { "id": "bonus-silver-lead", "kind": "bonus", "rewardPermille": 30, "text": "主角银白发", "weight": 1,
                  "conditions": [ { "type": "castCount", "op": ">=", "value": 1,
                    "where": [ { "type": "characterRole", "role": "lead" }, { "type": "characterLook", "id": "silver-hair" } ] } ] }
                """));
            File.WriteAllText(balancePath, balance.ToString());

            DataLoadResult ok = DataLoader.Load(dir);
            Assert.True(ok.Ok, string.Join("\n", ok.Errors));
            CommissionClauseDef def = ok.Data!.Balance.Commission.Clauses.First(c => c.Id == "bonus-silver-lead");
            Assert.Equal("core:silver-hair", def.Conditions[0].Where![1].Id); // where 里也补命名空间

            clauses[clauses.Count - 1]!["conditions"]![0]!["where"]![1]!["id"] = "no-such-look";
            File.WriteAllText(balancePath, balance.ToString());
            DataLoadResult bad = DataLoader.Load(dir);
            Assert.False(bad.Ok);
            Assert.Contains(bad.Errors, e => e.Contains("bonus-silver-lead") && e.Contains("外貌萌点不存在"));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void AllClauses_SettleOnlyAtEnd()
    {
        var s = new GameState(2003, 7UL, TestEnv.LoadRealData());
        ScenarioSetup.AddStandardTeam(s);
        AnimeWork work = ScenarioSetup.CreateSeason(s, "完结判", 10);
        CommissionSystem.AttachSynthetic(s, work, 1,
            CommissionSystem.Kpi("work.premiereViewers", 1, 80, 80),
            CommissionSystem.Kpi("work.evaluation", 1, 100, 100));
        var sim = new Simulation(s);
        for (int i = 0; i < 200 && !work.Evaluated; i++)
        {
            try
            {
                sim.AdvanceWeek();
            }
            catch (InvalidOperationException) when (s.PendingDecisions.Count > 0)
            {
                sim.ApplyCommand(new ResolveDeadlineCommand { DecisionId = s.PendingDecisions[0].Id, Option = DropOption.Delay });
            }

            // 首话播了也不判：完结前所有条款都待判。
            if (!work.Evaluated && work.Commission!.PaidEpisodes >= 1)
            {
                Assert.All(work.Commission.Clauses, c => Assert.Equal(0, c.Result));
            }

            s.PendingEvents.Clear();
        }

        Assert.True(work.Evaluated);
        Assert.All(work.Commission!.Clauses, c => Assert.NotEqual(0, c.Result));
        Assert.Equal(1, work.Commission.Clauses.First(c => c.Conditions[0].Field == "work.premiereViewers").Result);
    }

    private static void CopyDir(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (string file in Directory.GetFiles(from))
        {
            File.Copy(file, Path.Combine(to, Path.GetFileName(file)));
        }

        foreach (string sub in Directory.GetDirectories(from))
        {
            CopyDir(sub, Path.Combine(to, Path.GetFileName(sub)));
        }
    }
}
