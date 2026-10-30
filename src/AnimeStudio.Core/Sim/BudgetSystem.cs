using System;
using System.Collections.Generic;
using AnimeStudio.Core.Data;
using AnimeStudio.Core.Model;

namespace AnimeStudio.Core.Sim;

/// <summary>
/// 制作规格（v0.25；v0.31 整部作品一档，全程整数，不抽随机数）：预算档 + 「大制作」。
///
/// 预算档 = 这部作品每话画多少张（立项时定下，之后不能改；想把某一话做好用部门冲刺包）：
///   工作量：每话各工序 WorkloadTotal × tier.workload[工序]‰（没列 = 1000）；
///   基准：每话各工序 BenchmarkLoad × tier.benchmark[工序]‰（没列 = 等于 workload‰）。累加制下工作量多了分就多，
///         基准跟着涨一部分：同一支队伍做满时，质量 = 评分曲线(workload ÷ benchmark)，档位越高质量越高；
///   收入：授权费、BD × tier.revenuePermille（像游戏分价位）；
///   代价不另开一个数字：工作量照常变成工时、加班、外包费；做不完就少攒分、缺工作量折算成崩坏。
///   泡面、节约出不了神作画。
///
/// 大制作（开播时判定一次，之后不变）：
///   条件：作品档精良以上（rank ≥ premiumRank）、自主出资，且开播前做完的宣传包预算合计 ≥ bigProductionPromotion 万日元。
///   好处：hype 层 big-production +bigProductionHype‰。
///   代价：前三话口碑为负时再放大 bigProductionDisappoint‰（wom-big-production）；
///         播出的话出现大崩坏或强行交片 / 未完成版 → 缩水（一次），之后每话口碑 shrinkWom‰（wom-shrink）。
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

    public static BudgetTierDef? TierOf(GameState state, AnimeWork work) => TierDef(state.Data.Balance, work.BudgetTier);

    /// <summary>某档某工序的工作量‰（未启用 / 没列 = 1000）。</summary>
    public static int WorkloadPermille(BudgetTierDef? tier, string processId) =>
        tier is not null && tier.Workload.TryGetValue(processId, out int v) ? v : 1000;

    /// <summary>某档某工序的基准‰（没列 = 等于工作量‰，质量不变）。</summary>
    public static int BenchmarkPermille(BudgetTierDef? tier, string processId) =>
        tier is not null && tier.Benchmark.TryGetValue(processId, out int v) ? v : WorkloadPermille(tier, processId);

    /// <summary>基本收入倍率‰（未启用 = 1000）。</summary>
    public static int RevenuePermille(GameState state, AnimeWork work) => TierOf(state, work)?.RevenuePermille ?? 1000;

    public static bool AllowsGodAnimation(GameState state, AnimeWork work) => TierOf(state, work)?.NoGodAnimation != true;

    public static bool IsPremium(GameState state, AnimeWork work)
    {
        BudgetTierDef? tier = TierOf(state, work);
        return tier is not null && tier.Rank >= state.Data.Balance.Budget.PremiumRank;
    }

    // ---- 定档 ----

    /// <summary>定档合法性（立项时 / 开工前）。通过返回 null。</summary>
    public static string? Validate(GameState state, AnimeWork work, string tierId)
    {
        if (!Enabled(state))
        {
            return "没有启用制作规格。";
        }

        BudgetTierDef? tier = state.Data.Balance.Budget.Tiers.Find(t => t.Id == tierId);
        if (tier is null)
        {
            return $"预算档不存在：{tierId}";
        }

        foreach (Episode e in work.Episodes)
        {
            if (e.EpisodeNo > 0 && CardSystem.IsLocked(state, e))
            {
                return "已经开工，预算档不能再改（想把某一话做好，用部门冲刺包）。";
            }
        }

        // v0.26：承包作品的预算档不能低于委托书的下限。
        if (work.Commission is not null && tier.Rank < work.Commission.MinTierRank)
        {
            return $"委托要求至少「{CommissionSystem.TierName(state, work.Commission.MinTierRank)}」档。";
        }

        return null;
    }

    /// <summary>定档；不合法抛 ArgumentException（状态不变）。</summary>
    public static void SetTier(GameState state, AnimeWork work, string tierId)
    {
        string? error = Validate(state, work, tierId);
        if (error is not null)
        {
            throw new ArgumentException(error);
        }

        ApplyTier(state, work, tierId);
    }

    /// <summary>
    /// 不校验地定档（立项时用）：每话每道工序 WorkloadTotal × 新‰ ÷ 旧‰、BenchmarkLoad 同理。默认档存成 null（不写进快照）。
    /// 总集篇（EpisodeNo ≤ 0）不动。
    /// </summary>
    public static void ApplyTier(GameState state, AnimeWork work, string tierId)
    {
        BudgetTierDef? before = TierOf(state, work);
        BudgetTierDef? after = TierDef(state.Data.Balance, tierId);
        if (after is null)
        {
            return;
        }

        work.BudgetTier = after.Id == state.Data.Balance.Budget.DefaultTier ? null : after.Id;
        foreach (Episode episode in work.Episodes)
        {
            if (episode.EpisodeNo <= 0)
            {
                continue;
            }

            foreach (ProcessState process in episode.Processes)
            {
                int from = WorkloadPermille(before, process.ProcessId);
                int to = WorkloadPermille(after, process.ProcessId);
                if (from != to)
                {
                    process.WorkloadTotal = Math.Max(1, (int)((long)process.WorkloadTotal * to / from));
                    process.WorkloadDone = Math.Min(process.WorkloadDone, process.WorkloadTotal);
                }

                int bFrom = BenchmarkPermille(before, process.ProcessId);
                int bTo = BenchmarkPermille(after, process.ProcessId);
                if (bFrom != bTo)
                {
                    process.BenchmarkLoad = Math.Max(1, (int)((long)process.BenchmarkLoad * bTo / bFrom));
                }
            }
        }
    }

    // ---- 大制作 ----

    /// <summary>做完的宣传包预算合计（万日元，按 packages.json 的 cost）。</summary>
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

    /// <summary>按现在的档位和宣传，开播时会不会被当成大作（界面预估也用）。</summary>
    public static bool Qualifies(GameState state, AnimeWork work)
    {
        BudgetBalanceDef budget = state.Data.Balance.Budget;
        // v0.26：还要是自主出资——承包作品是委员会的大作，不是你的。
        return budget.Enabled
            && work.Commission is null
            && IsPremium(state, work)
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

    /// <summary>
    /// 每话播出时检查缩水（v0.31）：大制作播出的这一话出现大崩坏或强行交片 / 未完成版 → 缩水（一次）；
    /// 缩水之后每话返回 shrinkWom‰（否则 0）。
    /// </summary>
    public static int ShrinkWom(GameState state, AnimeWork work, Episode aired)
    {
        BudgetBalanceDef budget = state.Data.Balance.Budget;
        if (!budget.Enabled || !work.BigProduction)
        {
            return 0;
        }

        if (!work.Shrunk && (aired.MajorBreakdown || aired.ForcedDelivery || aired.Unfinished))
        {
            work.Shrunk = true;
            state.PendingEvents.Add(new BigProductionEvent(state.WeekIndex, work.Id, work.Title, shrunk: true));
        }

        return work.Shrunk ? budget.ShrinkWom : 0;
    }

    /// <summary>这张话型卡里作画 + 画面权重的占比‰（预算档主要影响这两维）。</summary>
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

    /// <summary>按这一档，全部正片的工作量比全标准多了多少‰（只算员工 / 外包要做的工序；泡面、节约为负）。</summary>
    public static int ExtraWorkloadPermille(GameState state, IReadOnlyList<string> episodeTypeIds, string? tierId)
    {
        BalanceDef balance = state.Data.Balance;
        BudgetTierDef? tier = TierDef(balance, tierId);
        long baseLoad = 0;
        long planned = 0;
        foreach (string typeId in episodeTypeIds)
        {
            EpisodeTypeDef? type = state.Data.GetEpisodeType(typeId);
            if (type is null)
            {
                continue;
            }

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
