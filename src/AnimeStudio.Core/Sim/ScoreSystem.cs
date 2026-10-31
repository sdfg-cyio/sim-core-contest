using System;
using System.Collections.Generic;
using AnimeStudio.Core.Data;
using AnimeStudio.Core.Model;

namespace AnimeStudio.Core.Sim;

/// <summary>
/// 评分因子（v0.19，全程整数，不抽随机数）。
///
/// v0.31 起全部在「比值‰」上算（1000 = 刚好达到市场基准），最后才过评分曲线：
/// 单话比值 = 制作比值 × (1 + 单话企划) × (1 + 表演) × (1 + 完成度)
/// 作品比值 = 汇总比值 × (1 + 作品企划) × (1 + 整体修正)
/// 每层 = 层内因子之和（‰），钳制到 balance.score.layers 的上下限。新系统往层里加因子，不改公式；
/// 新因子应该「平均为 0」（普通做法给 0，特别好 / 特别差才给正负），这样加进来不会拉动整体平衡。
///
/// 汇总分（峰终定律）= 全季均值 × wAll + 第 1～3 话均值 × wEarly + 最终话 × wFinale + 最好两话 × wBest + 最差两话 × wWorst。
/// </summary>
public static class ScoreSystem
{
    /// <summary>把因子按层作用到基础分上。</summary>
    public static int Apply(ScoreBalanceDef score, int baseScore, List<ScoreFactor> factors, IReadOnlyList<string> layers)
    {
        long result = Math.Max(0, baseScore);
        foreach (string layer in layers)
        {
            int sum = LayerSum(score, factors, layer);
            result = result * (1000 + sum) / 1000;
        }

        return (int)Math.Min(int.MaxValue, Math.Max(0, result));
    }

    /// <summary>某层因子之和（钳制后，‰）。</summary>
    public static int LayerSum(ScoreBalanceDef score, List<ScoreFactor> factors, string layer)
    {
        long sum = 0;
        foreach (ScoreFactor f in factors)
        {
            if (f.Layer == layer)
            {
                sum += f.Value;
            }
        }

        ScoreLayerDef? def = score.Layers.Find(l => l.Id == layer);
        long min = def?.Min ?? -900;
        long max = def?.Max ?? 1000000;
        return (int)Math.Max(Math.Max(-999, min), Math.Min(max, sum));
    }

    // ---- 单话因子 ----

    /// <summary>单话因子：单话企划、表演、完成度。</summary>
    public static void EpisodeFactors(GameState state, AnimeWork work, Episode episode, EpisodeTypeDef type, List<ScoreFactor> into)
    {
        ScoreBalanceDef score = state.Data.Balance.Score;
        List<Episode> regular = Regular(work);
        int position = regular.FindIndex(e => e.EpisodeId == episode.EpisodeId);

        // 单话企划：位置契合。
        int slot = 0;
        foreach (SlotRuleDef rule in score.SlotRules)
        {
            if (ContentIds.Qualify(rule.EpisodeTypeId) == episode.EpisodeTypeId && AtPosition(rule.Position, position, regular.Count))
            {
                slot += rule.Value;
            }
        }

        Add(into, ScoreFactorIds.SlotFit, ScoreLayers.EpisodePlan, slot);

        // 单话企划：主角色的人设魅力（只有指定了主角色的话：角色回 / 关系回）。
        foreach (int id in episode.CharacterIds)
        {
            Character? c = state.GetCharacter(id);
            ArchetypeDef? archetype = c is null ? null : state.Data.GetArchetype(c.ArchetypeId);
            if (archetype is not null)
            {
                int value = (archetype.Appeal - 1000) * score.FeaturedAppealScale / 1000 / Math.Max(1, episode.CharacterIds.Count);
                Add(into, ScoreFactorIds.FeaturedAppeal, ScoreLayers.EpisodePlan, value, c!.Name);
            }
        }

        // 单话企划：题材擅长的话型（主题材全额，副题材减半）。
        int elementType = 0;
        for (int i = 0; i < work.ElementIds.Count; i++)
        {
            ElementDef? element = state.Data.GetElement(work.ElementIds[i]);
            if (element is not null && element.FavoredEpisodeTypes.Exists(t => ContentIds.Qualify(t) == episode.EpisodeTypeId))
            {
                elementType += i == 0 ? score.ElementTypeBonus : score.ElementTypeBonus / 2;
            }
        }

        Add(into, ScoreFactorIds.ElementType, ScoreLayers.EpisodePlan, elementType);

        // 表演：这一话撑场的角色（主角色；没有指定时 = 主角和主要角色）的声优。
        var actors = new List<CastMember>();
        foreach (CastMember m in work.Cast)
        {
            bool featured = episode.CharacterIds.Count > 0
                ? episode.CharacterIds.Contains(m.CharacterId)
                : m.Role == CastRole.Lead || m.Role == CastRole.Main;
            if (featured)
            {
                actors.Add(m);
            }
        }

        foreach (CastMember m in actors)
        {
            Character? c = state.GetCharacter(m.CharacterId);
            VoiceActorDef? va = m.VoiceActorId is null ? null : state.GetVoiceActor(m.VoiceActorId);
            int acting = va is null ? score.NamelessActing : VoiceSystem.Acting(state, va);
            if (va is not null && c is not null && va.Archetypes.Contains(c.ArchetypeId))
            {
                acting += score.ArchetypeMatchActing;
            }

            int curve = score.PerformanceCurve.Count >= 2 ? Capacity.Interpolate(score.PerformanceCurve, acting) - score.PerformanceCurveOffset : 0;
            long value = (long)curve * type.PerformanceWeight / 1000 / actors.Count;
            Add(into, ScoreFactorIds.Voice, ScoreLayers.Performance, (int)value, va?.Name ?? (c?.Name + "（无名声优）"));
        }

        // 完成度层（v0.31）：强行交片 / 未完成版不再固定扣‰，代价是少攒的分 + 缺工作量折算的崩坏；余裕打磨改为自动精修（直接进工序分）。
        // 崩坏是整话修正：全话崩坏处数 ÷ 判定次数查曲线扣‰（不按维度权重摊，哪一维崩了观众都看得见）。
        // 预估时（未结算）只含已经判出来的崩坏，不含交片时缺工作量折算的部分。
        Add(into, ScoreFactorIds.Breakdown, ScoreLayers.Finish, -QualitySystem.EpisodeBreakdownPenalty(state.Data.Balance, episode));
    }

    /// <summary>
    /// 位置契合预览（v0.27 试玩反馈 F2，界面用，只读）：把 typeId 这张卡放在第 index 个正片位置（0 起，共 count 话）时的 slot-fit ‰。
    /// 规则同 EpisodeFactors。
    /// </summary>
    public static int SlotFitPreview(GameState state, string typeId, int index, int count)
    {
        int slot = 0;
        foreach (SlotRuleDef rule in state.Data.Balance.Score.SlotRules)
        {
            if (ContentIds.Qualify(rule.EpisodeTypeId) == typeId && AtPosition(rule.Position, index, count))
            {
                slot += rule.Value;
            }
        }

        return slot;
    }

    private static bool AtPosition(string position, int index, int count)
    {
        if (index < 0 || count <= 0)
        {
            return false;
        }

        int lateStart = count - Math.Max(1, count / 3);
        return position switch
        {
            "first" => index == 0,
            "early" => index < 3,
            "late" => index >= lateStart,
            "notLate" => index < lateStart,
            "last" => index == count - 1,
            "notLast" => index != count - 1,
            _ => false,
        };
    }

    // ---- 作品 ----

    /// <summary>汇总分（峰终权重）。scored = 有质量的正片（按 EpisodeNo）。</summary>
    public static int Aggregate(ScoreBalanceDef score, List<Episode> scored)
    {
        if (scored.Count == 0)
        {
            return 0;
        }

        long all = Average(scored, 0, scored.Count);
        long early = Average(scored, 0, Math.Min(3, scored.Count));
        long finale = scored[scored.Count - 1].Score;
        var sorted = new List<Episode>(scored);
        sorted.Sort((a, b) => a.Score != b.Score ? a.Score.CompareTo(b.Score) : a.EpisodeNo.CompareTo(b.EpisodeNo));
        int two = Math.Min(2, sorted.Count);
        long worst = Average(sorted, 0, two);
        long best = Average(sorted, sorted.Count - two, sorted.Count);
        long weights = score.WeightAll + score.WeightEarly + score.WeightFinale + score.WeightBest + score.WeightWorst;
        long sum = all * score.WeightAll + early * score.WeightEarly + finale * score.WeightFinale
            + best * score.WeightBest + worst * score.WeightWorst;
        return weights <= 0 ? (int)all : (int)(sum / weights);
    }

    /// <summary>作品因子：作品企划、整体修正。stability = 作画稳定度 0～100，softRules = 命中的软规则。</summary>
    public static void WorkFactors(GameState state, AnimeWork work, List<Episode> scored, int stability, List<string> softRules, List<ScoreFactor> into)
    {
        ScoreBalanceDef score = state.Data.Balance.Score;

        // 作品企划：系列构成。
        foreach (string rule in softRules)
        {
            Add(into, ScoreFactorIds.SoftRule, ScoreLayers.WorkPlan, -score.SoftRulePenalty, rule);
        }

        if (softRules.Count == 0)
        {
            Add(into, ScoreFactorIds.CleanStructure, ScoreLayers.WorkPlan, score.CleanStructureBonus);
        }

        // 作品企划：题材新鲜度（主题材全额，副题材减半；v0.27 读题材风向）与调性冲突。
        var elements = new List<ElementDef>();
        for (int i = 0; i < work.ElementIds.Count; i++)
        {
            ElementDef? element = state.Data.GetElement(work.ElementIds[i]);
            if (element is not null)
            {
                elements.Add(element);
            }
        }

        Add(into, ScoreFactorIds.Novelty, ScoreLayers.WorkPlan, CompetitionSystem.Novelty(state, work.ElementIds, score.NoveltyRare, score.NoveltySaturated));

        int clash = 0;
        for (int i = 0; i < elements.Count; i++)
        {
            for (int j = i + 1; j < elements.Count; j++)
            {
                foreach (ToneClashDef t in score.ToneClashes)
                {
                    if ((elements[i].Tones.Contains(t.A) && elements[j].Tones.Contains(t.B))
                        || (elements[i].Tones.Contains(t.B) && elements[j].Tones.Contains(t.A)))
                    {
                        clash += t.Value;
                    }
                }
            }
        }

        Add(into, ScoreFactorIds.ToneClash, ScoreLayers.WorkPlan, clash);

        // v0.36 看点：题材搭配、内核 × 题材、内核搭配（没选内核、搭配表没登记 = 0）。
        SellingPointSystem.PlanFactors(state, work, into);

        // 作品企划：角色阵容（人数、原型重复）。
        if (work.Cast.Count > 0 && (work.Cast.Count < score.CastMin || work.Cast.Count > score.CastMax))
        {
            Add(into, ScoreFactorIds.CastSize, ScoreLayers.WorkPlan, -score.CastSizePenalty);
        }

        var archetypes = new List<string>();
        int duplicates = 0;
        foreach (CastMember m in work.Cast)
        {
            Character? c = state.GetCharacter(m.CharacterId);
            if (c is null)
            {
                continue;
            }

            if (archetypes.Contains(c.ArchetypeId))
            {
                duplicates++;
            }
            else
            {
                archetypes.Add(c.ArchetypeId);
            }
        }

        Add(into, ScoreFactorIds.DuplicateArchetype, ScoreLayers.WorkPlan, -duplicates * score.DuplicateArchetypePenalty);

        // 整体修正：作画稳定度、烂尾（最终话明显低于全季均值）。
        Add(into, ScoreFactorIds.Stability, ScoreLayers.WorkAdjust, -(100 - stability) * score.VolatilityPerPoint);
        if (scored.Count >= 2)
        {
            long mean = Average(scored, 0, scored.Count);
            long finale = scored[scored.Count - 1].Score;
            long dropPermille = mean <= 0 ? 0 : (mean - finale) * 1000 / mean;
            if (dropPermille > score.BadEndingThreshold)
            {
                Add(into, ScoreFactorIds.BadEnding, ScoreLayers.WorkAdjust, -(int)((dropPermille - score.BadEndingThreshold) * score.BadEndingScale / 1000));
            }
        }

        // v0.37：终话的专属卡判败、选了时间循环却没破局（烂尾）。没选机制组技法 = 0。
        Add(into, ScoreFactorIds.MechanismEnding, ScoreLayers.WorkAdjust, MechanismSystem.EvaluationFactor(state, work));
    }

    private static long Average(List<Episode> list, int from, int to)
    {
        long sum = 0;
        for (int i = from; i < to; i++)
        {
            sum += list[i].Score;
        }

        return to > from ? sum / (to - from) : 0;
    }

    private static List<Episode> Regular(AnimeWork work)
    {
        var list = new List<Episode>();
        foreach (Episode e in work.Episodes)
        {
            if (e.EpisodeNo > 0)
            {
                list.Add(e);
            }
        }

        list.Sort((a, b) => a.EpisodeNo.CompareTo(b.EpisodeNo));
        return list;
    }

    /// <summary>值为 0 的因子不记（结算只列有影响的）。</summary>
    private static void Add(List<ScoreFactor> into, string id, string layer, int value, string? arg = null)
    {
        if (value != 0)
        {
            into.Add(new ScoreFactor { Id = id, Layer = layer, Value = value, Arg = arg });
        }
    }
}
