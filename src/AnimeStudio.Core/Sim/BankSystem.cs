using System;
using AnimeStudio.Core.Data;
using AnimeStudio.Core.Model;

namespace AnimeStudio.Core.Sim;

/// <summary>
/// 银行信用（v0.29，balance.bank；没启用时全部是中性值：额度无限、不计息、不破产，同 v0.28）。
///
/// 资金为负 = 欠银行的钱（自动透支，不弹窗）。钱进账时自然先抵掉欠款。
/// 资产 = 正的资金 + 待回款（完结收益没到账的部分）+ 在制作品已投入成本 × wipPermille + 座位 / 部门 / 房间估值（年代成本）。
/// 额度 = max(minLimit × 年代成本, 最近 peakWeeks 周资产最高值 × 星级比例)。信用评级 = 工作室星级。
/// 每周（Simulation 最后）：有欠款 → 扣利息（欠款 × 年利率 ÷ 48，至少 1 万）；欠款 &gt; 额度 → 超额周数 +1，到 bankruptWeeks → 破产；
///   回到额度内清零。超额时不能立项、招人、下工程包、建部门 / 房间、扩建（CanSpend）。
/// 不抽任何随机数。
/// </summary>
public static class BankSystem
{
    /// <summary>数据里有 bank 段，且这一局开了银行（NewGame 开局；测试场景 / 旧档不开）。</summary>
    public static bool Enabled(GameState state) => state.BankEnabled && state.Data.Balance.Bank.Enabled;

    public static long Debt(GameState state) => Math.Max(0, -state.Funds);

    /// <summary>星级档（1★ = 下标 0；超出取最后一项）。</summary>
    private static int Pick(System.Collections.Generic.List<int> list, GameState state) =>
        list.Count == 0 ? 0 : list[Math.Min(list.Count - 1, Math.Max(0, StudioRatingSystem.Stars(state) - 1))];

    public static int LimitPermille(GameState state) => Pick(state.Data.Balance.Bank.LimitPermille, state);

    public static int InterestPermille(GameState state) => Pick(state.Data.Balance.Bank.InterestPermille, state);

    /// <summary>待回款：已评价作品完结收益还没到账的部分。</summary>
    public static long Receivables(GameState state)
    {
        long sum = 0;
        foreach (AnimeWork w in state.Works)
        {
            sum += Math.Max(0, w.CompletionRevenueTotal - w.CompletionRevenuePaid);
        }

        return sum;
    }

    /// <summary>在制作品（未评价）已投入成本 × wipPermille。</summary>
    public static long WorkInProgress(GameState state)
    {
        long sum = 0;
        foreach (AnimeWork w in state.Works)
        {
            if (!w.Evaluated)
            {
                sum += Math.Max(0, w.Cost);
            }
        }

        return sum * state.Data.Balance.Bank.WipPermille / 1000;
    }

    /// <summary>设施估值：座位 × seatValue + 部门 / 培养室建造费 + 特殊房间建造费（都按年代成本）。</summary>
    public static long Facilities(GameState state)
    {
        long sum = 0;
        foreach (Team team in state.Teams)
        {
            sum += (long)team.RoomCapacity * state.Data.Balance.Bank.SeatValue;
            if (team.IsDepartment && state.Data.GetDepartment(team.DepartmentTypeId!) is { } def)
            {
                sum += def.BuildCost;
            }
        }

        foreach (string id in state.Rooms)
        {
            sum += state.Data.GetRoom(id)?.BuildCost ?? 0;
        }

        return EraSystem.Cost(state, sum);
    }

    public static long Assets(GameState state) =>
        Math.Max(0, state.Funds) + Receivables(state) + WorkInProgress(state) + Facilities(state);

    /// <summary>可透支额度（万）。没启用 = long.MaxValue。</summary>
    public static long Limit(GameState state)
    {
        if (!Enabled(state))
        {
            return long.MaxValue;
        }

        long byAssets = CreditAssets(state) * LimitPermille(state) / 1000;
        return Math.Max(EraSystem.Cost(state, state.Data.Balance.Bank.MinLimit), byAssets);
    }

    /// <summary>算额度用的资产 = max(当前资产, 最近 peakWeeks 周周末资产)。</summary>
    public static long CreditAssets(GameState state)
    {
        long best = Assets(state);
        foreach (long a in state.RecentAssets)
        {
            best = Math.Max(best, a);
        }

        return best;
    }

    /// <summary>记下本周周末资产，只留最近 peakWeeks 条。</summary>
    private static void RecordAssets(GameState state)
    {
        int keep = state.Data.Balance.Bank.PeakWeeks;
        if (keep <= 0)
        {
            state.RecentAssets.Clear();
            return;
        }

        state.RecentAssets.Add(Assets(state));
        if (state.RecentAssets.Count > keep)
        {
            state.RecentAssets.RemoveRange(0, state.RecentAssets.Count - keep);
        }
    }

    /// <summary>还能花多少（资金 + 剩余额度）。</summary>
    public static long Spendable(GameState state) => Enabled(state) ? state.Funds + Limit(state) : state.Funds;

    public static bool OverLimit(GameState state) => Enabled(state) && Debt(state) > Limit(state);

    /// <summary>
    /// 花 cost 万之前的校验（立项、招人、工程包、建部门 / 房间、扩建、买版权）。通过返回 null。
    /// 没启用银行时 = 旧规则：资金要够（cost ≤ 0 不查）。
    /// </summary>
    public static string? CanSpend(GameState state, long cost, string what)
    {
        if (state.Bankrupt)
        {
            return "工作室已经破产。";
        }

        if (!Enabled(state))
        {
            return cost > 0 && state.Funds < cost ? $"{what}要 {cost} 万，资金不够。" : null;
        }

        if (OverLimit(state))
        {
            return $"欠款 {Debt(state)} 万超出银行额度 {Limit(state)} 万，先回款再{what}。";
        }

        return cost > 0 && Spendable(state) < cost
            ? $"{what}要 {cost} 万，资金 + 银行额度只剩 {Math.Max(0, Spendable(state))} 万。"
            : null;
    }

    /// <summary>每周（Simulation 最后一步）：计息、超额计数、破产。</summary>
    public static void RunWeek(GameState state)
    {
        if (!Enabled(state) || state.Bankrupt)
        {
            return;
        }

        BankDef bank = state.Data.Balance.Bank;
        RecordAssets(state);
        long debt = Debt(state);
        if (debt > 0)
        {
            long interest = Math.Max(1, debt * InterestPermille(state) / 1000 / GameClock.WeeksPerYear);
            state.Funds -= interest;
            state.PendingEvents.Add(new BankInterestEvent(state.WeekIndex, Debt(state), interest, Limit(state)));
        }

        long limit = Limit(state);
        if (Debt(state) <= limit)
        {
            state.OverLimitWeeks = 0;
            return;
        }

        state.OverLimitWeeks++;
        if (bank.BankruptWeeks > 0 && state.OverLimitWeeks >= bank.BankruptWeeks && !state.NoBankruptcy)
        {
            state.Bankrupt = true;
            state.PendingEvents.Add(new BankruptEvent(state.WeekIndex, Debt(state), limit));
            return;
        }

        state.PendingEvents.Add(new OverLimitEvent(state.WeekIndex, Debt(state), limit,
            bank.BankruptWeeks > 0 ? bank.BankruptWeeks - state.OverLimitWeeks : 0));
    }
}
