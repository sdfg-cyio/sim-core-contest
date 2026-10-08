using System;
using AnimeStudio.Core.Common;
using AnimeStudio.Core.Data;
using AnimeStudio.Core.Model;

namespace AnimeStudio.Core.Sim;

/// <summary>
/// 士气（v0.27）：0～100，基线 50。
///   每周（AdvanceWeek，特质内耗之后、流水线之前）：每人向基线靠拢 driftPerWeek 点——高了慢慢回落，低了慢慢回升。
///   作品完结（WorkEvaluationSystem）：按评价给负责团队全员一次性加减（balance.morale.acclaim），之后照样慢慢回到基线。
/// 不消耗随机流。
/// </summary>
public static class MoraleSystem
{
    public static int Max(GameState state) => Math.Max(1, state.Data.Balance.Morale.Max);

    /// <summary>把士气钳到 [0, Max]（事件、特质、解雇改士气时都用它）。</summary>
    public static int Clamp(GameState state, int value) => Math.Max(0, Math.Min(Max(state), value));

    public static void RunWeek(GameState state)
    {
        MoraleDef def = state.Data.Balance.Morale;
        if (def.DriftPerWeek <= 0)
        {
            return;
        }

        foreach (Employee e in state.Employees)
        {
            if (e.Morale < def.Baseline)
            {
                e.Morale = Math.Min(def.Baseline, e.Morale + def.DriftPerWeek);
            }
            else if (e.Morale > def.Baseline)
            {
                e.Morale = Math.Max(def.Baseline, e.Morale - def.DriftPerWeek);
            }
        }
    }

    /// <summary>作品完结：口碑好全组加士气、烂作挨骂扣士气（作品的负责团队，按员工 Id 顺序）。</summary>
    public static void OnWorkEvaluated(GameState state, AnimeWork work)
    {
        int delta = AcclaimDelta(state.Data.Balance.Morale, work.Evaluation);
        if (delta == 0)
        {
            return;
        }

        int count = 0;
        foreach (Employee e in state.Employees)
        {
            if (e.TeamId == work.TeamId)
            {
                e.Morale = Clamp(state, e.Morale + delta);
                count++;
            }
        }

        if (count > 0)
        {
            state.PendingEvents.Add(new MoraleAcclaimEvent(state.WeekIndex, work.Title, work.Evaluation, delta, count));
        }
    }

    /// <summary>评价对应的全组士气变化（取「评价 ≥ minEvaluation」的最后一档，没有满足的 = 0）。</summary>
    public static int AcclaimDelta(MoraleDef def, int evaluation)
    {
        int delta = 0;
        foreach (MoraleAcclaimDef tier in def.Acclaim)
        {
            if (evaluation >= tier.MinEvaluation)
            {
                delta = tier.Morale;
            }
        }

        return delta;
    }
}

/// <summary>作品口碑带来的全组士气变化（v0.27）。</summary>
public sealed class MoraleAcclaimEvent : GameEvent
{
    public string WorkTitle { get; }

    public int Evaluation { get; }

    public int Delta { get; }

    public int Employees { get; }

    public MoraleAcclaimEvent(int weekIndex, string workTitle, int evaluation, int delta, int employees)
        : base(weekIndex)
    {
        WorkTitle = workTitle;
        Evaluation = evaluation;
        Delta = delta;
        Employees = employees;
    }

    public override string ToString() => $"《{WorkTitle}》评价 {Evaluation}，负责团队 {Employees} 人士气 {Delta:+0;-0}";
}
