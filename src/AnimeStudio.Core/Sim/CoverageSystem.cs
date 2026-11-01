using System;
using System.Collections.Generic;
using AnimeStudio.Core.Common;
using AnimeStudio.Core.Data;
using AnimeStudio.Core.Model;

namespace AnimeStudio.Core.Sim;

/// <summary>
/// 质量部 + 人力部（v0.40，docs/设计稿/新部门设计.md 第一～三节）。两个部门的主体是常驻的「覆盖率条」：
///   覆盖率‰ = Σ max(0, 成员读数 − memberFloor) × 1000 ÷ (分母人数 × 每人份额)，封顶 1000；读数 = 主 70% + 副 30%（DepartmentSystem.MemberSkill），
///   休假的人不算。质量部分母 = 制作组人数（× qualityShare），人力部分母 = 员工总数（× hrShare）。
///   到门槛（coverage.thresholds 五档）该档功能生效，掉下去当场失效（每次用时现算，不缓存）。
/// 质量部：20% 崩坏准确数 / 40% 开播存话精确值 / 60% 外包崩坏判定 × outsourceBreakdownPermille /
///   80% 打码口碑扣罚 × censorPenaltyPermille / 100% 全工作室崩坏判定 × studioBreakdownPermille；
///   挂靠（Team.AttachedWorkId，同时一部）：每周修复点 attachRepairPoints × 覆盖率，修已完工未交片各话的崩坏；考证：元素属于 researchCategories 时每话口碑 +researchWom‰。
/// 人力部：20% 候选人天赋上限区间 / 40% 忠诚准确值（以下只给三档）/ 60% 事件扣忠诚 × loyaltyLossPermille、涨薪门槛 raiseGapHr /
///   80% 签约金和招聘费 × signingPermille / 100% 解雇士气打击 × fireMoralePermille；猎头（Team.HeadhuntJob）；
///   培训班（training-room）开研究的局要有人力部，学员总数 ≤ 人事人数 × traineesPerHr。
/// 市场部（v0.41）：分母 = 员工总数（× marketShare）；五档功能和周边在 MarketSystem / MerchSystem。
/// 解锁：三个部门要研究（research.json kind=department，target = 部门 id）；IgnorePackageUnlocks 的测试场景不看。
/// 随机数：挂靠修崩坏、猎头用本地 Rng(WorldSeed ^ 周 ^ 团队)，不消耗三路随机流；没有这两个部门时什么都不做。
/// </summary>
public static class CoverageSystem
{
    public const string Quality = "quality";
    public const string Hr = "hr";
    public const string Market = "market";

    /// <summary>覆盖率部门的种类（departments.json 的 coverage 只能写这些）。</summary>
    public static readonly IReadOnlyList<string> Kinds = new[] { Quality, Hr, Market };

    /// <summary>潜力课的课程 id（只有名师档）。</summary>
    public const string PotentialCourse = "potential";

    /// <summary>潜力课固定的档次 id。</summary>
    public const string MasterTier = "master";

    private static CoverageBalanceDef B(GameState state) => state.Data.Balance.Coverage;

    public static DepartmentDef? DefOf(GameState state, Team? team) =>
        team?.DepartmentTypeId is string type ? state.Data.GetDepartment(type) : null;

    public static bool IsKind(GameState state, Team? team, string kind) => DefOf(state, team)?.Coverage == kind;

    // ---- 覆盖率 ----

    /// <summary>覆盖率‰（0～1000）。没有这种部门 = 0。</summary>
    public static int Permille(GameState state, string kind)
    {
        if (!state.Teams.Exists(t => IsKind(state, t, kind)))
        {
            return 0;
        }

        CoverageBalanceDef b = B(state);
        long sum = 0;
        int production = 0;
        foreach (Employee e in state.Employees)
        {
            Team? team = state.GetTeam(e.TeamId);
            if (team is null)
            {
                continue;
            }

            if (!team.IsDepartment)
            {
                production++;
            }
            else if (e.LeaveWeeks <= 0 && DefOf(state, team) is DepartmentDef def && def.Coverage == kind)
            {
                sum += Math.Max(0, DepartmentSystem.MemberSkill(state, def, e) - b.MemberFloor);
            }
        }

        int heads = kind == Quality ? production : state.Employees.Count;
        int share = Share(b, kind);
        if (heads <= 0)
        {
            return sum > 0 ? 1000 : 0;
        }

        return (int)Math.Min(1000, sum * 1000 / ((long)heads * Math.Max(1, share)));
    }

    /// <summary>每个分母人头要的份额：质量部 = 制作组人数，人力部 / 市场部 = 员工总数。</summary>
    public static int Share(CoverageBalanceDef b, string kind) => kind switch
    {
        Quality => b.QualityShare,
        Market => b.MarketShare,
        _ => b.HrShare,
    };

    /// <summary>到了第几档（0 = 一档都没到，5 = 满）。</summary>
    public static int Tier(GameState state, string kind)
    {
        int p = Permille(state, kind);
        List<int> thresholds = B(state).Thresholds;
        int tier = 0;
        foreach (int t in thresholds)
        {
            tier += p >= t ? 1 : 0;
        }

        return tier;
    }

    /// <summary>第 tier 档（1～5）的功能现在是否生效。</summary>
    public static bool Has(GameState state, string kind, int tier) => Tier(state, kind) >= tier;

    // ---- 解锁 ----

    /// <summary>建这种部门的研究门槛：不需要 / 已研究 = null，否则返回原因。</summary>
    public static string? Unlock(GameState state, DepartmentDef def)
    {
        if (state.IgnorePackageUnlocks)
        {
            return null;
        }

        ResearchDef? item = state.Data.Research.Find(r => r.Kind == ResearchKinds.Department && ContentIds.Qualify(r.Target) == def.Id);
        if (item is not null && !ResearchSystem.IsDone(state, item.Id))
        {
            return ResearchSystem.Active(state) ? $"{def.Name}要先研究「{item.Name}」。" : $"{def.Name}要开研究才有（这一局没开研究）。";
        }

        if (def.Training && HrTraining(state) && !state.Teams.Exists(t => IsKind(state, t, Hr)))
        {
            return "培训班归人力部管，先建人力部。";
        }

        return null;
    }

    /// <summary>培训并进人力部的局（开了研究，且不是不看解锁的测试场景）。不开研究的局培养室照旧独立。</summary>
    public static bool HrTraining(GameState state) => ResearchSystem.Active(state) && !state.IgnorePackageUnlocks;

    /// <summary>培训名额：人事人数 × traineesPerHr（只在 HrTraining 的局限制；-1 = 不限）。</summary>
    public static int TraineeCap(GameState state)
    {
        if (!HrTraining(state))
        {
            return -1;
        }

        int hr = state.Employees.FindAll(e => IsKind(state, state.GetTeam(e.TeamId), Hr)).Count;
        return hr * B(state).TraineesPerHr;
    }

    /// <summary>再进一名学员（招进 / 调进培训班）的校验：名额够 = null。</summary>
    public static string? ValidateTrainee(GameState state, Team target, int employeeId = 0)
    {
        int cap = TraineeCap(state);
        if (cap < 0 || !GrowthSystem.IsTrainingRoom(state, target))
        {
            return null;
        }

        int trainees = state.Employees.FindAll(e => e.Id != employeeId && GrowthSystem.InTraining(state, e)).Count;
        return trainees + 1 > cap ? $"培训名额满了（{cap} 人：每名人事带 {B(state).TraineesPerHr} 个学员）。" : null;
    }

    // ---- 每周 ----

    /// <summary>每周（成长之后、事件之前）：挂靠修崩坏、猎头。没有这两个部门时什么都不做。</summary>
    public static void RunWeek(GameState state)
    {
        foreach (Team team in state.Teams)
        {
            if (IsKind(state, team, Quality))
            {
                RunAttach(state, team);
            }
            else if (IsKind(state, team, Hr) && team.HeadhuntJob is not null)
            {
                RunHeadhunt(state, team);
            }
        }
    }

    private static Rng LocalRng(GameState state, Team team, ulong salt) =>
        new(state.WorldSeed ^ ((ulong)(uint)state.WeekIndex * 0x9E3779B97F4A7C15UL) ^ ((ulong)(uint)team.Id * 0xC2B2AE3D27D4EB4FUL) ^ salt, 4001);

    /// <summary>部门在岗成员的平均读数和平均稳定性（没人 = null）。</summary>
    private static (int Skill, int Stability)? Average(GameState state, Team team)
    {
        DepartmentDef? def = DefOf(state, team);
        long skill = 0;
        long stability = 0;
        int n = 0;
        foreach (Employee e in state.Employees)
        {
            if (e.TeamId == team.Id && e.LeaveWeeks <= 0)
            {
                skill += DepartmentSystem.MemberSkill(state, def, e);
                stability += e.Stability;
                n++;
            }
        }

        return n == 0 ? null : ((int)(skill / n), (int)(stability / n));
    }

    // ---- 质量部：挂靠 ----

    /// <summary>挂靠校验：workId = 0 是解除。</summary>
    public static string? ValidateAttach(GameState state, int teamId, int workId)
    {
        Team? team = state.GetTeam(teamId);
        if (!IsKind(state, team, Quality))
        {
            return "只有质量部能挂靠作品。";
        }

        if (workId == 0)
        {
            return null;
        }

        AnimeWork? work = state.Works.Find(w => w.Id == workId);
        return work is null || work.Evaluated ? "这部作品已经完结或不存在。" : null;
    }

    public static void Attach(GameState state, int teamId, int workId)
    {
        string? error = ValidateAttach(state, teamId, workId);
        if (error is not null)
        {
            throw new ArgumentException(error);
        }

        Team team = state.GetTeam(teamId)!;
        if (team.AttachedWorkId != workId)
        {
            team.AttachedWorkId = workId;
            team.RepairPoints = 0;
        }
    }

    /// <summary>作品有没有被质量部挂着（考证、规则原子 workFlag:qualityAttached）。</summary>
    public static bool Attached(GameState state, AnimeWork work) =>
        state.Teams.Exists(t => t.AttachedWorkId == work.Id && IsKind(state, t, Quality));

    /// <summary>
    /// 挂靠修崩坏：修复点 += attachRepairPoints × 覆盖率‰；每 repairCheckPoints 点按成员平均读数 / 稳定性的修复成功率判一次，
    /// 从交片最早的话修起。没有可修的崩坏时零头作废（不囤）。作品评价后自动解除。
    /// </summary>
    private static void RunAttach(GameState state, Team team)
    {
        AnimeWork? work = team.AttachedWorkId == 0 ? null : state.Works.Find(w => w.Id == team.AttachedWorkId);
        if (work is null || work.Evaluated)
        {
            team.AttachedWorkId = 0;
            team.RepairPoints = 0;
            return;
        }

        var targets = new List<(Episode Episode, ProcessState Process)>();
        foreach (Episode e in work.Episodes)
        {
            if (!QualitySystem.CanPolish(e))
            {
                continue;
            }

            foreach (ProcessState p in e.Processes)
            {
                if (p.Breakdowns > 0)
                {
                    targets.Add((e, p));
                }
            }
        }

        if (targets.Count == 0 || Average(state, team) is not (int skill, int stability))
        {
            team.RepairPoints = 0;
            return;
        }

        targets.Sort((a, b) => a.Episode.BroadcastWeekIndex != b.Episode.BroadcastWeekIndex
            ? a.Episode.BroadcastWeekIndex.CompareTo(b.Episode.BroadcastWeekIndex)
            : a.Episode.EpisodeNo.CompareTo(b.Episode.EpisodeNo));
        BalanceDef balance = state.Data.Balance;
        int pool = team.RepairPoints + B(state).AttachRepairPoints * Permille(state, Quality) / 1000;
        int step = Math.Max(1, balance.Score.RepairCheckPoints);
        int chance = QualitySystem.RepairChance(balance, skill, stability, 0);
        Rng rng = LocalRng(state, team, 0x51);
        int repaired = 0;
        foreach ((Episode _, ProcessState process) in targets)
        {
            int before = repaired;
            while (process.Breakdowns > 0 && pool >= step)
            {
                pool -= step;
                if (chance > 0 && rng.Next(1000) < chance)
                {
                    process.Breakdowns--;
                    process.Repaired++;
                    repaired++;
                }
            }

            if (repaired > before)
            {
                QualitySystem.RefreshQuality(state, work, process);
            }
        }

        team.RepairPoints = targets.Exists(t => t.Process.Breakdowns > 0) ? pool : 0;
        if (repaired > 0)
        {
            state.PendingEvents.Add(new QualityRepairEvent(state.WeekIndex, team.Id, work.Id, work.Title, repaired));
        }
    }

    /// <summary>考证（挂靠作品，元素属于历史 / 军事 / 职业大类）：每话口碑 +researchWom‰。不满足 = 0。</summary>
    public static int ResearchWom(GameState state, AnimeWork work)
    {
        CoverageBalanceDef b = B(state);
        if (b.ResearchWom <= 0 || !Attached(state, work))
        {
            return 0;
        }

        return work.ElementIds.Exists(id => state.Data.GetElement(id) is ElementDef e && b.ResearchCategories.Contains(e.Category)) ? b.ResearchWom : 0;
    }

    // ---- 质量部：五档 ----

    /// <summary>20%：玩家能看到每话剩几处崩坏的准确数。</summary>
    public static bool BreakdownCountVisible(GameState state) => Has(state, Quality, 1);

    /// <summary>40%：企划时「开播能存几话」给精确值（否则 ±1 话的区间）。</summary>
    public static bool ExactForecast(GameState state) => Has(state, Quality, 2);

    /// <summary>60%：外包贡献的崩坏判定概率倍率‰；100%：全工作室再 × studioBreakdownPermille。</summary>
    public static int BreakdownPermille(GameState state, bool outsourced)
    {
        int tier = Tier(state, Quality);
        if (tier < 3)
        {
            return 1000;
        }

        CoverageBalanceDef b = B(state);
        long p = outsourced ? b.OutsourceBreakdownPermille : 1000;
        p = tier >= 5 ? p * b.StudioBreakdownPermille / 1000 : p;
        return (int)p;
    }

    /// <summary>80%：打码的口碑扣罚（‰，正数）。</summary>
    public static int CensorPenalty(GameState state, int penalty) =>
        Has(state, Quality, 4) ? penalty * B(state).CensorPenaltyPermille / 1000 : penalty;

    // ---- 人力部：五档 ----

    /// <summary>
    /// 20%：候选人主维度天赋上限的区间（真实值 ± 半宽内偏移，按候选人 id 定，不抽随机数）。不够 20% / 知名老手（不抽天赋）= null。
    /// </summary>
    public static (int Min, int Max)? PotentialRange(GameState state, TalentCandidate c)
    {
        if (!Has(state, Hr, 1))
        {
            return null;
        }

        int half = B(state).PotentialRangeHalfWidth;
        int potential = c.Employee.Potential.Get(TalentSystem.MainDimension(state, c.Employee.JobId));
        int offset = half == 0 ? 0 : (int)((uint)(c.Id * 2654435761u) % (uint)(half * 2 + 1)) - half;
        int center = potential + offset;
        return (Math.Max(0, center - half), Math.Min(100, center + half));
    }

    /// <summary>40%：忠诚显示准确数字（0～100）；不够只给「低 / 中 / 高」。</summary>
    public static bool LoyaltyVisible(GameState state) => Has(state, Hr, 2);

    public static string LoyaltyText(GameState state, Employee e)
    {
        if (LoyaltyVisible(state))
        {
            return (e.Loyalty / 10).ToString();
        }

        CoverageBalanceDef b = B(state);
        return e.Loyalty < b.LoyaltyLow ? "低" : e.Loyalty >= b.LoyaltyHigh ? "高" : "中";
    }

    /// <summary>60%：事件扣忠诚（负数）打折；加忠诚不变。</summary>
    public static int LoyaltyDelta(GameState state, int delta) =>
        delta < 0 && Has(state, Hr, 3) ? delta * B(state).LoyaltyLossPermille / 1000 : delta;

    /// <summary>60%：涨了几点会要求加薪。</summary>
    public static int RaiseGap(GameState state) =>
        Has(state, Hr, 3) ? Math.Max(state.Data.Balance.Talent.RaiseGap, B(state).RaiseGapHr) : state.Data.Balance.Talent.RaiseGap;

    /// <summary>80%：签约金 / 招聘费打折。</summary>
    public static int SigningFee(GameState state, int fee) =>
        fee > 0 && Has(state, Hr, 4) ? (int)((long)fee * B(state).SigningPermille / 1000) : fee;

    /// <summary>100%：解雇时同组士气打击。</summary>
    public static int FireMoraleHit(GameState state, int hit) =>
        Has(state, Hr, 5) ? hit * B(state).FireMoralePermille / 1000 : hit;

    // ---- 人力部：猎头 ----

    public static HeadhuntTierDef? HeadhuntTier(GameState state, string tierId) => B(state).HeadhuntTiers.Find(h => h.Tier == tierId);

    public static string? ValidateHeadhunt(GameState state, int teamId, string jobId, string tierId)
    {
        Team? team = state.GetTeam(teamId);
        if (!IsKind(state, team, Hr))
        {
            return "只有人力部能找猎头。";
        }

        if (team!.HeadhuntJob is not null)
        {
            return $"{team.Name}已经在找人了，一次只能下一单。";
        }

        if (state.Data.GetJob(jobId) is null)
        {
            return $"没有这个职种：{jobId}";
        }

        HeadhuntTierDef? tier = HeadhuntTier(state, tierId);
        if (tier is null)
        {
            return $"猎头不找这一档：{tierId}";
        }

        if (!state.Employees.Exists(e => e.TeamId == team.Id && e.LeaveWeeks <= 0))
        {
            return $"{team.Name}还没有人。";
        }

        return BankSystem.CanSpend(state, EraSystem.Cost(state, tier.Cost), "付猎头费");
    }

    /// <summary>下猎头单：费用当场付清，之后每周判一次。</summary>
    public static void StartHeadhunt(GameState state, int teamId, string jobId, string tierId)
    {
        string? error = ValidateHeadhunt(state, teamId, jobId, tierId);
        if (error is not null)
        {
            throw new ArgumentException(error);
        }

        Team team = state.GetTeam(teamId)!;
        state.Funds -= EraSystem.Cost(state, HeadhuntTier(state, tierId)!.Cost);
        team.HeadhuntJob = jobId;
        team.HeadhuntTier = tierId;
        team.HeadhuntWeeks = 0;
    }

    /// <summary>撤单：费用不退。</summary>
    public static void CancelHeadhunt(GameState state, int teamId)
    {
        Team? team = state.GetTeam(teamId);
        if (!IsKind(state, team, Hr) || team!.HeadhuntJob is null)
        {
            throw new ArgumentException("这个部门没有在找人。");
        }

        team.HeadhuntJob = null;
        team.HeadhuntTier = null;
        team.HeadhuntWeeks = 0;
    }

    /// <summary>每周成功率‰ = 档次基础 × 人事平均读数 ÷ headhuntBaseSkill（封顶 1000）。没人 = 0。</summary>
    public static int HeadhuntChance(GameState state, Team team)
    {
        HeadhuntTierDef? tier = team.HeadhuntTier is null ? null : HeadhuntTier(state, team.HeadhuntTier);
        if (tier is null || Average(state, team) is not (int skill, int _))
        {
            return 0;
        }

        return (int)Math.Min(1000, (long)tier.Chance * skill / Math.Max(1, B(state).HeadhuntBaseSkill));
    }

    private static void RunHeadhunt(GameState state, Team team)
    {
        TalentTierDef? tier = state.Data.Balance.Talent.Tiers.Find(t => t.Id == team.HeadhuntTier);
        if (tier is null || state.Data.GetJob(team.HeadhuntJob!) is null)
        {
            team.HeadhuntJob = null;
            team.HeadhuntTier = null;
            team.HeadhuntWeeks = 0;
            return;
        }

        team.HeadhuntWeeks++;
        Rng rng = LocalRng(state, team, 0x77);
        if (!rng.ChancePermille(HeadhuntChance(state, team)))
        {
            return;
        }

        int weeks = B(state).HeadhuntListedWeeks;
        TalentCandidate c = TalentSystem.GenerateCandidate(state, rng, tier, state.WeekIndex + weeks, team.HeadhuntJob!);
        c.Exclusive = true;
        c.ExpiresWeek = state.WeekIndex + weeks;
        state.Candidates.Add(c);
        state.PendingEvents.Add(new HeadhuntFoundEvent(state.WeekIndex, c.Id, c.Employee.Name, c.Employee.JobId, tier.Id, weeks));
        team.HeadhuntJob = null;
        team.HeadhuntTier = null;
        team.HeadhuntWeeks = 0;
    }

    // ---- 旧档 ----

    /// <summary>
    /// v37 及以前读档（v0.40）：开了研究、建过培养室的局 → 人力部记为已研究；还没有人力部就补建一个空的（容量 4，不收钱），
    /// 原培养室留作培训班。不开研究的局培养室照旧独立，不动。
    /// </summary>
    public static void MigrateLegacy(GameState state)
    {
        if (!ResearchSystem.Active(state) || !state.Teams.Exists(t => GrowthSystem.IsTrainingRoom(state, t)))
        {
            return;
        }

        ResearchDef? item = state.Data.Research.Find(r => r.Kind == ResearchKinds.Department && ContentIds.Qualify(r.Target) == ContentIds.Qualify("hr-dept"));
        if (item is not null && !state.Research!.Done.Contains(item.Id))
        {
            state.Research.Done.Add(item.Id);
        }

        DepartmentDef? hr = state.Data.Departments.Find(d => d.Coverage == Hr);
        if (hr is not null && !state.Teams.Exists(t => IsKind(state, t, Hr)))
        {
            Team team = state.AddTeam(hr.Name, 4);
            team.DepartmentTypeId = hr.Id;
        }
    }
}
