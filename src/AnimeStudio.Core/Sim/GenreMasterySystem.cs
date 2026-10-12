using System;
using System.Collections.Generic;
using AnimeStudio.Core.Data;
using AnimeStudio.Core.Model;

namespace AnimeStudio.Core.Sim;

/// <summary>
/// 题材熟练度（v0.27.2，全程整数，不抽随机数）。规则见 GenreMasteryDef：
///   档位 = 0（没做过）；做过（有条目 / 有这个题材的作品 / 开局擅长）= 1；点数 ≥ thresholds[0] = 2；≥ thresholds[1] = 3。不掉档。
///   每周（流水线之前）：每部还有话在制作中的作品，主题材 +mainPointsPerWeek、副题材 +subPointsPerWeek。
///   效果：做这部作品时自家员工有效技能 + 加成、个人波动 × 倍率（QualitySystem.ComputeScore）。外包不吃。
/// </summary>
public static class GenreMasterySystem
{
    public const int MaxTier = 3;

    public static bool Enabled(GameState state) => state.Data.Balance.GenreMastery.Enabled;

    /// <summary>点数 → 档位（已知做过：至少 1 档）。</summary>
    public static int TierOf(GenreMasteryDef def, int points)
    {
        int tier = 1;
        for (int i = 0; i < def.Thresholds.Count && tier < MaxTier; i++)
        {
            if (points >= def.Thresholds[i])
            {
                tier = i + 2;
            }
        }

        return tier;
    }

    /// <summary>玩家在这个题材的档位（0～3）。</summary>
    public static int Tier(GameState state, string elementId)
    {
        if (!Enabled(state) || string.IsNullOrEmpty(elementId))
        {
            return 0;
        }

        GenreMastery? entry = Find(state.GenreMastery, elementId);
        if (entry is not null)
        {
            return TierOf(state.Data.Balance.GenreMastery, entry.Points);
        }

        if (state.SpecialtyGenre == elementId)
        {
            return 1;
        }

        foreach (AnimeWork w in state.Works)
        {
            if (w.ElementIds.Contains(elementId))
            {
                return 1; // 立项即 1 档（点数从下一周开始攒）
            }
        }

        return 0;
    }

    /// <summary>对手在这个题材的档位（0～3）：有条目 = 至少 1 档。</summary>
    public static int Tier(GameState state, RivalStudio studio, string elementId)
    {
        if (!Enabled(state))
        {
            return 0;
        }

        GenreMastery? entry = Find(studio.Mastery, elementId);
        return entry is null ? 0 : TierOf(state.Data.Balance.GenreMastery, entry.Points);
    }

    /// <summary>升到下一档还差多少点（已满档 = 0）。界面用。</summary>
    public static int PointsToNext(GameState state, string elementId)
    {
        GenreMasteryDef def = state.Data.Balance.GenreMastery;
        int tier = Tier(state, elementId);
        if (tier <= 0 || tier >= MaxTier || tier - 1 >= def.Thresholds.Count)
        {
            return 0;
        }

        int points = Find(state.GenreMastery, elementId)?.Points ?? 0;
        return Math.Max(0, def.Thresholds[tier - 1] - points);
    }

    /// <summary>一组题材（主 + 副）的有效技能加成：主题材全额 + 副题材 × subEffectPermille‰。</summary>
    public static int SkillBonus(GameState state, IReadOnlyList<string> elementIds, Func<string, int> tierOf)
    {
        GenreMasteryDef def = state.Data.Balance.GenreMastery;
        if (!def.Enabled)
        {
            return 0;
        }

        long bonus = 0;
        for (int i = 0; i < elementIds.Count; i++)
        {
            int tier = tierOf(elementIds[i]);
            if (tier <= 0)
            {
                continue;
            }

            int value = def.SkillBonus[Math.Min(tier, def.SkillBonus.Count) - 1];
            bonus += i == 0 ? value * 1000L : (long)value * def.SubEffectPermille;
        }

        return (int)(bonus / 1000);
    }

    /// <summary>一组题材的个人波动倍率‰：主题材的倍率，副题材把剩下的差距按 subEffectPermille‰ 再收一点。</summary>
    public static int NoisePermille(GameState state, IReadOnlyList<string> elementIds, Func<string, int> tierOf)
    {
        GenreMasteryDef def = state.Data.Balance.GenreMastery;
        if (!def.Enabled)
        {
            return 1000;
        }

        long noise = 1000;
        for (int i = 0; i < elementIds.Count; i++)
        {
            int tier = tierOf(elementIds[i]);
            if (tier <= 0)
            {
                continue;
            }

            int value = def.NoisePermille[Math.Min(tier, def.NoisePermille.Count) - 1];
            int effect = i == 0 ? 1000 : def.SubEffectPermille;
            // 每个题材收窄 (1000 − 倍率) × 效果‰ 的比例（乘法叠加：主 70%、副再收 15% 的一半……）。
            noise = noise * (1000 - (1000 - value) * effect / 1000) / 1000;
        }

        return (int)Math.Max(1, noise);
    }

    /// <summary>玩家作品的技能加成（ComputeScore 用）。</summary>
    public static int SkillBonus(GameState state, AnimeWork work) =>
        Enabled(state) ? SkillBonus(state, work.ElementIds, id => Tier(state, id)) : 0;

    public static int NoisePermille(GameState state, AnimeWork work) =>
        Enabled(state) ? NoisePermille(state, work.ElementIds, id => Tier(state, id)) : 1000;

    /// <summary>每周：还有话在制作中的作品给它的题材攒点（流水线之前调用）。</summary>
    public static void RunWeek(GameState state)
    {
        if (!Enabled(state))
        {
            return;
        }

        GenreMasteryDef def = state.Data.Balance.GenreMastery;
        if (state.SpecialtyGenre.Length > 0)
        {
            Ensure(state.GenreMastery, state.SpecialtyGenre);
        }

        foreach (AnimeWork work in state.Works)
        {
            if (!work.Episodes.Exists(e => e.DeliveryStatus == DeliveryStatus.InProduction))
            {
                continue;
            }

            for (int i = 0; i < work.ElementIds.Count; i++)
            {
                Ensure(state.GenreMastery, work.ElementIds[i]).Points += i == 0 ? def.MainPointsPerWeek : def.SubPointsPerWeek;
            }
        }
    }

    /// <summary>开局选擅长题材（直接 1 档）。只能在还没有任何作品、也没选过的时候选。</summary>
    public static string? SetSpecialty(GameState state, string elementId)
    {
        string id = ContentIds.Qualify(elementId);
        if (state.Data.GetElement(id) is null)
        {
            return $"没有这个题材：{elementId}";
        }

        if (state.SpecialtyGenre.Length > 0 || state.Works.Count > 0)
        {
            return "擅长题材只能在开局时选一次。";
        }

        state.SpecialtyGenre = id;
        Ensure(state.GenreMastery, id);
        return null;
    }

    /// <summary>找条目；没有就按题材 ID 有序插入一条（点数 0 = 1 档）。</summary>
    public static GenreMastery Ensure(List<GenreMastery> list, string elementId)
    {
        int index = 0;
        while (index < list.Count && string.CompareOrdinal(list[index].ElementId, elementId) < 0)
        {
            index++;
        }

        if (index < list.Count && list[index].ElementId == elementId)
        {
            return list[index];
        }

        var entry = new GenreMastery { ElementId = elementId };
        list.Insert(index, entry);
        return entry;
    }

    public static GenreMastery? Find(List<GenreMastery> list, string elementId)
    {
        foreach (GenreMastery m in list)
        {
            if (m.ElementId == elementId)
            {
                return m;
            }
        }

        return null;
    }

    /// <summary>档位的星号（0 档 = 空）。</summary>
    public static string Stars(int tier) => tier <= 0 ? string.Empty : new string('★', Math.Min(MaxTier, tier));
}
