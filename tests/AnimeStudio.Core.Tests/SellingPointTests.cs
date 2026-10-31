using System;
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
/// v0.36 看点·数值（看点设计.md）：数据、8 种形态、适配题材、工作量不进基准、栏位 / 互斥 / 研究门槛、使用价、搭配、
/// 人群偏好与见效、谜之光、开局自带、同维同形态互不占优、交叉点、标记。
/// </summary>
public class SellingPointTests
{
    private static GameData Data => TestEnv.LoadRealData();

    /// <summary>不开研究的场景（技法都能选）：一部 12 话作品，题材按传进来的（主题材在前）。</summary>
    private static (GameState State, AnimeWork Work) Scene(params string[] elements)
    {
        var state = new GameState(2003, 42, Data);
        AnimeWork work = ProductionSetup.CreateWork(state, "作品", 30, ScenarioSetup.DefaultSeason);
        work.ElementIds.AddRange(elements.Length > 0 ? elements.Select(e => ContentIds.Qualify(e)) : ScenarioSetup.DefaultElements);
        return (state, work);
    }

    private static (GameState State, AnimeWork Work) With(string technique, params string[] elements)
    {
        (GameState state, AnimeWork work) = Scene(elements);
        SellingPointSystem.Apply(state, work, Array.Empty<string>(), new[] { technique }, charge: false);
        return (state, work);
    }

    private static Episode First(AnimeWork work) => work.Episodes.First(e => e.EpisodeNo == 1);

    private static ProcessState Process(Episode e, string id) => e.Processes.Single(p => p.ProcessId == id);

    private static int Mid(Dictionary<string, int> table, string dim) => table[dim];

    // ---- 数据 ----

    [Fact]
    public void Data_ThemesTechniquesPairings_AndResearchItems()
    {
        GameData data = Data;
        Assert.Equal(42, data.SellingPoints.Count(x => x.Kind == SellingPointKinds.Theme));
        Assert.Equal(56, data.SellingPoints.Count(x => x.Kind == SellingPointKinds.Technique)); // v0.37 去掉「未完成画面播出」
        List<SellingPointDef> numeric = data.SellingPoints.Where(x => x.Kind == SellingPointKinds.Technique && x.Form != TechniqueForms.Mechanism).ToList();
        Assert.Equal(43, numeric.Count);
        Assert.All(data.SellingPoints.Where(x => x.Form == TechniqueForms.Mechanism), x => Assert.True(SellingPointSystem.Selectable(x), x.Name)); // v0.37 都能选

        // 8 种形态都有技法；数值技法要么有效果条目，要么是稳定 / 时点。
        foreach (string form in TechniqueForms.All.Where(f => f != TechniqueForms.Mechanism))
        {
            Assert.Contains(numeric, x => x.Form == form);
        }

        Assert.All(numeric, x => Assert.True(x.Flat.Count + x.Percent.Count + x.Workload.Count > 0 || x.Form is TechniqueForms.Stable or TechniqueForms.Timing, x.Name));

        // 每个看点一个研究项；三张搭配表都在。
        Assert.All(data.SellingPoints, x => Assert.NotNull(data.GetTargetResearch(x.Kind, x.Id)));
        Assert.True(data.Pairings.Count(p => p.Kind == PairingKinds.Genre) >= 208); // 题材搭配.csv 208 行（武侠仙侠拆两个）
        Assert.Equal(31, data.Pairings.Count(p => p.Kind == PairingKinds.Theme));
        Assert.True(data.Pairings.Count(p => p.Kind == PairingKinds.ThemeGenre) >= 191);
    }

    /// <summary>
    /// 同维度同形态的任意两个技法，各自都至少有一项优势（看点设计.md §三「靠强度、副效果、人群偏好、见效、价格拉开差别」）：
    /// 强度更高 / 多一条别人没有的副效果 / 讨好别人没讨好的人群、或少得罪一个人群 / 见效不同 / 使用价或研究价更低 / 适配题材更多。
    /// </summary>
    [Fact]
    public void SameDimensionAndForm_NoTechniqueStrictlyDominates()
    {
        GameData data = Data;
        // 机制组的效果各不相同（MechanismSystem），不按表上栏目比。
        List<SellingPointDef> numeric = data.SellingPoints.Where(x => x.Kind == SellingPointKinds.Technique && x.Form != TechniqueForms.Mechanism).ToList();
        int Research(SellingPointDef x) => data.GetTargetResearch(x.Kind, x.Id)!.Cost;
        IEnumerable<string> Good(SellingPointDef x) => x.Audience.Where(p => p.Value > 0).Select(p => p.Key);
        IEnumerable<string> Bad(SellingPointDef x) => x.Audience.Where(p => p.Value < 0).Select(p => p.Key);
        IEnumerable<string> Sides(SellingPointDef x) =>
            x.Flat.Concat(x.Percent).Concat(x.Workload).Where(e => e.Dimension != x.Dimension || e.Fixed).Select(e => e.Dimension + (e.Share > 0 ? "+" : "-"));

        bool Edge(SellingPointDef a, SellingPointDef b) =>
            a.Strength > b.Strength
            || Sides(a).Except(Sides(b)).Any()
            || Good(a).Except(Good(b)).Any() || Bad(b).Except(Bad(a)).Any() // 讨好的人群不一样 / 少得罪一个人群

            || (a.Payoff.Length > 0 && a.Payoff != b.Payoff)
            || a.UseTier < b.UseTier || Research(a) < Research(b)
            || a.Genres.Count > b.Genres.Count;

        var failures = new List<string>();
        foreach (SellingPointDef a in numeric)
        {
            foreach (SellingPointDef b in numeric)
            {
                if (a.Id != b.Id && a.Dimension == b.Dimension && a.Form == b.Form && !Edge(a, b))
                {
                    failures.Add($"{a.Name} 没有任何一项强过 {b.Name}（{TalentSystem.DimensionName(a.Dimension)}·{TechniqueForms.NameOf(a.Form)}）");
                }
            }
        }

        Assert.True(failures.Count == 0, string.Join("\n", failures));
    }

    // ---- 形态 ----

    [Fact]
    public void Flat_AddsWorkLevelTenths_ThatScoreAfterPercent()
    {
        (GameState state, AnimeWork work) = With("flashback-open"); // 脚本·定分·中，主题材校园日常不适配
        SellingPointBalanceDef b = state.Data.Balance.SellingPoints;
        Assert.Equal(Mid(b.FlatTenths, Dimensions.Script), SellingPointSystem.DimensionTenths(work, Dimensions.Script));

        Episode episode = First(work);
        foreach (ProcessState p in episode.Processes)
        {
            p.WorkloadDone = p.WorkloadTotal;
            p.Phase = ProcessPhase.Completed;
            p.Score = QualitySystem.ProcessBenchmark(state, work, p);
        }

        QualitySystem.SettleEpisode(state, work, episode);
        ProcessState script = Process(episode, "script");
        int bench = QualitySystem.ProcessBenchmark(state, work, script);
        long expected = script.Score + (long)Mid(b.FlatTenths, Dimensions.Script) * bench * state.Data.Balance.Score.BonusRatioPerPoint / 10000;
        Assert.Equal(expected, episode.DimensionScores[0]);
    }

    [Fact]
    public void Percent_GoesIntoDimensionLayer_WithSideFlat()
    {
        (GameState state, AnimeWork work) = With("dezaki"); // 分镜·修正·中，副效果「作画小加分」
        SellingPointBalanceDef b = state.Data.Balance.SellingPoints;
        Assert.Equal(Mid(b.PercentPermille, Dimensions.Direction), QualitySystem.DimensionPercent(state.Data.Balance, work, Dimensions.Direction));
        Assert.Equal(Mid(b.FlatTenths, Dimensions.Animation) * 333 / 1000, SellingPointSystem.DimensionTenths(work, Dimensions.Animation)); // 小加分不随强度
    }

    [Fact]
    public void Workload_ChangesWorkload_NotBenchmark()
    {
        (GameState plainState, AnimeWork plain) = Scene();
        SellingPointBalanceDef b = plainState.Data.Balance.SellingPoints;
        int strongPermille = SellingPointSystem.StrengthPermille(plainState, 3);

        // 换分：狂堆张数（作画·大），校园日常不适配。
        (_, AnimeWork heavy) = With("frame-heavy");
        int baseAnim = Process(First(plain), "animation").WorkloadTotal;
        int extra = Mid(b.WorkloadPermille, Dimensions.Animation) * strongPermille / 1000;
        Assert.Equal(baseAnim * (1000 + extra) / 1000, Process(First(heavy), "animation").WorkloadTotal);
        Assert.Equal(Process(First(plain), "animation").BenchmarkLoad, Process(First(heavy), "animation").BenchmarkLoad); // 不进基准

        // 省工 + 连带：兼用卡（作画·中，画面也减一半）。
        (_, AnimeWork bank) = With("bank-shots");
        int animCut = Mid(b.WorkloadPermille, Dimensions.Animation);
        int visualCut = Mid(b.WorkloadPermille, Dimensions.Visual) * 500 / 1000;
        Assert.Equal(baseAnim * (1000 - animCut) / 1000, Process(First(bank), "animation").WorkloadTotal);
        int baseVisual = Process(First(plain), "visual").WorkloadTotal;
        Assert.Equal(baseVisual * (1000 - visualCut) / 1000, Process(First(bank), "visual").WorkloadTotal);

        // 挪量：转描（作画减、画面加）。
        (_, AnimeWork roto) = With("rotoscope");
        Assert.True(Process(First(roto), "animation").WorkloadTotal < baseAnim);
        Assert.True(Process(First(roto), "visual").WorkloadTotal > baseVisual);

        // 豪华：视角反转（脚本 + 分镜加量，脚本修正一半档）。
        (GameState s4, AnimeWork pov) = With("pov-reversal");
        Assert.True(Process(First(pov), "script").WorkloadTotal > Process(First(plain), "script").WorkloadTotal);
        Assert.True(Process(First(pov), "storyboard").WorkloadTotal > Process(First(plain), "storyboard").WorkloadTotal);
        Assert.Equal(Mid(b.PercentPermille, Dimensions.Script) * strongPermille / 1000 * 500 / 1000, QualitySystem.DimensionPercent(s4.Data.Balance, pov, Dimensions.Script));
    }

    [Fact]
    public void GenreFit_RaisesStrengthOneTier_MainGenreOnly()
    {
        GameData data = Data;
        SellingPointDef heavy = data.GetSellingPoint("frame-heavy")!; // 大档，适配格斗
        Assert.Equal(4, SellingPointSystem.Strength(heavy, new[] { "core:fighting" }));
        Assert.Equal(3, SellingPointSystem.Strength(heavy, new[] { "core:jk", "core:fighting" })); // 副题材不算
        SellingPointDef chibi = data.GetSellingPoint("chibi-switch")!; // 中档，适配校园日常
        Assert.Equal(3, SellingPointSystem.Strength(chibi, new[] { "core:jk" }));
        Assert.Contains("适配题材 +1 档", SellingPointText.Describe(new GameState(2003, 1, data), chibi, new[] { "core:jk" }));
    }

    [Fact]
    public void CardSwap_RecomputesWorkload_WithTechnique()
    {
        (GameState state, AnimeWork work) = With("limited-animation");
        EpisodeTypeDef climax = state.Data.GetEpisodeType("climax")!;
        ProcessDef anim = state.Data.GetProcess("animation")!;
        int expected = ProductionSetup.Workload(state, anim, climax, work.EraWorkloadPermille)
            * SellingPointSystem.WorkloadPermille(state, work, "animation") / 1000;
        Assert.Equal(expected, ProductionSetup.Workload(state, anim, climax, work));
        Assert.True(SellingPointSystem.WorkloadPermille(state, work, "animation") < 1000);
        Assert.Equal(1000, SellingPointSystem.WorkloadPermille(state, work, "script"));
    }

    [Fact]
    public void Stable_CutsAnimationNoiseOnly()
    {
        (GameState state, AnimeWork work) = With("unified-design");
        Assert.Equal(1000 - state.Data.Balance.SellingPoints.StableNoisePermille, SellingPointSystem.AnimationNoisePermille(state, work));
        (GameState s2, AnimeWork plain) = Scene();
        Assert.Equal(1000, SellingPointSystem.AnimationNoisePermille(s2, plain));
    }

    [Fact]
    public void Timing_MysteryLight_CensorsServiceEpisodes_PremiereWom_DiscBonus()
    {
        (GameState state, AnimeWork work) = With("mystery-light", "core:isekai"); // 适配异世界 → 大档
        SellingPointBalanceDef b = state.Data.Balance.SellingPoints;
        int strength = SellingPointSystem.StrengthPermille(state, 3);
        Assert.Equal(b.TimingDiscPermille * strength / 1000, SellingPointSystem.TailPermille(state, work));

        Episode first = First(work);
        var factors = new List<ScoreFactor>();
        SellingPointSystem.OnEpisodeAired(state, work, first, factors);
        Assert.Contains(factors, f => f.Id == ScoreFactorIds.WomMysteryLight && f.Value == -b.TimingPremiereWom * strength / 1000);

        Episode swim = work.Episodes.First(x => x.EpisodeNo == 6);
        swim.EpisodeTypeId = "core:swimsuit";
        factors.Clear();
        SellingPointSystem.OnEpisodeAired(state, work, swim, factors);
        Assert.True(swim.Censored);
        Assert.DoesNotContain(factors, f => f.Id == ScoreFactorIds.WomMysteryLight); // 首话之后不再扣
    }

    [Fact]
    public void Payoffs_HypeAndTail()
    {
        (GameState s1, AnimeWork hype) = With("flashback-open"); // 见效·期待
        Assert.Equal(s1.Data.Balance.SellingPoints.HypePayoff, SellingPointSystem.HypeFactor(s1, hype));
        Assert.Contains(HeatSystem.HypeFactors(s1, hype), f => f.Id == ScoreFactorIds.Technique);
        (GameState s2, AnimeWork tail) = With("episodic-arc"); // 见效·长尾
        Assert.Equal(s2.Data.Balance.SellingPoints.TailPayoff, SellingPointSystem.TailPermille(s2, tail));
    }

    [Fact]
    public void AudiencePreference_WomByAudienceShare_Capped()
    {
        (GameState state, AnimeWork work) = Scene();
        work.SlotId = "late-night";
        SellingPointSystem.Apply(state, work, Array.Empty<string>(), new[] { "pov-reversal", "shinbo", "itano-circus" }, charge: false); // 男宅 + 三个
        var factors = new List<ScoreFactor>();
        SellingPointSystem.OnEpisodeAired(state, work, First(work), factors);
        ScoreFactor? wom = factors.Find(f => f.Id == ScoreFactorIds.WomTechnique);
        Assert.NotNull(wom);
        Assert.InRange(wom!.Value, 1, state.Data.Balance.SellingPoints.AudienceWomMax);
    }

    // ---- 立项 ----

    private static CreateWorkCommand Command(GameState state, string[] themes, string[] techniques, string tier = "") => new()
    {
        Title = "看点测试" + state.Works.Count,
        ElementIds = new[] { "core:baseball", "core:jk" },
        Cast = ScenarioSetup.DefaultCast.Select((c, i) => new CastSpec { Name = c.Name, ArchetypeId = c.ArchetypeId, Role = c.Role, Position = ScenarioSetup.DefaultPositions[i] }).ToArray(),
        EpisodeTypeIds = ScenarioSetup.DefaultSeason,
        AirStartWeekIndex = state.WeekIndex + 11,
        ThemeIds = themes,
        TechniqueIds = techniques,
        BudgetTier = tier,
    };

    [Fact]
    public void CreateWork_RejectsSlotsGroupsPairsMechanismAndUnresearched()
    {
        var state = new GameState(2003, 7, Data);
        var sim = new Simulation(state);
        string[] four = { "flashback-open", "ed-drop", "chibi-switch", "watercolor-bg" };
        Assert.Contains("3 个技法栏", sim.TryApplyCommand(Command(state, Array.Empty<string>(), four, "instant")));
        Assert.Contains("只能选一个", sim.TryApplyCommand(Command(state, Array.Empty<string>(), new[] { "watercolor-bg", "photoreal-bg" }))); // 背景风格组
        Assert.Contains("不能同时用", sim.TryApplyCommand(Command(state, Array.Empty<string>(), new[] { "frame-heavy", "limited-animation" }))); // 成对互斥
        // v0.37：机制组能选了；专属卡要先选它的技法。
        CreateWorkCommand loopWithout = Command(state, Array.Empty<string>(), Array.Empty<string>());
        loopWithout.EpisodeTypeIds = ScenarioSetup.DefaultSeason.Select((t, i) => i == 4 ? "loop" : t).ToArray();
        Assert.Contains("专属卡", sim.TryApplyCommand(loopWithout));
        Assert.Contains("选了两次", sim.TryApplyCommand(Command(state, new[] { "guts", "guts" }, Array.Empty<string>())));
        Assert.Contains("内核最多", sim.TryApplyCommand(Command(state, new[] { "guts", "hot-blood", "growth" }, Array.Empty<string>())));

        GameState game = NewGame.Create(Data, 7UL, 2003, StartType.Standard);
        var gameSim = new Simulation(game);
        Assert.Contains("还没研究", gameSim.TryApplyCommand(Command(game, Array.Empty<string>(), new[] { "dezaki" }))); // 创意技法要研究
        Assert.Empty(game.Works);
    }

    [Fact]
    public void CreateWork_AppliesEffects_ChargesUseCost()
    {
        var state = new GameState(2003, 7, Data);
        var sim = new Simulation(state);
        long before = state.Funds;
        string[] techniques = { "flashback-open", "dezaki", "pov-reversal" }; // 使用价 低 / 中 / 高
        Assert.Null(sim.TryApplyCommand(Command(state, new[] { "guts", "hot-blood" }, techniques)));
        AnimeWork work = state.Works[0];
        List<int> table = state.Data.Balance.SellingPoints.UseCost;
        long cost = EraSystem.Cost(state, table[0] + table[1] + table[2]);
        Assert.Equal(cost, work.SellingPointCost);
        Assert.Equal(before - cost, state.Funds);
        Assert.Equal(new[] { "core:guts", "core:hot-blood" }, work.ThemeIds);
        Assert.Equal(3, work.TechniqueIds.Count);
        Assert.Contains(work.DimensionBonuses, x => x.Source == "core:dezaki" && x.Dimension == Dimensions.Direction);
    }

    // ---- 搭配 ----

    [Fact]
    public void PlanFactors_GenrePair_ThemeGenre_ThemePair()
    {
        (GameState state, AnimeWork work) = Scene("baseball", "jk");
        work.ThemeIds.AddRange(new[] { "core:guts", "core:hot-blood" });
        SellingPointBalanceDef b = state.Data.Balance.SellingPoints;
        var factors = new List<ScoreFactor>();
        SellingPointSystem.PlanFactors(state, work, factors);
        Assert.Contains(factors, f => f.Id == ScoreFactorIds.GenrePairing && f.Value == b.GenrePairPermille[2]); // 棒球 × 校园日常 1 档（棒球英豪）
        Assert.Contains(factors, f => f.Id == ScoreFactorIds.ThemeGenre && f.Value == b.ThemeGenrePermille[2]); // 努力与根性 × 棒球（巨人之星），热血 × 棒球没登记
        Assert.Contains(factors, f => f.Id == ScoreFactorIds.ThemePairing && f.Value == b.ThemePairGood); // 热血 + 努力与根性
        Assert.Equal(b.GenrePairPermille[2] + b.ThemeGenrePermille[2] + b.ThemePairGood, SellingPointSystem.PairingBonus(state, work));

        // 第 2 个内核的内核 × 题材打折；两个内核相冲扣分。
        work.ThemeIds.Clear();
        work.ThemeIds.AddRange(new[] { "core:hot-blood", "core:guts" });
        factors.Clear();
        SellingPointSystem.PlanFactors(state, work, factors);
        Assert.Contains(factors, f => f.Id == ScoreFactorIds.ThemeGenre && f.Value == b.ThemeGenrePermille[2] * b.SecondThemePermille / 1000);
        work.ThemeIds.Clear();
        work.ThemeIds.AddRange(new[] { "core:hot-blood", "core:decadence" });
        factors.Clear();
        SellingPointSystem.PlanFactors(state, work, factors);
        Assert.Contains(factors, f => f.Id == ScoreFactorIds.ThemePairing && f.Value == b.ThemePairBad);
    }

    // ---- 研究 ----

    [Fact]
    public void StartNew_OwnsCommonThemesAndTechniques_GiftsThemes()
    {
        GameState game = NewGame.Create(Data, 7UL, 2003, StartType.Standard);
        bool Owns(string id) => SellingPointSystem.Available(game, game.Data.GetSellingPoint(id)!);
        Assert.True(Owns("flashback-open")); // 常年
        Assert.True(Owns("limited-animation")); // 技术 1963
        Assert.True(Owns("prescoring")); // 技术 1988
        Assert.False(Owns("rotoscope")); // 技术 2013：2003 年还不在研究栏
        Assert.False(Owns("dezaki")); // 创意：都要研究
        Assert.True(Owns("guts")); // 常识年 1970
        int themeGifts = game.Data.SellingPoints.Count(x => x.Kind == SellingPointKinds.Theme && Owns(x.Id))
            - game.Data.Research.Count(r => r.Kind == ResearchKinds.Theme && r.CommonYear > 0 && r.CommonYear <= 2003);
        Assert.InRange(themeGifts, game.Data.Balance.Research.StartThemeGiftMin, game.Data.Balance.Research.StartThemeGiftMax);
        Assert.False(ResearchSystem.Listed(game, game.Data.GetResearch("tech-rotoscope")!));
        Assert.True(ResearchSystem.Listed(game, game.Data.GetResearch("tech-dezaki")!));
        Assert.True(ResearchSystem.NeedsDepartment(game, game.Data.GetResearch("tech-dezaki")!));
    }

    [Fact]
    public void TechniqueFollowCut_ByYearsSinceFirst_ThemesDontCut()
    {
        GameData data = Data;
        ResearchBalanceDef b = data.Balance.Research;
        ResearchDef dezaki = data.GetResearch("tech-dezaki")!; // 1970
        ResearchDef ed = data.GetResearch("tech-ed-drop")!; // 2002
        ResearchDef theme = data.GetResearch("theme-legacy")!;
        GameState state = new GameState(2003, 1, data);
        Assert.Equal(b.FollowCutMax, ResearchSystem.FollowCut(state, dezaki));
        Assert.Equal(b.FollowCutMax * 1 / b.TechniqueFollowYears, ResearchSystem.FollowCut(state, ed));
        Assert.Equal(0, ResearchSystem.FollowCut(state, theme));
        Assert.Equal(0, ResearchSystem.FollowCut(new GameState(2003, 1, data), data.GetResearch("tech-life-flash")!)); // 2019 年前不缩
    }

    // ---- 标记 ----

    [Fact]
    public void RuleAtoms_SellingPoint_Tag_Counts()
    {
        (GameState state, AnimeWork work) = With("mystery-light");
        work.ThemeIds.Add("core:comedy");
        var ctx = new RuleContext(state) { Work = work };
        Assert.True(RuleEngine.Evaluate(ctx, new ConditionDef { Type = "sellingPoint", Id = "mystery-light" }));
        Assert.True(RuleEngine.Evaluate(ctx, new ConditionDef { Type = "sellingPoint", Id = "comedy" }));
        Assert.True(RuleEngine.Evaluate(ctx, new ConditionDef { Type = "sellingPointTag", Tag = "光遮挡" }));
        Assert.False(RuleEngine.Evaluate(ctx, new ConditionDef { Type = "sellingPointTag", Tag = "出崎" }));
        Assert.True(RuleEngine.Evaluate(ctx, new ConditionDef { Type = "compare", Field = "work.techniqueCount", Op = "==", Value = 1 }));
        Assert.True(RuleEngine.Evaluate(ctx, new ConditionDef { Type = "compare", Field = "work.themeCount", Op = "==", Value = 1 }));
        Assert.Equal("作品用了「谜之光遮挡」", IncidentCatalog.Condition(state.Data, new ConditionDef { Type = "sellingPoint", Id = "mystery-light" }));
    }

    [Fact]
    public void Dubbing_OutsourceCost_FollowsTechniqueWorkload()
    {
        (GameState state, AnimeWork work) = With("ad-lib"); // 配音·换分：多录 → 外包费跟着多
        Assert.True(SellingPointSystem.WorkloadPermille(state, work, "dubbing") > 1000);
        (GameState s2, AnimeWork plain) = Scene();
        Assert.Equal(1000, SellingPointSystem.WorkloadPermille(s2, plain, "dubbing"));
    }

    // ---- 交叉点（看点设计.md §三：定分利好弱作品，修正利好强作品）----

    [Fact]
    public void Crossover_FlatHelpsWeak_PercentHelpsAllStar()
    {
        List<BatchRun> runs = BatchSimulation.RunAll(Data, 4, BatchSimulation.SellingPointStrategies.Where(s => !s.Id.StartsWith("sp-std")).ToList());
        double Eval(string id) => runs.Where(r => r.StrategyId == id).Average(r => r.Evaluation);
        Assert.True(Eval("sp-weak-flat") - Eval("sp-weak") > Eval("sp-weak-pct") - Eval("sp-weak"), "弱队：定分应该比修正划算");
        Assert.True(Eval("sp-all-pct") - Eval("sp-all") > Eval("sp-all-flat") - Eval("sp-all"), "全明星：修正应该比定分划算");
    }
}

