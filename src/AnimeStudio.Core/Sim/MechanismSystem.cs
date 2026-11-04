using System;
using System.Collections.Generic;
using AnimeStudio.Core.Common;
using AnimeStudio.Core.Data;
using AnimeStudio.Core.Model;

namespace AnimeStudio.Core.Sim;

/// <summary>
/// 机制组技法（v0.37，设计 `看点设计.md` 第四节，数据 episode_types.json 的专属卡 + balance.mechanism）。
///
/// 专属卡（9 个技法、10 张卡）：
///   嵌入类（反转回 → 第 3 话，意识流终话 / OP 回收终话 → 最终话）：选了技法立项时自动放上，不能换走；
///   摆放类（循环回、破局回、揭穿回、回收回、重复回、致敬回、第四面墙回）：选了技法才出现在下拉里，摆放限制见 CardPlacements。
///   判定（播出时一次）：判定值 = 本话比值 − judgeBase + 噪声 + 每条前后条件 ±conditionPermille；碰到失败触发直接大败。
///   中段的卡动口碑（后面几话的观众）；终话的卡和「循环没破局」不动口碑，动完结时的核心粉丝率（BD / 周边）、配信长尾和作品整体修正。
///   循环回不判定：第 1～3 张口碑一张比一张少，第 loopFatigueFrom 张起变成重复疲劳。
/// 全作 4 个：一人原画（原画按指定者技能折算、疲劳大增，累倒 / 被解雇 → 画风断层）、赞助商植入（立项给钱、每话口碑扣）、
///   抄袭描摹（作画省工 + 修正，每播一话判被发现）、ED 舞蹈（作画加量也进基准：只花时间不加分，每话口碑小加）。
/// 作品隐形标签 AnimeWork.Tags（WorkTags）只用来触发评论 / 事件（规则原子 workTag）。
/// 离职、炎上没有成熟机制：「累倒休假 / 被解雇」当断层、抄袭被发现一次性结算都是临时替代（未定事务盘点.md）。
/// 噪声按话 id 哈希、不抽随机数；只有抄袭的发现判定抽 EventRng（选了才抽）。
/// </summary>
public static class MechanismSystem
{
    public const string SoloKeyAnimator = "core:solo-key-animator";
    public const string TimeLoop = "core:time-loop";
    public const string SponsorPlacement = "core:sponsor-placement";
    public const string TracePlagiarism = "core:trace-plagiarism";
    public const string EdDance = "core:ed-dance";

    /// <summary>一人原画只管原画（职种 key-animator），动画（中割）不受影响。</summary>
    public const string KeyAnimatorJob = "key-animator";

    public static MechanismBalanceDef Balance(GameState state) => state.Data.Balance.Mechanism;

    /// <summary>作品选了这个技法。</summary>
    public static bool Has(AnimeWork work, string techniqueId) => work.TechniqueIds.Contains(ContentIds.Qualify(techniqueId));

    // ---- 摆卡 ----

    /// <summary>
    /// 立项时的话型卡序列：选了嵌入类技法，把它的卡放到第 3 话 / 最终话（覆盖玩家放的卡；话数不够或位置已被另一张嵌入卡占了就不放，由 PlacementError 报）。
    /// </summary>
    public static string[] ResolveEpisodeTypes(GameData data, IReadOnlyList<string> episodeTypeIds, IReadOnlyList<string> techniqueIds)
    {
        var result = new string[episodeTypeIds.Count];
        for (int i = 0; i < result.Length; i++)
        {
            result[i] = ContentIds.Qualify(episodeTypeIds[i]);
        }

        foreach (EpisodeTypeDef t in data.EpisodeTypes)
        {
            if (!t.IsExclusive || !CardPlacements.IsEmbedded(t.Placement) || !Contains(techniqueIds, t.Technique))
            {
                continue;
            }

            int index = t.Placement == CardPlacements.Third ? 2 : result.Length - 1;
            EpisodeTypeDef? current = index >= 0 && index < result.Length ? data.GetEpisodeType(result[index]) : null;
            if (index >= 0 && index < result.Length && !(current is not null && current.IsExclusive && CardPlacements.IsEmbedded(current.Placement)))
            {
                result[index] = t.Id;
            }
        }

        return result;
    }

    /// <summary>
    /// 一整季的专属卡摆放合不合法（立项、换卡都用）。types = 正片的话型卡（按话号），techniqueIds = 作品的技法。通过返回 null。
    /// </summary>
    public static string? PlacementError(GameData data, IReadOnlyList<string> types, IReadOnlyList<string> techniqueIds)
    {
        int n = types.Count;
        for (int i = 0; i < n; i++)
        {
            EpisodeTypeDef? t = data.GetEpisodeType(types[i]);
            if (t is null || !t.IsExclusive)
            {
                continue;
            }

            string owner = data.GetSellingPoint(t.Technique)?.Name ?? t.Technique;
            if (!Contains(techniqueIds, t.Technique))
            {
                return $"「{t.Name}」是技法「{owner}」的专属卡，要先选这个技法。";
            }

            switch (t.Placement)
            {
                case CardPlacements.Third when i != 2:
                    return $"「{t.Name}」固定在第 3 话。";
                case CardPlacements.Last when i != n - 1:
                    return $"「{t.Name}」固定在最终话。";
                case CardPlacements.AfterLoop when IndexOf(data, types, EpisodeTypeIds.Loop, 0, i) < 0:
                    return $"第 {i + 1} 话「{t.Name}」前面要有循环回。";
                case CardPlacements.SecondHalf when i < SecondHalfStart(n):
                    return $"第 {i + 1} 话「{t.Name}」只能放后半（第 {SecondHalfStart(n) + 1} 话起）。";
                case CardPlacements.Run when !(i > 0 && Same(types[i - 1], t.Id)) && !(i + 1 < n && Same(types[i + 1], t.Id)):
                    return $"第 {i + 1} 话「{t.Name}」要 2 张以上连着放。";
            }
        }

        // 嵌入类：选了技法就必须在固定位置上。
        foreach (EpisodeTypeDef t in data.EpisodeTypes)
        {
            if (!t.IsExclusive || !CardPlacements.IsEmbedded(t.Placement) || !Contains(techniqueIds, t.Technique))
            {
                continue;
            }

            int index = t.Placement == CardPlacements.Third ? 2 : n - 1;
            if (index < 0 || index >= n || !Same(types[index], t.Id))
            {
                string owner = data.GetSellingPoint(t.Technique)?.Name ?? t.Technique;
                return t.Placement == CardPlacements.Third && n < 3
                    ? $"技法「{owner}」要至少 3 话。"
                    : $"技法「{owner}」的「{t.Name}」要放在{(t.Placement == CardPlacements.Third ? "第 3 话" : "最终话")}（位置被别的固定卡占了）。";
            }
        }

        return null;
    }

    /// <summary>后半从第几个正片（0 起）开始：n 话里的后 ⌊n/2⌋ 话。</summary>
    public static int SecondHalfStart(int n) => n - n / 2;

    /// <summary>
    /// 这一话能选哪些卡（界面下拉用）：普通卡（不含总集篇）+ 作品技法的摆放类专属卡；嵌入类不列（自动放、不能换）。
    /// </summary>
    public static List<EpisodeTypeDef> Choices(GameData data, IReadOnlyList<string> techniqueIds)
    {
        var list = new List<EpisodeTypeDef>();
        foreach (EpisodeTypeDef t in data.EpisodeTypes)
        {
            if (t.Id == EpisodeTypeIds.Recap)
            {
                continue;
            }

            if (!t.IsExclusive || (Contains(techniqueIds, t.Technique) && !CardPlacements.IsEmbedded(t.Placement)))
            {
                list.Add(t);
            }
        }

        return list;
    }

    /// <summary>这一话的卡是固定的嵌入卡（界面显示「固定」，不能换）。</summary>
    public static bool IsFixed(GameData data, string typeId)
    {
        EpisodeTypeDef? t = data.GetEpisodeType(typeId);
        return t is not null && t.IsExclusive && CardPlacements.IsEmbedded(t.Placement);
    }

    /// <summary>换卡校验（CardSystem.Validate 调）：嵌入卡不能换走；换完整季的摆放要合法。通过返回 null。</summary>
    public static string? SwapError(GameState state, AnimeWork work, Episode episode, string newTypeId)
    {
        GameData data = state.Data;
        if (IsFixed(data, episode.EpisodeTypeId) && !Same(episode.EpisodeTypeId, newTypeId))
        {
            return $"「{data.GetEpisodeType(episode.EpisodeTypeId)!.Name}」是技法固定的话，不能换。";
        }

        List<Episode> regular = Regular(work);
        if (work.TechniqueIds.Count == 0 && data.GetEpisodeType(newTypeId)?.IsExclusive != true)
        {
            return null;
        }

        var types = new List<string>(regular.Count);
        foreach (Episode e in regular)
        {
            types.Add(e.EpisodeId == episode.EpisodeId ? ContentIds.Qualify(newTypeId) : e.EpisodeTypeId);
        }

        return PlacementError(data, types, work.TechniqueIds);
    }

    // ---- 立项 ----

    /// <summary>
    /// 立项时（SellingPointSystem.Apply 之后）：抄袭描摹的作画修正、ED 舞蹈的基准加量、一人原画指定、赞助商给钱。没选机制组技法时什么都不做。
    /// </summary>
    public static void Apply(GameState state, AnimeWork work)
    {
        MechanismBalanceDef b = Balance(state);
        if (Has(work, TracePlagiarism) && b.TracePercentPermille != 0)
        {
            work.DimensionBonuses.Add(new DimensionBonus { Source = TracePlagiarism, Dimension = Dimensions.Animation, Permille = b.TracePercentPermille });
        }

        // ED 舞蹈：工作量已经在 SellingPointSystem.WorkloadPermille 里加了；这里把基准也加上（只花时间、不加正片分）。
        foreach (Episode episode in work.Episodes)
        {
            foreach (ProcessState process in episode.Processes)
            {
                int permille = BenchmarkPermille(state, work, process.ProcessId);
                if (episode.EpisodeNo > 0 && permille != 1000)
                {
                    process.BenchmarkLoad = Math.Max(1, (int)((long)process.BenchmarkLoad * permille / 1000));
                }
            }
        }

        if (Has(work, SoloKeyAnimator))
        {
            work.SoloAnimatorId = PickSolo(state, work);
        }

        if (Has(work, SponsorPlacement))
        {
            long fee = SponsorFee(state, work);
            work.SponsorFee = (int)fee;
            work.Revenue += fee;
            state.Funds += fee;
            state.PendingEvents.Add(new MechanismEvent(state.WeekIndex, MechanismEvent.Sponsor, work.Title) { Amount = fee });
        }
    }

    /// <summary>机制组技法给这道工序的工作量‰ 增量（抄袭描摹减作画、ED 舞蹈加作画；SellingPointSystem.WorkloadPermille 加进去）。</summary>
    public static int WorkloadDelta(GameState state, AnimeWork work, string? dimension)
    {
        if (dimension != Dimensions.Animation || work.TechniqueIds.Count == 0)
        {
            return 0;
        }

        MechanismBalanceDef b = Balance(state);
        return (Has(work, TracePlagiarism) ? b.TraceWorkloadPermille : 0) + (Has(work, EdDance) ? b.EdDanceWorkloadPermille : 0);
    }

    /// <summary>基准工作量‰（ED 舞蹈加的作画量也进基准；没有 = 1000）。立项和换卡重算都乘。</summary>
    public static int BenchmarkPermille(GameState state, AnimeWork work, string processId)
    {
        if (!Has(work, EdDance) || state.Data.GetProcess(processId)?.SkillDimension != Dimensions.Animation)
        {
            return 1000;
        }

        return 1000 + Balance(state).EdDanceWorkloadPermille;
    }

    /// <summary>赞助费（万日元）= 开播盘子（万人）× sponsorFeePerTenThousand × IP 评级系数 × 年代成本，钳到 [min, max]。</summary>
    public static long SponsorFee(GameState state, AnimeWork work)
    {
        MechanismBalanceDef b = Balance(state);
        long viewers = DemographicSystem.ReferenceViewers(state, work);
        IpRecord? ip = state.GetIp(work.IpId);
        int rating = ip is null ? 0 : IpSystem.Rating(state.Data.Balance, ip.TotalFans);
        int ipPermille = b.SponsorIpPermille.Count == 0 ? 1000 : b.SponsorIpPermille[Math.Min(rating, b.SponsorIpPermille.Count - 1)];
        long fee = EraSystem.Cost(state, viewers / 10_000 * b.SponsorFeePerTenThousand * ipPermille / 1000);
        return Math.Max(b.SponsorFeeMin, Math.Min(b.SponsorFeeMax, fee));
    }
    // ---- 一人原画 ----

    /// <summary>作品所在团队里作画技能最高的原画（同分取 Id 小）；没有 = 0。</summary>
    public static int PickSolo(GameState state, AnimeWork work)
    {
        Employee? best = null;
        foreach (Employee e in state.Employees)
        {
            if (e.TeamId != work.TeamId || e.JobId != KeyAnimatorJob)
            {
                continue;
            }

            if (best is null || e.Skills.Get(Dimensions.Animation) > best.Skills.Get(Dimensions.Animation))
            {
                best = e;
            }
        }

        return best?.Id ?? 0;
    }

    /// <summary>还在扛全片的指定者（选了一人原画、指定了、还没断层）；否则 null。</summary>
    public static Employee? ActiveSolo(GameState state, AnimeWork work)
    {
        if (work.SoloAnimatorId <= 0 || work.Tags.Contains(WorkTags.StyleBreak) || !Has(work, SoloKeyAnimator))
        {
            return null;
        }

        return state.Employees.Find(e => e.Id == work.SoloAnimatorId);
    }

    /// <summary>
    /// 原画贡献用谁的技能（QualitySystem.Contribute）：一人原画在扛时，作画工序上的原画都按指定者的作画技能折算；动画（中割）照旧。
    /// 返回 null = 照常按自己的技能。
    /// </summary>
    public static Employee? SkillSource(GameState state, AnimeWork work, Employee employee, string dimension)
    {
        if (dimension != Dimensions.Animation || employee.JobId != KeyAnimatorJob)
        {
            return null;
        }

        return ActiveSolo(state, work);
    }

    /// <summary>画风断层之后作画崩坏概率 ×‰。</summary>
    public static int BreakdownPermille(GameState state, AnimeWork work, string dimension) =>
        dimension == Dimensions.Animation && work.Tags.Contains(WorkTags.StyleBreak) ? Balance(state).StyleBreakBreakdownPermille : 1000;

    /// <summary>员工的疲劳累积 ×‰（是某部还在做作画的一人原画指定者 = soloFatiguePermille；PipelineSystem.SettleFatigue 读）。</summary>
    public static int FatiguePermille(GameState state, Employee employee)
    {
        foreach (AnimeWork work in state.Works)
        {
            if (work.SoloAnimatorId == employee.Id && ActiveSolo(state, work) is not null && AnimationPending(state, work))
            {
                return Balance(state).SoloFatiguePermille;
            }
        }

        return 1000;
    }

    /// <summary>
    /// 每周（流水线之后）：一人原画还没指定的补指定；指定者累倒（疲劳满）、休假或被解雇 → 画风断层（剩下的话按各人技能算、崩坏概率升）。
    /// 临时替代：游戏没有离职机制，先用「累倒休假 / 被解雇」当断层（未定事务盘点.md）。
    /// </summary>
    public static void RunWeek(GameState state)
    {
        foreach (AnimeWork work in state.Works)
        {
            if (!Has(work, SoloKeyAnimator) || work.Tags.Contains(WorkTags.StyleBreak) || !AnimationPending(state, work))
            {
                continue;
            }

            if (work.SoloAnimatorId <= 0)
            {
                work.SoloAnimatorId = PickSolo(state, work);
                continue;
            }

            Employee? solo = state.Employees.Find(e => e.Id == work.SoloAnimatorId);
            if (solo is not null && solo.LeaveWeeks <= 0 && solo.Fatigue < state.Data.Balance.MaxFatigue && solo.TeamId == work.TeamId)
            {
                continue;
            }

            work.Tags.Add(WorkTags.StyleBreak);
            string reason = solo is null ? "不在了" : solo.LeaveWeeks > 0 ? "倒下休假" : solo.TeamId != work.TeamId ? "被调走" : "累垮了";
            state.PendingEvents.Add(new MechanismEvent(state.WeekIndex, MechanismEvent.StyleBreak, work.Title)
            {
                Name = solo?.Name ?? string.Empty,
                Note = reason,
            });
        }
    }

    /// <summary>还有没做完作画的正片。</summary>
    private static bool AnimationPending(GameState state, AnimeWork work)
    {
        foreach (Episode e in work.Episodes)
        {
            if (e.EpisodeNo <= 0 || e.DeliveryStatus != DeliveryStatus.InProduction)
            {
                continue;
            }

            foreach (ProcessState p in e.Processes)
            {
                if (state.Data.GetProcess(p.ProcessId)?.SkillDimension == Dimensions.Animation && p.WorkloadDone < p.WorkloadTotal)
                {
                    return true;
                }
            }
        }

        return false;
    }
    // ---- 播出 ----

    /// <summary>
    /// 一话播出（SellingPointSystem.OnEpisodeAired 调，在热度链里）：专属卡判定、前面判败的卡留下的「被骗」口碑、赞助商 / ED 舞蹈的每话口碑、抄袭的发现判定。
    /// 口碑都并进 wom-mechanism（抄袭被发现另记 wom-plagiarism）。
    /// </summary>
    public static void OnEpisodeAired(GameState state, AnimeWork work, Episode episode, List<ScoreFactor> factors)
    {
        MechanismBalanceDef b = Balance(state);
        List<Episode> regular = Regular(work);
        int index = regular.FindIndex(e => e.EpisodeId == episode.EpisodeId);
        if (index < 0)
        {
            return;
        }

        long wom = 0;
        EpisodeTypeDef? type = state.Data.GetEpisodeType(episode.EpisodeTypeId);
        if (type is not null && type.IsExclusive && episode.MechanismResult.Length == 0)
        {
            Judge(state, work, regular, index);
            wom += Effect(state, work, regular, index).Wom;
        }

        // 前面判败的卡（反转回）：受骗观众之后每话还扣。
        for (int i = 0; i < index; i++)
        {
            if (IsFail(regular[i].MechanismResult) && Card(state, regular[i].EpisodeTypeId) is MechanismCardDef card)
            {
                wom += card.Fail.WomAfter * (regular[i].MechanismResult == MechanismResults.SmallFail ? b.SmallFailPermille : 1000) / 1000;
            }
        }

        if (Has(work, SponsorPlacement))
        {
            wom += GenreFit(state, work, SponsorPlacement) ? b.SponsorFitWom : b.SponsorWom;
        }

        if (Has(work, EdDance))
        {
            wom += (long)b.EdDanceWom * StrengthPermille(state, work, EdDance) / 1000;
        }

        HeatSystem.AddWom(factors, ScoreFactorIds.WomMechanism, (int)wom);

        if (Has(work, TracePlagiarism) && !work.Tags.Contains(WorkTags.Plagiarism))
        {
            JudgeTrace(state, work, episode, regular, index, factors);
        }
    }

    /// <summary>判定一张专属卡，写进 episode.MechanismResult / Value / Note，打作品标签，发消息。</summary>
    private static void Judge(GameState state, AnimeWork work, List<Episode> regular, int index)
    {
        MechanismBalanceDef b = Balance(state);
        Episode episode = regular[index];
        EpisodeTypeDef type = state.Data.GetEpisodeType(episode.EpisodeTypeId)!;
        string key = Key(type.Id);

        if (type.Id == EpisodeTypeIds.Loop)
        {
            // 循环回不判定：前几张是话题，第 loopFatigueFrom 张起是重复疲劳。
            int nth = Count(state.Data, regular, EpisodeTypeIds.Loop, 0, index + 1);
            bool tired = nth >= b.LoopFatigueFrom;
            episode.MechanismResult = tired ? MechanismResults.BigFail : MechanismResults.Success;
            episode.MechanismNote = tired ? $"第 {nth} 张循环回：观众看腻了" : $"第 {nth} 张循环回：越看越有话题";
            Tag(work, key, !tired);
            return;
        }

        if (type.Id == EpisodeTypeIds.Repeat && index + 1 < regular.Count && regular[index + 1].EpisodeTypeId == EpisodeTypeIds.Repeat)
        {
            // 重复回只在连段最后一张判定（赌注 = 连段长度）。
            episode.MechanismResult = MechanismResults.Running;
            episode.MechanismNote = "重复中……";
            return;
        }

        Conditions c = Evaluate(state, regular, index);
        if (episode.MajorBreakdown)
        {
            c.Trigger ??= "这一话大崩坏";
        }
        else if (episode.Score < b.JudgeBase)
        {
            c.Notes.Add($"这一话本身做得不够好（单话 {episode.Score / 10}% 基准）");
        }

        long value = (long)episode.Score - b.JudgeBase + Noise(episode, work, b.JudgeNoise)
            + (long)(c.Met - c.Missed) * b.ConditionPermille;
        episode.MechanismValue = (int)Math.Max(int.MinValue / 2, Math.Min(int.MaxValue / 2, value));
        episode.MechanismResult = c.Trigger is not null ? MechanismResults.BigFail
            : value >= 0 ? MechanismResults.Success
            : value >= b.SmallFailFloor ? MechanismResults.SmallFail
            : MechanismResults.BigFail;
        episode.MechanismNote = c.Trigger is not null ? c.Trigger + (c.Notes.Count > 0 ? "；" + string.Join("、", c.Notes) : string.Empty) : string.Join("、", c.Notes);
        Tag(work, key, episode.MechanismResult == MechanismResults.Success);
        state.PendingEvents.Add(new MechanismEvent(state.WeekIndex, MechanismEvent.Judged, work.Title)
        {
            EpisodeNo = episode.EpisodeNo,
            Name = type.Name,
            Result = episode.MechanismResult,
            Note = episode.MechanismNote,
        });
    }

    private static void Tag(AnimeWork work, string key, bool success)
    {
        string tag = key + (success ? WorkTags.SuccessSuffix : WorkTags.FailSuffix);
        if (!work.Tags.Contains(tag))
        {
            work.Tags.Add(tag);
        }
    }

    /// <summary>
    /// 一张已判定的专属卡的效果（已乘成败倍率、技法强度、张数）。播出时取 Wom；完结时把 CoreFans / Tail / Evaluation 加起来。
    /// 成功 × 技法强度‰（适配题材高一档）；小败 × smallFailPermille；大败原样。
    /// </summary>
    public static MechanismEffectDef Effect(GameState state, AnimeWork work, List<Episode> regular, int index)
    {
        MechanismBalanceDef b = Balance(state);
        Episode episode = regular[index];
        EpisodeTypeDef? type = state.Data.GetEpisodeType(episode.EpisodeTypeId);
        MechanismCardDef? card = type is null ? null : Card(state, type.Id);
        if (card is null || episode.MechanismResult.Length == 0)
        {
            return new MechanismEffectDef();
        }

        if (episode.MechanismResult == MechanismResults.Running)
        {
            return new MechanismEffectDef();
        }

        bool success = episode.MechanismResult == MechanismResults.Success;
        MechanismEffectDef def = success ? card.Success : card.Fail;
        long permille = success ? StrengthPermille(state, work, type!.Technique)
            : episode.MechanismResult == MechanismResults.SmallFail ? b.SmallFailPermille : 1000;
        long units = 1000;
        if (type!.Id == EpisodeTypeIds.Loop && success)
        {
            // 第 1～3 张：话题一张比一张少（3/3、2/3、1/3）。
            int nth = Count(state.Data, regular, EpisodeTypeIds.Loop, 0, index + 1);
            int span = Math.Max(1, b.LoopFatigueFrom - 1);
            units = 1000L * Math.Max(1, span + 1 - nth) / span;
        }
        else if (type.Id == EpisodeTypeIds.LoopBreak && success)
        {
            units = 1000L * Math.Min(b.LoopBreakMax, Count(state.Data, regular, EpisodeTypeIds.Loop, 0, index));
        }
        else if (type.Id == EpisodeTypeIds.Repeat)
        {
            units = 1000L * RunLength(regular, index);
        }

        var result = new MechanismEffectDef
        {
            Wom = (int)(def.Wom * permille / 1000 * units / 1000),
            WomAfter = def.WomAfter,
            CoreFans = (int)(def.CoreFans * permille / 1000),
            Tail = (int)(def.Tail * permille / 1000),
            Evaluation = (int)(def.Evaluation * permille / 1000),
        };

        if (type.Id == EpisodeTypeIds.Payoff && success)
        {
            // 回收回：离最早的铺垫越远，长尾越多。
            int first = FirstOf(state.Data, regular, 0, SecondHalfStart(regular.Count), EpisodeTypeIds.Event, EpisodeTypeIds.Turning);
            int distance = first < 0 ? 0 : index - first;
            result.Tail = (int)Math.Min(b.PayoffTailMax, (long)def.Tail * distance * permille / 1000);
        }

        return result;
    }

    /// <summary>判定的前后条件：满足几条、没满足几条、失败触发（非 null = 直接大败）、给玩家看的原因。</summary>
    private sealed class Conditions
    {
        public int Met;
        public int Missed;
        public string? Trigger;
        public readonly List<string> Notes = new();

        public void Check(bool ok, string good, string bad)
        {
            if (ok)
            {
                Met++;
                Notes.Add(good);
            }
            else
            {
                Missed++;
                Notes.Add(bad);
            }
        }
    }
    /// <summary>各专属卡读前后什么（技法专属卡.csv「读前后什么」栏；比设计稿放宽：条件是加减分，只有失败触发才直接判败）。</summary>
    private static Conditions Evaluate(GameState state, List<Episode> regular, int index)
    {
        GameData d = state.Data;
        var c = new Conditions();
        int n = regular.Count;
        string id = regular[index].EpisodeTypeId;
        bool Is(int i, params string[] ids) => i >= 0 && i < n && Array.IndexOf(ids, regular[i].EpisodeTypeId) >= 0;
        bool Calm(int i) => i >= 0 && i < n && !Is(i, EpisodeTypeIds.Event, EpisodeTypeIds.Turning, EpisodeTypeIds.Climax);

        switch (id)
        {
            case EpisodeTypeIds.Twist:
            {
                c.Check(Calm(0), "第 1 话够平静", "第 1 话就不平静");
                c.Check(Calm(1), "第 2 话够平静", "第 2 话就不平静");
                c.Check(FirstOf(d, regular, index + 1, n, EpisodeTypeIds.Turning, EpisodeTypeIds.Climax) >= 0, "后面有转折 / 高潮接住", "后面没有转折 / 高潮接住");
                if (Is(0, EpisodeTypeIds.Turning, EpisodeTypeIds.Climax) || Is(1, EpisodeTypeIds.Turning, EpisodeTypeIds.Climax))
                {
                    c.Trigger = "前两话已经是转折 / 高潮，没有反差";
                }

                break;
            }
            case EpisodeTypeIds.StreamFinale:
                c.Check(FirstOf(d, regular, Math.Max(0, index - 3), index, EpisodeTypeIds.Climax) >= 0, "前三话里有高潮，像升华", "前三话没有高潮，像跑题");
                if (FirstOf(d, regular, 0, index, EpisodeTypeIds.Climax) < 0)
                {
                    c.Trigger = "全片没有高潮回，铺垫不够";
                }

                break;
            case EpisodeTypeIds.OpFinale:
                c.Check(FirstOf(d, regular, 0, index, EpisodeTypeIds.Climax) >= 0, "前面燃过", "前面没燃过");
                c.Check(SoundAboveAverage(regular, index), "这一话声音比全片平均好", "这一话声音不比平时好");
                if (FirstOf(d, regular, 0, index, EpisodeTypeIds.Climax) < 0)
                {
                    c.Trigger = "中途没有高潮回，尬燃";
                }

                break;
            case EpisodeTypeIds.LoopBreak:
                c.Check(FirstOf(d, regular, 0, index, EpisodeTypeIds.Loop) >= 0, "前面循环过", "前面没有循环");
                c.Check(FirstOf(d, regular, index + 1, n, EpisodeTypeIds.Loop) < 0, "之后不再循环", "破局之后又循环了");
                break;
            case EpisodeTypeIds.Reveal:
            {
                int seeds = Count(d, regular, 0, index, EpisodeTypeIds.Character, EpisodeTypeIds.Event, EpisodeTypeIds.Relationship);
                c.Check(seeds >= 1, "前面有角色 / 事件铺垫", "前面没有角色 / 事件铺垫");
                c.Check(seeds >= 2, "伏笔够足", "伏笔不够足");
                if (index == n - 1)
                {
                    c.Trigger = "放在最终话，来不及解释";
                }

                break;
            }
            case EpisodeTypeIds.Payoff:
            {
                int seeds = Count(d, regular, 0, SecondHalfStart(n), EpisodeTypeIds.Event, EpisodeTypeIds.Turning);
                c.Check(seeds >= 1, "前半埋了伏笔", "前半没埋伏笔");
                c.Check(seeds >= 2, "伏笔够多", "伏笔不够多");
                if (seeds == 0)
                {
                    c.Trigger = "前半一张事件 / 转折都没有，回收了个寂寞";
                }

                break;
            }
            case EpisodeTypeIds.Repeat:
            {
                int run = RunLength(regular, index);
                int before = index - run;
                c.Check(before < 0 || WomPositive(regular[before]), "前面口碑好，观众陪着玩", "前面口碑一般，没人陪着玩");
                if (run > Balance(state).RepeatRunMax)
                {
                    c.Trigger = $"连着 {run} 话重复，观众弃了";
                }

                break;
            }
            case EpisodeTypeIds.Homage:
                c.Check(Is(index - 1, EpisodeTypeIds.Climax, EpisodeTypeIds.Event) || Is(index + 1, EpisodeTypeIds.Climax, EpisodeTypeIds.Event),
                    "挨着高潮 / 事件回，梗接得上", "前后没有高潮 / 事件回");
                break;
            case EpisodeTypeIds.Meta:
                c.Check(Is(index - 1, EpisodeTypeIds.Daily) || Is(index + 1, EpisodeTypeIds.Daily), "挨着日常回", "前后没有日常回");
                if (Is(index - 1, EpisodeTypeIds.Climax) || Is(index + 1, EpisodeTypeIds.Climax))
                {
                    c.Trigger = "挨着高潮回，破坏沉浸";
                }

                break;
        }

        return c;
    }

    /// <summary>重复回：这一话所在连段（连着的重复回）有几张。</summary>
    private static int RunLength(List<Episode> regular, int index)
    {
        int start = index;
        while (start > 0 && regular[start - 1].EpisodeTypeId == EpisodeTypeIds.Repeat)
        {
            start--;
        }

        int end = index;
        while (end + 1 < regular.Count && regular[end + 1].EpisodeTypeId == EpisodeTypeIds.Repeat)
        {
            end++;
        }

        return end - start + 1;
    }

    /// <summary>这一话的口碑（画面质量那一条）是正的（没开热度时看总质量 ≥ 50）。</summary>
    private static bool WomPositive(Episode episode)
    {
        ScoreFactor? quality = episode.WomFactors.Find(f => f.Id == ScoreFactorIds.WomQuality);
        return quality is not null ? quality.Value > 0 : episode.OverallQuality >= 50;
    }

    /// <summary>这一话声音质量比前面各话的平均高（前面没有 = 算高）。</summary>
    private static bool SoundAboveAverage(List<Episode> regular, int index)
    {
        int sound = ((IList<string>)Dimensions.All).IndexOf(Dimensions.Sound);
        if (sound < 0 || regular[index].Quality.Count <= sound)
        {
            return false;
        }

        long sum = 0;
        int count = 0;
        for (int i = 0; i < index; i++)
        {
            if (regular[i].Quality.Count > sound)
            {
                sum += regular[i].Quality[sound];
                count++;
            }
        }

        return count == 0 || regular[index].Quality[sound] * count > sum;
    }

    /// <summary>判定噪声 ±noise‰：按话 id、作品 id 哈希（不抽随机数，读档重放一样）。</summary>
    private static int Noise(Episode episode, AnimeWork work, int noise)
    {
        if (noise <= 0)
        {
            return 0;
        }

        unchecked
        {
            uint h = (uint)episode.EpisodeId * 2654435761u ^ (uint)work.Id * 40503u;
            h ^= h >> 15;
            h *= 2246822519u;
            h ^= h >> 13;
            return (int)(h % (uint)(noise * 2 + 1)) - noise;
        }
    }

    // ---- 抄袭描摹 ----

    /// <summary>
    /// 每播一话判一次被发现（抽 EventRng）：概率‰ = traceChance × (1 + 本话观众 ÷ 参照观众) × (1 + 星数 × traceStarPermille‰)，最多 traceChanceMax。
    /// 被发现（临时替代：没有炎上机制，一次性结算）：外单信誉扣、星级进度条扣（不降星）、核心粉丝率扣（BD、IP 粉丝跟着少），
    /// 已播各话的口碑一起追究（当前观众 × 已播话数 × traceWomPerEpisode）。
    /// </summary>
    private static void JudgeTrace(GameState state, AnimeWork work, Episode episode, List<Episode> regular, int index, List<ScoreFactor> factors)
    {
        MechanismBalanceDef b = Balance(state);
        long reference = Math.Max(1, DemographicSystem.ReferenceViewers(state, work));
        long chance = (long)b.TraceChance * (1000 + Math.Max(0, episode.Viewers) * 1000 / reference) / 1000;
        chance = chance * (1000 + (long)StudioRatingSystem.Stars(state) * b.TraceStarPermille) / 1000;
        int permille = (int)Math.Min(b.TraceChanceMax, chance);
        if (permille <= 0 || !state.EventRng.ChancePermille(permille))
        {
            return;
        }

        work.Tags.Add(WorkTags.Plagiarism);
        state.ContractStanding += b.TraceStanding;
        state.StarProgress = Math.Max(0, state.StarProgress + (int)((long)state.StarProgress * b.TraceStarProgressPermille / 1000));
        int aired = index + 1;
        HeatSystem.AddWom(factors, ScoreFactorIds.WomPlagiarism, Math.Max(b.TraceWomMax, aired * b.TraceWomPerEpisode));
        state.PendingEvents.Add(new MechanismEvent(state.WeekIndex, MechanismEvent.Exposed, work.Title) { EpisodeNo = episode.EpisodeNo });
        // v0.44 大事记：当事人 = 这一话作画出力最多的人（描摹的那位；外包 = 0）。
        ChronicleSystem.Record(state, ChronicleTypes.PlagiarismExposed, work, episode.EpisodeNo, employeeId: ChronicleSystem.TopEmployee(episode, Dimensions.Animation));
    }
    // ---- 完结 ----

    /// <summary>完结时各专属卡 + 「循环没破局」+ 抄袭被发现的效果合计。</summary>
    private static MechanismEffectDef Totals(GameState state, AnimeWork work)
    {
        var sum = new MechanismEffectDef();
        if (work.TechniqueIds.Count == 0)
        {
            return sum;
        }

        List<Episode> regular = Regular(work);
        for (int i = 0; i < regular.Count; i++)
        {
            MechanismEffectDef e = Effect(state, work, regular, i);
            sum.CoreFans += e.CoreFans;
            sum.Tail += e.Tail;
            sum.Evaluation += e.Evaluation;
        }

        if (LoopUnbroken(state, work, regular) && Card(state, EpisodeTypeIds.LoopBreak) is MechanismCardDef loopBreak)
        {
            sum.CoreFans += loopBreak.Missing.CoreFans;
            sum.Tail += loopBreak.Missing.Tail;
            sum.Evaluation += loopBreak.Missing.Evaluation;
        }

        if (work.Tags.Contains(WorkTags.Plagiarism))
        {
            sum.CoreFans += Balance(state).TraceCoreFans;
        }

        return sum;
    }

    /// <summary>选了时间循环、却没放破局回（烂尾）。</summary>
    private static bool LoopUnbroken(GameState state, AnimeWork work, List<Episode> regular) =>
        Has(work, TimeLoop) && FirstOf(state.Data, regular, 0, regular.Count, EpisodeTypeIds.LoopBreak) < 0;

    /// <summary>作品整体修正层的 mechanism-ending 因子‰（终话的卡判败、循环没破局；ScoreSystem.WorkFactors 读）。</summary>
    public static int EvaluationFactor(GameState state, AnimeWork work) => Totals(state, work).Evaluation;

    /// <summary>完结核心粉丝率 ×(1000 + 它)‰（HeatSystem.SettleCoreFans 读；BD / 周边、IP 粉丝都跟着它走）。</summary>
    public static int CoreFanPermille(GameState state, AnimeWork work) => Math.Max(-900, Totals(state, work).CoreFans);

    /// <summary>完结 BD / 配信长尾 +‰（SellingPointSystem.TailPermille 加进去）。</summary>
    public static int TailPermille(GameState state, AnimeWork work) => Totals(state, work).Tail;

    /// <summary>评价之后（WorkEvaluationSystem）：打「循环没破局」「个人风格」标签；一人原画扛完全片，指定者出名。</summary>
    public static void OnWorkEvaluated(GameState state, AnimeWork work)
    {
        if (work.TechniqueIds.Count == 0)
        {
            return;
        }

        if (LoopUnbroken(state, work, Regular(work)) && !work.Tags.Contains(WorkTags.LoopUnbroken))
        {
            work.Tags.Add(WorkTags.LoopUnbroken);
        }

        Employee? solo = ActiveSolo(state, work);
        if (solo is not null)
        {
            work.Tags.Add(WorkTags.SoloStyle);
            solo.Famous = true;
            state.PendingEvents.Add(new MechanismEvent(state.WeekIndex, MechanismEvent.SoloStyle, work.Title) { Name = solo.Name });
        }
    }

    // ---- 工具 ----

    /// <summary>技法实际强度的 ‰（中档 1000；主题材在适配题材里高一档）。成功加成乘它。</summary>
    public static int StrengthPermille(GameState state, AnimeWork work, string techniqueId)
    {
        SellingPointDef? sp = state.Data.GetSellingPoint(techniqueId);
        return sp is null ? 1000 : SellingPointSystem.StrengthPermille(state, SellingPointSystem.Strength(sp, work.ElementIds));
    }

    /// <summary>主题材在技法的适配题材里。</summary>
    public static bool GenreFit(GameState state, AnimeWork work, string techniqueId)
    {
        SellingPointDef? sp = state.Data.GetSellingPoint(techniqueId);
        return sp is not null && work.ElementIds.Count > 0 && sp.Genres.Contains(work.ElementIds[0]);
    }

    /// <summary>专属卡的成败效果（balance.mechanism.cards，键不带命名空间）。</summary>
    public static MechanismCardDef? Card(GameState state, string typeId) =>
        Balance(state).Cards.TryGetValue(Key(typeId), out MechanismCardDef? card) ? card : null;

    /// <summary>core:twist → twist（其他命名空间原样）。</summary>
    public static string Key(string typeId) =>
        typeId.StartsWith(ContentIds.CoreNamespace + ":", StringComparison.Ordinal) ? typeId.Substring(ContentIds.CoreNamespace.Length + 1) : typeId;

    public static bool IsFail(string result) => result is MechanismResults.SmallFail or MechanismResults.BigFail;

    /// <summary>正片（按话号）。</summary>
    public static List<Episode> Regular(AnimeWork work)
    {
        var list = work.Episodes.FindAll(e => e.EpisodeNo > 0);
        list.Sort((a, b) => a.EpisodeNo != b.EpisodeNo ? a.EpisodeNo.CompareTo(b.EpisodeNo) : a.EpisodeId.CompareTo(b.EpisodeId));
        return list;
    }

    /// <summary>[from, to) 里第一张是这些卡之一的位置（没有 = −1）。</summary>
    private static int FirstOf(GameData data, List<Episode> regular, int from, int to, params string[] ids)
    {
        for (int i = Math.Max(0, from); i < Math.Min(to, regular.Count); i++)
        {
            if (Array.IndexOf(ids, regular[i].EpisodeTypeId) >= 0)
            {
                return i;
            }
        }

        return -1;
    }

    /// <summary>[from, to) 里有几张是这些卡之一。</summary>
    private static int Count(GameData data, List<Episode> regular, int from, int to, params string[] ids)
    {
        int count = 0;
        for (int i = Math.Max(0, from); i < Math.Min(to, regular.Count); i++)
        {
            count += Array.IndexOf(ids, regular[i].EpisodeTypeId) >= 0 ? 1 : 0;
        }

        return count;
    }

    private static int Count(GameData data, List<Episode> regular, string id, int from, int to) => Count(data, regular, from, to, new[] { id });

    /// <summary>types 里 [from, to) 第一张 id（没有 = −1）。</summary>
    private static int IndexOf(GameData data, IReadOnlyList<string> types, string id, int from, int to)
    {
        for (int i = Math.Max(0, from); i < Math.Min(to, types.Count); i++)
        {
            if (Same(types[i], id))
            {
                return i;
            }
        }

        return -1;
    }

    private static bool Same(string a, string b) => ContentIds.Qualify(a) == ContentIds.Qualify(b);

    private static bool Contains(IReadOnlyList<string> ids, string id)
    {
        string q = ContentIds.Qualify(id);
        foreach (string x in ids)
        {
            if (ContentIds.Qualify(x) == q)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>这一季的循环回张数（规则原子 work.loopCount）。</summary>
    public static int LoopCount(AnimeWork work) => Regular(work).FindAll(e => e.EpisodeTypeId == EpisodeTypeIds.Loop).Count;

    /// <summary>这一话往前连着几张同一张卡（含本话；规则原子 episode.mechanismStreak）。</summary>
    public static int Streak(AnimeWork work, Episode episode)
    {
        List<Episode> regular = Regular(work);
        int index = regular.FindIndex(e => e.EpisodeId == episode.EpisodeId);
        if (index < 0)
        {
            return 0;
        }

        int streak = 1;
        while (index - streak >= 0 && regular[index - streak].EpisodeTypeId == episode.EpisodeTypeId)
        {
            streak++;
        }

        return streak;
    }
}

/// <summary>专属卡判定结果（Episode.MechanismResult）。</summary>
public static class MechanismResults
{
    public const string Success = "success";
    public const string SmallFail = "smallFail";
    public const string BigFail = "bigFail";

    /// <summary>重复回连段还没播完（在最后一张判定）。</summary>
    public const string Running = "running";

    public static readonly IReadOnlyList<string> All = new[] { Success, SmallFail, BigFail, Running };
}

/// <summary>
/// 作品隐形标签（AnimeWork.Tags，规则原子 workTag）。另外每张专属卡判定后打「卡 key + -success / -fail」（如 twist-success、loop-fail）。
/// </summary>
public static class WorkTags
{
    public const string StyleBreak = "style-break";
    public const string SoloStyle = "solo-style";
    public const string Plagiarism = "plagiarism";
    public const string LoopUnbroken = "loop-unbroken";
    public const string SuccessSuffix = "-success";
    public const string FailSuffix = "-fail";

    public static readonly IReadOnlyList<string> Fixed = new[] { StyleBreak, SoloStyle, Plagiarism, LoopUnbroken };

    /// <summary>标签合不合法（固定的几个，或「专属卡 key + -success / -fail」）。</summary>
    public static bool IsValid(GameData data, string tag)
    {
        if (((IList<string>)Fixed).Contains(tag))
        {
            return true;
        }

        foreach (string suffix in new[] { SuccessSuffix, FailSuffix })
        {
            if (tag.EndsWith(suffix, StringComparison.Ordinal) && data.GetEpisodeType(tag.Substring(0, tag.Length - suffix.Length))?.IsExclusive == true)
            {
                return true;
            }
        }

        return false;
    }
}
