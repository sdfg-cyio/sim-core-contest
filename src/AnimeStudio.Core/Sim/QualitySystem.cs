using System;
using System.Collections.Generic;
using AnimeStudio.Core.Common;
using AnimeStudio.Core.Data;
using AnimeStudio.Core.Model;

namespace AnimeStudio.Core.Sim;

/// <summary>
/// 5 维质量系统（v0.6，全程整数）。
///
/// 工序质量（工序完工时写入 ProcessState.Quality，一次）：
///   个人质量 = 技能[工序维度] + 波动，波动 ∈ [−a, a]，a = (1000 − 稳定性) × qualityVariance ÷ 1000，钳制 0～100；
///   工序质量 = 按贡献点数加权平均（贡献按员工 ID 升序，逐人抽 PipelineRng）；
///   无贡献：纯外包工序取 outsourcedQuality，否则 0；
///   班长拉动：作品所属团队有班长且班长在本队时，q += (班长水平 − q) × leaderPull ÷ 1000，班长水平 = 其五维技能最高值。
///
/// 单话质量（交片时结算，一次）：
///   维度质量 = 对应工序质量；未完成工序现算质量再 × 完成度‰ 折算；
///   总质量 = Σ(话型权重 × 维度质量) ÷ Σ权重，强行交片 −forcedDeliveryPenalty，未完成版 −unfinishedPenalty，
///            余裕打磨 +PolishBonus（v0.9，EconomySystem 每周累积）；
///   崩坏：总质量 &lt; breakdownThreshold 必崩；强行/未完成时再按概率判定（负担 ≥ breakdownHighLoad 用高负担概率）；
///   崩坏后作画 × breakdownAnimationFactor‰ 并重算总质量；
///   神作画：作画 ≥ godAnimationThreshold 且未崩坏。
///   NoQuality 话型（总集篇）只置 QualitySettled，不算质量、不抽随机数。
/// 静态方法：ScheduleSystem.ResolveDrop 为静态入口，同样需要结算。
/// </summary>
public static class QualitySystem
{
    /// <summary>计算一道工序的质量（按当前贡献）。会消耗 PipelineRng。</summary>
    public static int ProcessQuality(GameState state, AnimeWork work, ProcessState process, ProcessDef def) =>
        ComputeProcessQuality(state, work, process, def, state.PipelineRng);

    /// <summary>
    /// 预估质量（v0.18，看板显示用）：已完工返回已写入的质量；未完工按当前贡献现算、不加波动（技能原值），
    /// 不消耗任何随机数，所以打开看板不会改变结果。还没有贡献的员工工序返回 null。
    /// </summary>
    public static int? PreviewProcessQuality(GameState state, AnimeWork work, ProcessState process)
    {
        if (process.IsCompleted)
        {
            return process.Quality;
        }

        ProcessDef? def = state.Data.GetProcess(process.ProcessId);
        if (def is null || (process.Contributions.Count == 0 && def.AllowedJobs.Count > 0))
        {
            return null;
        }

        return ComputeProcessQuality(state, work, process, def, rng: null);
    }

    /// <summary>rng 为 null 时不加波动（预估）；否则逐人抽一次波动（顺序与 v0.6 相同）。</summary>
    private static int ComputeProcessQuality(GameState state, AnimeWork work, ProcessState process, ProcessDef def, Rng? rng)
    {
        BalanceDef balance = state.Data.Balance;
        int quality;
        long outsourcedPoints = 0;
        long totalPoints = 0;
        if (process.Contributions.Count == 0)
        {
            quality = def.AllowedJobs.Count == 0 ? balance.OutsourcedQuality : 0;

            // v0.16：配音（声音维度的纯外包工序）的质量 = 本话声优演技；没签声优时仍是外包默认质量。
            if (def.AllowedJobs.Count == 0 && def.SkillDimension == Dimensions.Sound)
            {
                Episode? owner = work.Episodes.Find(e => e.Processes.Contains(process));
                int? voice = owner is null ? null : VoiceSystem.DubbingQuality(state, work, owner);
                if (voice is not null)
                {
                    quality = voice.Value;
                }
            }
        }
        else
        {
            long weighted = 0;
            long points = 0;
            foreach (Contribution contribution in process.Contributions)
            {
                int personal = 0;
                if (contribution.IsOutsourced)
                {
                    // v0.13 外包：质量 = 外包公司质量均值 ± 波动（同员工的稳定性公式）。
                    OutsourcerDef? outsourcer = state.Data.GetOutsourcer(contribution.OutsourcerId!);
                    if (outsourcer is not null)
                    {
                        int amplitude = (1000 - Clamp(outsourcer.Stability, 0, 1000)) * balance.QualityVariance / 1000;
                        personal = Clamp(outsourcer.Quality + (rng?.Next(-amplitude, amplitude + 1) ?? 0), 0, 100);
                    }

                    outsourcedPoints += contribution.Points;
                }
                else
                {
                    Employee? employee = FindEmployee(state, contribution.EmployeeId);
                    if (employee is not null)
                    {
                        int amplitude = (1000 - Clamp(employee.Stability, 0, 1000)) * balance.QualityVariance / 1000;
                        int skill = employee.Skills.Get(def.SkillDimension);
                        personal = Clamp(skill + (rng?.Next(-amplitude, amplitude + 1) ?? 0), 0, 100);
                    }
                }

                weighted += (long)personal * contribution.Points;
                points += contribution.Points;
            }

            quality = points <= 0 ? 0 : (int)(weighted / points);
            totalPoints = points;
        }

        Team? team = state.GetTeam(work.TeamId);
        if (team is not null && team.LeaderId > 0)
        {
            Employee? leader = FindEmployee(state, team.LeaderId);
            if (leader is not null && leader.TeamId == team.Id)
            {
                // 班长管不住外面的人：外包那部分点数只按一半的拉动算（没有外包时与 v0.6 完全相同）。
                int pull = balance.LeaderPull;
                if (outsourcedPoints > 0 && totalPoints > 0)
                {
                    pull = (int)((long)pull * (totalPoints - outsourcedPoints / 2) / totalPoints);
                }

                int level = LeaderLevel(leader);
                quality += (level - quality) * pull / 1000;
            }
        }

        return Clamp(quality, 0, 100);
    }

    /// <summary>交片时结算单话质量（一次）。已结算则跳过。</summary>
    public static void SettleEpisode(GameState state, AnimeWork work, Episode episode)
    {
        if (episode.QualitySettled)
        {
            return;
        }

        episode.QualitySettled = true;
        EpisodeTypeDef? type = state.Data.GetEpisodeType(episode.EpisodeTypeId);
        if (type is null || type.NoQuality)
        {
            return;
        }

        BalanceDef balance = state.Data.Balance;
        episode.Quality.Clear();
        foreach (string dimension in Dimensions.All)
        {
            episode.Quality.Add(DimensionQuality(state, work, episode, dimension));
        }

        // 余裕打磨（v0.9）：只有全部完成的话才会积累 PolishBonus，这里作为负惩罚并入。
        int penalty = (episode.ForcedDelivery ? balance.ForcedDeliveryPenalty : 0)
            + (episode.Unfinished ? balance.UnfinishedPenalty : 0)
            - episode.PolishBonus;
        episode.OverallQuality = Overall(type, episode.Quality, penalty);

        bool breakdown = episode.OverallQuality < balance.BreakdownThreshold;
        if (!breakdown && (episode.ForcedDelivery || episode.Unfinished))
        {
            int chance = type.Load >= balance.BreakdownHighLoad ? balance.BreakdownChanceHighLoad : balance.BreakdownChance;
            breakdown = state.PipelineRng.ChancePermille(chance);
        }

        int animationIndex = IndexOf(Dimensions.Animation);
        if (breakdown)
        {
            episode.Quality[animationIndex] = episode.Quality[animationIndex] * balance.BreakdownAnimationFactor / 1000;
            episode.OverallQuality = Overall(type, episode.Quality, penalty);
        }

        episode.Breakdown = breakdown;
        episode.GodAnimation = !breakdown && episode.Quality[animationIndex] >= balance.GodAnimationThreshold;

        state.PendingEvents.Add(new EpisodeQualitySettledEvent(
            state.WeekIndex, work.Title, episode.EpisodeId, episode.EpisodeNo,
            episode.Quality, episode.OverallQuality, episode.Breakdown, episode.GodAnimation));
    }

    /// <summary>维度质量：取该维度第一道工序（按工序 order）。完成的用已写入的质量，未完成的现算并按完成度折算。</summary>
    private static int DimensionQuality(GameState state, AnimeWork work, Episode episode, string dimension)
    {
        foreach (ProcessDef def in state.Data.Processes)
        {
            if (def.SkillDimension != dimension)
            {
                continue;
            }

            foreach (ProcessState process in episode.Processes)
            {
                if (process.ProcessId != def.Id)
                {
                    continue;
                }

                if (process.IsCompleted)
                {
                    return process.Quality;
                }

                if (process.WorkloadDone <= 0)
                {
                    return 0;
                }

                return ProcessQuality(state, work, process, def) * process.Completion / 1000;
            }
        }

        return 0;
    }

    private static int Overall(EpisodeTypeDef type, List<int> quality, int penalty)
    {
        long weighted = 0;
        long weightSum = 0;
        for (int i = 0; i < Dimensions.All.Count; i++)
        {
            int weight = type.DimensionWeights.TryGetValue(Dimensions.All[i], out int w) ? w : 0;
            weighted += (long)weight * quality[i];
            weightSum += weight;
        }

        int overall = weightSum <= 0 ? 0 : (int)(weighted / weightSum);
        return Clamp(overall - penalty, 0, 100);
    }

    private static int LeaderLevel(Employee leader)
    {
        int level = 0;
        foreach (string dimension in Dimensions.All)
        {
            level = Math.Max(level, leader.Skills.Get(dimension));
        }

        return level;
    }

    private static Employee? FindEmployee(GameState state, int id)
    {
        foreach (Employee employee in state.Employees)
        {
            if (employee.Id == id)
            {
                return employee;
            }
        }

        return null;
    }

    private static int IndexOf(string dimension)
    {
        for (int i = 0; i < Dimensions.All.Count; i++)
        {
            if (Dimensions.All[i] == dimension)
            {
                return i;
            }
        }

        throw new ArgumentException(dimension);
    }

    private static int Clamp(int value, int min, int max) => value < min ? min : value > max ? max : value;
}
