using System;
using System.Collections.Generic;
using AnimeStudio.Core.Data;
using AnimeStudio.Core.Model;

namespace AnimeStudio.Core.Sim;

/// <summary>
/// 看点（v0.36，设计 `看点设计.md`，数据 selling_points.json / pairings.json / balance.sellingPoints）。全程整数，不抽随机数。
///
/// 立项时选、整部生效、立项后不能改：内核 themeSlots 栏；技法占预算档栏位（泡面 3、节约 5、标准 8、精良 12、剧场级 15）。
/// 都要研究过（不开研究的局全部能用）；使用价立项时付（× 年代成本，计入作品成本）。
///
/// 技法的效果写在形态里，技法只填表（维度、强度、条目的 share）。实际强度 = 表上强度，主题材在适配题材里 +1 档（最多 4）。
///   每条效果 = 该维档位（flatTenths / percentPermille / workloadPermille）× strengthPermille[强度]‰ × share‰；fixed 条目不乘强度（按中档）。
///   定分 → DimensionBonus.Tenths（作品级固定加点，和工序固定加点同维相加、一起软钳）；
///   修正 → DimensionBonus.Permille（维度加成层，和部门全作 % 一起软钳）；
///   换分 / 豪华 / 省工 / 挪量 → 该维各工序工作量 × (1000 + Σ)‰，不动基准（对齐决议第 26 条：多做的活换分、少做的活少分）；
///   稳定 → 作画贡献的波动 × (1000 − stableNoisePermille × 强度)‰；
///   时点（谜之光）→ 福利话打码（福利度打折）、首话口碑扣、完结 BD 加。
/// 附带：人群偏好（每话口碑 ±，按该人群在观众里的占比）、见效（期待 / 口碑 / 长尾）。
/// 机制组（v0.37）的效果在 MechanismSystem：这里只把它的工作量、口碑、长尾并进来。
/// 搭配（作品企划层）：题材×题材（主 × 每个副）、内核×题材（主题材全额、副题材减半；第 2 个内核再打折）、内核×内核。
/// 对手、批量、生涯 bot 不用看点（批量的看点对照做法除外）。
/// </summary>
public static class SellingPointSystem
{
    public static SellingPointBalanceDef Balance(GameState state) => state.Data.Balance.SellingPoints;

    // ---- 能不能选 ----

    /// <summary>研究过了（不开研究 / 没有研究项 = 能用）。</summary>
    public static bool Available(GameState state, SellingPointDef sp)
    {
        if (!ResearchSystem.Active(state))
        {
            return true;
        }

        ResearchDef? item = state.Data.GetTargetResearch(sp.Kind, sp.Id);
        return item is null || ResearchSystem.IsDone(state, item.Id);
    }

    /// <summary>这一版能不能选（effectVersion 非空 = 效果以后才接；v0.37 起机制组都能选，见 MechanismSystem）。</summary>
    public static bool Selectable(SellingPointDef sp) => sp.EffectVersion.Length == 0;

    /// <summary>技法栏位数（按预算档；没启用预算档按默认档）。</summary>
    public static int TechniqueSlots(GameState state, string? tierId)
    {
        BudgetBalanceDef budget = state.Data.Balance.Budget;
        string id = string.IsNullOrEmpty(tierId) ? budget.DefaultTier : tierId!;
        return Balance(state).TechniqueSlots.TryGetValue(id, out int slots) ? slots : 0;
    }

    public static int ThemeSlots(GameState state) => state.Data.SellingPoints.Count == 0 ? 0 : Balance(state).ThemeSlots;

    /// <summary>校验一组看点（立项时；界面也用）：存在、研究过、这一版能选、栏位够、不重复、不互斥。通过返回 null。</summary>
    public static string? Validate(GameState state, IReadOnlyList<string> themeIds, IReadOnlyList<string> techniqueIds, string? tierId)
    {
        if (themeIds.Count > ThemeSlots(state))
        {
            return $"内核最多 {ThemeSlots(state)} 个。";
        }

        var seen = new HashSet<string>();
        foreach (string id in themeIds)
        {
            SellingPointDef? sp = state.Data.GetSellingPoint(id);
            if (sp is null || sp.Kind != SellingPointKinds.Theme)
            {
                return $"内核不存在：{id}";
            }

            if (!seen.Add(sp.Id))
            {
                return $"内核「{sp.Name}」选了两次。";
            }

            if (!Available(state, sp))
            {
                return $"内核「{sp.Name}」还没研究，先在研究页研究。";
            }
        }

        int slots = TechniqueSlots(state, tierId);
        if (techniqueIds.Count > slots)
        {
            return $"这个预算档只有 {slots} 个技法栏。";
        }

        var picked = new List<SellingPointDef>();
        foreach (string id in techniqueIds)
        {
            SellingPointDef? sp = state.Data.GetSellingPoint(id);
            if (sp is null || sp.Kind != SellingPointKinds.Technique)
            {
                return $"技法不存在：{id}";
            }

            if (!seen.Add(sp.Id))
            {
                return $"技法「{sp.Name}」选了两次。";
            }

            if (!Selectable(sp))
            {
                return $"技法「{sp.Name}」的效果 {sp.EffectVersion} 才接入，现在还不能用。";
            }

            if (!Available(state, sp))
            {
                return $"技法「{sp.Name}」还没研究，先在研究页研究。";
            }

            string? clash = Clash(sp, picked);
            if (clash is not null)
            {
                return clash;
            }

            picked.Add(sp);
        }

        return null;
    }

    /// <summary>sp 和已选的技法冲不冲突（同互斥组、成对互斥）。不冲突返回 null。界面灰掉选项时也用。</summary>
    public static string? Clash(SellingPointDef sp, IReadOnlyList<SellingPointDef> picked)
    {
        foreach (SellingPointDef other in picked)
        {
            if (other.Id == sp.Id)
            {
                continue;
            }

            foreach (string g in sp.Groups)
            {
                if (other.Groups.Contains(g))
                {
                    return $"「{sp.Name}」和「{other.Name}」都是{g}，只能选一个。";
                }
            }

            if (sp.Conflicts.Contains(other.Id))
            {
                return $"「{sp.Name}」和「{other.Name}」不能同时用。";
            }
        }

        return null;
    }

    /// <summary>这组技法的使用价合计（万日元，× 年代成本）。内核不收钱。</summary>
    public static long UseCost(GameState state, IReadOnlyList<string> techniqueIds)
    {
        List<int> table = Balance(state).UseCost;
        long sum = 0;
        foreach (string id in techniqueIds)
        {
            SellingPointDef? sp = state.Data.GetSellingPoint(id);
            if (sp is not null && sp.UseTier >= 1 && sp.UseTier <= table.Count)
            {
                sum += table[sp.UseTier - 1];
            }
        }

        return EraSystem.Cost(state, sum);
    }

    // ---- 强度、条目 ----

    /// <summary>实际强度：表上强度，主题材在适配题材里 +1 档（最多 4）。</summary>
    public static int Strength(SellingPointDef sp, IReadOnlyList<string> elementIds)
    {
        bool fit = elementIds.Count > 0 && sp.Genres.Contains(elementIds[0]);
        return Math.Min(4, Math.Max(1, sp.Strength + (fit ? 1 : 0)));
    }

    public static int StrengthPermille(GameState state, int strength)
    {
        List<int> table = Balance(state).StrengthPermille;
        return table.Count == 0 ? 1000 : table[Math.Max(0, Math.Min(table.Count - 1, strength - 1))];
    }

    /// <summary>一条效果的值 = 档位[维度] × 强度‰ × share‰（fixed 不乘强度）。</summary>
    public static int EffectValue(GameState state, Dictionary<string, int> table, TechniqueEffect effect, int strength)
    {
        long baseValue = table.TryGetValue(effect.Dimension, out int v) ? v : 0;
        long scaled = effect.Fixed ? baseValue : baseValue * StrengthPermille(state, strength) / 1000;
        return (int)(scaled * effect.Share / 1000);
    }

    private static IEnumerable<SellingPointDef> Techniques(GameState state, AnimeWork work)
    {
        foreach (string id in work.TechniqueIds)
        {
            SellingPointDef? sp = state.Data.GetSellingPoint(id);
            if (sp is not null && sp.Kind == SellingPointKinds.Technique)
            {
                yield return sp;
            }
        }
    }

    /// <summary>作品选了这个技法 / 内核。</summary>
    public static bool Has(AnimeWork work, string id)
    {
        string qualified = ContentIds.Qualify(id);
        return work.TechniqueIds.Contains(qualified) || work.ThemeIds.Contains(qualified);
    }

    /// <summary>作品有技法带这个标签。</summary>
    public static bool HasTag(GameState state, AnimeWork work, string tag)
    {
        foreach (SellingPointDef sp in Techniques(state, work))
        {
            if (sp.Tag == tag)
            {
                return true;
            }
        }

        return false;
    }

    // ---- 立项 ----

    /// <summary>
    /// 立项时（CreateWorkCommand 在定档之后）：记下内核 / 技法，定分、修正写进 DimensionBonuses，各话工作量乘技法‰，付使用价。
    /// 不校验（调用方先 Validate）。work.ElementIds 要已经填好（适配题材读主题材）。
    /// </summary>
    public static void Apply(GameState state, AnimeWork work, IReadOnlyList<string> themeIds, IReadOnlyList<string> techniqueIds, bool charge = true)
    {
        SellingPointBalanceDef b = Balance(state);
        foreach (string id in themeIds)
        {
            work.ThemeIds.Add(ContentIds.Qualify(id));
        }

        foreach (string id in techniqueIds)
        {
            SellingPointDef? sp = state.Data.GetSellingPoint(id);
            if (sp is null)
            {
                continue;
            }

            work.TechniqueIds.Add(sp.Id);
            int strength = Strength(sp, work.ElementIds);
            foreach (TechniqueEffect e in sp.Flat)
            {
                AddBonus(work, sp.Id, e.Dimension, 0, EffectValue(state, b.FlatTenths, e, strength));
            }

            foreach (TechniqueEffect e in sp.Percent)
            {
                AddBonus(work, sp.Id, e.Dimension, EffectValue(state, b.PercentPermille, e, strength), 0);
            }
        }

        foreach (Episode episode in work.Episodes)
        {
            if (episode.EpisodeNo <= 0)
            {
                continue;
            }

            foreach (ProcessState process in episode.Processes)
            {
                int permille = WorkloadPermille(state, work, process.ProcessId);
                if (permille != 1000)
                {
                    process.WorkloadTotal = Math.Max(1, (int)((long)process.WorkloadTotal * permille / 1000));
                }
            }
        }

        if (charge)
        {
            long cost = UseCost(state, techniqueIds);
            if (cost > 0)
            {
                work.SellingPointCost = (int)Math.Min(int.MaxValue, cost);
                work.Cost += cost;
                state.Funds -= cost;
            }
        }
    }

    private static void AddBonus(AnimeWork work, string source, string dimension, int permille, int tenths)
    {
        if (permille != 0 || tenths != 0)
        {
            work.DimensionBonuses.Add(new DimensionBonus { Source = source, Dimension = dimension, Permille = permille, Tenths = tenths });
        }
    }

    /// <summary>
    /// 技法给这道工序的工作量‰（1000 = 不变，至少 100）。按作品记下的技法现算（换卡重算工作量时也乘它）。
    /// </summary>
    public static int WorkloadPermille(GameState state, AnimeWork work, string processId)
    {
        if (work.TechniqueIds.Count == 0)
        {
            return 1000;
        }

        string? dimension = state.Data.GetProcess(processId)?.SkillDimension;
        if (dimension is null)
        {
            return 1000;
        }

        long sum = MechanismSystem.WorkloadDelta(state, work, dimension); // v0.37：抄袭描摹、ED 舞蹈
        foreach (SellingPointDef sp in Techniques(state, work))
        {
            int strength = Strength(sp, work.ElementIds);
            foreach (TechniqueEffect e in sp.Workload)
            {
                if (e.Dimension == dimension)
                {
                    sum += EffectValue(state, Balance(state).WorkloadPermille, e, strength);
                }
            }
        }

        return (int)Math.Max(100, Math.Min(5000, 1000 + sum));
    }

    /// <summary>作画贡献的波动‰（稳定形态；没有 = 1000）。</summary>
    public static int AnimationNoisePermille(GameState state, AnimeWork work)
    {
        if (work.TechniqueIds.Count == 0)
        {
            return 1000;
        }

        long cut = 0;
        foreach (SellingPointDef sp in Techniques(state, work))
        {
            if (sp.Form == TechniqueForms.Stable)
            {
                cut += (long)Balance(state).StableNoisePermille * StrengthPermille(state, Strength(sp, work.ElementIds)) / 1000;
            }
        }

        return (int)Math.Max(0, 1000 - cut);
    }

    /// <summary>作品级固定加点（十分之一点）：某一维 DimensionBonuses.Tenths 之和。</summary>
    public static int DimensionTenths(AnimeWork work, string dimension)
    {
        long sum = 0;
        foreach (DimensionBonus bonus in work.DimensionBonuses)
        {
            if (bonus.Dimension == dimension)
            {
                sum += bonus.Tenths;
            }
        }

        return (int)Math.Max(int.MinValue / 20, Math.Min(int.MaxValue / 20, sum));
    }

    // ---- 搭配（作品企划层） ----

    /// <summary>题材×题材、内核×题材、内核×内核三条因子（0 不加）。</summary>
    public static void PlanFactors(GameState state, AnimeWork work, List<ScoreFactor> into)
    {
        SellingPointBalanceDef b = Balance(state);
        GameData data = state.Data;
        int genre = 0;
        for (int i = 1; i < work.ElementIds.Count; i++)
        {
            genre += Lookup(b.GenrePairPermille, data.PairingTier(PairingKinds.Genre, work.ElementIds[0], work.ElementIds[i]));
        }

        Add(into, ScoreFactorIds.GenrePairing, genre);

        long themeGenre = 0;
        for (int t = 0; t < work.ThemeIds.Count; t++)
        {
            long sum = 0;
            for (int i = 0; i < work.ElementIds.Count; i++)
            {
                int v = Lookup(b.ThemeGenrePermille, data.PairingTier(PairingKinds.ThemeGenre, work.ThemeIds[t], work.ElementIds[i]));
                sum += i == 0 ? v : v / 2;
            }

            themeGenre += t == 0 ? sum : sum * b.SecondThemePermille / 1000;
        }

        Add(into, ScoreFactorIds.ThemeGenre, (int)themeGenre);

        int themes = 0;
        for (int i = 0; i < work.ThemeIds.Count; i++)
        {
            for (int j = i + 1; j < work.ThemeIds.Count; j++)
            {
                int tier = data.PairingTier(PairingKinds.Theme, work.ThemeIds[i], work.ThemeIds[j]);
                themes += tier > 0 ? b.ThemePairGood : tier < 0 ? b.ThemePairBad : 0;
            }
        }

        Add(into, ScoreFactorIds.ThemePairing, themes);
    }

    /// <summary>三条搭配因子之和（规则原子 work.pairingBonus、界面预估用）。</summary>
    public static int PairingBonus(GameState state, AnimeWork work)
    {
        var factors = new List<ScoreFactor>();
        PlanFactors(state, work, factors);
        int sum = 0;
        foreach (ScoreFactor f in factors)
        {
            sum += f.Value;
        }

        return sum;
    }

    private static int Lookup(List<int> table, int tier) => tier > 0 && tier < table.Count ? table[tier] : 0;

    private static void Add(List<ScoreFactor> into, string id, int value)
    {
        if (value != 0)
        {
            into.Add(new ScoreFactor { Id = id, Layer = ScoreLayers.WorkPlan, Value = value });
        }
    }

    // ---- 见效、人群、时点 ----

    /// <summary>见效·期待：开播期待 +‰（每个「期待」技法 hypePayoff）。</summary>
    public static int HypeFactor(GameState state, AnimeWork work)
    {
        int sum = 0;
        foreach (SellingPointDef sp in Techniques(state, work))
        {
            sum += sp.Payoff == TechniquePayoffs.Hype ? Balance(state).HypePayoff : 0;
        }

        return sum;
    }

    /// <summary>
    /// 一话播出后（DemographicSystem 之后）：人群偏好 + 见效·口碑 → wom-technique；时点（谜之光）：福利话打码、首话口碑扣 → wom-mystery-light。
    /// </summary>
    public static void OnEpisodeAired(GameState state, AnimeWork work, Episode episode, List<ScoreFactor> factors)
    {
        if (work.TechniqueIds.Count == 0 || episode.EpisodeNo <= 0)
        {
            return;
        }

        SellingPointBalanceDef b = Balance(state);
        long audience = 0;
        int payoff = 0;
        int timing = 0;
        List<(AudienceGroupDef Group, long People)>? composition = null;
        long total = 0;
        foreach (SellingPointDef sp in Techniques(state, work))
        {
            if (sp.Audience.Count > 0 && DemographicSystem.Enabled(state))
            {
                if (composition is null)
                {
                    composition = DemographicSystem.Composition(state, work);
                    foreach ((AudienceGroupDef _, long people) in composition)
                    {
                        total += people;
                    }
                }

                foreach ((AudienceGroupDef group, long people) in composition)
                {
                    if (total > 0 && sp.Audience.TryGetValue(group.Id, out int sign))
                    {
                        audience += sign * b.AudienceWom * people * 1000 / total;
                    }
                }
            }

            payoff += sp.Payoff == TechniquePayoffs.Wom ? b.WomPayoff : 0;
            if (sp.Form == TechniqueForms.Timing)
            {
                timing = Math.Max(timing, StrengthPermille(state, Strength(sp, work.ElementIds)));
            }
        }

        int fit = (int)Math.Max(-b.AudienceWomMax, Math.Min(b.AudienceWomMax, audience / 1000));
        HeatSystem.AddWom(factors, ScoreFactorIds.WomTechnique, fit + payoff);

        if (timing > 0)
        {
            EpisodeTypeDef? type = state.Data.GetEpisodeType(episode.EpisodeTypeId);
            if (type is not null && type.Service >= b.TimingServiceMin)
            {
                episode.Censored = true; // 谜之光：福利度按打码算（DemographicSystem.ServiceLevel），口碑扣在首话一次
            }

            if (FirstAired(work, episode))
            {
                HeatSystem.AddWom(factors, ScoreFactorIds.WomMysteryLight, -(int)((long)b.TimingPremiereWom * timing / 1000));
            }
        }

        // v0.37 机制组：专属卡判定、赞助商 / ED 舞蹈的每话口碑、抄袭的发现判定。
        MechanismSystem.OnEpisodeAired(state, work, episode, factors);
    }

    private static bool FirstAired(AnimeWork work, Episode episode)
    {
        foreach (Episode e in work.Episodes)
        {
            if (e.EpisodeNo > 0 && e.AirSlot < episode.AirSlot)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>完结收益（BD / 商品 + 配信长尾）+‰：见效·长尾 tailPayoff 每个，时点 timingDiscPermille × 强度。</summary>
    public static int TailPermille(GameState state, AnimeWork work)
    {
        SellingPointBalanceDef b = Balance(state);
        long sum = 0;
        foreach (SellingPointDef sp in Techniques(state, work))
        {
            if (sp.Form == TechniqueForms.Timing)
            {
                // 谜之光表上见效也写「长尾」：就是这一条，不再另加 tailPayoff
                sum += (long)b.TimingDiscPermille * StrengthPermille(state, Strength(sp, work.ElementIds)) / 1000;
            }
            else if (sp.Payoff == TechniquePayoffs.Tail)
            {
                sum += b.TailPayoff;
            }
        }

        sum += MechanismSystem.TailPermille(state, work); // v0.37：意识流终话、回收回（成败都可能动长尾）
        return (int)Math.Max(-900, Math.Min(1000, sum));
    }
}
