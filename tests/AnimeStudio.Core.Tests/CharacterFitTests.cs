using System.Collections.Generic;
using System.Linq;
using AnimeStudio.Core.Common;
using AnimeStudio.Core.Data;
using AnimeStudio.Core.Model;
using AnimeStudio.Core.Sim;
using Xunit;

namespace AnimeStudio.Core.Tests;

/// <summary>v0.38 人物：适配度、反差规则、软钳、市场系数、立项校验、CP、官方 CP、名实检查、原作生成（人物设计.md）。</summary>
public class CharacterFitTests
{
    private static GameState NewState() => new(2003, 20261101UL, TestEnv.LoadRealData());

    private static CharacterDesign D(string personality, string[]? traits = null, string[]? looks = null, Gender gender = Gender.Female, string race = "core:human") =>
        ScenarioSetup.Design(personality, gender, traits, looks, race);

    private static readonly string[] Dino = { "core:dinosaur" };

    [Fact]
    public void NoFit_IsExactly1000()
    {
        GameData data = TestEnv.LoadRealData();
        List<FitHit> hits = CharacterFitSystem.PreviewHits(data, D("core:serious"), CastRole.Support, Dino);
        Assert.Empty(hits);
        Assert.Equal(1000, CharacterFitSystem.FitOf(data, hits));
    }

    /// <summary>经典每条都加；同一角色多条反差只算一条。</summary>
    [Fact]
    public void Classic_Adds_ContrastOnlyStrongestPerCharacter()
    {
        GameData data = TestEnv.LoadRealData();
        CharacterBalanceDef b = data.Balance.Characters;
        CharacterDesign d = D("core:tsundere", new[] { "core:otaku", "core:demon-lord" }, new[] { "core:twintails" });
        List<FitHit> hits = CharacterFitSystem.PreviewHits(data, d, CastRole.Support, Dino);

        Assert.Equal(2, hits.Count(h => h.Tier == FitTiers.Contrast));
        Assert.Single(hits, h => h.Tier == FitTiers.Contrast && h.Counted);
        Assert.Contains(hits, h => h.Tier == FitTiers.Classic && h.B == "core:twintails");
        Assert.Equal(1000 + b.ClassicPermille + b.ContrastPermille, CharacterFitSystem.FitOf(data, hits));
    }

    /// <summary>同一部作品同一反差组合只算一次，归分量最高的人；不同的反差组合各算各的。</summary>
    [Fact]
    public void SameContrastInOneWork_CountsOnce_ForTheHeaviestRole()
    {
        GameState state = NewState();
        CharacterBalanceDef b = state.Data.Balance.Characters;
        AnimeWork work = ProductionSetup.CreateWork(state, "反差", ScenarioSetup.StandardPreweeks + 1, ScenarioSetup.DefaultSeason);
        work.ElementIds.AddRange(Dino);
        Character support = state.AddCharacter("配角傲娇", D("core:tsundere", new[] { "core:otaku" }));
        Character lead = state.AddCharacter("主角傲娇", D("core:tsundere", new[] { "core:otaku" }));
        Character other = state.AddCharacter("另一个", D("core:tsundere", new[] { "core:bad-cook" }));
        ProductionSetup.AddToCast(state, work, support.Id, CastRole.Support); // 演员表顺序在前，但分量低
        ProductionSetup.AddToCast(state, work, lead.Id, CastRole.Lead);
        ProductionSetup.AddToCast(state, work, other.Id, CastRole.Support);

        List<int> fits = CharacterFitSystem.CastFit(state, work);
        Assert.Equal(1000, fits[0]);
        Assert.Equal(1000 + b.ContrastPermille, fits[1]);
        Assert.Equal(1000 + b.ContrastPermille, fits[2]);
    }

    /// <summary>加成超过 fitSoftCap 后变软（QualitySystem.SoftClamp），不是硬封顶。</summary>
    [Fact]
    public void ManyHits_AreSoftClamped()
    {
        GameData data = TestEnv.LoadRealData();
        CharacterDesign d = D("core:tsundere", new[] { "core:childhood-friend", "core:little-sister" }, new[] { "core:twintails", "core:blonde", "core:tsurime", "core:fang" });
        List<FitHit> hits = CharacterFitSystem.PreviewHits(data, d, CastRole.Rival, new[] { "core:jk" });
        int sum = hits.Where(h => h.Counted).Sum(h => h.Permille);
        Assert.True(sum > data.Balance.Characters.FitSoftCap);
        int fit = CharacterFitSystem.FitOf(data, hits);
        Assert.Equal(1000 + QualitySystem.SoftClamp(sum, data.Balance.Characters.FitSoftCap, 0), fit);
        Assert.True(fit > 1000 + data.Balance.Characters.FitSoftCap && fit < 1000 + sum);
    }

    /// <summary>市场系数只加不减：流行区间内加、区间外为 0；常青一直有小加成；偏好人群按占比加。</summary>
    [Fact]
    public void Market_TrendWindow_Evergreen_AndAudience()
    {
        GameData data = TestEnv.LoadRealData();
        CharacterBalanceDef b = data.Balance.Characters;
        var none = new Dictionary<string, int>();
        CharacterDesign tsundere = D("core:tsundere"); // 傲娇 2005-2013，人类没有流行
        Assert.Equal(1000 + b.TrendPermille, CharacterFitSystem.Market(data, tsundere, 2010, none));
        Assert.Equal(1000, CharacterFitSystem.Market(data, tsundere, 2020, none));
        Assert.Equal(1000 + b.EvergreenPermille, CharacterFitSystem.Market(data, D("core:genki"), 2020, none));

        var otaku = new Dictionary<string, int> { ["otakuM"] = 500 };
        Assert.Equal(1000 + 500 * b.AudiencePermille / 1000, CharacterFitSystem.Market(data, tsundere, 2020, otaku));
    }

    [Fact]
    public void EveryPersonality_HasActionText()
    {
        GameData data = TestEnv.LoadRealData();
        Assert.Equal(20, data.CharacterTagsOf(CharacterTagKinds.Personality).Count);
        Assert.All(data.CharacterTagsOf(CharacterTagKinds.Personality), p => Assert.True(data.Text.Has($"personality.{p.Id}.action"), p.Id));
    }

    // ---- 立项 ----

    private static CreateWorkCommand Plan(string title, params CastSpec[] cast) => new()
    {
        Title = title,
        ElementIds = Dino,
        Cast = cast,
        EpisodeTypeIds = ScenarioSetup.DefaultSeason,
        AirStartWeekIndex = 12,
    };

    private static CastSpec Spec(string name, CastRole role, CharacterDesign? design = null) =>
        new() { Name = name, Role = role, Design = design ?? D("core:genki") };

    [Fact]
    public void CreateWork_CastLimits_RolesAndDesign()
    {
        GameState state = NewState();
        ScenarioSetup.AddStandardTeam(state);

        // 0 个角色可以立项（人数是硬限制 0～castMax，不扣分）；关系类型默认无感情线。
        Assert.Null(CreateWorkCommand.Validate(state, Plan("空")));
        CastSpec[] six = Enumerable.Range(0, 6).Select(i => Spec("角" + i, i == 0 ? CastRole.Lead : CastRole.Support)).ToArray();
        Assert.Contains("最多 5 个", CreateWorkCommand.Validate(state, Plan("六人", six)));
        Assert.Contains("搭档最多一名", CreateWorkCommand.Validate(state, Plan("双搭档", Spec("A", CastRole.Lead), Spec("B", CastRole.Partner), Spec("C", CastRole.Partner))));
        Assert.Contains("正好一名主角", CreateWorkCommand.Validate(state, Plan("无主角", Spec("A", CastRole.Companion))));
        Assert.Contains("设定萌点最多 2 个", CreateWorkCommand.Validate(state, Plan("萌点",
            Spec("A", CastRole.Lead, D("core:genki", new[] { "core:idol", "core:otaku", "core:hero" })))));
        Assert.Contains("同一个部件槽", CreateWorkCommand.Validate(state, Plan("两个发型",
            Spec("A", CastRole.Lead, D("core:genki", looks: new[] { "core:twintails", "core:ponytail" })))));
        Assert.Contains("种族不存在", CreateWorkCommand.Validate(state, Plan("种族", Spec("A", CastRole.Lead, D("core:genki", race: "core:tsundere")))));
        CreateWorkCommand badRelation = Plan("关系", Spec("A", CastRole.Lead));
        badRelation.Relation = "polyamory";
        Assert.Contains("未知关系类型", CreateWorkCommand.Validate(state, badRelation));

        new Simulation(state).ApplyCommand(Plan("空"));
        AnimeWork empty = state.Works.Single(w => w.Title == "空");
        Assert.Empty(empty.Cast);
        Assert.Equal(RelationIds.Ensemble, empty.Relation);
        Assert.Equal(0, CpSystem.NameCheck(state, empty));
    }

    // ---- CP ----

    /// <summary>每播一话，演员表里每一对按定位档涨热度（不只两人回）；没列的定位对不涨。</summary>
    [Fact]
    public void CpHeat_GrowsForEveryListedPair_EachEpisode()
    {
        GameState state = NewState();
        AnimeWork work = ScenarioSetup.CreateSeason(state, "CP", ScenarioSetup.StandardPreweeks);
        int lead = work.Cast[0].CharacterId, partner = work.Cast[1].CharacterId, mascot = work.Cast[2].CharacterId, support = work.Cast[3].CharacterId;
        Episode daily = work.Episodes.First(e => e.CharacterIds.Count == 0 && e.EpisodeNo > 1);
        daily.Quality.Add(1);
        daily.OverallQuality = 50;
        PopularitySystem.OnEpisodeAired(state, work, daily);

        int Heat(int a, int b) => state.GetRelationship(a, b, create: false)?.Heat ?? 0;
        Assert.True(Heat(lead, partner) > Heat(lead, support), "主角 × 搭档（高）> 主角 × 配角（低）");
        Assert.True(Heat(lead, support) > 0);
        Assert.Equal(0, Heat(lead, mascot)); // 主角 × 吉祥物没列
        Assert.Equal(0, Heat(mascot, support));
    }

    /// <summary>两对占比都 ≥ disputeShare = CP 之争；定官方 CP 后结束，落败那对的另一方掉长期喜爱；定了不能撤。</summary>
    [Fact]
    public void Dispute_EndsWithOfficialCp_LosersLoseAffection()
    {
        GameState state = NewState();
        ScenarioSetup.AddStandardTeam(state);
        new Simulation(state).ApplyCommand(Plan("三角", Spec("A", CastRole.Lead), Spec("B", CastRole.Partner), Spec("C", CastRole.Rival)));
        AnimeWork work = state.Works.Single();
        Character a = state.Characters.Single(c => c.Name == "A"), b = state.Characters.Single(c => c.Name == "B"), c = state.Characters.Single(c => c.Name == "C");
        state.GetRelationship(a.Id, b.Id, create: true)!.Heat = 500;
        state.GetRelationship(a.Id, c.Id, create: true)!.Heat = 450;
        c.Affection = 1000;

        Assert.Equal(new[] { b.Id, c.Id }, CpSystem.DisputeRivals(state, a));
        Assert.Equal(526, CpSystem.SharesOf(state, a.Id)[0].Share);
        Assert.Contains("完结后", CpSystem.OfficialCpError(state, a.Id, b.Id));

        work.Evaluated = true;
        new Simulation(state).ApplyCommand(new SetOfficialCpCommand { CharacterA = b.Id, CharacterB = a.Id });
        IpRecord ip = state.GetIp(work.IpId)!;
        Assert.Equal((a.Id, b.Id), (ip.OfficialCpA, ip.OfficialCpB));
        Assert.False(CpSystem.InDispute(state, a));
        Assert.Equal(1000 - 1000 * state.Data.Balance.Characters.LoserAffectionLoss / 1000, c.Affection);
        Assert.Contains("不能撤销", CpSystem.OfficialCpError(state, a.Id, c.Id));
    }

    // ---- 名实检查 ----

    /// <summary>
    /// 只看主角、只扣和声明对不上的占比：声明百合，主角的 CP 里男女那对占 60% → 扣基准的 60%。
    /// 声明无感情线、主角没有一对过上榜线、通配性别的对都不扣。
    /// </summary>
    [Fact]
    public void NameCheck_OnlyMismatchedShareOfTheLead()
    {
        GameState state = NewState();
        ScenarioSetup.AddStandardTeam(state);
        CreateWorkCommand plan = Plan("百合", Spec("A", CastRole.Lead), Spec("B", CastRole.Partner), Spec("M", CastRole.Rival, D("core:genki", gender: Gender.Male)),
            Spec("R", CastRole.Mascot, D("core:genki", gender: Gender.Unknown, race: "core:robot")));
        plan.Relation = RelationIds.Yuri;
        new Simulation(state).ApplyCommand(plan);
        AnimeWork work = state.Works.Single();
        int Id(string n) => state.Characters.Single(c => c.Name == n).Id;
        int baseline = state.Data.Balance.Characters.NameCheckBase;

        state.GetRelationship(Id("A"), Id("B"), create: true)!.Heat = 40;
        state.GetRelationship(Id("A"), Id("M"), create: true)!.Heat = 60;
        Assert.Equal(0, CpSystem.NameCheck(state, work)); // 都没过上榜线

        state.GetRelationship(Id("A"), Id("B"), create: true)!.Heat = 400;
        state.GetRelationship(Id("A"), Id("M"), create: true)!.Heat = 600;
        Assert.Equal(-baseline * 600 / 1000, CpSystem.NameCheck(state, work));

        state.GetRelationship(Id("A"), Id("R"), create: true)!.Heat = 1000; // 通配：算对得上
        Assert.Equal(-baseline * 300 / 1000, CpSystem.NameCheck(state, work));

        work.Relation = RelationIds.Ensemble;
        Assert.Equal(0, CpSystem.NameCheck(state, work));
        work.Relation = RelationIds.Romance; // 恋爱：主角和异性才算，女女那对对不上
        Assert.Equal(-baseline * 200 / 1000, CpSystem.NameCheck(state, work));
    }

    // ---- 原作生成 ----

    /// <summary>原作角色约一半适配（每项属性 50% 按适配加权）；性别按关系类型配；人数在 0～castMax。</summary>
    [Fact]
    public void SourceCast_AboutHalfFit_GendersFollowRelation()
    {
        GameState state = NewState();
        var rng = new Rng(7UL);
        int total = 0, fitted = 0;
        foreach (string relation in new[] { RelationIds.Yuri, RelationIds.Harem, RelationIds.Romance, RelationIds.Ensemble })
        {
            for (int i = 0; i < 50; i++)
            {
                string[] elements = { state.Data.Elements[rng.Next(state.Data.Elements.Count)].Id };
                List<RightsCharacter> cast = CharacterGenerator.SourceCast(state, rng, relation, elements, 4);
                Assert.Equal(CastRole.Lead, cast[0].Role);
                Assert.Equal(CastRole.Partner, cast[1].Role);
                Assert.All(cast, c => Assert.Null(CreateWorkCommand.DesignError(state.Data, c.Design)));
                // 机器人、幽灵可能被掷成「无 / 不明」，算通配。
                bool Is(RightsCharacter c, Gender g) => c.Design.Gender == g || CpSystem.IsWildcard(c.Design.Gender);
                if (relation == RelationIds.Yuri)
                {
                    Assert.True(Is(cast[0], Gender.Female) && Is(cast[1], Gender.Female));
                }

                if (relation == RelationIds.Harem)
                {
                    Assert.True(Is(cast[0], Gender.Male) && cast.Skip(1).All(c => Is(c, Gender.Female)));
                }

                foreach (RightsCharacter c in cast)
                {
                    total++;
                    fitted += CharacterFitSystem.FitOf(state.Data, CharacterFitSystem.PreviewHits(state.Data, c.Design, c.Role, elements)) > 1000 ? 1 : 0;
                }
            }
        }

        int share = fitted * 1000 / total;
        Assert.InRange(share, 300, 800);
    }

    [Fact]
    public void Offers_CarryRelation_AndCastWithinLimit()
    {
        GameState state = NewState();
        IpSystem.RunWeek(state);
        Assert.NotEmpty(state.RightsOffers);
        Assert.All(state.RightsOffers, o =>
        {
            Assert.Contains(o.Relation, RelationIds.All);
            Assert.InRange(o.Characters.Count, 0, state.Data.Balance.Characters.CastMax);
        });
    }
}
