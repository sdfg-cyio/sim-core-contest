using System;
using System.Collections.Generic;
using AnimeStudio.Core.Data;
using AnimeStudio.Core.Model;

namespace AnimeStudio.Core.Sim;

/// <summary>声优名册里的一行（界面 / 控制台用，v0.16）。只读，不推进任何随机流。</summary>
public sealed class VoiceActorView
{
    public string Id { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public string Agency { get; set; } = string.Empty;

    public int Age { get; set; }

    /// <summary>演技显示区间：看得清时 Min = Max。</summary>
    public int ActingMin { get; set; }

    public int ActingMax { get; set; }

    public int Stars { get; set; }

    public int Fame { get; set; }

    public int Ask { get; set; }

    public int Slots { get; set; }

    /// <summary>该季已被占用的档期（别家 + 本社）。</summary>
    public int Booked { get; set; }

    public int Relation { get; set; }

    public int CooldownUntilWeek { get; set; }

    /// <summary>擅长性格（v0.38）。</summary>
    public List<string> Personalities { get; } = new();

    public Gender Gender { get; set; }
}

/// <summary>谈判同意概率的一项（面板上逐项显示来源）。</summary>
public readonly struct ChanceFactor
{
    public ChanceFactor(string label, int value)
    {
        Label = label;
        Value = value;
    }

    public string Label { get; }

    public int Value { get; }
}

/// <summary>
/// 声优系统（v0.16，设计「捧红他，然后请不起他」）。
///
/// 谈判（NegotiateVoiceCommand）：同意概率‰ = 500 + 报价曲线 + 合作关系 + 本季档期 + 角色定位 + 名气差距 + 音响部选角加成，钳制 0～1000；
///   抽 EventRng 一次。成功 → 签约锁价；失败 → 冷却 cooldownWeeks 周，压价被拒合作关系 −1，差一点时事务所还价（当周有效）。
///   档期满了直接拒绝（不抽随机数）。只能在作品开播前给还没有声优的角色选角。
/// 别家占用的档期：由 WorldSeed × 声优 × 季派生（不消耗随机数），名气越高越容易被占满。
/// 效果：
///   开播那周（作品第一话正片播出）：有声优的演员关注度 += 声优名气 × firstAirBuzz‰；角色上一部由别的声优配 → 粉丝反弹；
///   每话播出：人气增量 × 演技曲线‰；声优擅长的性格里有角色的性格时设定魅力 × personalityMatch‰；角色关注度增量的 fameShare‰ 转为声优名气；
///   配音质量：本话主角色（没有则主角）声优的平均演技，代替外包默认质量；
///   片酬：每播一话正片，按签约价付全体有声优的演员。
/// 完结：合作关系 +1、履历 +1、年轻声优演技成长；角色记住这次的声优（续作换人时反弹）。
/// 作品里没有任何声优时，以上全部不发生——与 v0.15 结果相同。
/// </summary>
public static class VoiceSystem
{
    /// <summary>一季 12 周（与外单旺季一致）。</summary>
    public const int SeasonWeeks = 12;

    public static int Season(int week) => Math.Max(0, week - 1) / SeasonWeeks;

    /// <summary>作品属于哪一季：开播周所在的季（未定档用当前周）。</summary>
    public static int SeasonOf(GameState state, AnimeWork work) =>
        Season(work.AirStartWeekIndex > 0 ? work.AirStartWeekIndex : state.WeekIndex);

    /// <summary>v0.25：作品占几季档期 = ⌈正片话数 ÷ 12⌉（12 话及以下 = 1，24 话 = 2）。</summary>
    public static int SeasonSpan(AnimeWork work)
    {
        int regular = 0;
        foreach (Episode e in work.Episodes)
        {
            regular += e.EpisodeNo > 0 ? 1 : 0;
        }

        return Math.Max(1, (regular + SeasonWeeks - 1) / SeasonWeeks);
    }

    /// <summary>作品是否占着这一季的档期（开播季起 SeasonSpan 季）。</summary>
    public static bool Occupies(GameState state, AnimeWork work, int season)
    {
        int start = SeasonOf(state, work);
        return season >= start && season < start + SeasonSpan(work);
    }

    /// <summary>这部作品占的各季里，这名声优最满的那一季已接几部。</summary>
    private static int BookedFor(GameState state, VoiceActorDef def, AnimeWork work)
    {
        int start = SeasonOf(state, work);
        int most = 0;
        for (int i = 0; i < SeasonSpan(work); i++)
        {
            most = Math.Max(most, Booked(state, def, start + i));
        }

        return most;
    }

    // ---- 状态与查询（不推进随机流）----

    /// <summary>取声优状态；不存在且 create 时按初始值建立。</summary>
    public static VoiceActorState? GetState(GameState state, string voiceActorId, bool create)
    {
        VoiceActorDef? def = state.GetVoiceActor(voiceActorId);
        if (def is null)
        {
            return null;
        }

        VoiceActorState? s = state.VoiceActors.Find(v => v.VoiceActorId == def.Id);
        if (s is null && create)
        {
            s = new VoiceActorState { VoiceActorId = def.Id, Fame = def.Fame, Acting = def.Acting };
            state.VoiceActors.Add(s);
        }

        return s;
    }

    public static int Fame(GameState state, VoiceActorDef def) => GetState(state, def.Id, create: false)?.Fame ?? def.Fame;

    public static int Acting(GameState state, VoiceActorDef def) => GetState(state, def.Id, create: false)?.Acting ?? def.Acting;

    public static int Relation(GameState state, VoiceActorDef def) => GetState(state, def.Id, create: false)?.Relation ?? 0;

    public static int Age(GameState state, VoiceActorDef def) => GameClock.GetDate(state.WeekIndex, state.StartYear).Year - def.BirthYear;

    /// <summary>要价（万 / 话）= askCurve(名气) × 年代成本（v0.29），至少 1。</summary>
    public static int Ask(GameState state, VoiceActorDef def)
    {
        List<CurvePoint> curve = state.Data.Balance.Voice.AskCurve;
        int ask = curve.Count >= 2 ? Capacity.Interpolate(curve, Fame(state, def)) : 1;
        return (int)Math.Max(1, EraSystem.Cost(state, ask));
    }

    /// <summary>别家在这一季占用的档期：由 WorldSeed 派生，名气越高越容易满。</summary>
    public static int RivalBookings(GameState state, VoiceActorDef def, int season)
    {
        ulong x = state.WorldSeed ^ Fnv(def.Id) ^ ((ulong)(uint)season * 0x9E3779B97F4A7C15UL);
        x = (x ^ (x >> 30)) * 0xBF58476D1CE4E5B9UL;
        x = (x ^ (x >> 27)) * 0x94D049BB133111EBUL;
        x ^= x >> 31;
        int roll = (int)(x % 1000);
        int fame = Fame(state, def);
        VoicePoolDef pool = state.Data.Balance.Voice.Pool;
        int busy = fame >= pool.TopFame ? pool.TopBusyBonus : 0; // v0.29：一线常忙
        int booked = (int)((long)def.Slots * (roll + fame + busy) / 1600);
        // v0.29：一线别家最多占到只剩 1 档（请得到，但难按标准价请到）；其余档照旧可能整季满。
        int cap = busy > 0 ? def.Slots - 1 : def.Slots;
        return Math.Max(0, Math.Min(cap, booked));
    }

    /// <summary>本社在这一季用了这名声优几次（未完结、同季开播的作品）。</summary>
    public static int OwnBookings(GameState state, VoiceActorDef def, int season)
    {
        int count = 0;
        foreach (AnimeWork work in state.Works)
        {
            if (!work.Evaluated && Occupies(state, work, season) && work.Cast.Exists(m => m.VoiceActorId == def.Id))
            {
                count++;
            }
        }

        return count;
    }

    /// <summary>v0.29：一线（名气 ≥ voice.pool.topFame，且启用了一线常忙）。</summary>
    public static bool IsTop(GameState state, VoiceActorDef def) =>
        state.Data.Balance.Voice.Pool.TopBusyBonus > 0 && Fame(state, def) >= state.Data.Balance.Voice.Pool.TopFame;

    public static int Booked(GameState state, VoiceActorDef def, int season) =>
        Math.Min(def.Slots, RivalBookings(state, def, season) + OwnBookings(state, def, season));

    /// <summary>演技能否看清：名气 ≥ hiddenFame、合作过、或者本社有音响部成员。</summary>
    public static bool ActingRevealed(GameState state, VoiceActorDef def)
    {
        if (Fame(state, def) >= state.Data.Balance.Voice.HiddenFame || Relation(state, def) != 0 || (GetState(state, def.Id, false)?.Roles ?? 0) > 0)
        {
            return true;
        }

        foreach (Team team in state.Teams)
        {
            if (team.IsDepartment && state.Data.GetDepartment(team.DepartmentTypeId!)?.SkillDimension == Dimensions.Sound
                && state.CountMembers(team.Id) > 0)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>声优星级：按演技（看不清时按显示区间的中值），门槛见 balance.voice.starThresholds。</summary>
    public static int Stars(GameState state, VoiceActorDef def) => StarRatings.FromThresholds(state.Data.Balance.Voice.StarThresholds, Acting(state, def));

    /// <summary>声优名册（按名气降序、Id 升序），season 为要看档期的季。</summary>
    public static List<VoiceActorView> Roster(GameState state, int season)
    {
        var views = new List<VoiceActorView>();
        int range = state.Data.Balance.Voice.HiddenRange;
        foreach (VoiceActorDef def in VoicePoolSystem.Active(state)) // v0.29：引退的不进名册
        {
            int acting = Acting(state, def);
            bool revealed = ActingRevealed(state, def);
            var view = new VoiceActorView
            {
                Id = def.Id,
                Name = def.Name,
                Agency = def.Agency,
                Age = Age(state, def),
                ActingMin = revealed ? acting : Math.Max(0, acting - range),
                ActingMax = revealed ? acting : Math.Min(100, acting + range),
                Stars = Stars(state, def),
                Fame = Fame(state, def),
                Ask = Ask(state, def),
                Slots = def.Slots,
                Booked = Booked(state, def, season),
                Relation = Relation(state, def),
                CooldownUntilWeek = GetState(state, def.Id, false)?.CooldownUntilWeek ?? 0,
            };
            view.Personalities.AddRange(def.Personalities);
            view.Gender = def.Gender;
            views.Add(view);
        }

        views.Sort((a, b) => a.Fame != b.Fame ? b.Fame.CompareTo(a.Fame) : string.CompareOrdinal(a.Id, b.Id));
        return views;
    }

    // ---- 谈判 ----

    /// <summary>谈判前置校验（不抽随机数）。通过返回 null。</summary>
    public static string? Validate(GameState state, int workId, int characterId, string voiceActorId, int offerFee, bool counter = false)
    {
        AnimeWork? work = state.Works.Find(w => w.Id == workId);
        VoiceActorDef? def = state.GetVoiceActor(voiceActorId);
        if (work is null || def is null)
        {
            return work is null ? $"作品不存在：{workId}" : $"声优不存在：{voiceActorId}";
        }

        CastMember? member = work.Cast.Find(m => m.CharacterId == characterId);
        if (member is null)
        {
            return $"角色 {characterId} 不是《{work.Title}》的演员。";
        }

        if (work.Evaluated || work.Episodes.Exists(e => e.DeliveryStatus == DeliveryStatus.Aired))
        {
            return "已经开播，不能再选角。";
        }

        if (member.VoiceActorId is not null)
        {
            return "这名角色已经签了声优。";
        }

        if (work.Cast.Exists(m => m.VoiceActorId == def.Id))
        {
            return $"{def.Name} 已经在本作配另一名角色。";
        }

        if (offerFee < 1)
        {
            return "报价必须为正。";
        }

        VoiceActorState? s = GetState(state, def.Id, create: false);
        if (s is not null && s.RetiredYear > 0)
        {
            return $"{def.Name} 已经引退了。";
        }

        if (!counter && s is not null && s.CooldownUntilWeek > state.WeekIndex)
        {
            return $"{def.Name} 第 {s.CooldownUntilWeek} 周前不再谈（上次谈判失败）。";
        }

        return BookedFor(state, def, work) >= def.Slots
            ? (SeasonSpan(work) > 1 ? $"{def.Name} 这两季里有一季档期已经排满。" : $"{def.Name} 这一季的档期已经排满。")
            : null;
    }

    /// <summary>同意概率‰ 与逐项来源（面板显示，不抽随机数）。</summary>
    public static (int Chance, List<ChanceFactor> Factors) Chance(GameState state, int workId, int characterId, string voiceActorId, int offerFee)
    {
        VoiceBalanceDef v = state.Data.Balance.Voice;
        AnimeWork work = state.Works.Find(w => w.Id == workId)!;
        VoiceActorDef def = state.GetVoiceActor(voiceActorId)!;
        CastMember member = work.Cast.Find(m => m.CharacterId == characterId)!;
        var factors = new List<ChanceFactor> { new("基础", v.BaseChance) };

        int ask = Ask(state, def);
        int priceRatio = (int)((long)offerFee * 1000 / ask);
        factors.Add(new($"报价 {priceRatio / 10}%", v.PriceCurve.Count >= 2 ? Capacity.Interpolate(v.PriceCurve, priceRatio) - 500 : 0));

        int relation = Relation(state, def);
        int relationBonus = Math.Max(-v.MaxCollaborationBonus, Math.Min(v.MaxCollaborationBonus, relation * v.PerCollaboration));
        if (Age(state, def) >= v.VeteranAge)
        {
            relationBonus = relationBonus * v.VeteranRelationMultiplier / 1000; // 资深声优更看重交情
        }

        if (relationBonus != 0)
        {
            factors.Add(new($"合作关系 {relation}", relationBonus));
        }

        int booked = BookedFor(state, def, work);
        factors.Add(new($"本季已接 {booked} 部", booked == 0 ? v.IdleBonus : booked == 1 ? v.OneBookingBonus : -v.BusyPenalty));

        if (member.Role == CastRole.Lead)
        {
            factors.Add(new("主角", v.LeadBonus));
        }
        else if (CastRoles.Weight(member.Role) == CastWeight.Support)
        {
            factors.Add(new(CastRoles.Name(member.Role), -v.SupportPenalty));
        }

        if (Fame(state, def) >= v.FameGapFame && !state.Works.Exists(w => w.Evaluated && w.Evaluation >= v.FameGapEvaluation))
        {
            factors.Add(new("工作室还没有代表作", -v.FameGapPenalty));
        }

        if (IsTop(state, def) && v.Pool.TopNegotiationPenalty > 0)
        {
            // v0.29：标准价大多谈不下来，要加价；v0.39 音响部「声优选角」有效期内免掉这一条（每谈一次用掉一次）。
            factors.Add(WaivesTopPenalty(state, work)
                ? new ChanceFactor("一线档期紧（音响部选角免了）", 0)
                : new ChanceFactor("一线档期紧", -v.Pool.TopNegotiationPenalty));
        }

        int total = 0;
        foreach (ChanceFactor f in factors)
        {
            total += f.Value;
        }

        return (Math.Max(0, Math.Min(1000, total)), factors);
    }

    /// <summary>v0.39 声优选角：还有免除次数、在有效期内。</summary>
    public static bool WaivesTopPenalty(GameState state, AnimeWork work) =>
        work.CastingWaivers > 0 && state.WeekIndex <= work.CastingWaiverUntil;

    /// <summary>谈判（不合法抛 ArgumentException）。返回是否谈成。</summary>
    public static bool Negotiate(GameState state, int workId, int characterId, string voiceActorId, int offerFee)
    {
        string? error = Validate(state, workId, characterId, voiceActorId, offerFee);
        if (error is not null)
        {
            throw new ArgumentException(error);
        }

        VoiceBalanceDef v = state.Data.Balance.Voice;
        VoiceActorDef def = state.GetVoiceActor(voiceActorId)!;
        AnimeWork work = state.Works.Find(w => w.Id == workId)!;
        (int chance, List<ChanceFactor> _) = Chance(state, workId, characterId, voiceActorId, offerFee);
        if (IsTop(state, def) && v.Pool.TopNegotiationPenalty > 0 && WaivesTopPenalty(state, work))
        {
            work.CastingWaivers--; // v0.39 声优选角：谈一次（成不成）用掉一次
        }

        int roll = state.EventRng.Next(1000);
        VoiceActorState s = GetState(state, def.Id, create: true)!;
        if (roll < chance)
        {
            Sign(state, work, characterId, def, offerFee);
            state.PendingEvents.Add(new VoiceNegotiationEvent(state.WeekIndex, def.Id, def.Name, characterId, true, chance, offerFee, 0));
            return true;
        }

        s.CooldownUntilWeek = state.WeekIndex + v.CooldownWeeks;
        int ask = Ask(state, def);
        if ((long)offerFee * 1000 < (long)ask * v.LowballPermille)
        {
            s.Relation--; // 压价被拒：得罪了
        }

        int counterFee = 0;
        int margin = IsTop(state, def) && v.Pool.TopCounterMargin > 0 ? v.Pool.TopCounterMargin : v.CounterMargin;
        if (roll < chance + margin)
        {
            counterFee = Math.Max(ask, (int)((long)offerFee * v.CounterRaise / 1000));
            s.CounterFee = counterFee;
            s.CounterWeek = state.WeekIndex;
            s.CounterWorkId = workId;
            s.CounterCharacterId = characterId;
        }

        state.PendingEvents.Add(new VoiceNegotiationEvent(state.WeekIndex, def.Id, def.Name, characterId, false, chance, offerFee, counterFee));
        return false;
    }

    /// <summary>接受事务所的还价（只在还价当周有效，不受冷却限制）。</summary>
    public static void AcceptCounter(GameState state, string voiceActorId)
    {
        VoiceActorDef def = state.GetVoiceActor(voiceActorId) ?? throw new ArgumentException($"声优不存在：{voiceActorId}");
        VoiceActorState? s = GetState(state, def.Id, create: false);
        if (s is null || s.CounterFee <= 0 || s.CounterWeek != state.WeekIndex)
        {
            throw new ArgumentException($"{def.Name} 没有有效的还价（还价只在当周有效）。");
        }

        string? error = Validate(state, s.CounterWorkId, s.CounterCharacterId, def.Id, s.CounterFee, counter: true);
        if (error is not null)
        {
            throw new ArgumentException(error);
        }

        AnimeWork work = state.Works.Find(w => w.Id == s.CounterWorkId)!;
        int fee = s.CounterFee;
        s.CounterFee = 0;
        Sign(state, work, s.CounterCharacterId, def, fee);
        state.PendingEvents.Add(new VoiceNegotiationEvent(state.WeekIndex, def.Id, def.Name, s.CounterCharacterId, true, 1000, fee, 0));
    }

    private static void Sign(GameState state, AnimeWork work, int characterId, VoiceActorDef def, int fee)
    {
        CastMember member = work.Cast.Find(m => m.CharacterId == characterId)!;
        member.VoiceActorId = def.Id;
        member.ContractFee = fee;
        GetState(state, def.Id, create: true);
    }

    // ---- 播出与完结 ----

    /// <summary>每话正片播出、算人气之前：开播热度与换声优反弹（每部作品一次）。</summary>
    public static void OnEpisodeAired(GameState state, AnimeWork work, Episode episode)
    {
        if (work.VoiceBuzzApplied || episode.EpisodeNo <= 0 || !HasAnyVoice(state, work))
        {
            return;
        }

        work.VoiceBuzzApplied = true;
        VoiceBalanceDef v = state.Data.Balance.Voice;
        foreach (CastMember member in work.Cast)
        {
            Character? character = state.GetCharacter(member.CharacterId);
            if (character is null)
            {
                continue;
            }

            VoiceActorDef? def = member.VoiceActorId is null ? null : state.GetVoiceActor(member.VoiceActorId);
            if (def is not null)
            {
                character.Attention += (int)((long)Fame(state, def) * v.FirstAirBuzz / 1000);
            }

            if (character.LastVoiceActorId is not null && character.LastVoiceActorId != member.VoiceActorId)
            {
                int affectionLoss = (int)((long)character.Affection * v.RecastAffection / 1000);
                int attentionLoss = (int)((long)character.Attention * v.RecastAttention / 1000);
                character.Affection -= affectionLoss;
                character.Attention -= attentionLoss;
                state.PendingEvents.Add(new VoiceRecastEvent(
                    state.WeekIndex, work.Title, character.Id, character.Name, character.LastVoiceActorId, member.VoiceActorId, affectionLoss + attentionLoss));
                ChronicleSystem.Record(state, ChronicleTypes.VoiceRecast, work, character.Id); // v0.44 大事记
            }
        }
    }

    /// <summary>人气增量倍率‰：演技曲线 × 原型匹配（没有声优为 1000）。</summary>
    public static int PopularityModifier(GameState state, CastMember member, Character character)
    {
        VoiceActorDef? def = member.VoiceActorId is null ? null : state.GetVoiceActor(member.VoiceActorId);
        if (def is null)
        {
            return 1000;
        }

        VoiceBalanceDef v = state.Data.Balance.Voice;
        int acting = v.ActingCurve.Count >= 2 ? Capacity.Interpolate(v.ActingCurve, Acting(state, def)) : 1000;
        int match = def.Personalities.Contains(character.Design.PersonalityId) ? v.PersonalityMatch : 1000;
        return (int)((long)acting * match / 1000);
    }

    /// <summary>角色本话的关注度增量转一部分为声优名气。</summary>
    public static void AddFame(GameState state, CastMember member, int gain)
    {
        if (member.VoiceActorId is null || gain <= 0)
        {
            return;
        }

        VoiceActorState? s = GetState(state, member.VoiceActorId, create: true);
        if (s is not null)
        {
            s.Fame = Math.Min(1000, s.Fame + (int)((long)gain * state.Data.Balance.Voice.FameShare / 1000));
        }
    }

    /// <summary>配音质量：本话主角色（没有则主角）声优的平均演技；都没有声优返回 null（走外包默认质量）。</summary>
    public static int? DubbingQuality(GameState state, AnimeWork work, Episode episode)
    {
        var ids = new List<int>(episode.CharacterIds);
        if (ids.Count == 0)
        {
            CastMember? lead = work.Cast.Find(m => m.Role == CastRole.Lead);
            if (lead is not null)
            {
                ids.Add(lead.CharacterId);
            }
        }

        long sum = 0;
        int count = 0;
        foreach (int id in ids)
        {
            CastMember? member = work.Cast.Find(m => m.CharacterId == id);
            VoiceActorDef? def = member?.VoiceActorId is null ? null : state.GetVoiceActor(member.VoiceActorId);
            if (def is not null)
            {
                sum += Acting(state, def);
                count++;
            }
        }

        return count == 0 ? null : (int)(sum / count);
    }

    /// <summary>本话片酬：全体有声优的演员签约价之和。</summary>
    public static int EpisodeFees(AnimeWork work)
    {
        int total = 0;
        foreach (CastMember member in work.Cast)
        {
            total += member.VoiceActorId is null ? 0 : member.ContractFee;
        }

        return total;
    }

    /// <summary>完结：合作关系 +1、履历 +1、年轻声优演技成长；角色记住这次的声优。</summary>
    public static void OnWorkEvaluated(GameState state, AnimeWork work)
    {
        VoiceBalanceDef v = state.Data.Balance.Voice;
        foreach (CastMember member in work.Cast)
        {
            Character? character = state.GetCharacter(member.CharacterId);
            if (member.VoiceActorId is null)
            {
                continue;
            }

            VoiceActorDef? def = state.GetVoiceActor(member.VoiceActorId);
            VoiceActorState? s = GetState(state, member.VoiceActorId, create: true);
            if (def is null || s is null)
            {
                continue;
            }

            s.Relation++;
            s.Roles++;
            if (Age(state, def) < v.GrowthAge && s.Acting < v.GrowthCap)
            {
                s.Acting = Math.Min(v.GrowthCap, s.Acting + v.GrowthPerRole);
            }

            if (character is not null)
            {
                character.LastVoiceActorId = def.Id;
            }
        }
    }

    public static bool HasAnyVoice(GameState state, AnimeWork work) =>
        work.Cast.Exists(m => m.VoiceActorId is not null) || work.Cast.Exists(m => state.GetCharacter(m.CharacterId)?.LastVoiceActorId is not null);

    /// <summary>FNV-1a 64（不用 string.GetHashCode：每次进程启动随机化）。</summary>
    private static ulong Fnv(string text)
    {
        ulong hash = 14695981039346656037UL;
        foreach (char c in text)
        {
            hash ^= c;
            hash *= 1099511628211UL;
        }

        return hash;
    }
}

/// <summary>
/// 星级（v0.16，设计：显示型星级）。星级由数值换算，只是给门槛起的名字；机制读数值本身。
/// 门槛升序：值 ≥ 第 i 项 → (i + 2) 星；低于第一项为 1 星。
/// </summary>
public static class StarRatings
{
    public static int FromThresholds(IReadOnlyList<int> thresholds, int value)
    {
        int stars = 1;
        foreach (int t in thresholds)
        {
            if (value >= t)
            {
                stars++;
            }
        }

        return stars;
    }

    public static int Character(BalanceDef balance, Model.Character character) =>
        FromThresholds(balance.CharacterStarThresholds, character.Popularity);
}
