using System;
using System.Collections.Generic;
using AnimeStudio.Core.Common;
using AnimeStudio.Core.Data;
using AnimeStudio.Core.Model;

namespace AnimeStudio.Core.Sim;

/// <summary>
/// 声优池（v0.29，balance.voice.pool；targetSize = 0 不启用，同 v0.28）。
///
/// 每年 refreshMonth 月第 1 周（第一次运行时从 talent.eraAnchorYear 一年年补到开局年，所以 2020 开局的名册是「演变到 2020」的样子）：
///   1. 年轻声优（&lt; voice.growthAge 岁）演技自然 +yearlyGrowth；
///   2. 名气向 fameByActing(演技) 靠拢 driftPermille‰：被捧红的会慢慢回落（一直有戏、演技好的才留在高位），演技好的新人慢慢出头；
///   3. 引退：≥ hardRetireAge 一定退；≥ retireAge 每年 retirePermille‰；≥ fadeAge 且名气 &lt; fadeFame 每年 fadePermille‰（转幕后）。
///      本社有未完结作品正在用的不退（合同演完）；
///   4. 出道：补到 targetSize（每年 debutMin～debutMax 人），偶尔有话题新人。
/// 用本地 Rng（WorldSeed × 年），不消耗三路随机流。只改 VoiceActorState / DebutVoiceActors，不碰别的系统。
/// </summary>
public static class VoicePoolSystem
{
    public static bool Enabled(GameState state) => state.Data.Balance.Voice.Pool.TargetSize > 0 && state.Data.VoiceActors.Count > 0;

    public static bool IsRetired(GameState state, VoiceActorDef def) => (VoiceSystem.GetState(state, def.Id, create: false)?.RetiredYear ?? 0) > 0;

    /// <summary>还在接戏的声优（名册、谈判、bot 挑人用）。</summary>
    public static List<VoiceActorDef> Active(GameState state)
    {
        var list = new List<VoiceActorDef>();
        foreach (VoiceActorDef def in state.AllVoiceActors())
        {
            if (!IsRetired(state, def))
            {
                list.Add(def);
            }
        }

        return list;
    }

    /// <summary>开局 / 读旧档：从基准年补到今年（之前没跑过时）。</summary>
    public static void EnsureInitialized(GameState state)
    {
        if (!Enabled(state) || state.VoicePoolYear > 0)
        {
            return;
        }

        int year = EraSystem.Year(state);
        int from = Math.Min(year, state.Data.Balance.Talent.EraAnchorYear > 0 ? state.Data.Balance.Talent.EraAnchorYear : year);
        for (int y = from + 1; y <= year; y++)
        {
            Step(state, y);
        }

        state.VoicePoolYear = year;
    }

    public static void RunWeek(GameState state)
    {
        if (!Enabled(state))
        {
            return;
        }

        if (state.VoicePoolYear == 0)
        {
            EnsureInitialized(state);
            return;
        }

        GameDate date = GameClock.GetDate(state.WeekIndex, state.StartYear);
        if (date.Year > state.VoicePoolYear && date.Month == state.Data.Balance.Voice.Pool.RefreshMonth && date.WeekOfMonth == 1)
        {
            Step(state, date.Year);
            state.VoicePoolYear = date.Year;
        }
    }

    private static void Step(GameState state, int year)
    {
        VoiceBalanceDef v = state.Data.Balance.Voice;
        VoicePoolDef pool = v.Pool;
        var rng = new Rng(state.WorldSeed ^ ((ulong)(uint)year * 0xA24BAED4963EE407UL), 7717);

        int active = 0;
        foreach (VoiceActorDef def in new List<VoiceActorDef>(state.AllVoiceActors()))
        {
            VoiceActorState s = VoiceSystem.GetState(state, def.Id, create: true)!;
            if (s.RetiredYear > 0)
            {
                continue;
            }

            int age = year - def.BirthYear;
            if (age < v.GrowthAge && s.Acting < v.GrowthCap)
            {
                s.Acting = Math.Min(v.GrowthCap, s.Acting + pool.YearlyGrowth);
            }

            if (pool.FameByActing.Count >= 2)
            {
                int target = Capacity.Interpolate(pool.FameByActing, s.Acting);
                s.Fame = Math.Max(0, Math.Min(1000, s.Fame + (int)((long)(target - s.Fame) * pool.DriftPermille / 1000)));
            }

            bool retire = age >= pool.HardRetireAge
                || (age >= pool.RetireAge && rng.ChancePermille(pool.RetirePermille))
                || (age >= pool.FadeAge && s.Fame < pool.FadeFame && rng.ChancePermille(pool.FadePermille));
            if (retire && !InUse(state, def))
            {
                s.RetiredYear = year;
                continue;
            }

            active++;
        }

        // 补到 targetSize；池子不缺人时每年也出 debutMin 个新面孔，但最多涨到 targetSize + debutMax（没人退的年份不会越滚越大）。
        int gap = pool.TargetSize - active;
        int debuts = gap > 0 ? Math.Min(pool.DebutMax, Math.Max(pool.DebutMin, gap))
            : active < pool.TargetSize + pool.DebutMax ? Math.Min(pool.DebutMin, pool.TargetSize + pool.DebutMax - active) : 0;

        for (int i = 0; i < debuts; i++)
        {
            Debut(state, rng, year, i + 1);
        }
    }

    private static bool InUse(GameState state, VoiceActorDef def) =>
        state.Works.Exists(w => !w.Evaluated && w.Cast.Exists(m => m.VoiceActorId == def.Id));

    private static void Debut(GameState state, Rng rng, int year, int index)
    {
        VoicePoolDef pool = state.Data.Balance.Voice.Pool;
        bool buzz = rng.ChancePermille(pool.BuzzDebutPermille);
        int acting = Math.Min(100, rng.Next(pool.DebutActingMin, pool.DebutActingMax + 1) + (buzz ? pool.BuzzActing : 0));
        int fame = Math.Min(1000, rng.Next(pool.DebutFameMin, pool.DebutFameMax + 1) + (buzz ? pool.BuzzFame : 0));

        // v0.38：擅长性格 1～3 个（第 2、3 个各一半概率，抽重了就少一个）、性别男女各半。
        List<string> personalities = state.Data.CharacterTagsOf(CharacterTagKinds.Personality).ConvertAll(t => t.Id);
        var picks = new List<string>();
        if (personalities.Count > 0)
        {
            picks.Add(rng.Pick(personalities));
            for (int extra = 0; extra < 2 && rng.ChancePermille(500); extra++)
            {
                string next = rng.Pick(personalities);
                if (!picks.Contains(next))
                {
                    picks.Add(next);
                }
            }
        }

        Gender gender = rng.Next(2) == 0 ? Gender.Female : Gender.Male;

        var def = new VoiceActorDef
        {
            Id = ContentIds.Qualify($"debut-{year}-{index}"),
            Name = Name(state, rng),
            Agency = Agency(state, rng),
            BirthYear = year - rng.Next(pool.DebutAgeMin, pool.DebutAgeMax + 1),
            Acting = acting,
            Fame = fame,
            Slots = 4,
            Gender = gender,
        };
        def.Personalities.AddRange(picks);
        state.DebutVoiceActors.Add(def);
        state.VoiceActors.Add(new VoiceActorState { VoiceActorId = def.Id, Fame = fame, Acting = acting });
    }

    private static string Name(GameState state, Rng rng)
    {
        VoicePoolDef pool = state.Data.Balance.Voice.Pool;
        List<string> family = pool.FamilyNames.Count > 0 ? pool.FamilyNames : state.Data.Balance.Talent.FamilyNames;
        List<string> given = pool.GivenNames.Count > 0 ? pool.GivenNames : state.Data.Balance.Talent.GivenNames;
        if (family.Count == 0 || given.Count == 0)
        {
            return "新人声优";
        }

        // 重名时换一个（最多试几次，名册里看得出是两个人就行）。
        string name = rng.Pick(family) + " " + rng.Pick(given);
        for (int i = 0; i < 4 && Exists(state, name); i++)
        {
            name = rng.Pick(family) + " " + rng.Pick(given);
        }

        return name;
    }

    private static bool Exists(GameState state, string name)
    {
        foreach (VoiceActorDef def in state.AllVoiceActors())
        {
            if (def.Name == name)
            {
                return true;
            }
        }

        return false;
    }

    private static string Agency(GameState state, Rng rng)
    {
        List<string> agencies = state.Data.Balance.Voice.Pool.Agencies;
        if (agencies.Count > 0)
        {
            return rng.Pick(agencies);
        }

        var seen = new List<string>();
        foreach (VoiceActorDef def in state.Data.VoiceActors)
        {
            if (def.Agency.Length > 0 && !seen.Contains(def.Agency))
            {
                seen.Add(def.Agency);
            }
        }

        return seen.Count > 0 ? rng.Pick(seen) : string.Empty;
    }
}
