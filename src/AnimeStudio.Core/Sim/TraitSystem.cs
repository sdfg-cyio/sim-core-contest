using System;
using System.Collections.Generic;
using AnimeStudio.Core.Data;
using AnimeStudio.Core.Model;

namespace AnimeStudio.Core.Sim;

/// <summary>
/// 员工特质的系统效果（v0.15，设计 §4.3「全明星团队：质量上限高 / 成本高，特质冲突和相性问题多」）。
///   入职：五维最高技能 ≥ autoSkill 的员工自动获得该特质（明星）；
///   签约金：周薪高于职种基础周薪的部分 × signingWeeks，社里每已有一名明星再 +starSigningEscalation‰（高手稀缺）；
///   每周（AdvanceWeek 开头）：带 moraleDrainPerPeer 的员工，同队每多一个带 clashWith 特质的其他在职成员，士气 −N。
///     士气低 → 产能下降（moraleCurve），并触发组内冲突 / 被挖角等事件。
/// 没有 traits.json 或没人带这类特质时不做任何事。
/// </summary>
public static class TraitSystem
{
    /// <summary>入职时自动获得的特质（按 traits.json 顺序）。</summary>
    public static void AssignOnHire(GameState state, Employee employee)
    {
        int top = TopSkill(employee);
        foreach (TraitDef def in state.Data.Traits)
        {
            if (def.AutoSkill > 0 && top >= def.AutoSkill && !employee.Traits.Contains(def.Id))
            {
                employee.Traits.Add(def.Id);
            }
        }
    }

    /// <summary>签约金（万日元）。普通员工（周薪 ≤ 基础周薪）为 0。</summary>
    public static int SigningFee(GameState state, Employee employee)
    {
        BalanceDef balance = state.Data.Balance;
        if (balance.SigningWeeks <= 0 || !balance.BaseWeeklySalary.TryGetValue(employee.JobId, out int baseSalary))
        {
            return 0;
        }

        int premium = employee.WeeklySalary - baseSalary;
        if (premium <= 0)
        {
            return 0;
        }

        int stars = 0;
        if (IsStar(state, employee))
        {
            foreach (Employee e in state.Employees)
            {
                stars += IsStar(state, e) ? 1 : 0;
            }
        }

        return (int)((long)premium * balance.SigningWeeks * (1000 + (long)stars * balance.StarSigningEscalation) / 1000);
    }

    /// <summary>带任一「自动获得」特质的员工 = 明星。</summary>
    public static bool IsStar(GameState state, Employee employee)
    {
        foreach (TraitDef def in state.Data.Traits)
        {
            if (def.AutoSkill > 0 && employee.Traits.Contains(def.Id))
            {
                return true;
            }
        }

        return false;
    }

    public static void RunWeek(GameState state)
    {
        foreach (TraitDef def in state.Data.Traits)
        {
            if (def.MoraleDrainPerPeer <= 0 || def.ClashWith.Length == 0)
            {
                continue;
            }

            // 先按周初状态数人头，再统一扣（与员工顺序无关）。
            var drains = new List<(Employee Employee, int Amount)>();
            foreach (Employee e in state.Employees)
            {
                if (e.TeamId == Team.NoTeam || !e.Traits.Contains(def.Id))
                {
                    continue;
                }

                int peers = 0;
                foreach (Employee other in state.Employees)
                {
                    if (other.Id != e.Id && other.TeamId == e.TeamId && other.LeaveWeeks == 0 && other.Traits.Contains(def.ClashWith))
                    {
                        peers++;
                    }
                }

                if (def.MaxPeers > 0)
                {
                    peers = Math.Min(peers, def.MaxPeers);
                }

                if (peers > 0)
                {
                    drains.Add((e, peers * def.MoraleDrainPerPeer));
                }
            }

            foreach ((Employee e, int amount) in drains)
            {
                e.Morale = Math.Max(0, e.Morale - amount);
            }
        }
    }

    private static int TopSkill(Employee employee)
    {
        int top = 0;
        foreach (string dimension in Dimensions.All)
        {
            top = Math.Max(top, employee.Skills.Get(dimension));
        }

        return top;
    }
}
