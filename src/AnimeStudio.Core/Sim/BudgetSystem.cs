using System;
using System.Collections.Generic;
using AnimeStudio.Core.Data;
using AnimeStudio.Core.Model;

namespace AnimeStudio.Core.Sim;

/// <summary>
/// 制作规格（v0.25，全程整数，不抽随机数）：每话预算档 + 「大制作」。
///
/// 预算档 = 这一话画多少张：
///   工作量：工序 WorkloadTotal × tier.workload[工序]‰（没列 = 1000）；改档按「新‰ ÷ 旧‰」等比缩放，部门工程包改过的工作量保留。
///   质量：交片结算时，该维度分 × (1000 + tier.dimensionBonus[维度])‰（QualitySystem.SettleEpisode）；
///         制作分因此变了多少记一条 budget 因子（layer = craft，只显示）。节约档出不了神作画。
///   锁定：和换卡同一时点（CardSystem.IsLocked：分镜或之后的工序有进度、已交片、总集篇）。
///   代价不另开一个数字：工作量照常变成工时、加班、外包费；做不完时工序分除以更大的总量。
///
/// 大制作（开播时按立项计划判定一次，之后不变）：
///   条件：计划里精良以上（rank ≥ premiumRank）的正片 ≥ bigProductionShare‰，且开播前做完的宣传包预算合计 ≥ bigProductionPromotion 万。
///   好处：hype 层 big-production +bigProductionHype‰。
///   代价：前三话口碑为负时再放大 bigProductionDisappoint‰（wom-big-production）；
///         播出中计划里的精良以上跌破门槛 → 缩水（一次），之后每话口碑 shrinkWom‰（wom-shrink）。
/// budget 段未启用（tiers 为空）时什么都不做。
/// </summary>
public static class BudgetSystem
{
    public static bool Enabled(GameState state) => state.Data.Balance.Budget.Enabled;

    /// <summary>预算档定义；空 / 未知 id = 默认档。未启用返回 null。</summary>
    public static BudgetTierDef? TierDef(BalanceDef balance, string? tierId)
    {
        BudgetBalanceDef budget = balance.Budget;
        if (!budget.Enabled)
        {
            return null;
        }

        string id = string.IsNullOrEmpty(tierId) ? budget.DefaultTier : tierId!;
        return budget.Tiers.Find(t => t.Id == id) ?? budget.Tiers.Find(t => t.Id == budget.DefaultTier);
    }

    public static BudgetTierDef? TierOf(GameState state, Episode episode) => TierDef(state.Data.Balance, episode.BudgetTier);

    /// <summary>某档某工序的工作量‰（未启用 / 没列 = 1000）。</summary>
    public static int WorkloadPermille(BudgetTierDef? tier, string processId) =>
        tier is not null && tier.Workload.TryGetValue(processId, out int v) ? v : 1000;

    /// <summary>某档某维度的分数 ±‰（未启用 / 没列 = 0）。</summary>
    public static int DimensionBonus(BudgetTierDef? tier, string dimension) =>
        tier is not null && tier.DimensionBonus.TryGetValue(dimension, out int v) ? v : 0;

    /// <summary>维度分 × (1000 + 档位加成)‰。</summary>
    public static int ApplyDimension(BudgetTierDef? tier, string dimension, int score)
    {
        int bonus = DimensionBonus(tier, dimension);
        return bonus == 0 ? score : (int)Math.Min(int.MaxValue, Math.Max(0L, (long)score * (1000 + bonus) / 1000));
    }

    public static bool AllowsGodAnimation(GameState state, Episode episode) => TierOf(state, episode)?.NoGodAnimation != true;

    public static bool IsPremium(GameState state, Episode episode)
    {
        BudgetTierDef? tier = TierOf(state, episode);
        return tier is not null && tier.Rank >= state.Data.Balance.Budget.PremiumRank;
    }

    // ---- 改档 ----

    /// <summary>改档合法性。通过返回 null。</summary>
    public static string? Validate(GameState state, Episode episode, string tierId)
    {
        if (!Enabled(state))
        {
            return "没有启用制作规格。";
        }

        if (state.Data.Balance.Budget.Tiers.Find(t => t.Id == tierId) is null)
        {
            return $"预算档不存在：{tierId}";
        }

        if (episode.EpisodeNo <= 0)
        {
            return "总集篇没有预算档。";
        }

        if (CardSystem.IsLocked(state, episode))
        {
            return $"第 {episode.EpisodeNo} 话分镜已开工（或已交片），预算档已锁定。";
        }

        // v0.26：承包作品的预算档不能低于委托书的下限。
        if (CardSystem.TryFind(state, episode.EpisodeId, out AnimeWork work, out _) && work.Commission is not null
            && state.Data.Balance.Budget.Tiers.Find(t => t.Id == tierId)!.Rank < work.Commission.MinTierRank)
        {
            return $"委托要求每话至少「{CommissionSystem.TierName(state, work.Commission.MinTierRank)}」档。";
        }

        return null;
    }

    /// <summary>改档；不合法抛 ArgumentException（状态不变）。</summary>
    public static void SetTier(GameState state, Episode episode, string tierId)
    {
        string? error = Validate(state, episode, tierId);
        if (error is not null)
        {
            throw new ArgumentException(error);
        }

        ApplyTier(state, episode, tierId);
    }

    /// <summary>
    /// 不校验锁定地改档（立项时用）：每道工序 WorkloadTotal × 新‰ ÷ 旧‰。默认档存成空串（不写进快照）。
    /// </summary>
    public static void ApplyTier(GameState state, Episode episode, string tierId)
    {
        BudgetTierDef? before = TierOf(state, episode);
        BudgetTierDef? after = TierDef(state.Data.Balance, tierId);
        if (after is null)
        {
            return;
        }

        episode.BudgetTier = after.Id == state.Data.Balance.Budget.DefaultTier ? null : after.Id;
        foreach (ProcessState process in episode.Processes)
        {
            int from = WorkloadPermille(before, process.ProcessId);
            int to = WorkloadPermille(after, process.ProcessId);
            if (from != to)
            {
                process.WorkloadTotal = Math.Max(1, (int)((long)process.WorkloadTotal * to / from));
                process.WorkloadDone = Math.Min(process.WorkloadDone, process.WorkloadTotal);
            }
        }
    }

    // ---- 大制作 ----

    /// <summary>计划里精良以上的正片占比‰。</summary>
    public static int PremiumShare(GameState state, AnimeWork work)
    {
        int regular = 0;
        int premium = 0;
        foreach (Episode e in work.Episodes)
        {
            if (e.EpisodeNo > 0)
            {
                regular++;
                premium += IsPremium(state, e) ? 1 : 0;
            }
        }

        return regular == 0 ? 0 : premium * 1000 / regular;
    }

    /// <summary>做完的宣传包预算合计（万，按 packages.json 的 cost）。</summary>
    public static long PromotionSpend(GameState state, AnimeWork work)
    {
        long sum = 0;
        if (work.Promotion is null)
        {
            return 0;
        }

        foreach (PromoRecord r in work.Promotion.Records)
        {
            sum += state.Data.GetPackage(r.PackageId)?.Cost ?? 0;
        }

        return sum;
    }

    /// <summary>按现在的计划和宣传，开播时会不会被当成大作（界面预估也用）。</summary>
    public static bool Qualifies(GameState state, AnimeWork work)
    {
        BudgetBalanceDef budget = state.Data.Balance.Budget;
        // v0.26：还要是自主出资——承包作品是委员会的大作，不是你的。
        return budget.Enabled
            && work.Commission is null
            && PremiumShare(state, work) >= budget.BigProductionShare
            && PromotionSpend(state, work) >= budget.BigProductionPromotion;
    }

    /// <summary>开播前 = 按现在算；开播后 = 当时判定的结果。</summary>
    public static bool IsBigProduction(GameState state, AnimeWork work) => work.Hype > 0 ? work.BigProduction : Qualifies(state, work);

    /// <summary>开播那一刻判定（HeatSystem 在算期待之前调用一次）。</summary>
    public static void JudgeAtPremiere(GameState state, AnimeWork work)
    {
        if (!Enabled(state) || work.Hype > 0)
        {
            return;
        }

        work.BigProduction = Qualifies(state, work);
        if (work.BigProduction)
        {
            state.PendingEvents.Add(new BigProductionEvent(state.WeekIndex, work.Id, work.Title, shrunk: false));
        }
    }

    /// <summary>大制作的开播期待‰（hype 层）。</summary>
    public static int HypeFactor(GameState state, AnimeWork work) =>
        Enabled(state) && IsBigProduction(state, work) ? state.Data.Balance.Budget.BigProductionHype : 0;

    /// <summary>前三话负口碑的放大（HeatSystem 的三话定律之后调用）：返回放大后的口碑‰。</summary>
    public static int Disappoint(GameState state, AnimeWork work, int wom)
    {
        if (!Enabled(state) || !work.BigProduction || wom >= 0)
        {
            return wom;
        }

        return (int)((long)wom * (1000 + state.Data.Balance.Budget.BigProductionDisappoint) / 1000);
    }

    /// <summary>每话播出时检查缩水；缩水之后每话返回 shrinkWom‰（否则 0）。</summary>
    public static int ShrinkWom(GameState state, AnimeWork work)
    {
        BudgetBalanceDef budget = state.Data.Balance.Budget;
        if (!budget.Enabled || !work.BigProduction)
        {
            return 0;
        }

        if (!work.Shrunk && PremiumShare(state, work) < budget.BigProductionShare)
        {
            work.Shrunk = true;
            state.PendingEvents.Add(new BigProductionEvent(state.WeekIndex, work.Id, work.Title, shrunk: true));
        }

        return work.Shrunk ? budget.ShrinkWom : 0;
    }

    /// <summary>这张话型卡里作画 + 画面权重的占比‰（预算档主要影响这两维；文戏话加预算不太值）。</summary>
    public static int SakugaShare(EpisodeTypeDef type)
    {
        int total = 0;
        int sakuga = 0;
        foreach (KeyValuePair<string, int> w in type.DimensionWeights)
        {
            total += w.Value;
            if (w.Key == Dimensions.Animation || w.Key == Dimensions.Visual)
            {
                sakuga += w.Value;
            }
        }

        return total <= 0 ? 0 : sakuga * 1000 / total;
    }

    // ---- 立项页预估 ----

    /// <summary>按档位计划，全部正片的工作量比全标准多了多少‰（只算员工 / 外包要做的工序）。</summary>
    public static int ExtraWorkloadPermille(GameState state, IReadOnlyList<string> episodeTypeIds, IReadOnlyList<string> tiers)
    {
        BalanceDef balance = state.Data.Balance;
        long baseLoad = 0;
        long planned = 0;
        for (int i = 0; i < episodeTypeIds.Count; i++)
        {
            EpisodeTypeDef? type = state.Data.GetEpisodeType(episodeTypeIds[i]);
            if (type is null)
            {
                continue;
            }

            BudgetTierDef? tier = TierDef(balance, i < tiers.Count ? tiers[i] : null);
            foreach (ProcessDef process in state.Data.Processes)
            {
                long load = ProductionSetup.Workload(state, process, type);
                baseLoad += load;
                planned += load * WorkloadPermille(tier, process.Id) / 1000;
            }
        }

        return baseLoad <= 0 ? 0 : (int)((planned - baseLoad) * 1000 / baseLoad);
    }
}
