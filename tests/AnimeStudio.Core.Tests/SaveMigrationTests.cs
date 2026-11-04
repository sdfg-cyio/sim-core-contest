using System;
using System.Linq;
using System.Collections.Generic;
using System.IO;
using AnimeStudio.Core.Data;
using AnimeStudio.Core.Model;
using AnimeStudio.Core.Sim;
using Newtonsoft.Json;
using Xunit;

namespace AnimeStudio.Core.Tests;

/// <summary>
/// 存档迁移链守护：tests/fixtures/saves/v{n}.json 是各 SchemaVersion 的真实快照，
/// 永久保留（每升版新增一份，旧的永不删、永不重写）。任何破坏旧档可读性的改动都会在这里先红。
/// </summary>
public class SaveMigrationTests
{
    /// <summary>v41（v0.44 大事记）：本作 / 对手 / 题材的条目（当事员工、社名、参数）读回来不变；能继续跑、继续往后记。</summary>
    [Fact]
    public void FixtureV41_Loads_WithChronicle_AndContinuesRunning()
    {
        GameSnapshot snapshot = LoadFixture("v41.json");
        Assert.Equal(41, snapshot.SchemaVersion);
        var state = GameState.Restore(snapshot, TestEnv.LoadRealData());
        ChronicleEntry major = state.Chronicle.Single(e => e.Type == ChronicleTypes.MajorBreakdown);
        Assert.Equal((state.Works[0].Id, 300, 3, "2"), (major.WorkId, major.EmployeeId, major.Value, major.Arg));
        ChronicleEntry rival = state.Chronicle.Single(e => e.RivalWorkId == 9001);
        Assert.Equal((7, "存档 对手社", 55), (rival.StudioId, rival.StudioName, rival.Value));
        Assert.Single(state.Chronicle, e => e.Type == ChronicleTypes.TrendRise && e.Arg == "core:mecha");
        Assert.Contains(state.Chronicle, e => e.Type == ChronicleTypes.Delay && e.WorkId == state.Works[0].Id); // 跑到第 20 周自然记下的
        Assert.Contains(state.Chronicle, e => e.Type == ChronicleTypes.Greenlit && e.RivalWorkId > 0);
        AssertRoundTrip(snapshot, state);
        ContinueRunning(LoadFixture("v41.json"), 4);
    }

    /// <summary>v40 → v41：只改版本号，大事记为空（旧的开播 / 霸权不补记），读档后接着往后记。</summary>
    [Fact]
    public void FixtureV40_MigratesToV41_EmptyChronicle()
    {
        var state = GameState.Restore(LoadFixture("v40.json"), TestEnv.LoadRealData());
        Assert.Empty(state.Chronicle);
        Assert.Equal(SnapshotMigrations.CurrentVersion, state.Capture().SchemaVersion);
    }

    /// <summary>v40（v0.42 版权合作）：邀约、在约 / 到期的合约（含不显示的翻车率、分成口径、翻车周）、商务拓展有效期读回来不变；能继续跑。</summary>
    [Fact]
    public void FixtureV40_Loads_WithCollab_AndContinuesRunning()
    {
        GameSnapshot snapshot = LoadFixture("v40.json");
        Assert.Equal(40, snapshot.SchemaVersion);
        var state = GameState.Restore(snapshot, TestEnv.LoadRealData());
        CollabDeal offer = Assert.Single(state.CollabOffers);
        Assert.True(offer.Exclusive);
        Assert.Equal(2, state.CollabDeals.Count);
        CollabDeal game = state.CollabDeals.Single(d => d.Active);
        Assert.Equal((500, 30, 1100, 26L, 900L), (game.ShareBasisPermille, game.FlopWeek, game.Performance, game.ShareRevenue, game.FansLost));
        Assert.Single(state.CollabDeals, d => d.Ended && d.FansGained == 450);
        Assert.Equal((60, 1, 4), (state.BizDevUntilWeek, state.CollabSeason, state.NextCollabId));
        AssertRoundTrip(snapshot, state);
        ContinueRunning(LoadFixture("v40.json"), 4);
    }

    /// <summary>v39 → v40：只改版本号，没有邀约 / 合约，商务拓展没开。</summary>
    [Fact]
    public void FixtureV39_MigratesToV40_NoCollab()
    {
        var state = GameState.Restore(LoadFixture("v39.json"), TestEnv.LoadRealData());
        Assert.Empty(state.CollabOffers);
        Assert.Empty(state.CollabDeals);
        Assert.Equal(0, state.BizDevUntilWeek);
        Assert.Equal(SnapshotMigrations.CurrentVersion, state.Capture().SchemaVersion);
    }

    /// <summary>v39（v0.41 市场部 + 周边）：在售 / 已关的周边线、日元零头、适配记录、角色歌唱片加成读回来不变；能继续跑（在售线照常卖）。</summary>
    [Fact]
    public void FixtureV39_Loads_WithMerchAndAdaptation_AndContinuesRunning()
    {
        GameSnapshot snapshot = LoadFixture("v39.json");
        Assert.Equal(39, snapshot.SchemaVersion);
        var state = GameState.Restore(snapshot, TestEnv.LoadRealData());
        Assert.Single(state.Teams, t => CoverageSystem.IsKind(state, t, CoverageSystem.Market));
        Assert.Equal(2, state.MerchLines.Count);
        MerchLine goods = state.MerchLines.Single(l => !l.Closed);
        Assert.Equal((1234, 800L, 28), (goods.Sold, goods.YenCarry, goods.LockedUntilWeek));
        Assert.Single(state.MerchLines, l => l.Closed && l.BaseWorkId == state.Works[0].Id);
        Assert.Equal(3, state.NextMerchLineId);
        Assert.Equal(2, state.AdaptationRecords.Count);
        Assert.Contains(state.Characters, c => c.RecordBonus == 150);
        AssertRoundTrip(snapshot, state);
        ContinueRunning(LoadFixture("v39.json"), 4);
    }

    /// <summary>v38 → v39：只改版本号，周边 / 适配记录为空，作品没有角色收入字段也照常读。</summary>
    [Fact]
    public void FixtureV38_MigratesToV39_NoMerch()
    {
        var state = GameState.Restore(LoadFixture("v38.json"), TestEnv.LoadRealData());
        Assert.Empty(state.MerchLines);
        Assert.Empty(state.AdaptationRecords);
        Assert.Equal(SnapshotMigrations.CurrentVersion, state.Capture().SchemaVersion);
    }

    /// <summary>v38（v0.40 质量部 + 人力部）：挂靠、修复点、猎头单、专属候选人、潜力课次数读回来不变；能继续跑。</summary>
    [Fact]
    public void FixtureV38_Loads_WithCoverageDepartments_AndContinuesRunning()
    {
        GameSnapshot snapshot = LoadFixture("v38.json");
        Assert.Equal(38, snapshot.SchemaVersion);
        var state = GameState.Restore(snapshot, TestEnv.LoadRealData());
        Team quality = state.Teams.Single(t => CoverageSystem.IsKind(state, t, CoverageSystem.Quality));
        Assert.Equal((state.Works[0].Id, 7), (quality.AttachedWorkId, quality.RepairPoints));
        Team hr = state.Teams.Single(t => CoverageSystem.IsKind(state, t, CoverageSystem.Hr));
        Assert.Equal(("artist", "regular", 3), (hr.HeadhuntJob, hr.HeadhuntTier, hr.HeadhuntWeeks));
        Assert.Single(state.Candidates, c => c.Exclusive);
        Assert.Single(state.Employees, e => e.PotentialClasses == 1);
        AssertRoundTrip(snapshot, state);
        ContinueRunning(LoadFixture("v38.json"), 4);
    }

    /// <summary>v37 → v38：开研究、建过培养室的旧档 → 人力部已研究，补建一个空人力部。</summary>
    [Fact]
    public void FixtureV37_MigratesToV38_TrainingRoomJoinsHr()
    {
        var state = GameState.Restore(LoadFixture("v37.json"), TestEnv.LoadRealData());
        Assert.Contains("core:dept-hr", state.Research!.Done);
        Assert.Single(state.Teams, t => CoverageSystem.IsKind(state, t, CoverageSystem.Hr));
    }

    /// <summary>v37（v0.39 专业部门）：部门升级、外单冷却、品牌、音效素材库、作品 / 话的部门效果、常驻和占人到播完的包读回来不变；能继续跑。</summary>
    [Fact]
    public void FixtureV37_Loads_WithDepartmentRework_AndContinuesRunning()
    {
        GameSnapshot snapshot = LoadFixture("v37.json");
        Assert.Equal(37, snapshot.SchemaVersion);
        var state = GameState.Restore(snapshot, TestEnv.LoadRealData());
        Assert.True(DepartmentSystem.HasUpgrade(state, "recording-studio"));
        Assert.Single(state.ExternalCooldowns);
        Assert.Equal(2, state.StudioBrand);
        Assert.Equal(20, state.SfxLibraryTenths);
        AnimeWork work = state.Works[0];
        Assert.Equal((2, 15, 100, 300), (work.CastingWaivers, work.StabilityBonus, work.ActingBonusPermille, work.NoiseCut["visual"]));
        Episode song = work.Episodes.First(e => e.EpisodeNo == 2);
        Assert.True(song.InsertSong && song.GodSong);
        Assert.Equal((200, 61), (song.SpotlightPermille, song.BdQuality));
        Assert.Contains(state.DepartmentJobs, j => j.Ongoing && j.IpId == work.IpId);
        Assert.Contains(state.DepartmentJobs, j => j.Holding);
        AssertRoundTrip(snapshot, state); // 读写一致
        ContinueRunning(LoadFixture("v37.json"), 4);
    }

    /// <summary>
    /// 读写一致：除了 v0.40 迁移补建的人力部（开研究、建过培养室的旧档），读回来再存应和原快照逐字节一样。
    /// </summary>
    private static void AssertRoundTrip(GameSnapshot snapshot, GameState state)
    {
        GameSnapshot captured = state.Capture();
        var known = new HashSet<int>(snapshot.Teams.Select(t => t.Id));
        List<Team> added = captured.Teams.Where(t => !known.Contains(t.Id)).ToList();
        Assert.All(added, t => Assert.True(CoverageSystem.IsKind(state, t, CoverageSystem.Hr), $"读档多出了团队 {t.Name}"));
        captured.Teams = captured.Teams.Where(t => known.Contains(t.Id)).ToList();
        Assert.Equal(JsonConvert.SerializeObject(snapshot), JsonConvert.SerializeObject(captured));
    }

    /// <summary>v36 → v37：录音棚（特殊房间）换成音响部升级（有音响部）或退建造费（没有）；旧外单邀约清掉；部门名声不再读。</summary>
    [Fact]
    public void FixtureV36_MigratesToV37_RoomBecomesUpgrade()
    {
        GameSnapshot snapshot = LoadFixture("v36.json");
        snapshot.Rooms.Add("core:recording-studio");
        var state = GameState.Restore(snapshot, TestEnv.LoadRealData());
        Assert.Empty(state.ExternalOffers);
        Assert.Equal(state.Teams.Exists(t => t.DepartmentTypeId == "core:sound-dept"), DepartmentSystem.HasUpgrade(state, "recording-studio"));
        Assert.DoesNotContain("\"Rooms\"", JsonConvert.SerializeObject(state.Capture()));
    }

    /// <summary>v36（v0.38 人物）：人物设定、叙事定位、关系类型声明、官方 CP、原作模板的设定读回来不变；能继续跑。</summary>
    [Fact]
    public void FixtureV36_Loads_WithCharacterDesign_AndContinuesRunning()
    {
        GameSnapshot snapshot = LoadFixture("v36.json");
        Assert.Equal(36, snapshot.SchemaVersion);
        var state = GameState.Restore(snapshot, TestEnv.LoadRealData());
        AnimeWork work = state.Works[0];
        Character lead = state.GetCharacter(work.Cast[0].CharacterId)!;
        Assert.Equal("core:airhead", lead.Design.PersonalityId);
        Assert.Equal(new[] { "core:ahoge", "core:brown-hair" }, lead.Design.LookIds);
        Assert.Equal(1224, lead.Design.Birthday);
        Assert.Equal(new[] { "core:senpai" }, state.GetCharacter(work.Cast[1].CharacterId)!.Design.TraitIds);
        Assert.Equal(CastRole.Partner, work.Cast[1].Role);
        Assert.Equal(Gender.Unknown, state.GetCharacter(work.Cast[2].CharacterId)!.Design.Gender);
        Assert.Equal(RelationIds.Yuri, work.Relation);
        Assert.Equal((1, 2), (state.GetIp(work.IpId)!.OfficialCpA, state.GetIp(work.IpId)!.OfficialCpB));
        RightsOffer offer = state.RightsOffers.Last();
        Assert.Equal("romance", offer.Relation);
        Assert.Equal("core:elf", offer.Characters[1].Design.RaceId);
        AssertRoundTrip(snapshot, state); // 读写一致
        ContinueRunning(LoadFixture("v36.json"), 4);
    }

    /// <summary>v35 → v36：原型换成性格（可靠前辈 → 包容、吉祥物 → 天然呆），定位换成性别（吉祥物 / 反派 → 不明），旧 Main = 伙伴，新人声优的擅长原型换成性格。</summary>
    [Fact]
    public void FixtureV35_MigratesToV36_ArchetypeAndPositionBecomeDesign()
    {
        GameSnapshot snapshot = LoadFixture("v35.json");
        var state = GameState.Restore(snapshot, TestEnv.LoadRealData());
        AnimeWork work = state.Works[0];
        Character lead = state.GetCharacter(work.Cast[0].CharacterId)!;
        Assert.Equal("core:airhead", lead.Design.PersonalityId);
        Assert.Equal(Gender.Female, lead.Design.Gender);
        Assert.Equal(CharacterFitSystem.HumanRaceId, lead.Design.RaceId);
        Assert.Equal(CastRole.Companion, work.Cast[1].Role); // 旧 Main
        Character mascot = state.Characters.First(c => c.Name == "小霸");
        Assert.Equal("core:airhead", mascot.Design.PersonalityId);
        Assert.Equal(Gender.Unknown, mascot.Design.Gender);
        Assert.All(state.Characters, c => Assert.NotNull(state.Data.GetCharacterTag(c.Design.PersonalityId)));
        Assert.Equal(new[] { "core:genki" }, state.DebutVoiceActors[0].Personalities);
    }

    /// <summary>v35（v0.37 看点·机制）：一人原画指定者、赞助费、作品隐形标签、单话专属卡判定读回来不变；能继续跑。</summary>
    [Fact]
    public void FixtureV35_Loads_WithMechanism_AndContinuesRunning()
    {
        GameSnapshot snapshot = LoadFixture("v35.json");
        Assert.Equal(35, snapshot.SchemaVersion);
        var state = GameState.Restore(snapshot, TestEnv.LoadRealData());
        AnimeWork work = state.Works[0];
        Assert.Equal(300, work.SoloAnimatorId);
        Assert.Equal(120, work.SponsorFee);
        Assert.Equal(new[] { WorkTags.StyleBreak, "twist-fail" }, work.Tags);
        Episode first = work.Episodes.First(e => e.EpisodeNo == 1);
        Assert.Equal(MechanismResults.SmallFail, first.MechanismResult);
        Assert.Equal(-80, first.MechanismValue);
        AssertRoundTrip(snapshot, state); // 读写一致
        ContinueRunning(LoadFixture("v35.json"), 4);
    }

    /// <summary>v34 → v35：作品没有机制组字段（指定者 0、没有标签、没有判定）。</summary>
    [Fact]
    public void FixtureV34_MigratesToV35_EmptyMechanism()
    {
        var state = GameState.Restore(LoadFixture("v34.json"), TestEnv.LoadRealData());
        Assert.All(state.Works, w => Assert.True(w.SoloAnimatorId == 0 && w.Tags.Count == 0 && w.SponsorFee == 0));
        Assert.All(state.Works.SelectMany(w => w.Episodes), e => Assert.Equal(string.Empty, e.MechanismResult));
    }

    /// <summary>v34（v0.36 看点）：作品的内核、技法、维度加成（定分 Tenths / 修正 Permille）、技法改过的工作量、使用价读回来不变；能继续跑。</summary>
    [Fact]
    public void FixtureV34_Loads_WithSellingPoints_AndContinuesRunning()
    {
        GameSnapshot snapshot = LoadFixture("v34.json");
        Assert.Equal(34, snapshot.SchemaVersion);
        var state = GameState.Restore(snapshot, TestEnv.LoadRealData());
        AnimeWork work = state.Works[0];
        Assert.Equal(new[] { "core:guts", "core:hot-blood" }, work.ThemeIds);
        Assert.Equal(new[] { "core:flashback-open", "core:dezaki", "core:limited-animation" }, work.TechniqueIds);
        Assert.Contains(work.DimensionBonuses, b => b.Source == "core:flashback-open" && b.Tenths > 0 && b.Permille == 0);
        Assert.Contains(work.DimensionBonuses, b => b.Source == "core:dezaki" && b.Permille > 0);
        Assert.True(work.SellingPointCost > 0);
        Assert.True(SellingPointSystem.WorkloadPermille(state, work, "animation") < 1000);
        AssertRoundTrip(snapshot, state); // 读写一致
        ContinueRunning(LoadFixture("v34.json"), 4);
    }

    /// <summary>v33 → v34：作品没有看点；研究档按开局年补内核 / 技法的常识自带（不随机送）。</summary>
    [Fact]
    public void FixtureV33_MigratesToV34_SeedsCommonSellingPoints()
    {
        var state = GameState.Restore(LoadFixture("v33.json"), TestEnv.LoadRealData());
        Assert.All(state.Works, w => Assert.Empty(w.TechniqueIds));
        Assert.Contains("core:theme-guts", state.Research!.Done); // 常识年 1970
        Assert.Contains("core:tech-flashback-open", state.Research.Done); // 常年
        Assert.DoesNotContain("core:tech-dezaki", state.Research.Done); // 创意：要研究
    }

    /// <summary>v33（v0.34 研究）：研究部、已研究、队列、进度与已付、自动接下一项、作品工艺代与先驱 / 跟风标记读回来不变；能继续跑。</summary>
    [Fact]
    public void FixtureV33_Loads_WithResearch_AndContinuesRunning()
    {
        GameSnapshot snapshot = LoadFixture("v33.json");
        Assert.Equal(33, snapshot.SchemaVersion);
        var state = GameState.Restore(snapshot, TestEnv.LoadRealData());
        ResearchState r = state.Research!;
        Assert.Equal(new[] { "core:genre-jk", "core:genre-mecha", "core:genre-dinosaur" }, r.Done.Where(id => id.StartsWith("core:genre-"))); // v0.36 起读档补内核 / 技法常识自带
        Assert.Equal(new[] { "core:genre-band", "core:genre-idol" }, r.Queue);
        Assert.Equal((120, true), (r.Progress[0].Points, r.Progress[0].Paid));
        Assert.True(r.AutoNext);
        Assert.True(ResearchSystem.HasDepartment(state));
        Assert.Contains(state.Employees, e => e.JobId == "researcher" && e.Skills.Research == 62);
        AnimeWork work = state.Works[0];
        Assert.Equal(1, work.CraftEra);
        Assert.True(work.Pioneer && work.TrendFollow && !work.BehindCraft);
        Assert.False(ResearchSystem.GenreAvailable(state, "idol"));
        ContinueRunning(LoadFixture("v33.json"), 4);
    }

    /// <summary>v32（v0.33 职种）：摄影·CG、八项属性、交际课程、班长读回来不变；能继续跑。</summary>
    [Fact]
    public void FixtureV32_Loads_WithCompositorAndAttributes_AndContinuesRunning()
    {
        GameSnapshot snapshot = LoadFixture("v32.json");
        Assert.Equal(32, snapshot.SchemaVersion);
        var state = GameState.Restore(snapshot, TestEnv.LoadRealData());
        Assert.Contains(state.Employees, e => e.JobId == "compositor");
        Assert.Contains(state.Employees, e => e.JobId == "promoter" && e.Skills.Social == 55 && e.Skills.Management == 55);
        Assert.Contains(state.Teams, t => t.Course == Dimensions.Social);
        Employee leader = state.Employees.Single(e => e.Id == state.GetTeam(Team.StartingTeamId)!.LeaderId);
        Assert.Equal(72, leader.Skills.Management);
        Assert.True(QualitySystem.LeaderBonus(state.Data.Balance, leader) > 0);
        ContinueRunning(LoadFixture("v32.json"), 4);
    }

    [Fact]
    public void FixtureV31_Loads_WithDimensionBonusAndPolishPriority_AndContinuesRunning()
    {
        GameSnapshot snapshot = LoadFixture("v31.json");
        Assert.Equal(31, snapshot.SchemaVersion);
        var state = GameState.Restore(snapshot, TestEnv.LoadRealData());
        AnimeWork work = state.Works[0];
        DimensionBonus bonus = Assert.Single(work.DimensionBonuses);
        Assert.Equal((Dimensions.Animation, 80), (bonus.Dimension, bonus.Permille));
        Episode priority = Assert.Single(work.Episodes, e => e.PolishPriority);
        Assert.Equal("animation", priority.PolishProcessId);
        Assert.Contains(work.Episodes.SelectMany(e => e.Processes), p => p.Repaired > 0);
        ContinueRunning(LoadFixture("v31.json"), 4);
    }

    /// <summary>v30 → v31：新字段取默认值（没有维度加成、没有指定精修、修掉 0 处）。</summary>
    [Fact]
    public void V30Fixture_MigratesWithEmptyQualityLayer()
    {
        var state = GameState.Restore(LoadFixture("v30.json"), TestEnv.LoadRealData());
        Assert.All(state.Works, w => Assert.Empty(w.DimensionBonuses));
        Assert.All(state.Works.SelectMany(w => w.Episodes), e => Assert.False(e.PolishPriority));
        Assert.All(state.Works.SelectMany(w => w.Episodes).SelectMany(e => e.Processes), p => Assert.Equal(0, p.Repaired));
    }

    /// <summary>v30（v0.31 累加制）：整部预算档、工序分数 / 基准工作量读回来不变；能继续跑。</summary>
    [Fact]
    public void FixtureV30_Loads_WithWorkTierAndScores_AndContinuesRunning()
    {
        GameSnapshot snapshot = LoadFixture("v30.json");
        Assert.Equal(30, snapshot.SchemaVersion);
        var state = GameState.Restore(snapshot, TestEnv.LoadRealData());
        AnimeWork work = state.Works[0];
        Assert.Equal("premium", work.BudgetTier);
        Assert.All(work.Episodes.Where(e => e.EpisodeNo > 0).SelectMany(e => e.Processes), p => Assert.True(p.BenchmarkLoad > 0));
        Assert.Contains(work.Episodes.SelectMany(e => e.Processes), p => p.WorkloadDone > 0 && p.Score > 0);
        ContinueRunning(LoadFixture("v30.json"), 4);
    }

    /// <summary>v29 → v30：作品档取各话档位的众数；没交片的工序按旧贡献补算分数和基准工作量；已结算的单话分改成比值‰。</summary>
    [Fact]
    public void V29Fixture_MigratesToAccumulatedScores()
    {
        GameSnapshot snapshot = LoadFixture("v29.json");
        var state = GameState.Restore(snapshot, TestEnv.LoadRealData());
        AnimeWork work = state.Works[0];
        Assert.Null(work.BudgetTier); // v29 fixture 只有 3 话改了档，其余标准 → 众数 = 标准
        foreach (Episode e in work.Episodes.Where(e => e.EpisodeNo > 0))
        {
            foreach (ProcessState p in e.Processes)
            {
                Assert.True(p.BenchmarkLoad > 0);
                if (p.WorkloadDone > 0) Assert.True(p.Score > 0, $"第 {e.EpisodeNo} 话 {p.ProcessId} 做了 {p.WorkloadDone} 点却没有分");
            }

            if (e.QualitySettled) Assert.InRange(e.Score, 1, 5 * QualitySystem.RatioScale);
        }

        ContinueRunning(LoadFixture("v29.json"), 4);
    }

    /// <summary>v29（v0.29）：银行（透支、超额周数）、出道新人、引退声优读回来不变；引退的不进名册、谈不了；能继续跑。</summary>
    [Fact]
    public void FixtureV29_Loads_WithBankAndVoicePool_AndContinuesRunning()
    {
        GameSnapshot snapshot = LoadFixture("v29.json");
        Assert.Equal(29, snapshot.SchemaVersion);
        var state = GameState.Restore(snapshot, TestEnv.LoadRealData());
        Assert.True(state.BankEnabled);
        Assert.Equal(3, state.OverLimitWeeks);
        Assert.True(BankSystem.OverLimit(state));
        Assert.NotNull(state.GetVoiceActor("core:debut-2003-1"));
        Assert.Contains(VoiceSystem.Roster(state, 0), v => v.Id == "core:debut-2003-1");
        Assert.DoesNotContain(VoiceSystem.Roster(state, 0), v => v.Id == "core:kurosaki-jin");
        ContinueRunning(LoadFixture("v29.json"), 4);
    }

    /// <summary>v28 → v29：旧档不开银行（资金为负照旧没有后果）、声优池读档后第一次推进时初始化。</summary>
    [Fact]
    public void V28Fixture_HasNoBank_AndVoicePoolStartsOnNextWeek()
    {
        GameSnapshot snapshot = LoadFixture("v28.json");
        Assert.Equal(28, snapshot.SchemaVersion);
        var state = GameState.Restore(snapshot, TestEnv.LoadRealData());
        Assert.False(state.BankEnabled);
        Assert.Equal(long.MaxValue, BankSystem.Limit(state));
        Assert.Equal(0, state.VoicePoolYear);
        VoicePoolSystem.RunWeek(state); // 第一次推进时（AdvanceWeek 开头）就是这一步
        Assert.Equal(EraSystem.Year(state), state.VoicePoolYear);
    }

    /// <summary>v24 → v25：删除制作进行，旧档里的制作进行改成演出家，读档后能继续跑。</summary>
    [Fact]
    public void V24Fixture_ProducerBecomesDirector()
    {
        GameSnapshot snapshot = LoadFixture("v24.json");
        Assert.Equal(24, snapshot.SchemaVersion);
        snapshot.Employees[0].JobId = "producer";
        SnapshotMigrations.Migrate(snapshot);
        Assert.Equal(SnapshotMigrations.CurrentVersion, snapshot.SchemaVersion);
        Assert.Equal("director", snapshot.Employees[0].JobId);
        Assert.DoesNotContain(snapshot.Employees, e => e.JobId == "producer");
        ContinueRunning(snapshot, 4);
    }

    [Fact]
    public void FixtureV1_Loads_Migrates_AndContinuesRunning()
    {
        GameSnapshot snapshot = LoadFixture("v1.json");
        Assert.Equal(1, snapshot.SchemaVersion);

        SnapshotMigrations.Migrate(snapshot);
        Assert.Equal(SnapshotMigrations.CurrentVersion, snapshot.SchemaVersion);

        // v1→v2：EpisodeId 全局唯一且非 0；旧 Index 平移为 EpisodeNo（正片 1..N 各一次，总集篇为 0）。
        var ids = new HashSet<int>();
        foreach (AnimeWork work in snapshot.Works)
        {
            var nos = new HashSet<int>();
            foreach (Episode episode in work.Episodes)
            {
                Assert.NotEqual(0, episode.EpisodeId);
                Assert.True(ids.Add(episode.EpisodeId), $"EpisodeId 重复：{episode.EpisodeId}");
                if (episode.EpisodeNo > 0)
                {
                    Assert.True(nos.Add(episode.EpisodeNo), $"EpisodeNo 重复：{episode.EpisodeNo}");
                }
            }

            Assert.Contains(1, nos);
        }

        // 待决事项已改为 EpisodeId 引用且能解析到正片。
        foreach (PendingDecision decision in snapshot.PendingDecisions)
        {
            Assert.Contains(decision.EpisodeId, ids);
        }

        AssertSingleDefaultTeam(snapshot);
        ContinueRunning(snapshot, 4);
    }

    [Fact]
    public void FixtureV2_Loads_AndContinuesRunning()
    {
        GameSnapshot snapshot = LoadFixture("v2.json");
        Assert.Equal(2, snapshot.SchemaVersion);

        SnapshotMigrations.Migrate(snapshot);
        Assert.Equal(SnapshotMigrations.CurrentVersion, snapshot.SchemaVersion);

        AssertSingleDefaultTeam(snapshot);
        ContinueRunning(snapshot, 4);
    }

    [Fact]
    public void FixtureV3_Loads_AndContinuesRunning()
    {
        GameSnapshot snapshot = LoadFixture("v3.json");
        Assert.Equal(3, snapshot.SchemaVersion);

        SnapshotMigrations.Migrate(snapshot);
        Assert.Equal(SnapshotMigrations.CurrentVersion, snapshot.SchemaVersion);

        AssertSingleDefaultTeam(snapshot);
        AssertQualityBackfilled(snapshot);
        ContinueRunning(snapshot, 4);
    }

    [Fact]
    public void FixtureV4_Loads_AndContinuesRunning()
    {
        GameSnapshot snapshot = LoadFixture("v4.json");
        Assert.Equal(4, snapshot.SchemaVersion);

        SnapshotMigrations.Migrate(snapshot);
        Assert.Equal(SnapshotMigrations.CurrentVersion, snapshot.SchemaVersion);

        AssertSingleDefaultTeam(snapshot);
        ContinueRunning(snapshot, 4);
    }

    [Fact]
    public void FixtureV5_Loads_AndContinuesRunning()
    {
        GameSnapshot snapshot = LoadFixture("v5.json");
        Assert.Equal(5, snapshot.SchemaVersion);

        SnapshotMigrations.Migrate(snapshot);
        Assert.Equal(SnapshotMigrations.CurrentVersion, snapshot.SchemaVersion);

        // v5：事件日志随档保存，每条都带追溯码。
        Assert.NotEmpty(snapshot.IncidentLog);
        Assert.All(snapshot.IncidentLog, i => Assert.False(string.IsNullOrEmpty(i.Cause)));
        AssertSingleDefaultTeam(snapshot);

        // v5→v6：话型卡 ID 补 core 命名空间；v5 没有角色。
        AssertEpisodeTypesQualified(snapshot);
        Assert.Empty(snapshot.Characters);
        ContinueRunning(snapshot, 4);
    }

    [Fact]
    public void FixtureV6_Loads_AndContinuesRunning()
    {
        GameSnapshot snapshot = LoadFixture("v6.json");
        Assert.Equal(6, snapshot.SchemaVersion);

        SnapshotMigrations.Migrate(snapshot);
        Assert.Equal(SnapshotMigrations.CurrentVersion, snapshot.SchemaVersion);

        // v6：角色、演员表、主角色与人气随档保存（第 20 周已播出数话）。
        Assert.NotEmpty(snapshot.Characters);
        Assert.Contains(snapshot.Characters, c => c.Attention > 0);
        AnimeWork work = Assert.Single(snapshot.Works);
        Assert.NotEmpty(work.Cast);
        Assert.Contains(work.Episodes, e => e.CharacterIds.Count > 0);
        AssertEpisodeTypesQualified(snapshot);
        AssertSingleDefaultTeam(snapshot);
        ContinueRunning(snapshot, 4);
    }

    [Fact]
    public void FixtureV7_Loads_AndContinuesRunning()
    {
        GameSnapshot snapshot = LoadFixture("v7.json");
        Assert.Equal(7, snapshot.SchemaVersion);

        SnapshotMigrations.Migrate(snapshot);

        // v7：资金与周薪随档保存（第 20 周，已发过 20 周工资，作品已有成本）。
        Assert.NotEqual(3000, snapshot.Funds);
        Assert.All(snapshot.Employees, e => Assert.True(e.WeeklySalary > 0));
        Assert.True(Assert.Single(snapshot.Works).Cost > 0);
        AssertSingleDefaultTeam(snapshot);
        ContinueRunning(snapshot, 4);
    }

    [Fact]
    public void FixtureV8_Loads_WithElements_AndContinuesRunning()
    {
        GameSnapshot snapshot = LoadFixture("v8.json");
        Assert.Equal(8, snapshot.SchemaVersion);

        SnapshotMigrations.Migrate(snapshot);

        AnimeWork work = Assert.Single(snapshot.Works);
        Assert.Equal(new[] { "core:jk", "core:dinosaur" }, work.ElementIds);
        ContinueRunning(snapshot, 4);
    }

    [Fact]
    public void V7Fixture_MigratesWithoutElements_AndCommentsStillGenerate()
    {
        GameSnapshot snapshot = LoadFixture("v7.json");
        SnapshotMigrations.Migrate(snapshot);
        var state = GameState.Restore(snapshot, TestEnv.LoadRealData());
        AnimeWork work = Assert.Single(state.Works);
        Assert.Empty(work.ElementIds);

        Episode aired = work.Episodes.Find(e => e.DeliveryStatus == DeliveryStatus.Aired)!;
        Content.CommentFeed feed = Content.CommentGenerator.ForEpisode(state, work, aired);
        Assert.NotEmpty(feed.Danmaku);
        Assert.All(feed.All(), c => Assert.DoesNotContain("{", c.Text));
    }

    [Fact]
    public void V6Fixture_MigratesWithStartingFunds_AndSalariesAreFilledOnFirstPayday()
    {
        GameSnapshot snapshot = LoadFixture("v6.json");
        SnapshotMigrations.Migrate(snapshot);
        Assert.Equal(3000, snapshot.Funds);

        var state = GameState.Restore(snapshot, TestEnv.LoadRealData());
        Assert.All(state.Employees, e => Assert.Equal(0, e.WeeklySalary));
        var sim = new Simulation(state);
        while (state.PendingDecisions.Count > 0)
        {
            sim.ApplyCommand(new ResolveDeadlineCommand { DecisionId = state.PendingDecisions[0].Id, Option = DropOption.Delay });
        }

        sim.AdvanceWeek();
        Assert.All(state.Employees, e => Assert.True(e.WeeklySalary > 0));
        Assert.True(state.Funds < 3000);
    }

    [Fact]
    public void FixtureV9_Loads_WithOutsourcing_AndContinuesRunning()
    {
        GameSnapshot snapshot = LoadFixture("v9.json");
        Assert.Equal(9, snapshot.SchemaVersion);
        SnapshotMigrations.Migrate(snapshot);

        AnimeWork work = Assert.Single(snapshot.Works);
        Assert.Equal("core:overseas", Assert.Single(work.Outsourcing).OutsourcerId);
        Assert.Contains(work.Episodes, e => e.Processes.Exists(p => p.Contributions.Exists(c => c.OutsourcerId == "core:overseas")));
        ContinueRunning(snapshot, 4);
    }

    [Fact]
    public void FixtureV10_Loads_WithDepartments_AndContinuesRunning()
    {
        GameSnapshot snapshot = LoadFixture("v10.json");
        Assert.Equal(10, snapshot.SchemaVersion);
        SnapshotMigrations.Migrate(snapshot);

        Assert.Equal(3, snapshot.Teams.FindAll(t => t.IsDepartment).Count);
        Assert.Contains(snapshot.DepartmentJobs, j => j.PackageId == "core:art-settings" && j.Completed);
        Assert.Contains(snapshot.DepartmentAssets, a => a.PackageId == "core:art-settings");
        ContinueRunning(snapshot, 4);
    }

    [Fact]
    public void FixtureV11_Loads_WithStarAndExternalContract_AndContinuesRunning()
    {
        GameSnapshot snapshot = LoadFixture("v11.json");
        Assert.Equal(11, snapshot.SchemaVersion);
        SnapshotMigrations.Migrate(snapshot);

        Assert.Contains(snapshot.Employees, e => e.Traits.Contains("star"));
        Assert.Contains(snapshot.DepartmentJobs, j => j.IsExternal && j.OfferId == 1);
        ContinueRunning(snapshot, 4);
    }

    [Fact]
    public void FixtureV12_Loads_WithVoiceActors_AndContinuesRunning()
    {
        GameSnapshot snapshot = LoadFixture("v12.json");
        Assert.Equal(12, snapshot.SchemaVersion);
        SnapshotMigrations.Migrate(snapshot);

        Assert.NotEqual(0UL, snapshot.WorldSeed);
        Assert.Contains(snapshot.Works[0].Cast, m => m.VoiceActorId is not null && m.ContractFee > 0);
        Assert.NotEmpty(snapshot.VoiceActors);
        ContinueRunning(snapshot, 4);
    }

    [Fact]
    public void V12Fixture_MigratesQualityToScores()
    {
        GameSnapshot snapshot = LoadFixture("v12.json");
        SnapshotMigrations.Migrate(snapshot);

        Assert.Equal(SnapshotMigrations.CurrentVersion, snapshot.SchemaVersion);
        var done =snapshot.Works.SelectMany(w => w.Episodes).SelectMany(e => e.Processes).Where(p => p.IsCompleted && p.Quality > 0).ToList();
        Assert.NotEmpty(done);
        Assert.All(done, p => Assert.True(p.Score > p.Quality, $"质量 {p.Quality} → 分数 {p.Score}"));
        Assert.All(snapshot.Works.SelectMany(w => w.Episodes).Where(e => e.QualitySettled && e.Quality.Count > 0),
            e => Assert.Equal(e.Quality.Count, e.DimensionScores.Count));
    }

    [Fact]
    public void FixtureV13_Loads_WithScoreFactors_AndContinuesRunning()
    {
        GameSnapshot snapshot = LoadFixture("v13.json");
        Assert.Equal(13, snapshot.SchemaVersion);
        SnapshotMigrations.Migrate(snapshot);

        Episode settled = snapshot.Works[0].Episodes.First(e => e.QualitySettled && e.Quality.Count > 0);
        Assert.True(settled.Score > 0 && settled.CraftScore > 0);
        Assert.NotEmpty(settled.ScoreFactors);
        ContinueRunning(snapshot, 4);
    }

    [Fact]
    public void FixtureV15_Loads_WithIpsAndRightsMarket_AndContinuesRunning()
    {
        GameSnapshot snapshot = LoadFixture("v15.json");
        Assert.Equal(15, snapshot.SchemaVersion);
        SnapshotMigrations.Migrate(snapshot);
        Assert.NotEmpty(snapshot.Ips);
        Assert.NotEmpty(snapshot.RightsOffers);
        Assert.All(snapshot.Works, w => Assert.True(w.IpId > 0));
        ContinueRunning(snapshot, 4);
    }

    [Fact]
    public void FixtureV16_Loads_WithSlotAndAudience_AndContinuesRunning()
    {
        GameSnapshot snapshot = LoadFixture("v16.json");
        Assert.Equal(16, snapshot.SchemaVersion);
        SnapshotMigrations.Migrate(snapshot);
        AnimeWork work = snapshot.Works[0];
        Assert.Equal("web", work.SlotId);
        Assert.True(work.PremierePool > 0 && work.Pool > 0);
        Assert.NotEqual(string.Empty, work.Relation);
        ContinueRunning(snapshot, 4);
    }

    [Fact]
    public void FixtureV17_Loads_WithPromotion_AndContinuesRunning()
    {
        GameSnapshot snapshot = LoadFixture("v17.json");
        Assert.Equal(17, snapshot.SchemaVersion);
        SnapshotMigrations.Migrate(snapshot);
        PromotionPlan plan = snapshot.Works[0].Promotion!;
        Assert.Equal("yuri", plan.ClaimRelation);
        Assert.Contains(plan.Records, r => r.Kind == "announce");
        Assert.Contains(snapshot.Employees, e => e.JobId == "promoter" && e.Skills.Social > 0); // v0.33：宣传并入交际
        ContinueRunning(snapshot, 4);
    }

    [Fact]
    public void FixtureV18_Loads_WithWomFactors_AndContinuesRunning()
    {
        GameSnapshot snapshot = LoadFixture("v18.json");
        Assert.Equal(18, snapshot.SchemaVersion);
        SnapshotMigrations.Migrate(snapshot);
        var aired = snapshot.Works[0].Episodes.FindAll(e => e.Viewers > 0);
        Assert.NotEmpty(aired);
        Assert.All(aired, e => Assert.Equal(e.ViewerChange, HeatSystem.SumOf(e.WomFactors)));
        ContinueRunning(snapshot, 4);
    }

    [Fact]
    public void FixtureV19_Loads_WithTalentMarket_AndContinuesRunning()
    {
        GameSnapshot snapshot = LoadFixture("v19.json");
        Assert.Equal(19, snapshot.SchemaVersion);
        SnapshotMigrations.Migrate(snapshot);
        Assert.NotEmpty(snapshot.Candidates);
        Assert.Single(snapshot.Contracts);
        Assert.Equal(50, snapshot.ContractStanding);
        Assert.All(snapshot.Employees, e => Assert.True(e.Potential.Top() >= e.Skills.Top()));
        ContinueRunning(snapshot, 4);
    }

    [Fact]
    public void FixtureV20_Loads_WithTrainingRoom_AndContinuesRunning()
    {
        GameSnapshot snapshot = LoadFixture("v20.json");
        Assert.Equal(20, snapshot.SchemaVersion);
        SnapshotMigrations.Migrate(snapshot);
        Assert.Contains(snapshot.Teams, t => t.DepartmentTypeId == "core:training-room" && t.Course == Dimensions.Animation);
        Assert.Contains(snapshot.Employees, e => e.Experience.Top() > 0);
        Assert.All(snapshot.Employees, e => Assert.True(e.SalarySkill > 0 || e.Skills.Top() == 0));
        ContinueRunning(snapshot, 4);
    }

    [Fact]
    public void FixtureV21_Loads_WithBudgetTiers_AndContinuesRunning()
    {
        GameSnapshot snapshot = LoadFixture("v21.json");
        Assert.Equal(21, snapshot.SchemaVersion);
        SnapshotMigrations.Migrate(snapshot);
        // v0.31：每话档位（第 1 话精良、第 2 话节约、第 10 话剧场级，其余标准）→ 整部取众数 = 标准。
        Assert.Null(snapshot.Works[0].BudgetTier);
        ContinueRunning(snapshot, 4);
    }

    /// <summary>v22（v0.26）：承包作品（委托 + 对赌条款）和公告板原样读回、能接着跑。</summary>
    [Fact]
    public void FixtureV22_Loads_WithCommission_AndContinuesRunning()
    {
        GameSnapshot snapshot = LoadFixture("v22.json");
        Assert.Equal(22, snapshot.SchemaVersion);
        SnapshotMigrations.Migrate(snapshot);
        Commission? c = snapshot.Works[0].Commission;
        Assert.NotNull(c);
        Assert.Equal(2, c!.Clauses.Count);
        Assert.Equal("work.premiereViewers", c.Clauses[0].Conditions[0].Field);
        Assert.True(c.Paid > 0 && c.Paid == snapshot.Works[0].CommissionRevenue);
        Assert.NotEmpty(snapshot.Commissions);
        Assert.Contains(snapshot.Ips, ip => ip.ClientOwned);
        ContinueRunning(snapshot, 4);
    }

    /// <summary>v24（v0.27）：士气 0～100、工作室评级；正式数据没有事件，读回后照常能跑。</summary>
    [Fact]
    public void FixtureV24_Loads_WithHundredScaleMorale_AndContinuesRunning()
    {
        GameSnapshot snapshot = LoadFixture("v24.json");
        Assert.Equal(24, snapshot.SchemaVersion);
        SnapshotMigrations.Migrate(snapshot);
        Assert.All(snapshot.Employees, e => Assert.InRange(e.Morale, 0, 100));
        Assert.True(snapshot.StudioStars >= 1);
        ContinueRunning(snapshot, 4);
    }

    /// <summary>v21 → v22：旧作品全是自主出资、旧 IP 都归自己。</summary>
    [Fact]
    public void V21Fixture_IsAllSelfFunded()
    {
        GameSnapshot snapshot = LoadFixture("v21.json");
        SnapshotMigrations.Migrate(snapshot);
        Assert.Equal(SnapshotMigrations.CurrentVersion, snapshot.SchemaVersion);
        Assert.All(snapshot.Works, w => Assert.Null(w.Commission));
        Assert.All(snapshot.Ips, ip => Assert.False(ip.ClientOwned));
        Assert.Empty(snapshot.Commissions);
    }

    /// <summary>v20 → v21：旧作品全是标准档、不是大制作。</summary>
    [Fact]
    public void V20Fixture_IsAllStandardBudget()
    {
        GameSnapshot snapshot = LoadFixture("v20.json");
        SnapshotMigrations.Migrate(snapshot);
        Assert.Equal(SnapshotMigrations.CurrentVersion, snapshot.SchemaVersion);
        Assert.All(snapshot.Works, w => Assert.False(w.BigProduction || w.Shrunk));
        Assert.All(snapshot.Works, w => Assert.Null(w.BudgetTier));
    }

    /// <summary>v19 → v20：定薪技能 = 当前主技能（读档不会立刻全员要求加薪），经验从 0 攒。</summary>
    [Fact]
    public void V19Fixture_GetsSalarySkill_NoInstantRaiseDemands()
    {
        GameSnapshot snapshot = LoadFixture("v19.json");
        SnapshotMigrations.Migrate(snapshot);
        Assert.All(snapshot.Employees, e => Assert.True(e.SalarySkill > 0));
        var state = GameState.Restore(snapshot, TestEnv.LoadRealData());
        try
        {
            new Simulation(state).AdvanceWeek();
        }
        catch (InvalidOperationException) when (state.PendingDecisions.Count > 0)
        {
        }

        Assert.DoesNotContain(state.PendingIncidents, p => p.IncidentId == "test:growth_raise");
    }

    /// <summary>v18 → v19：旧员工天赋上限 = 当前 + 5（不会凭空冒出天才）、明星 = 知名；读档后推进一周人才市场就刷新。</summary>
    [Fact]
    public void V18Fixture_GetsPotential_AndMarketOpensOnNextWeek()
    {
        GameSnapshot snapshot = LoadFixture("v18.json");
        SnapshotMigrations.Migrate(snapshot);
        Assert.All(snapshot.Employees, e =>
        {
            Assert.True(e.Potential.Top() >= e.Skills.Top() && e.Potential.Top() <= Math.Min(100, e.Skills.Top() + 5));
            Assert.Equal(e.Traits.Contains("star"), e.Famous);
            Assert.True(e.CareerStartYear > 0);
        });
        var state = GameState.Restore(snapshot, TestEnv.LoadRealData());
        Assert.Empty(state.Candidates);
        try
        {
            new Simulation(state).AdvanceWeek();
        }
        catch (InvalidOperationException) when (state.PendingDecisions.Count > 0)
        {
        }

        Assert.NotEmpty(state.Candidates);
    }

    /// <summary>v17 → v18：旧档已播出的话没有口碑因子（空），读档后继续播出的话会记录。</summary>
    [Fact]
    public void V17Fixture_NewEpisodesGetWomFactors()
    {
        GameSnapshot snapshot = LoadFixture("v17.json");
        SnapshotMigrations.Migrate(snapshot);
        var state = GameState.Restore(snapshot, TestEnv.LoadRealData());
        int airedBefore = state.Works[0].Episodes.FindAll(e => e.Viewers > 0).Count;
        Assert.All(state.Works[0].Episodes, e => Assert.Empty(e.WomFactors));
        var sim = new Simulation(state);
        for (int i = 0; i < 8; i++)
        {
            try
            {
                sim.AdvanceWeek();
            }
            catch (InvalidOperationException) when (state.PendingDecisions.Count > 0)
            {
                sim.ApplyCommand(new ResolveDeadlineCommand { DecisionId = state.PendingDecisions[0].Id, Option = DropOption.Delay });
            }
        }

        var aired = state.Works[0].Episodes.FindAll(e => e.Viewers > 0);
        Assert.True(aired.Count > airedBefore);
        Assert.Contains(aired, e => e.WomFactors.Count > 0);
    }

    /// <summary>v15 → v16：时段空 = 深夜档；播出中的旧档读档后按现在的人群盘子继续算观众。</summary>
    [Fact]
    public void V15Fixture_DefaultsToLateNight_AndKeepsAiring()
    {
        GameSnapshot snapshot = LoadFixture("v15.json");
        SnapshotMigrations.Migrate(snapshot);
        Assert.Equal(SnapshotMigrations.CurrentVersion, snapshot.SchemaVersion);
        var state = GameState.Restore(snapshot, TestEnv.LoadRealData());
        Assert.Equal("late-night", DemographicSystem.SlotOf(state, state.Works[0])!.Id);
        ContinueRunning(snapshot, 4);
    }

    /// <summary>v14 → v15：每部作品一个原创 IP，角色归入作品的 IP。</summary>
    [Fact]
    public void V14Fixture_MigratesWorksIntoIps()
    {
        GameSnapshot snapshot = LoadFixture("v14.json");
        SnapshotMigrations.Migrate(snapshot);
        Assert.Equal(SnapshotMigrations.CurrentVersion, snapshot.SchemaVersion);
        AnimeWork work = snapshot.Works[0];
        IpRecord ip = Assert.Single(snapshot.Ips);
        Assert.Equal(ip.Id, work.IpId);
        Assert.Equal(work.Title, ip.Name);
        Assert.All(work.Cast, m => Assert.Equal(ip.Id, snapshot.Characters.Find(c => c.Id == m.CharacterId)!.IpId));
    }

    [Fact]
    public void FixtureV14_Loads_WithHeat_AndContinuesRunning()
    {
        GameSnapshot snapshot = LoadFixture("v14.json");
        Assert.Equal(14, snapshot.SchemaVersion);
        SnapshotMigrations.Migrate(snapshot);

        AnimeWork work = snapshot.Works[0];
        Assert.True(work.Hype > 0 && work.PremiereViewers > 0 && work.LicenseRevenue > 0);
        Assert.Contains(work.Episodes, e => e.Viewers > 0);
        ContinueRunning(snapshot, 4);
    }

    /// <summary>v13 存档（播出中、没有观众记录）读档后继续跑：下一话播出时补定期待，之后观众正常结算。</summary>
    [Fact]
    public void V13Fixture_MidAir_GetsHypeOnNextEpisode()
    {
        GameSnapshot snapshot = LoadFixture("v13.json");
        SnapshotMigrations.Migrate(snapshot);
        Assert.Equal(0, snapshot.Works[0].Hype);
        var state = GameState.Restore(snapshot, TestEnv.LoadRealData());
        var sim = new Simulation(state);
        for (int i = 0; i < 6 && state.Works[0].Hype == 0; i++)
        {
            sim.AdvanceWeek();
            while (state.PendingDecisions.Count > 0)
            {
                sim.ApplyCommand(new ResolveDeadlineCommand { DecisionId = state.PendingDecisions[0].Id, Option = DropOption.Delay });
            }
        }

        Assert.True(state.Works[0].Hype > 0);
        Assert.True(state.Works[0].Viewers > 0);
    }

    [Fact]
    public void V11Fixture_GetsADerivedWorldSeed()
    {
        GameSnapshot a = LoadFixture("v11.json");
        GameSnapshot b = LoadFixture("v11.json");
        SnapshotMigrations.Migrate(a);
        SnapshotMigrations.Migrate(b);
        Assert.NotEqual(0UL, a.WorldSeed);
        Assert.Equal(a.WorldSeed, b.WorldSeed); // 确定性派生
    }

    [Fact]
    public void OldFixtures_MigrateEpisodeTypeIdsToCoreNamespace()
    {
        for (int version = 1; version <= 4; version++)
        {
            GameSnapshot snapshot = LoadFixture($"v{version}.json");
            SnapshotMigrations.Migrate(snapshot);
            AssertEpisodeTypesQualified(snapshot);
        }
    }

    private static void AssertEpisodeTypesQualified(GameSnapshot snapshot)
    {
        foreach (AnimeWork work in snapshot.Works)
        {
            Assert.All(work.Episodes, e => Assert.StartsWith("core:", e.EpisodeTypeId, StringComparison.Ordinal));
        }
    }

    /// <summary>v3→v4：员工有非零技能；已交片/已播出的话标记已结算；在制话已完工工序有回填质量。</summary>
    private static void AssertQualityBackfilled(GameSnapshot snapshot)
    {
        Assert.All(snapshot.Employees, e => Assert.True(
            e.Skills.Script + e.Skills.Direction + e.Skills.Animation + e.Skills.Visual + e.Skills.Sound > 0));
        foreach (AnimeWork work in snapshot.Works)
        {
            foreach (Episode episode in work.Episodes)
            {
                if (episode.DeliveryStatus != DeliveryStatus.InProduction)
                {
                    Assert.True(episode.QualitySettled);
                }
                else
                {
                    Assert.All(episode.Processes, p =>
                        Assert.True(p.Phase != ProcessPhase.Completed || p.Quality > 0));
                }
            }
        }
    }

    /// <summary>v2→v3：补建团队 1，全体员工与作品归属团队 1，房间装得下全部员工。</summary>
    private static void AssertSingleDefaultTeam(GameSnapshot snapshot)
    {
        Team team = Assert.Single(snapshot.Teams);
        Assert.Equal(Team.StartingTeamId, team.Id);
        Assert.Equal(0, team.LeaderId);
        Assert.True(team.RoomCapacity >= snapshot.Employees.Count);
        Assert.All(snapshot.Employees, e => Assert.Equal(Team.StartingTeamId, e.TeamId));
        Assert.All(snapshot.Works, w => Assert.Equal(Team.StartingTeamId, w.TeamId));
    }

    /// <summary>
    /// 生成器：min 团队 + 12 周前置季跑到第 20 周，中途经历落下待决（Delay）与强行交片。
    /// 输出 v{CurrentVersion}.json；已存在的 fixture 拒绝覆盖（已发布快照永不重写）。
    /// </summary>
    [Fact(Skip = "fixture 已生成；升 SchemaVersion 后临时移除 Skip 生成新版本快照")]
    public void GenerateFixtureForCurrentVersion()
    {
        string path = Path.Combine(TestEnv.FixturePath("saves"), $"v{SnapshotMigrations.CurrentVersion}.json");
        if (File.Exists(path))
        {
            throw new InvalidOperationException($"fixture 已存在，拒绝覆盖：{path}");
        }

        var state = new GameState(2003, 20260926UL, TestEnv.LoadRealData());
        ScenarioSetup.AddMinimumTeam(state);
        AnimeWork fixtureWork = ScenarioSetup.CreateSeason(state, $"v{SnapshotMigrations.CurrentVersion} 存档", preweeks: 12);

        // v21 起：fixture 带预算档（v30 起整部一档：精良）。
        BudgetSystem.SetTier(state, fixtureWork, "premium");

        // v22 起：fixture 是承包作品（档次 1，一条首话观众对赌 + 一条完结评价对赌），公告板带委托书。
        CommissionSystem.AttachSynthetic(state, fixtureWork, 1,
            CommissionSystem.Kpi("work.premiereViewers", 20, 80, 80),
            CommissionSystem.Kpi("work.evaluation", 50, 100, 100));
        CommissionSystem.RunWeek(state);

        // v9 起：fixture 带外包订单与外包贡献，守护外包字段的存档格式。
        new SetOutsourcingCommand { WorkId = fixtureWork.Id, ProcessId = "animation", OutsourcerId = "core:overseas", SharePermille = 500 }.Apply(state);

        // v10 起：fixture 带专业部门、进行中与已完成的工程包、部门资产。
        var fixtureDepts = ScenarioSetup.AddStandardDepartments(state);
        new StartPackageCommand { TeamId = fixtureDepts.Visual, PackageId = "art-settings", WorkId = fixtureWork.Id }.Apply(state);
        new StartPackageCommand { TeamId = fixtureDepts.Sound, PackageId = "original-soundtrack", WorkId = fixtureWork.Id }.Apply(state);

        // v11 起：fixture 带一名明星（特质 + 签约金）和一张已接的外单。
        Employee fixtureStar = ScenarioSetup.CreateEmployee(state, 300, "明星原画", "key-animator");
        fixtureStar.Skills.Set(Dimensions.Animation, 88);
        fixtureStar.TeamId = fixtureDepts.Animation;
        state.AddEmployee(fixtureStar);
        state.ExternalOffers.Add(new ExternalOffer { Id = 1, TeamId = fixtureDepts.Animation, JobId = "key-animation", Weeks = 2, Staff = 2, Payout = 150, ExpiresWeek = 3 });
        new AcceptOfferCommand { OfferId = 1 }.Apply(state);

        // v12 起：fixture 带签约声优（谈判走 EventRng）与声优状态。
        ScenarioSetup.CastVoices(state, fixtureWork, "rookie", 2000);

        // v16 起：fixture 放网络配信时段，播出后带人群盘子与关系 / 调性判定。
        fixtureWork.SlotId = "web";

        // v17 起：fixture 带宣传部、宣传计划（目标人群、定位、主推角色）和已完成 / 进行中的宣传包。
        int promoDept = ScenarioSetup.AddPromotionDepartment(state);
        new SetPromotionPlanCommand { WorkId = fixtureWork.Id, TargetGroups = new[] { "otakuM" }, ClaimRelation = "yuri", ClaimMood = "healing", FeaturedCharacterId = fixtureWork.Cast[0].CharacterId }.Apply(state);
        new StartPackageCommand { TeamId = promoDept, PackageId = "promo-magazine", WorkId = fixtureWork.Id }.Apply(state);
        state.PendingEvents.Clear();
        new Simulation(state).AdvanceWeek();
        new Simulation(state).AdvanceWeek();
        new StartPackageCommand { TeamId = promoDept, PackageId = "promo-voice", WorkId = fixtureWork.Id }.Apply(state);

        // v19 起：fixture 带人才市场候选人、招来的员工（天赋上限）、一张进行中的外单与名气。
        state.Teams[0].RoomCapacity = 20;
        TalentSystem.Refresh(state);
        TalentCandidate hire = state.Candidates.First(c => c.MinReputation == 0 && state.Data.GetJob(c.Employee.JobId)!.Processes.Count > 0);
        new HireCommand { CandidateId = hire.Id, TeamId = 1 }.Apply(state);
        state.ContractOffers.Add(new ContractOffer { Id = state.NextContractId++, Client = "fixture 社", Staff = 2, Weeks = 30, Pay = 300, ExpiresWeek = 40 });
        new AcceptContractCommand { OfferId = state.ContractOffers[0].Id, TeamId = 1 }.Apply(state);
        state.ContractStanding = 50;

        // v20 起：fixture 带培养室（课程、讲师、学员）、经验与定薪技能。
        new CreateDepartmentCommand { DepartmentTypeId = "training-room", TeamName = "培养室", RoomCapacity = 4 }.Apply(state);
        Team fixtureRoom = state.Teams[state.Teams.Count - 1];
        Employee fixtureTrainee = state.Employees.First(e => e.JobId == "inbetweener" && e.TeamId == 1);
        new MoveEmployeeToTeamCommand { EmployeeId = fixtureTrainee.Id, TeamId = fixtureRoom.Id }.Apply(state);
        var sim = new Simulation(state);
        while (state.WeekIndex < 20)
        {
            try
            {
                sim.AdvanceWeek();
            }
            catch (InvalidOperationException) when (state.PendingDecisions.Count > 0)
            {
                sim.ApplyCommand(new ResolveDeadlineCommand
                {
                    DecisionId = state.PendingDecisions[0].Id,
                    Option = DropOption.Delay,
                });
            }

            state.PendingEvents.Clear();
        }

        // v29 起：fixture 开了银行、在透支（超额 3 周）；声优池有一名出道新人、一名引退的初始声优。
        state.BankEnabled = true;
        long overdrawn = -BankSystem.Limit(state) - 100;
        state.OverLimitWeeks = 3;
        state.DebutVoiceActors.Add(new VoiceActorDef
        {
            Id = "core:debut-2003-1", Name = "存档 新人", Agency = "星屑事务所", BirthYear = 1983, Acting = 55, Fame = 60, Slots = 4,
            Personalities = { "core:genki" },
        });
        state.VoiceActors.Add(new VoiceActorState { VoiceActorId = "core:debut-2003-1", Fame = 60, Acting = 55 });
        VoiceSystem.GetState(state, "kurosaki-jin", create: true)!.RetiredYear = 2003;

        // v33 起：fixture 开了研究（研究部、已研究、队列两项、第一项付过钱有进度、自动接下一项），作品带工艺代与标记。
        int fixtureLab = ScenarioSetup.AddFreeDepartment(state, "research-dept", "研究部", 4);
        Employee fixtureResearcher = ScenarioSetup.CreateEmployee(state, 310, "存档 研究员", "researcher");
        fixtureResearcher.TeamId = fixtureLab;
        fixtureResearcher.Skills.Research = 62;
        fixtureResearcher.Skills.Management = 40;
        state.AddEmployee(fixtureResearcher);
        state.Research = new ResearchState { AutoNext = true, LastWeekPoints = 42 };
        state.Research.Done.AddRange(new[] { "core:genre-jk", "core:genre-mecha", "core:genre-dinosaur" });
        state.Research.Queue.AddRange(new[] { "core:genre-band", "core:genre-idol" });
        state.Research.Progress.Add(new ResearchProgress { Id = "core:genre-band", Points = 120, Paid = true });
        fixtureWork.CraftEra = 1;
        fixtureWork.Pioneer = true;
        fixtureWork.TrendFollow = true;

        // v34 起：fixture 作品带内核两个、技法三个（定分 Tenths、修正 Permille、省工改过工作量），研究档带内核 / 技法已研究。
        SellingPointSystem.Apply(state, fixtureWork, new[] { "guts", "hot-blood" }, new[] { "flashback-open", "dezaki", "limited-animation" });
        state.Research.Done.AddRange(new[] { "core:theme-guts", "core:tech-flashback-open" });

        // v35 起：fixture 作品带机制组技法（一人原画指定者、赞助费、隐形标签），一话带专属卡判定结果。
        fixtureWork.TechniqueIds.AddRange(new[] { MechanismSystem.SoloKeyAnimator, MechanismSystem.SponsorPlacement });
        fixtureWork.SoloAnimatorId = fixtureStar.Id;
        fixtureWork.SponsorFee = 120;
        fixtureWork.Tags.AddRange(new[] { WorkTags.StyleBreak, "twist" + WorkTags.FailSuffix });
        Episode judged = fixtureWork.Episodes.First(e => e.EpisodeNo == 1);
        judged.MechanismResult = MechanismResults.SmallFail;
        judged.MechanismValue = -80;
        judged.MechanismNote = "存档 判定原因";

        // v36 起：角色带人物设定（默认演员：性别、种族、性格、萌点、外貌、生日），作品声明百合、IP 定了官方 CP，版权池原作带关系类型和人物设定。
        Character fixtureLead = state.GetCharacter(fixtureWork.Cast[0].CharacterId)!;
        fixtureLead.Design.Birthday = 1224;
        IpRecord fixtureIp = state.GetIp(fixtureWork.IpId)!;
        fixtureIp.OfficialCpA = fixtureWork.Cast[0].CharacterId;
        fixtureIp.OfficialCpB = fixtureWork.Cast[1].CharacterId;
        state.RightsOffers.Add(new RightsOffer
        {
            Id = state.NextRightsOfferId++, Name = "存档 原作", Source = IpSource.Manga, Readers = 50000, Price = 300, ExpiresWeek = 40, Relation = "romance",
            Characters =
            {
                new RightsCharacter { Name = "存档 男主", Role = CastRole.Lead, Design = ScenarioSetup.Design("core:hot-blooded", Gender.Male, new[] { "core:hero" }, new[] { "core:short-hair", "core:red-hair" }) },
                new RightsCharacter { Name = "存档 搭档", Role = CastRole.Partner, Design = ScenarioSetup.Design("core:tsundere", Gender.Female, null, new[] { "core:twintails", "core:blonde" }, "core:elf") },
            },
        });

        // v37 起：音响部建了录音棚（部门升级）、一种外单在冷却、工作室品牌 2 级、音效素材库；作品带选角免除、稳定度 / 演技加成、降波动，
        // 一话带插入曲 / 神曲 / 关键话造势、一话 BD 修正质量；宣传部开着粉丝社群运营（常驻），音响部一单占人到播完。
        state.GetTeam(fixtureDepts.Sound)!.Upgrades.Add("recording-studio");
        state.ExternalCooldowns.Add(new ExternalCooldown { TeamId = fixtureDepts.Visual, JobId = "illustration", UntilWeek = 60 });
        state.StudioBrand = 2;
        state.StudioBrandWeek = 18;
        state.SfxLibraryTenths = 20;
        state.SfxLibraryCraft = 1;
        fixtureWork.CastingWaivers = 2;
        fixtureWork.CastingWaiverUntil = 30;
        fixtureWork.StabilityBonus = 15;
        fixtureWork.ActingBonusPermille = 100;
        fixtureWork.NoiseCut["visual"] = 300;
        Episode song = fixtureWork.Episodes.First(e => e.EpisodeNo == 2);
        song.InsertSong = true;
        song.GodSong = true;
        song.SpotlightPermille = 200;
        song.BdQuality = 61;
        state.DepartmentJobs.Add(new DepartmentJob { Id = 900, PackageId = "core:fan-club", TeamId = promoDept, IpId = fixtureWork.IpId, StartWeek = 18, WeeksLeft = 3, Cost = 40, Power = 900, Ongoing = true });
        state.DepartmentJobs.Add(new DepartmentJob { Id = 901, PackageId = "core:sound-supervision", TeamId = fixtureDepts.Sound, WorkId = fixtureWork.Id, StartWeek = 16, Cost = 200, Power = 1000, Holding = true });

        // v38 起：质量部挂靠本作（带修复点零头）、人力部有一张进行中的猎头单、市场上有一名专属候选人、一名员工上过潜力课；人力部已研究。
        int fixtureQuality = ScenarioSetup.AddQualityDepartment(state, 1, 60);
        state.GetTeam(fixtureQuality)!.AttachedWorkId = fixtureWork.Id;
        state.GetTeam(fixtureQuality)!.RepairPoints = 7;
        int fixtureHr = ScenarioSetup.AddFreeDepartment(state, "hr-dept", "人力部", 4);
        Team hrTeam = state.GetTeam(fixtureHr)!;
        hrTeam.HeadhuntJob = "artist";
        hrTeam.HeadhuntTier = "regular";
        hrTeam.HeadhuntWeeks = 3;
        state.Research.Done.Add("core:dept-hr");
        state.Candidates[0].Exclusive = true;
        fixtureTrainee.PotentialClasses = 1;

        // v39 起：市场部（已研究）、一条在售谷子线（卖过、带日元零头、还在锁定期）、一条已关的唱片线、两条适配记录、主角有角色歌的唱片加成。
        ScenarioSetup.AddMarketDepartment(state, 1, 60);
        state.Research.Done.Add("core:dept-market");
        state.MerchLines.Add(new MerchLine
        {
            Id = state.NextMerchLineId++, IpId = fixtureWork.IpId, Kind = "goods", Target = MerchTargets.Character, CharacterIds = { fixtureLead.Id },
            Price = 1200, Produced = 3000, Sold = 1234, OpenedWeek = 15, LockedUntilWeek = 28, Revenue = 148, Cost = 170, YenCarry = 800,
        });
        state.MerchLines.Add(new MerchLine
        {
            Id = state.NextMerchLineId++, IpId = fixtureWork.IpId, Kind = "record", Target = MerchTargets.Work, BaseWorkId = fixtureWork.Id,
            Price = 3000, Produced = 500, Sold = 420, OpenedWeek = 10, LockedUntilWeek = 23, Revenue = 126, Cost = 140, Closed = true,
        });
        state.AdaptationRecords.Add(new AdaptationRecord { Kind = AdaptationKinds.GenreGenre, A = "core:jk", B = "core:dinosaur", Tier = 2, WorkId = fixtureWork.Id, WorkTitle = fixtureWork.Title, Evaluation = 58, Viewers = 90000, Times = 2, Week = 12 });
        state.AdaptationRecords.Add(new AdaptationRecord { Kind = AdaptationKinds.GenreGroup, A = "core:jk", B = "otakuM", Tier = 700, WorkId = fixtureWork.Id, WorkTitle = fixtureWork.Title, Evaluation = 58, Viewers = 40000, Week = 12 });
        fixtureLead.RecordBonus = 150;

        // v40 起：一份挂着的独占邀约、一份在约的游戏联动（已定下翻车周、分成过一期、签太多掉过粉）、一份到期的地方旅游（涨过粉）、商务拓展有效期、邀约刷到的季。
        state.CollabOffers.Clear();
        state.CollabDeals.Clear();
        state.NextCollabId = 1;
        state.CollabOffers.Add(new CollabDeal
        {
            Id = state.NextCollabId++, IpId = fixtureWork.IpId, Kind = "cafe", Partner = "存档 咖啡", Tier = "small", Fee = 40, SharePermille = 120, Exclusive = true,
            TermWeeks = 52, ExpiresWeek = 23, FlopChance = 216, FlopFanPermille = 30,
        });
        state.CollabDeals.Add(new CollabDeal
        {
            Id = state.NextCollabId++, IpId = fixtureWork.IpId, Kind = "game", Partner = "存档 游戏", Tier = "mid", Fee = 180, SharePermille = 80, TermWeeks = 52, ExpiresWeek = 10,
            FlopChance = 300, ShareBasisPermille = 500, FlopFanPermille = 120, SignedWeek = 6, Performance = 1100, SignHeat = 1200, FlopWeek = 30, ShareRevenue = 26, FansLost = 900,
        });
        state.CollabDeals.Add(new CollabDeal
        {
            Id = state.NextCollabId++, IpId = fixtureWork.IpId, Kind = "tourism", Partner = "存档 观光", Tier = "major", Fee = 60, TermWeeks = 13, ExpiresWeek = 5,
            SignedWeek = 3, Performance = 800, SignHeat = 1000, FansGained = 450, Ended = true,
        });
        state.BizDevUntilWeek = 60;
        state.CollabSeason = 1;

        // v41 起：大事记（跑到第 20 周自然记下的之外，补三条各字段都有的：本作大崩坏带当事员工、对手开播带社名、题材升温）。
        state.Chronicle.Add(new ChronicleEntry { Week = 20, Type = ChronicleTypes.MajorBreakdown, WorkId = fixtureWork.Id, Title = fixtureWork.Title, EmployeeId = fixtureStar.Id, Value = 3, Arg = "2" });
        state.Chronicle.Add(new ChronicleEntry { Week = 20, Type = ChronicleTypes.Premiere, RivalWorkId = 9001, StudioId = 7, Title = "存档 对手作品", StudioName = "存档 对手社", Value = 55 });
        state.Chronicle.Add(new ChronicleEntry { Week = 20, Type = ChronicleTypes.TrendRise, Value = 720, Arg = "core:mecha" });
        GameSnapshot output = state.Capture();
        output.Funds = overdrawn;

        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, JsonConvert.SerializeObject(output, Formatting.Indented));
    }

    private static GameSnapshot LoadFixture(string name)
    {
        string path = TestEnv.FixturePath(Path.Combine("saves", name));
        Assert.True(File.Exists(path), $"缺少存档 fixture：{path}");
        return JsonConvert.DeserializeObject<GameSnapshot>(File.ReadAllText(path))!;
    }

    /// <summary>读档后能继续运行 N 周（含落下待决的自动处理路径），且快照仍无浮点。</summary>
    private static void ContinueRunning(GameSnapshot snapshot, int weeks)
    {
        var state = GameState.Restore(snapshot, TestEnv.LoadRealData());
        var sim = new Simulation(state);
        int startWeek = state.WeekIndex;
        for (int i = 0; i < weeks; i++)
        {
            try
            {
                sim.AdvanceWeek();
            }
            catch (InvalidOperationException) when (state.PendingDecisions.Count > 0)
            {
                sim.ApplyCommand(new ResolveDeadlineCommand
                {
                    DecisionId = state.PendingDecisions[0].Id,
                    Option = DropOption.Delay,
                });
                sim.AdvanceWeek();
            }

            state.PendingEvents.Clear();
        }

        Assert.Equal(startWeek + weeks, state.WeekIndex);

        string json = JsonConvert.SerializeObject(state.Capture(), Formatting.Indented);
        Assert.DoesNotMatch(@"\d+\.\d", json);
    }
}
