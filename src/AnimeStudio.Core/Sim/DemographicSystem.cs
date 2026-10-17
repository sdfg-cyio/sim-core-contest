using System;
using System.Collections.Generic;
using AnimeStudio.Core.Data;
using AnimeStudio.Core.Model;

namespace AnimeStudio.Core.Sim;

/// <summary>
/// 受众人群、播出时段、关系 / 调性暗中判定（v0.22，全程整数，不抽随机数）。公式见 AudienceBalanceDef。
/// 关系和调性不在任何面板明示：播出中只体现在评论 / 热搜（规则原子 relation / mood），完结后作品库揭晓。
/// HeatSystem 调用：开播时 PremierePoolOf 定首话观众；每话播出后 OnEpisodeAired 更新判定与盘子，返回口碑修正。
/// audience 段未启用时 HeatSystem 退回 heat.baseViewers。
/// </summary>
public static class DemographicSystem
{
    public static bool Enabled(GameState state) => state.Data.Balance.Audience.Enabled && state.Data.Balance.Heat.Enabled;

    public static BroadcastSlotDef? GetSlot(GameData data, string? id)
    {
        AudienceBalanceDef audience = data.Balance.Audience;
        string wanted = string.IsNullOrEmpty(id) ? audience.DefaultSlot : id!;
        return audience.Slots.Find(s => s.Id == wanted);
    }

    public static BroadcastSlotDef? SlotOf(GameState state, AnimeWork work) => GetSlot(state.Data, work.SlotId);

    /// <summary>立项校验：时段存在、门槛达标（工作室有过评价 ≥ minEvaluation 的作品）。</summary>
    public static string? SlotError(GameState state, string? slotId)
    {
        if (!state.Data.Balance.Audience.Enabled || string.IsNullOrEmpty(slotId))
        {
            return null;
        }

        BroadcastSlotDef? slot = GetSlot(state.Data, slotId);
        if (slot is null)
        {
            return $"播出时段不存在：{slotId}";
        }

        if (slot.MinEvaluation > 0 && BestEvaluation(state) < slot.MinEvaluation)
        {
            return $"{slot.Name}需要工作室有过评价 {slot.MinEvaluation} 以上的作品（电视台不把好时段给新公司）。";
        }

        return null;
    }

    public static int BestEvaluation(GameState state)
    {
        int best = 0;
        foreach (AnimeWork w in state.Works)
        {
            if (w.Evaluated)
            {
                best = Math.Max(best, w.Evaluation);
            }
        }

        return best;
    }

    /// <summary>作品播出那一年（没定档按本周）。</summary>
    public static int AirYear(GameState state, AnimeWork work)
    {
        int week = work.AirStartWeekIndex > 0 ? work.AirStartWeekIndex : state.WeekIndex;
        return GameClock.GetDate(week, state.StartYear).Year;
    }

    /// <summary>某人群在某年的人数。</summary>
    public static long Population(AudienceGroupDef group, int year) =>
        group.Population.Count >= 2 ? Capacity.Interpolate(group.Population, year) : group.Population.Count == 1 ? group.Population[0].Y : 0;

    /// <summary>
    /// 作品对某人群的基础吸引度‰（只看题材）= max(主题材, 各副题材 × subElementWeight‰)。
    /// 副题材是「拓宽到别的人群」，不在同一人群里叠加（JK × 恐龙对宅男的吸引 = JK 本身，对儿童 = 恐龙打折）。
    /// </summary>
    public static int BaseAppeal(GameState state, AnimeWork work, string groupId) => BaseAppeal(state.Data, work.ElementIds, groupId);

    public static int BaseAppeal(GameData data, IReadOnlyList<string> elementIds, string groupId)
    {
        AudienceBalanceDef audience = data.Balance.Audience;
        int best = 0;
        for (int i = 0; i < elementIds.Count; i++)
        {
            ElementDef? element = data.GetElement(elementIds[i]);
            int v = element is not null && element.Audience.TryGetValue(groupId, out int a) ? a : 0;
            best = Math.Max(best, i == 0 ? v : v * audience.SubElementWeight / 1000);
        }

        return Math.Min(1000, best);
    }

    /// <summary>
    /// 一个人群的盘子（人）。revealed = 计入已显形的关系 / 调性（v0.23：以及破圈）。
    /// v0.23：× 知名度乘数（宣传）；宣传定位在判定前按定位算（观众先信宣传）。不宣传时与 v0.22 相同。
    /// </summary>
    public static long GroupPool(GameState state, AnimeWork work, AudienceGroupDef group, int year, bool revealed, bool withBreakout = true)
    {
        BroadcastSlotDef? slot = SlotOf(state, work);
        if (slot is null)
        {
            return 0;
        }

        int coverage = slot.Coverage.TryGetValue(group.Id, out int c) ? c : 0;
        int appeal = BaseAppeal(state, work, group.Id);
        if (revealed && withBreakout)
        {
            (coverage, appeal) = PromotionSystem.Breakout(state, work, group.Id, coverage, appeal);
        }

        long pool = Population(group, year) * coverage / 1000 * appeal / 1000;
        int modifier = ClaimActive(work) ? ClaimModifier(state, work, group) : revealed ? Modifier(state, work, group) : 0;
        pool = pool * (1000 + modifier) / 1000;
        pool = pool * PromotionSystem.AwarenessMultiplier(state, work, group.Id) / 1000;
        pool = pool * (1000 + FashionSystem.PoolBonus(state, work)) / 1000; // v0.27.3：风口上本来不看这类题材的人也来看
        return Math.Max(0, pool);
    }

    /// <summary>「会感兴趣的人」：盘子不乘知名度、不计显形（黑马的权重用）。</summary>
    public static long InterestPool(GameState state, AnimeWork work, AudienceGroupDef group, int year)
    {
        BroadcastSlotDef? slot = SlotOf(state, work);
        int coverage = slot is not null && slot.Coverage.TryGetValue(group.Id, out int c) ? c : 0;
        return Population(group, year) * coverage / 1000 * BaseAppeal(state, work, group.Id) / 1000;
    }

    /// <summary>宣传定位还在起作用：有定位、还没判定（v0.23）。</summary>
    public static bool ClaimActive(AnimeWork work)
    {
        PromotionPlan? plan = work.Promotion;
        return plan is not null && plan.Judgement.Length == 0 && (plan.ClaimRelation.Length > 0 || plan.ClaimMood.Length > 0);
    }

    /// <summary>按宣传定位算的修正‰：关系标签的偏好 + 调性标签按 claimMoodShare 的偏离 × 敏感度。</summary>
    public static int ClaimModifier(GameState state, AnimeWork work, AudienceGroupDef group)
    {
        AudienceBalanceDef audience = state.Data.Balance.Audience;
        PromotionPlan plan = work.Promotion!;
        long value = 0;
        if (plan.ClaimRelation.Length > 0 && group.Relation.TryGetValue(plan.ClaimRelation, out int pref))
        {
            value += pref;
        }

        if (plan.ClaimMood.Length > 0 && group.Mood.TryGetValue(plan.ClaimMood, out int sensitivity))
        {
            int baseShare = BaseMood(state, work)[plan.ClaimMood];
            int claimed = Math.Max(baseShare, state.Data.Balance.Promotion.ClaimMoodShare);
            value += (long)(claimed - baseShare) * sensitivity / 1000;
        }

        return (int)Math.Max(-audience.ModifierMax, Math.Min(audience.ModifierMax, value));
    }

    /// <summary>还没立项时估算盘子（企划页、挑原作用）：这组题材放在这个时段、这一年，未显形。</summary>
    public static long EstimatePool(GameData data, IReadOnlyList<string> elementIds, string? slotId, int year)
    {
        BroadcastSlotDef? slot = GetSlot(data, slotId);
        if (slot is null)
        {
            return 0;
        }

        long total = 0;
        foreach (AudienceGroupDef group in data.Balance.Audience.Groups)
        {
            if (slot.Coverage.TryGetValue(group.Id, out int coverage))
            {
                total += Population(group, year) * coverage / 1000 * BaseAppeal(data, elementIds, group.Id) / 1000;
            }
        }

        return total;
    }

    public static long PoolOf(GameState state, AnimeWork work, bool revealed, bool withBreakout = true)
    {
        int year = AirYear(state, work);
        long total = 0;
        foreach (AudienceGroupDef group in state.Data.Balance.Audience.Groups)
        {
            total += GroupPool(state, work, group, year, revealed, withBreakout);
        }

        return total;
    }

    /// <summary>开播时的盘子（关系 / 调性还没显形）；开播后读存下来的值。</summary>
    public static long PremierePoolOf(GameState state, AnimeWork work) =>
        work.PremierePool > 0 ? work.PremierePool : PoolOf(state, work, revealed: false);

    /// <summary>期待‰ 折算观众的参照人数：启用受众时 = 开播盘子，否则 heat.baseViewers。</summary>
    public static long ReferenceViewers(GameState state, AnimeWork work)
    {
        if (Enabled(state))
        {
            return Math.Max(1, PremierePoolOf(state, work));
        }

        return state.Data.Balance.Heat.BaseViewers;
    }

    /// <summary>软上限参照：启用受众时 = 当前盘子（关系 / 调性显形后会变），否则 heat.baseViewers。</summary>
    public static long CapReference(GameState state, AnimeWork work)
    {
        if (Enabled(state))
        {
            return Math.Max(1, work.Pool > 0 ? work.Pool : PremierePoolOf(state, work));
        }

        return state.Data.Balance.Heat.BaseViewers;
    }

    /// <summary>当前盘子的平均付费意愿‰（未启用 = 1000）。</summary>
    public static int SpendPermille(GameState state, AnimeWork work) => SpendPermille(state, work, merch: false);

    /// <summary>
    /// merch = true（v0.27.5）：按周边付费意愿 merchSpend 算（孩子买玩具、宅群买手办，大众不买；没写 = spend）。
    /// </summary>
    public static int SpendPermille(GameState state, AnimeWork work, bool merch)
    {
        if (!Enabled(state))
        {
            return 1000;
        }

        int year = AirYear(state, work);
        bool revealed = work.Pool > 0;
        long people = 0;
        long weighted = 0;
        // v0.23：破圈来的路人不摊薄付费意愿（他们自己掏得少，但会带动原有人群一起买），按未破圈的构成算。
        foreach (AudienceGroupDef group in state.Data.Balance.Audience.Groups)
        {
            long pool = GroupPool(state, work, group, year, revealed, withBreakout: false);
            people += pool;
            weighted += pool * (merch && group.MerchSpend > 0 ? group.MerchSpend : group.Spend);
        }

        // IP 粉丝（前作粉丝、原作读者）是额外来的人，付费意愿按 fanSpend 算（认这个 IP 的人更舍得买）。
        long fans = IpFanPeople(state, work);
        people += fans;
        weighted += fans * state.Data.Balance.Audience.FanSpend;
        return people > 0 ? (int)(weighted / people) : 1000;
    }

    /// <summary>IP 粉丝带来的人数 = ip-fans 期待因子‰ × 参照人数（开播后读记下的因子）。</summary>
    public static long IpFanPeople(GameState state, AnimeWork work)
    {
        int factor = 0;
        if (work.Hype > 0)
        {
            ScoreFactor? f = work.HypeFactors.Find(x => x.Id == ScoreFactorIds.IpFans);
            factor = f?.Value ?? 0;
        }
        else
        {
            factor = IpSystem.HypeFactor(state, work);
        }

        return Math.Max(0, (long)factor * ReferenceViewers(state, work) / 1000);
    }

    public static int LicenseMultiplier(GameState state, AnimeWork work) =>
        Enabled(state) ? SlotOf(state, work)?.LicenseMultiplier ?? 1000 : 1000;

    public static int StreamingMultiplier(GameState state, AnimeWork work) =>
        Enabled(state) ? SlotOf(state, work)?.StreamingMultiplier ?? 1000 : 1000;

    /// <summary>
    /// 一话播出后（HeatSystem 记下本话观众之后调用）：更新调性突变、打码、关系、调性、盘子；
    /// 下一话的口碑修正加进 factors（wom-mood-shift / wom-censor / wom-fit）。
    /// </summary>
    public static void OnEpisodeAired(GameState state, AnimeWork work, Episode episode, List<ScoreFactor> factors)
    {
        if (!Enabled(state))
        {
            return;
        }

        AudienceBalanceDef audience = state.Data.Balance.Audience;
        EpisodeTypeDef? type = state.Data.GetEpisodeType(episode.EpisodeTypeId);
        if (episode.EpisodeNo > 0 && type is not null)
        {
            // 突变：本话往题材里本来很少的方向猛推（治愈番突然来一记重转折）。第 1 话不算（那是立调子），
            // 同一个方向只算第一次（之后观众就有心理准备了）。做得好是话题，做砸了是「乱改风格」，中间没人在意。
            string pushed = Strongest(type.MoodPush, out int push);
            if (AiredRegular(work) > 1 && push >= audience.MoodShiftPush && pushed.Length > 0
                && BaseMood(state, work)[pushed] < audience.MoodShiftMinorShare && !ShiftedBefore(state, work, episode, pushed))
            {
                episode.MoodShift = true;
                work.MoodShifts++;
                if (episode.OverallQuality >= audience.MoodShiftGoodQuality)
                {
                    HeatSystem.AddWom(factors, ScoreFactorIds.WomMoodShift, audience.MoodShiftBuzz);
                }
                else if (episode.OverallQuality < audience.MoodShiftBadQuality)
                {
                    HeatSystem.AddWom(factors, ScoreFactorIds.WomMoodShift, -audience.MoodShiftBuzz);
                }
            }

            // 尺度：超过时段上限就打码，观众不满。
            BroadcastSlotDef? slot = SlotOf(state, work);
            if (slot is not null && type.Intensity > slot.IntensityLimit)
            {
                episode.Censored = true;
                HeatSystem.AddWom(factors, ScoreFactorIds.WomCensor, -audience.CensorWomPenalty);
            }
        }

        work.Relation = RelationOf(state, work);
        work.Mood = MoodOf(state, work);
        work.Pool = PoolOf(state, work, revealed: true);
        FashionSystem.OnRelationRevealed(state, work, factors); // v0.27.2：显形成潮流片类型，口碑一次

        // fit：内容显形后吸引来的人比开播时多（对上了喜欢它的人）→ 口碑 +，少 → −。
        long premiere = Math.Max(1, PremierePoolOf(state, work));
        long fit = (work.Pool - premiere) * 1000 / premiere * audience.FitWomPerMille / 1000;
        HeatSystem.AddWom(factors, ScoreFactorIds.WomFit, (int)Math.Max(-audience.FitWomMax, Math.Min(audience.FitWomMax, fit)));
    }

    // ---- 调性 ----

    /// <summary>
    /// 调性向量（四维，未归一）：题材底色 × moodBaseWeight × 已播正片数 ÷ 1000 + 已播各话推力之和。
    /// 底色 = 主题材 × 2 + 各副题材，按和归一到 1000。
    /// </summary>
    public static Dictionary<string, long> MoodVector(GameState state, AnimeWork work)
    {
        AudienceBalanceDef audience = state.Data.Balance.Audience;
        Dictionary<string, int> baseMood = BaseMood(state, work);
        int aired = AiredRegular(work);
        var vector = new Dictionary<string, long>();
        foreach (string id in MoodIds.All)
        {
            vector[id] = (long)baseMood[id] * audience.MoodBaseWeight * Math.Max(1, aired) / 1000;
        }

        foreach (Episode e in work.Episodes)
        {
            if (e.EpisodeNo <= 0 || e.DeliveryStatus != DeliveryStatus.Aired)
            {
                continue;
            }

            EpisodeTypeDef? type = state.Data.GetEpisodeType(e.EpisodeTypeId);
            if (type is null)
            {
                continue;
            }

            foreach (string id in MoodIds.All)
            {
                vector[id] += type.MoodPush.TryGetValue(id, out int p) ? p : 0;
            }
        }

        return vector;
    }

    /// <summary>题材底色（四维，和为 1000；题材都没写调性时四维平均）。</summary>
    public static Dictionary<string, int> BaseMood(GameState state, AnimeWork work)
    {
        var raw = new Dictionary<string, long>();
        foreach (string id in MoodIds.All)
        {
            raw[id] = 0;
        }

        for (int i = 0; i < work.ElementIds.Count; i++)
        {
            ElementDef? element = state.Data.GetElement(work.ElementIds[i]);
            if (element is null)
            {
                continue;
            }

            foreach (string id in MoodIds.All)
            {
                raw[id] += (element.Mood.TryGetValue(id, out int v) ? v : 0) * (i == 0 ? 2 : 1);
            }
        }

        return Normalize(raw);
    }

    /// <summary>当前最强的调性。</summary>
    public static string MoodOf(GameState state, AnimeWork work)
    {
        Dictionary<string, long> vector = MoodVector(state, work);
        string best = MoodIds.All[0];
        foreach (string id in MoodIds.All)
        {
            if (vector[id] > vector[best])
            {
                best = id;
            }
        }

        return best;
    }

    // ---- 关系 ----

    /// <summary>角色性别（由定位推出；吉祥物 / 反派 / 未指定 = 不计）。</summary>
    public static int Gender(Character? c) => c?.Position switch
    {
        CharacterPosition.MaleLead or CharacterPosition.MaleSupport => 1,
        CharacterPosition.FemaleLead or CharacterPosition.FemaleSupport => 2,
        _ => 0,
    };

    /// <summary>按演员表与已播关系回判定（规则见 AudienceBalanceDef）。没有已播关系回 = 群像。</summary>
    public static string RelationOf(GameState state, AnimeWork work)
    {
        AudienceBalanceDef audience = state.Data.Balance.Audience;
        var pairs = new List<(int A, int B, int Count)>();
        foreach (Episode e in work.Episodes)
        {
            if (e.EpisodeNo <= 0 || e.DeliveryStatus != DeliveryStatus.Aired || e.CharacterIds.Count != 2)
            {
                continue;
            }

            EpisodeTypeDef? type = state.Data.GetEpisodeType(e.EpisodeTypeId);
            if (type is null || type.RequiredCharacters != 2)
            {
                continue;
            }

            int a = Math.Min(e.CharacterIds[0], e.CharacterIds[1]);
            int b = Math.Max(e.CharacterIds[0], e.CharacterIds[1]);
            int index = pairs.FindIndex(p => p.A == a && p.B == b);
            if (index < 0)
            {
                pairs.Add((a, b, 1));
            }
            else
            {
                pairs[index] = (a, b, pairs[index].Count + 1);
            }
        }

        if (pairs.Count == 0)
        {
            return RelationIds.Ensemble;
        }

        // 后宫 / 逆后宫：主角一人，异性主要角色多，主角和其中好几个人都有关系回。
        CastMember? lead = work.Cast.Find(m => m.Role == CastRole.Lead);
        int leadGender = lead is null ? 0 : Gender(state.GetCharacter(lead.CharacterId));
        if (lead is not null && leadGender != 0)
        {
            int other = 3 - leadGender;
            int partners = 0;
            foreach (CastMember m in work.Cast)
            {
                if (m.CharacterId != lead.CharacterId && m.Role != CastRole.Support && Gender(state.GetCharacter(m.CharacterId)) == other)
                {
                    partners++;
                }
            }

            int paired = 0;
            foreach ((int a, int b, _) in pairs)
            {
                int partner = a == lead.CharacterId ? b : b == lead.CharacterId ? a : 0;
                if (partner > 0 && Gender(state.GetCharacter(partner)) == other)
                {
                    paired++;
                }
            }

            if (partners >= audience.HaremMinPartners && paired >= audience.HaremMinPaired)
            {
                return leadGender == 1 ? RelationIds.Harem : RelationIds.ReverseHarem;
            }
        }

        int total = 0;
        int ff = 0;
        int mm = 0;
        foreach ((int a, int b, int count) in pairs)
        {
            int ga = Gender(state.GetCharacter(a));
            int gb = Gender(state.GetCharacter(b));
            total += count;
            ff += ga == 2 && gb == 2 ? count : 0;
            mm += ga == 1 && gb == 1 ? count : 0;
        }

        if (ff * 1000 >= total * audience.SameSexShare)
        {
            return RelationIds.Yuri;
        }

        if (mm * 1000 >= total * audience.SameSexShare)
        {
            return RelationIds.Bl;
        }

        // 恋爱：最多的一对是男女，而且明显比第二对多。
        pairs.Sort((x, y) => y.Count != x.Count ? y.Count.CompareTo(x.Count) : x.A != y.A ? x.A.CompareTo(y.A) : x.B.CompareTo(y.B));
        (int topA, int topB, int topCount) = pairs[0];
        int second = pairs.Count > 1 ? pairs[1].Count : 0;
        if (Gender(state.GetCharacter(topA)) + Gender(state.GetCharacter(topB)) == 3 && (long)topCount * 1000 >= (long)second * audience.RomanceDominance)
        {
            return RelationIds.Romance;
        }

        return RelationIds.Ensemble;
    }

    /// <summary>某人群的修正‰ = 关系偏好 + Σ 调性偏离底色 × 敏感度，钳制到 ±modifierMax。</summary>
    public static int Modifier(GameState state, AnimeWork work, AudienceGroupDef group)
    {
        AudienceBalanceDef audience = state.Data.Balance.Audience;
        long value = 0;
        string relation = string.IsNullOrEmpty(work.Relation) ? RelationIds.Ensemble : work.Relation;
        if (group.Relation.TryGetValue(relation, out int pref))
        {
            value += pref;
        }

        Dictionary<string, int> share = Normalize(MoodVector(state, work));
        Dictionary<string, int> baseMood = BaseMood(state, work);
        foreach (string id in MoodIds.All)
        {
            if (group.Mood.TryGetValue(id, out int sensitivity))
            {
                value += (long)(share[id] - baseMood[id]) * sensitivity / 1000;
            }
        }

        // v0.27.5 福利：作品福利度偏离常态 × 这群人的福利敏感度（宅男 / 海外喜欢，儿童 / 宅女反感）。
        if (audience.ServiceNorm > 0 && group.Service != 0)
        {
            value += (long)(ServiceLevel(state, work) - audience.ServiceNorm) * group.Service / 1000;
        }

        return (int)Math.Max(-audience.ModifierMax, Math.Min(audience.ModifierMax, value));
    }

    /// <summary>作品福利度‰（v0.27.5）：已播正片的话型福利度平均，打码的话 × censoredServicePermille‰。没播 = 0。</summary>
    public static int ServiceLevel(GameState state, AnimeWork work)
    {
        AudienceBalanceDef audience = state.Data.Balance.Audience;
        long sum = 0;
        int n = 0;
        foreach (Episode e in work.Episodes)
        {
            if (e.EpisodeNo <= 0 || e.DeliveryStatus != DeliveryStatus.Aired)
            {
                continue;
            }

            int service = state.Data.GetEpisodeType(e.EpisodeTypeId)?.Service ?? 0;
            sum += e.Censored ? (long)service * audience.CensoredServicePermille / 1000 : service;
            n++;
        }

        return n == 0 ? 0 : (int)(sum / n);
    }

    /// <summary>当前观众构成的加权质量敏感度‰（v0.27.5；没启用 / 没有观众 = 1000）。</summary>
    public static int QualitySensitivity(GameState state, AnimeWork work)
    {
        AudienceBalanceDef audience = state.Data.Balance.Audience;
        if (!Enabled(state) || !audience.QualitySensitivityEnabled)
        {
            return 1000;
        }

        long people = 0;
        long weighted = 0;
        foreach ((AudienceGroupDef group, long n) in Composition(state, work))
        {
            people += n;
            weighted += n * group.QualitySensitivity;
        }

        int sensitivity = people > 0 ? (int)(weighted / people) : 1000;

        // 冲着福利来的人不太挑剧情：福利度每 1000‰ 让敏感度 × (1 − serviceTolerance‰)。
        if (audience.ServiceTolerance > 0)
        {
            long cut = (long)Math.Min(1000, ServiceLevel(state, work)) * audience.ServiceTolerance / 1000;
            sensitivity = (int)(sensitivity * (1000 - cut) / 1000);
        }

        return sensitivity;
    }

    /// <summary>各人群当前人数（界面「观众构成」用；revealed 规则同 SpendPermille）。</summary>
    public static List<(AudienceGroupDef Group, long People)> Composition(GameState state, AnimeWork work)
    {
        var list = new List<(AudienceGroupDef, long)>();
        if (!Enabled(state))
        {
            return list;
        }

        int year = AirYear(state, work);
        bool revealed = work.Pool > 0;
        foreach (AudienceGroupDef group in state.Data.Balance.Audience.Groups)
        {
            list.Add((group, GroupPool(state, work, group, year, revealed)));
        }

        return list;
    }

    public static string RelationName(string id) => id switch
    {
        RelationIds.Harem => "后宫",
        RelationIds.ReverseHarem => "逆后宫",
        RelationIds.Yuri => "百合",
        RelationIds.Bl => "BL",
        RelationIds.Romance => "恋爱",
        RelationIds.Ensemble => "群像",
        _ => id,
    };

    public static string MoodName(string id) => id switch
    {
        MoodIds.Healing => "治愈",
        MoodIds.Comedy => "搞笑",
        MoodIds.Passion => "热血",
        MoodIds.Heavy => "沉重",
        _ => id,
    };

    private static int AiredRegular(AnimeWork work)
    {
        int n = 0;
        foreach (Episode e in work.Episodes)
        {
            n += e.EpisodeNo > 0 && e.DeliveryStatus == DeliveryStatus.Aired ? 1 : 0;
        }

        return n;
    }

    /// <summary>这部作品之前是否已经往 mood 方向突变过。</summary>
    private static bool ShiftedBefore(GameState state, AnimeWork work, Episode current, string mood)
    {
        foreach (Episode e in work.Episodes)
        {
            if (e != current && e.MoodShift && state.Data.GetEpisodeType(e.EpisodeTypeId) is EpisodeTypeDef t && Strongest(t.MoodPush, out _) == mood)
            {
                return true;
            }
        }

        return false;
    }

    private static string Strongest(Dictionary<string, int> push, out int value)
    {
        string best = string.Empty;
        value = 0;
        foreach (string id in MoodIds.All)
        {
            if (push.TryGetValue(id, out int v) && v > value)
            {
                best = id;
                value = v;
            }
        }

        return best;
    }

    private static Dictionary<string, int> Normalize(Dictionary<string, long> raw)
    {
        long sum = 0;
        foreach (string id in MoodIds.All)
        {
            sum += Math.Max(0, raw[id]);
        }

        var result = new Dictionary<string, int>();
        foreach (string id in MoodIds.All)
        {
            result[id] = sum > 0 ? (int)(Math.Max(0, raw[id]) * 1000 / sum) : 1000 / MoodIds.All.Count;
        }

        return result;
    }
}
