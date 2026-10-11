using System;
using AnimeStudio.Core.Data;
using AnimeStudio.Core.Model;

namespace AnimeStudio.Core.Sim;

/// <summary>
/// 特殊房间（v0.27，rooms.json）：建造（一次性付 buildCost × 年代成本）→ 每周维护费（和房租一起扣）→ 长期效果。每种只能建一间。
/// 效果由读的人查：EconomySystem（纯外包工序的每话外包费倍率）、QualitySystem（声音维度加成）。
/// </summary>
public static class RoomSystem
{
    public static bool Has(GameState state, string roomId) => state.Rooms.Contains(ContentIds.Qualify(roomId));

    /// <summary>建造校验：存在、没建过、钱够。返回 null = 可以建。</summary>
    public static string? Validate(GameState state, string roomId)
    {
        RoomDef? def = state.Data.GetRoom(roomId);
        if (def is null)
        {
            return $"没有这种房间：{roomId}";
        }

        if (Has(state, def.Id))
        {
            return $"{def.Name}已经建好了。";
        }

        long cost = EraSystem.Cost(state, def.BuildCost);
        return state.Funds < cost ? $"建{def.Name}要 {cost} 万，资金不够。" : null;
    }

    public static void Build(GameState state, string roomId)
    {
        string? error = Validate(state, roomId);
        if (error is not null)
        {
            throw new ArgumentException(error);
        }

        RoomDef def = state.Data.GetRoom(roomId)!;
        state.Funds -= EraSystem.Cost(state, def.BuildCost);
        state.Rooms.Add(def.Id);
    }

    /// <summary>本周所有已建房间的维护费（年代成本）。</summary>
    public static long WeeklyUpkeep(GameState state)
    {
        long total = 0;
        foreach (string id in state.Rooms)
        {
            RoomDef? def = state.Data.GetRoom(id);
            if (def is not null)
            {
                total += def.WeeklyUpkeep;
            }
        }

        return EraSystem.Cost(state, total);
    }

    /// <summary>纯外包工序的每话外包费倍率‰（多间房间相乘；没有 = 1000）。</summary>
    public static int OutsourceCostPermille(GameState state, string processId)
    {
        long permille = 1000;
        foreach (string id in state.Rooms)
        {
            RoomDef? def = state.Data.GetRoom(id);
            if (def is not null && def.OutsourceCostPermille.TryGetValue(processId, out int p))
            {
                permille = permille * p / 1000;
            }
        }

        return (int)permille;
    }

    /// <summary>声音维度加成（已建房间之和）。</summary>
    public static int SoundSkillBonus(GameState state)
    {
        int bonus = 0;
        foreach (string id in state.Rooms)
        {
            bonus += state.Data.GetRoom(id)?.SoundSkillBonus ?? 0;
        }

        return bonus;
    }
}
