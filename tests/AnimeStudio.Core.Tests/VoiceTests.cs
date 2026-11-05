using System;
using System.Linq;
using AnimeStudio.Core.Content;
using AnimeStudio.Core.Data;
using AnimeStudio.Core.Model;
using AnimeStudio.Core.Sim;
using Newtonsoft.Json;
using Xunit;

namespace AnimeStudio.Core.Tests;

/// <summary>
/// v0.16 声优：要价、档期、谈判（同意概率各项、签约锁价、冷却、压价得罪、还价、档期满）、
/// 对人气 / 配音 / 成本 / 授权费的影响、「捧红他，然后请不起他」、换声优反弹、角色星级与周边、演技隐藏、名册。
/// </summary>
public class VoiceTests
{
    private const ulong Seed = 20260926UL;

    [Trait("Data", "Full")]
    [Fact]
    public void Ask_RisesWithFame_AndRivalBookingsAreDeterministicAndFreeOfRng()
    {
        GameState state = NewState();
        VoiceActorDef rookie = Va(state, "minase-koharu");
        VoiceActorDef top = Va(state, "amagi-makoto");
        Assert.True(VoiceSystem.Ask(state, top) > VoiceSystem.Ask(state, rookie) * 5);

        var rng = state.EventRng.Capture();
        int a = VoiceSystem.RivalBookings(state, top, 3);
        int b = VoiceSystem.RivalBookings(ForecastSystem.Clone(state), top, 3);
        Assert.Equal(a, b);
        Assert.Equal(rng.State, state.EventRng.Capture().State); // 查询档期不消耗随机数

        // 名气越高越容易被别家占满（16 位声优 × 8 季的平均）。
        double avgTop = Enumerable.Range(0, 8).Average(s => (double)VoiceSystem.RivalBookings(state, top, s) / top.Slots);
        double avgRookie = Enumerable.Range(0, 8).Average(s => (double)VoiceSystem.RivalBookings(state, rookie, s) / rookie.Slots);
        Assert.True(avgTop > avgRookie);
    }

    [Trait("Data", "Full")]
    [Fact]
    public void Chance_ListsEachFactor_AndMoreMoneyOrLeadRoleHelps()
    {
        (GameState state, AnimeWork work) = Season();
        int lead = work.Cast[0].CharacterId;
        int support = work.Cast[2].CharacterId;
        VoiceActorDef va = Va(state, "sakurai-nanami");
        int ask = VoiceSystem.Ask(state, va);

        (int atAsk, var factors) = VoiceSystem.Chance(state, work.Id, lead, va.Id, ask);
        Assert.Equal(factors.Sum(f => f.Value), atAsk);
        Assert.Contains(factors, f => f.Label == "主角" && f.Value == 100);

        Assert.True(VoiceSystem.Chance(state, work.Id, lead, va.Id, ask * 13 / 10).Chance > atAsk);
        Assert.True(VoiceSystem.Chance(state, work.Id, lead, va.Id, ask * 7 / 10).Chance < atAsk);
        Assert.True(VoiceSystem.Chance(state, work.Id, support, va.Id, ask).Chance < atAsk);

        // 一线声优对还没有代表作的工作室打折扣。
        var top = VoiceSystem.Chance(state, work.Id, lead, "amagi-makoto", VoiceSystem.Ask(state, Va(state, "amagi-makoto"))).Factors;
        Assert.Contains(top, f => f.Label == "工作室还没有代表作");
    }

    [Trait("Data", "Full")]
    [Fact]
    public void Success_LocksTheFee_FailureCoolsDown_LowballOffends()
    {
        (GameState state, AnimeWork work) = Season();
        int lead = work.Cast[0].CharacterId;
        var sim = new Simulation(state);

        // 必成：新人、两倍要价、主角、本季档期空（挑一位这一季没被别家占的新人）。
        int season = VoiceSystem.SeasonOf(state, work);
        VoiceActorDef rookie = state.Data.VoiceActors.First(v => v.Fame < 150 && VoiceSystem.Booked(state, v, season) == 0);
        int fee = VoiceSystem.Ask(state, rookie) * 2;
        Assert.Equal(1000, VoiceSystem.Chance(state, work.Id, lead, rookie.Id, fee).Chance);
        sim.ApplyCommand(new NegotiateVoiceCommand { WorkId = work.Id, CharacterId = lead, VoiceActorId = rookie.Id, OfferFee = fee });
        Assert.Equal(rookie.Id, work.Cast[0].VoiceActorId);
        Assert.Equal(fee, work.Cast[0].ContractFee);
        Assert.Throws<ArgumentException>(() => sim.ApplyCommand(new NegotiateVoiceCommand
        {
            WorkId = work.Id, CharacterId = lead, VoiceActorId = "aoi-hinata", OfferFee = 10,
        })); // 已签

        // 必败：一线、要价一半（压价）、配角、没有代表作。
        int support = work.Cast[2].CharacterId;
        VoiceActorDef top = Va(state, "kanzaki-rena");
        int lowball = Math.Max(1, VoiceSystem.Ask(state, top) / 2);
        Assert.Equal(0, VoiceSystem.Chance(state, work.Id, support, top.Id, lowball).Chance);
        sim.ApplyCommand(new NegotiateVoiceCommand { WorkId = work.Id, CharacterId = support, VoiceActorId = top.Id, OfferFee = lowball });
        VoiceActorState s = VoiceSystem.GetState(state, top.Id, create: false)!;
        Assert.Null(work.Cast[2].VoiceActorId);
        Assert.Equal(-1, s.Relation);                          // 压价被拒，得罪了
        Assert.Equal(state.WeekIndex + 8, s.CooldownUntilWeek);
        Assert.NotNull(VoiceSystem.Validate(state, work.Id, support, top.Id, lowball * 4)); // 冷却中：这段时间只能谈一次
    }

    [Trait("Data", "Full")]
    [Fact]
    public void Counter_CanBeAcceptedThatWeekOnly()
    {
        (GameState state, AnimeWork work) = Season();
        int main = work.Cast[1].CharacterId;
        VoiceActorDef va = Va(state, "takamine-shion");
        VoiceActorState s = VoiceSystem.GetState(state, va.Id, create: true)!;
        s.CounterFee = 20;
        s.CounterWeek = state.WeekIndex;
        s.CounterWorkId = work.Id;
        s.CounterCharacterId = main;
        s.CooldownUntilWeek = state.WeekIndex + 8;

        new AcceptVoiceCounterCommand { VoiceActorId = va.Id }.Apply(state); // 冷却中也能接受还价
        Assert.Equal(va.Id, work.Cast[1].VoiceActorId);
        Assert.Equal(20, work.Cast[1].ContractFee);
        Assert.Throws<ArgumentException>(() => new AcceptVoiceCounterCommand { VoiceActorId = va.Id }.Apply(state)); // 只能用一次
    }

    [Trait("Data", "Full")]
    [Fact]
    public void FullSchedule_IsRejectedWithoutTouchingRng()
    {
        (GameState state, AnimeWork work) = Season();
        // v0.29：一线别家最多占到只剩 1 档，最后一档被本社同季的另一部用掉 → 满。
        int season = VoiceSystem.SeasonOf(state, work);
        VoiceActorDef top = state.Data.VoiceActors.First(v => VoiceSystem.IsTop(state, v) && VoiceSystem.Booked(state, v, season) == v.Slots - 1);
        AnimeWork other = ScenarioSetup.CreateSeason(state, "声优同季", work.AirStartWeekIndex - state.WeekIndex);
        SignOne(state, other, other.Cast[0].CharacterId, top.Id);
        Assert.Equal(top.Slots, VoiceSystem.Booked(state, top, season));
        var before = state.EventRng.Capture();
        Assert.Throws<ArgumentException>(() => new NegotiateVoiceCommand
        {
            WorkId = work.Id, CharacterId = work.Cast[0].CharacterId, VoiceActorId = top.Id, OfferFee = 999,
        }.Apply(state));
        Assert.Equal(before.State, state.EventRng.Capture().State);
    }

    [Trait("Data", "Full")]
    [Fact]
    public void Voices_RaisePopularity_SetDubbingQuality_AndCostFees()
    {
        (GameState plainState, AnimeWork plain) = Season();
        Run(plainState, plain);
        (GameState voicedState, AnimeWork voiced) = Season();
        SignAll(voicedState, voiced, "amagi-makoto", "kurosaki-jin", "takamine-shion", "sakurai-nanami");
        Run(voicedState, voiced);

        Character leadPlain = plainState.GetCharacter(plain.Cast[0].CharacterId)!;
        Character leadVoiced = voicedState.GetCharacter(voiced.Cast[0].CharacterId)!;
        Assert.True(leadVoiced.Popularity > leadPlain.Popularity + 50, $"{leadPlain.Popularity} → {leadVoiced.Popularity}");

        // v0.19：声优演技进表演层（不再等于声音维度）。同一话：制作分相同，一线声优让单话分和评价都明显更高。
        Episode normal = voiced.Episodes.Find(e => e.EpisodeNo == 1)!;
        Episode normalPlain = plain.Episodes.Find(e => e.EpisodeNo == 1)!;
        Assert.False(normal.ForcedDelivery);
        Assert.Equal(normalPlain.CraftScore, normal.CraftScore);
        Assert.True(normal.ScoreFactors.Exists(f => f.Layer == ScoreLayers.Performance && f.Value > 0));
        Assert.True(normal.Score > normalPlain.Score * 12 / 10, $"{normalPlain.Score} → {normal.Score}");
        Assert.True(voiced.Evaluation >= plain.Evaluation + 10, $"评价 {plain.Evaluation} → {voiced.Evaluation}");
        Assert.True(voiced.Cost > plain.Cost);
        Assert.True(VoiceSystem.GetState(voicedState, "amagi-makoto", false)!.Fame > Va(voicedState, "amagi-makoto").Fame);
    }

    [Fact]
    public void RaiseThemUp_ThenTheyCostMore_AndRecastingAngersFans()
    {
        (GameState state, AnimeWork first) = Season();
        VoiceActorDef rookie = Va(state, "minase-koharu");
        int askBefore = VoiceSystem.Ask(state, rookie);
        SignAll(state, first, rookie.Id, "shirasagi-yuki", "aoi-hinata", "himura-sora");
        Run(state, first);

        VoiceActorState s = VoiceSystem.GetState(state, rookie.Id, false)!;
        Assert.True(s.Fame > rookie.Fame);
        Assert.True(VoiceSystem.Ask(state, rookie) > askBefore, "捧红了，身价上涨");
        Assert.Equal(1, s.Relation);
        Assert.True(s.Acting > rookie.Acting, "年轻声优演技成长");
        Character lead = state.GetCharacter(first.Cast[0].CharacterId)!;
        Assert.Equal(rookie.Id, lead.LastVoiceActorId);

        // 续作：换掉主角的声优 → 开播时粉丝反弹。
        AnimeWork sequel = ScenarioSetup.CreateSequel(state, first, "第二季", 10);
        Assert.Equal(first.Cast.Select(m => m.CharacterId), sequel.Cast.Select(m => m.CharacterId));
        Assert.All(sequel.Cast, m => Assert.Null(m.VoiceActorId)); // 合同不继承
        SignOne(state, sequel, sequel.Cast[0].CharacterId, "aoi-hinata");
        int affection = lead.Affection;
        var sim = new Simulation(state);
        VoiceRecastEvent? recast = null;
        for (int i = 0; i < 40 && recast is null; i++)
        {
            sim.AdvanceWeek();
            recast = state.PendingEvents.OfType<VoiceRecastEvent>().FirstOrDefault(e => e.CharacterId == lead.Id);
            state.PendingEvents.Clear();
            ResolveDrops(state, sim);
        }

        Assert.NotNull(recast);
        Assert.True(lead.Affection < affection);
        Assert.Equal(rookie.Id, recast!.OldVoiceActorId);
    }

    [Fact]
    public void CharacterStars_FollowPopularity_AndAddMerchRevenue()
    {
        GameData data = TestEnv.LoadRealData();
        var c = new Character();
        Assert.Equal(1, StarRatings.Character(data.Balance, c));
        c.Affection = 150;
        Assert.Equal(2, StarRatings.Character(data.Balance, c));
        c.Attention = 400;
        Assert.Equal(4, StarRatings.Character(data.Balance, c));

        (GameState state, AnimeWork work) = Season();
        Run(state, work);
        int stars = work.Cast.Sum(m => StarRatings.Character(state.Data.Balance, state.GetCharacter(m.CharacterId)!) - 1);
        Assert.True(stars > 0);
        var ctx = new Rules.RuleContext(state) { Work = work, Character = state.GetCharacter(work.Cast[0].CharacterId) };
        Assert.True(Rules.RuleEngine.Evaluate(ctx, new Rules.ConditionDef { Type = "compare", Field = "character.stars", Op = ">=", Value = 2 }));
    }

    [Trait("Data", "Full")]
    [Fact]
    public void RookieActing_IsHiddenUntilTheStudioHasASoundDepartment()
    {
        GameState state = NewState();
        VoiceActorView before = VoiceSystem.Roster(state, 0).Single(v => v.Id == "core:kanade-mio");
        Assert.True(before.ActingMax - before.ActingMin > 0);
        VoiceActorView famous = VoiceSystem.Roster(state, 0).Single(v => v.Id == "core:amagi-makoto");
        Assert.Equal(famous.ActingMin, famous.ActingMax);

        ScenarioSetup.AddStandardDepartments(state);
        VoiceActorView after = VoiceSystem.Roster(state, 0).Single(v => v.Id == "core:kanade-mio");
        Assert.Equal(70, after.ActingMin);
        Assert.Equal(70, after.ActingMax);
        Assert.Equal(30, VoiceSystem.Roster(state, 0).Count); // v0.29：初始 30 人（新人 12 / 中坚 10 / 一线 8）
    }

    [Trait("Data", "Full")]
    [Fact]
    public void VoiceCastingPackage_WaivesTopPenalty_AndCommentsNameTheVoiceActor()
    {
        (GameState state, AnimeWork work) = Season();
        var depts = ScenarioSetup.AddStandardDepartments(state);
        int lead = work.Cast[0].CharacterId;
        // v0.39：选角免掉「一线档期紧」（只对一线声优有用，次数用完 / 过期就没了）。
        VoiceActorDef top = state.AllVoiceActors().First(v => v.Id != "core:sakurai-nanami" && v.Id != "sakurai-nanami");
        VoiceSystem.GetState(state, top.Id, create: true)!.Fame = state.Data.Balance.Voice.Pool.TopFame;
        Assert.True(VoiceSystem.IsTop(state, top));
        int TopPenalty() => VoiceSystem.Chance(state, work.Id, lead, top.Id, 10).Factors.Where(f => f.Label.StartsWith("一线档期紧")).Sum(f => f.Value);
        Assert.Equal(-state.Data.Balance.Voice.Pool.TopNegotiationPenalty, TopPenalty());
        int normal = VoiceSystem.Chance(state, work.Id, lead, "sakurai-nanami", 10).Chance;
        new StartPackageCommand { TeamId = depts.Sound, PackageId = "voice-casting", WorkId = work.Id }.Apply(state);
        var sim = new Simulation(state);
        sim.AdvanceWeek();
        sim.AdvanceWeek();
        Assert.Equal(3, work.CastingWaivers);
        Assert.Equal(0, TopPenalty());
        Assert.Equal(normal, VoiceSystem.Chance(state, work.Id, lead, "sakurai-nanami", 10).Chance);
        int until = work.CastingWaiverUntil;
        work.CastingWaiverUntil = state.WeekIndex - 1;
        Assert.Equal(-state.Data.Balance.Voice.Pool.TopNegotiationPenalty, TopPenalty()); // 过期
        work.CastingWaiverUntil = until;

        SignOne(state, work, lead, "sakurai-nanami");
        Run(state, work);
        Comment? praise = null;
        foreach (Episode ep in work.Episodes.Where(e => e.CharacterIds.Contains(lead)))
        {
            for (int salt = 0; salt < 30 && praise is null; salt++)
            {
                praise = CommentGenerator.ForEpisode(state, work, ep, salt).All().FirstOrDefault(c => c.TemplateId == "core:x_va_praise");
            }
        }

        Assert.NotNull(praise);
        Assert.Contains("樱井 七海", praise!.Text);
        Assert.Contains("voice:core:sakurai-nanami", praise.Facts);
        Assert.All(praise.Facts, f => Assert.True(CommentGenerator.IsResolvable(state, f), f));
    }

    [Fact]
    public void WithoutVoices_SnapshotHasNoVoiceFields()
    {
        (GameState state, AnimeWork work) = Season();
        Run(state, work);
        string json = JsonConvert.SerializeObject(state.Capture());
        Assert.DoesNotContain("VoiceActorId", json);
        Assert.DoesNotContain("\"VoiceActors\"", json);
        Assert.DoesNotContain("ContractFee", json);
        Assert.Contains("WorldSeed", json);
    }

    // ---- 工具 ----

    private static GameState NewState() => new(2003, Seed, TestEnv.LoadRealData());

    private static VoiceActorDef Va(GameState state, string id) => state.Data.GetVoiceActor(id)!;

    private static (GameState, AnimeWork) Season()
    {
        GameState state = NewState();
        ScenarioSetup.AddStandardTeam(state);
        return (state, ScenarioSetup.CreateSeason(state, "声优", ScenarioSetup.StandardPreweeks));
    }

    /// <summary>不经谈判直接签（测试效果用）：按要价锁定。</summary>
    private static void SignOne(GameState state, AnimeWork work, int characterId, string voiceActorId)
    {
        CastMember m = work.Cast.Find(x => x.CharacterId == characterId)!;
        m.VoiceActorId = state.Data.GetVoiceActor(voiceActorId)!.Id;
        m.ContractFee = VoiceSystem.Ask(state, state.Data.GetVoiceActor(voiceActorId)!);
    }

    private static void SignAll(GameState state, AnimeWork work, params string[] ids)
    {
        for (int i = 0; i < ids.Length && i < work.Cast.Count; i++)
        {
            SignOne(state, work, work.Cast[i].CharacterId, ids[i]);
        }
    }

    private static void Run(GameState state, AnimeWork work)
    {
        var sim = new Simulation(state);
        for (int i = 0; i < 100 && !work.Evaluated; i++)
        {
            sim.AdvanceWeek();
            state.PendingEvents.Clear();
            ResolveDrops(state, sim);
        }

        Assert.True(work.Evaluated);
    }

    private static void ResolveDrops(GameState state, Simulation sim)
    {
        while (state.PendingDecisions.Count > 0)
        {
            sim.ApplyCommand(new ResolveDeadlineCommand { DecisionId = state.PendingDecisions[0].Id, Option = DropOption.Delay });
        }
    }
}
