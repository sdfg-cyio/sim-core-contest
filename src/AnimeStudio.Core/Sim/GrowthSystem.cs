using System;
using System.Collections.Generic;
using AnimeStudio.Core.Data;
using AnimeStudio.Core.Model;

namespace AnimeStudio.Core.Sim;

/// <summary>
/// 员工成长（v0.24.1，全程整数，不抽随机数）。两条硬约束防止练满：
///   1. 天赋上限（Employee.Potential，隐藏）：技能永远不超过；每点所需经验按 growthCost 曲线越往上越贵，离上限 ≤ nearCapGap 时再翻倍。
///      v0.40 取消 70 封顶：边干边学八项都练到天赋上限；评价 ≥ workBonusEvaluation 的作品完结，出过力的人那一维 +workBonus（额外加速）。
///      研究、交际、管理只在部门干活、培养室练时涨，制作组里干活不涨（v0.33）。
///   2. 衰退：入行满 declineYears 年后，每年第一周所有维度 −1（技能和上限一起）；进修可以抵消。
/// 边干边学：本周在某一维干了活（工序贡献 / 工程包 / 外单）→ 经验 += growthExp × 带教倍率；攒满 growthCost(技能) 技能 +1。
/// 培养室 / 培训班（部门 Training，v0.27.4 改）：成员不干活，按团队课程 + 档次学（花钱买时间：学费、经验倍率、周数），
/// 一直练到天赋上限，没有讲师；一期结业回原团队，忠诚 +。v0.40 开研究的局归人力部管（名额、潜力课见 CoverageSystem）：
/// 潜力课只有名师档，结业时主维度天赋上限 + potentialGains[已上次数]，每多上一次抬得越少；不涨技能。
/// growthExp ≤ 0 时整个系统不做任何事。
/// </summary>
public static class GrowthSystem
{
    public const string Refresher = "refresher";

    public static bool Enabled(GameState state) => state.Data.Balance.Talent.GrowthEnabled;

    /// <summary>员工是否在培养室里。</summary>
    public static bool InTraining(GameState state, Employee e) => IsTrainingRoom(state, state.GetTeam(e.TeamId));

    /// <summary>培养室学员（v0.27.4 起没有讲师：培养室里的人都是学员）。</summary>
    public static bool IsTrainee(GameState state, Employee e) => InTraining(state, e);

    /// <summary>培养室这一期的档次（没设 / 找不到 = 第一档；没配档次 = null，走旧口径）。</summary>
    public static TrainingTierDef? TierOf(GameState state, Team? team)
    {
        List<TrainingTierDef> tiers = state.Data.Balance.Talent.TrainingTiers;
        if (tiers.Count == 0)
        {
            return null;
        }

        return tiers.Find(x => x.Id == team?.CourseTier) ?? tiers[0];
    }

    /// <summary>一期多少周。</summary>
    public static int TrainingWeeks(GameState state, Team? team) => TierOf(state, team)?.Weeks ?? state.Data.Balance.Talent.TrainingWeeks;

    /// <summary>学员每周的学费（万，随年代涨；进修课程也收）。不是学员 = 0。</summary>
    public static long TrainingFee(GameState state, Employee e) =>
        IsTrainee(state, e) && TierOf(state, state.GetTeam(e.TeamId)) is TrainingTierDef tier ? EraSystem.Cost(state, tier.Fee) : 0;

    public static bool IsTrainingRoom(GameState state, Team? team) =>
        team?.DepartmentTypeId is string type && state.Data.GetDepartment(type) is { Training: true };

    /// <summary>每周（流水线之后、工程包结算之前）：边干边学、培养室、年初衰退、季度成长报告。</summary>
    public static void RunWeek(GameState state)
    {
        if (!Enabled(state))
        {
            return;
        }

        TalentBalanceDef t = state.Data.Balance.Talent;

        // 工程包、外单也算干活（工程包按部门技能维度，外单按各自主维度）。
        // v0.33：有副属性的部门（宣传部、新部门）经验按 departmentMainPermille 分给主 / 副两项（总量不变）。
        var split = new List<(int EmployeeId, string Dimension, int Permille)>();
        foreach (DepartmentJob job in state.DepartmentJobs)
        {
            if (job.Completed)
            {
                continue;
            }

            Team? team = state.GetTeam(job.TeamId);
            DepartmentDef? dept = team?.DepartmentTypeId is string type ? state.Data.GetDepartment(type) : null;
            if (dept is null)
            {
                continue;
            }

            foreach (int id in job.StaffIds)
            {
                if (dept.SubDimension.Length == 0)
                {
                    state.WeekWork.Add((id, dept.SkillDimension));
                    continue;
                }

                int main = state.Data.Balance.DepartmentMainPermille;
                split.Add((id, dept.SkillDimension, main));
                split.Add((id, dept.SubDimension, 1000 - main));
            }
        }

        foreach (ContractJob c in state.Contracts)
        {
            foreach (int id in c.StaffIds)
            {
                Employee? e = state.Employees.Find(x => x.Id == id);
                if (e is not null)
                {
                    state.WeekWork.Add((id, TalentSystem.MainDimension(state, e.JobId)));
                }
            }
        }

        // v0.34：研究部在岗成员（开着研究、队列里有活）也算干活，经验同样按主 / 副分。
        if (ResearchSystem.Active(state) && state.Research!.Queue.Count > 0)
        {
            int main = state.Data.Balance.DepartmentMainPermille;
            foreach ((Employee e, DepartmentDef dept) in ResearchSystem.Researchers(state))
            {
                split.Add((e.Id, dept.SkillDimension, dept.SubDimension.Length == 0 ? 1000 : main));
                if (dept.SubDimension.Length > 0)
                {
                    split.Add((e.Id, dept.SubDimension, 1000 - main));
                }
            }
        }

        var worked = new List<(int EmployeeId, string Dimension)>(state.WeekWork);
        foreach ((int id, string dim, int _) in split)
        {
            worked.Add((id, dim));
        }

        worked.Sort((a, b) => a.EmployeeId != b.EmployeeId ? a.EmployeeId.CompareTo(b.EmployeeId) : string.CompareOrdinal(a.Dimension, b.Dimension));
        var permilles = new Dictionary<(int, string), int>();
        foreach ((int id, string dim, int permille) in split)
        {
            permilles[(id, dim)] = permilles.TryGetValue((id, dim), out int p) ? p + permille : permille;
        }

        var gained = new HashSet<(int, string)>();
        foreach ((int id, string dim) in worked)
        {
            Employee? e = state.Employees.Find(x => x.Id == id);
            if (e is null || InTraining(state, e) || !gained.Add((id, dim)))
            {
                continue;
            }

            long exp = (long)t.GrowthExp * MentorFactor(state, e, dim) / 1000;
            if (!state.WeekWork.Contains((id, dim)) && permilles.TryGetValue((id, dim), out int share))
            {
                exp = exp * Math.Min(1000, share) / 1000;
            }

            Gain(state, e, dim, exp, int.MaxValue);
        }

        // 制作班有作品在做、但这周轮不到自己那道工序的人（编剧、演出常见）：在现场看着也学一点（idleExp‰）。
        if (t.IdleExp > 0)
        {
            var busyIds = new HashSet<int>();
            foreach ((int id, string _) in worked)
            {
                busyIds.Add(id);
            }

            foreach (Employee e in state.Employees)
            {
                Team? team = state.GetTeam(e.TeamId);
                if (busyIds.Contains(e.Id) || team is null || team.IsDepartment || e.LeaveWeeks > 0 || TalentSystem.IsOnContract(state, e.Id)
                    || !state.Works.Exists(w => w.TeamId == team.Id && !w.Evaluated && !w.Episodes.TrueForAll(x => x.QualitySettled)))
                {
                    continue;
                }

                string dim = TalentSystem.MainDimension(state, e.JobId);
                Gain(state, e, dim, (long)t.GrowthExp * t.IdleExp / 1000 * MentorFactor(state, e, dim) / 1000, int.MaxValue);
            }
        }

        RunTraining(state);
        if (GameClock.GetDate(state.WeekIndex, state.StartYear) is { Month: 1, WeekOfMonth: 1 } && state.WeekIndex > 0)
        {
            Decline(state);
        }

        if (state.WeekIndex > 0 && state.WeekIndex % 12 == 0)
        {
            Report(state);
        }
    }

    /// <summary>
    /// 攒经验：技能到 cap（或天赋上限）就不再加。返回涨了几点。
    /// </summary>
    public static int Gain(GameState state, Employee e, string dim, long exp, int cap)
    {
        TalentBalanceDef t = state.Data.Balance.Talent;
        int limit = Math.Min(cap, e.Potential.Get(dim));
        int skill = e.Skills.Get(dim);
        if (skill >= limit || exp <= 0)
        {
            return 0;
        }

        long pool = e.Experience.Get(dim) + exp;
        int gained = 0;
        while (skill < limit)
        {
            long cost = t.GrowthCost.Count >= 2 ? Capacity.Interpolate(t.GrowthCost, skill) : 1000;
            if (e.Potential.Get(dim) - skill <= t.NearCapGap)
            {
                cost = cost * t.NearCapFactor / 1000;
            }

            if (pool < cost)
            {
                break;
            }

            pool -= cost;
            skill++;
            gained++;
        }

        e.Skills.Set(dim, skill);
        e.Experience.Set(dim, skill >= limit ? 0 : (int)Math.Min(int.MaxValue, pool));
        return gained;
    }

    /// <summary>带教倍率‰：带「带新人」特质的班长比自己高 mentorGap 以上 → mentorTraitFactor；同队有人高 mentorGap 以上 → mentorFactor。</summary>
    public static int MentorFactor(GameState state, Employee e, string dim)
    {
        TalentBalanceDef t = state.Data.Balance.Talent;
        int mine = e.Skills.Get(dim);
        Team? team = state.GetTeam(e.TeamId);
        Employee? leader = team is null ? null : state.Employees.Find(x => x.Id == team.LeaderId);
        if (leader is not null && leader.Id != e.Id && leader.Traits.Contains(t.MentorTrait) && leader.Skills.Get(dim) - mine >= t.MentorGap)
        {
            return t.MentorTraitFactor;
        }

        foreach (Employee peer in state.Employees)
        {
            if (peer.Id != e.Id && peer.TeamId == e.TeamId && e.TeamId != Team.NoTeam && peer.Skills.Get(dim) - mine >= t.MentorGap)
            {
                return t.MentorFactor;
            }
        }

        return 1000;
    }

    // ---- 培养室 ----

    private static void RunTraining(GameState state)
    {
        TalentBalanceDef t = state.Data.Balance.Talent;
        foreach (Team team in state.Teams)
        {
            if (!IsTrainingRoom(state, team) || team.Course is null)
            {
                continue;
            }

            TrainingTierDef? tier = TierOf(state, team);
            int weeks = TrainingWeeks(state, team);
            var trainees = state.Employees.FindAll(x => x.TeamId == team.Id && x.LeaveWeeks <= 0);
            trainees.Sort((a, b) => a.Id.CompareTo(b.Id));
            foreach (Employee e in trainees)
            {
                e.TrainingWeeks++;
                if (team.Course == Refresher)
                {
                    // 进修：不涨技能，攒够 refresherWeeks 周抵消一年衰退。
                    if (CareerYears(state, e) >= t.RefresherYears)
                    {
                        e.RefresherWeeks++;
                        if (e.RefresherWeeks >= t.RefresherWeeks)
                        {
                            e.RefresherWeeks = 0;
                            e.DeclineShield++;
                        }
                    }
                }
                else if (team.Course != CoverageSystem.PotentialCourse) // v0.40 潜力课不涨技能，结业时抬上限
                {
                    // v0.27.4：档次定经验倍率；一直练到天赋上限（Gain 里封顶），不再看讲师。
                    Gain(state, e, team.Course, (long)t.GrowthExp * (tier?.Exp ?? 2500) / 1000, int.MaxValue);
                }

                if (e.TrainingWeeks >= weeks)
                {
                    Graduate(state, e, team);
                }
            }
        }
    }

    private static void Graduate(GameState state, Employee e, Team room)
    {
        TalentBalanceDef t = state.Data.Balance.Talent;
        int to = state.GetTeam(e.TrainingFrom) is Team back && !IsTrainingRoom(state, back) && state.CountMembers(back.Id) < back.RoomCapacity ? back.Id : Team.NoTeam;
        string course = room.Course ?? string.Empty;
        if (course == CoverageSystem.PotentialCourse)
        {
            // v0.40 潜力课：主维度天赋上限 + potentialGains[已上次数]（超出按最后一项），封顶 100。上限隐藏，结业报告不报数。
            List<int> gains = state.Data.Balance.Coverage.PotentialGains;
            string main = TalentSystem.MainDimension(state, e.JobId);
            int gain = gains.Count == 0 ? 0 : gains[Math.Min(e.PotentialClasses, gains.Count - 1)];
            e.Potential.Set(main, Math.Min(100, e.Potential.Get(main) + gain));
            e.PotentialClasses++;
            e.PlateauNoted = false;
        }

        int before = e.TrainingStartSkill;
        int after = course is Refresher or CoverageSystem.PotentialCourse ? 0 : e.Skills.Get(course);
        e.TeamId = to;
        e.Loyalty = Math.Min(1000, e.Loyalty + t.TrainingLoyalty);
        e.TrainingFrom = 0;
        e.TrainingWeeks = 0;
        e.TrainingStartSkill = 0;
        state.PendingEvents.Add(new TrainingFinishedEvent(state.WeekIndex, e.Id, e.Name, course, before, after, to == Team.NoTeam));
    }

    /// <summary>调动后（MoveEmployeeToTeamCommand）：进培养室记来处；提前叫回清空进度（经验保留）。</summary>
    public static void OnMoved(GameState state, Employee e, int fromTeamId)
    {
        Team? to = state.GetTeam(e.TeamId);
        if (IsTrainingRoom(state, to))
        {
            if (!IsTrainingRoom(state, state.GetTeam(fromTeamId)))
            {
                e.TrainingFrom = fromTeamId;
                e.TrainingWeeks = 0;
                e.TrainingStartSkill = to!.Course is string c && Dimensions.IsDepartmentSkill(c) ? e.Skills.Get(c) : 0;
            }

            return;
        }

        e.TrainingFrom = 0;
        e.TrainingWeeks = 0;
        e.TrainingStartSkill = 0;
    }

    /// <summary>换档次（v0.27.4）：已经在练的人进度保留，按新档次的周数结业。</summary>
    public static void SetCourseTier(GameState state, int teamId, string tierId)
    {
        Team team = state.GetTeam(teamId) ?? throw new ArgumentException("没有这个团队。");
        if (!IsTrainingRoom(state, team))
        {
            throw new ArgumentException($"{team.Name} 不是培养室。");
        }

        if (!state.Data.Balance.Talent.TrainingTiers.Exists(x => x.Id == tierId))
        {
            throw new ArgumentException($"没有这个培养档次：{tierId}");
        }

        if (team.Course == CoverageSystem.PotentialCourse && tierId != CoverageSystem.MasterTier)
        {
            throw new ArgumentException("潜力课只有名师班，先换课程。");
        }

        team.CourseTier = tierId;
    }

    public static void SetCourse(GameState state, int teamId, string course)
    {
        Team team = state.GetTeam(teamId) ?? throw new ArgumentException("没有这个团队。");
        if (!IsTrainingRoom(state, team))
        {
            throw new ArgumentException($"{team.Name} 不是培养室。");
        }

        bool potential = course == CoverageSystem.PotentialCourse;
        if (course != Refresher && !potential && !Dimensions.IsDepartmentSkill(course))
        {
            throw new ArgumentException($"没有这个课程：{course}");
        }

        if (potential && !state.Data.Balance.Talent.TrainingTiers.Exists(x => x.Id == CoverageSystem.MasterTier))
        {
            throw new ArgumentException("没有名师班，开不了潜力课。");
        }

        if (team.Course == course)
        {
            return;
        }

        team.Course = course;
        if (potential)
        {
            team.CourseTier = CoverageSystem.MasterTier; // v0.40：潜力课只有名师班
        }

        foreach (Employee e in state.Employees)
        {
            if (e.TeamId == team.Id)
            {
                e.TrainingWeeks = 0; // 换课程 = 重新开一期
                e.TrainingStartSkill = Dimensions.IsDepartmentSkill(course) ? e.Skills.Get(course) : 0;
            }
        }
    }

    // ---- 好作品、衰退 ----

    /// <summary>作品完结（WorkEvaluationSystem 调用）：评价 ≥ workBonusEvaluation → 本作出过力的人那一维 +workBonus（不超过天赋上限；v0.40 起不限 70 以上）。</summary>
    public static void OnWorkEvaluated(GameState state, AnimeWork work)
    {
        TalentBalanceDef t = state.Data.Balance.Talent;
        if (!Enabled(state) || work.Evaluation < t.WorkBonusEvaluation)
        {
            return;
        }

        var done = new HashSet<(int, string)>();
        foreach (Episode episode in work.Episodes)
        {
            foreach (ProcessState process in episode.Processes)
            {
                ProcessDef? def = state.Data.GetProcess(process.ProcessId);
                if (def is null)
                {
                    continue;
                }

                foreach (Contribution c in process.Contributions)
                {
                    if (!c.IsOutsourced)
                    {
                        done.Add((c.EmployeeId, def.SkillDimension));
                    }
                }
            }
        }

        var list = new List<(int Id, string Dim)>(done);
        list.Sort((a, b) => a.Id != b.Id ? a.Id.CompareTo(b.Id) : string.CompareOrdinal(a.Dim, b.Dim));
        foreach ((int id, string dim) in list)
        {
            Employee? e = state.Employees.Find(x => x.Id == id);
            int skill = e?.Skills.Get(dim) ?? 0;
            if (e is not null && skill < e.Potential.Get(dim))
            {
                e.Skills.Set(dim, Math.Min(e.Potential.Get(dim), skill + t.WorkBonus));
            }
        }
    }

    public static int CareerYears(GameState state, Employee e) => e.CareerStartYear <= 0 ? 0 : EraSystem.Year(state) - e.CareerStartYear;

    private static IReadOnlyList<string> AllDimensions => Dimensions.AllEight;

    private static void Decline(GameState state)
    {
        TalentBalanceDef t = state.Data.Balance.Talent;
        foreach (Employee e in state.Employees)
        {
            if (CareerYears(state, e) < t.DeclineYears)
            {
                continue;
            }

            if (e.DeclineShield > 0)
            {
                e.DeclineShield--;
                continue;
            }

            foreach (string dim in AllDimensions)
            {
                int s = e.Skills.Get(dim);
                if (s > 0)
                {
                    e.Skills.Set(dim, s - 1);
                }

                e.Potential.Set(dim, Math.Max(0, e.Potential.Get(dim) - 1));
            }

            state.PendingEvents.Add(new GrowthNoteEvent(state.WeekIndex, e.Id, e.Name, GrowthNoteEvent.Declined, TalentSystem.MainDimension(state, e.JobId), -1));
        }
    }

    /// <summary>每 12 周：主技能涨了的人报一条「作画 +2」；接近上限、这一季没涨的人提示一次瓶颈。</summary>
    private static void Report(GameState state)
    {
        TalentBalanceDef t = state.Data.Balance.Talent;
        foreach (Employee e in state.Employees)
        {
            string dim = TalentSystem.MainDimension(state, e.JobId);
            int skill = e.Skills.Get(dim);
            if (e.ReportedSkill <= 0)
            {
                e.ReportedSkill = skill;
                continue;
            }

            if (skill > e.ReportedSkill)
            {
                state.PendingEvents.Add(new GrowthNoteEvent(state.WeekIndex, e.Id, e.Name, GrowthNoteEvent.Grew, dim, skill - e.ReportedSkill));
            }
            else if (!e.PlateauNoted && e.Potential.Get(dim) - skill <= t.NearCapGap)
            {
                e.PlateauNoted = true;
                state.PendingEvents.Add(new GrowthNoteEvent(state.WeekIndex, e.Id, e.Name, GrowthNoteEvent.Plateau, dim, 0));
            }

            e.ReportedSkill = skill;
        }
    }

    // ---- 转职 ----

    public static string? ValidateJobChange(GameState state, int employeeId, string jobId)
    {
        Employee? e = state.Employees.Find(x => x.Id == employeeId);
        if (e is null)
        {
            return "没有这名员工。";
        }

        JobChangeDef? route = state.Data.Balance.Talent.JobChanges.Find(r => r.From == e.JobId && r.To == jobId);
        if (route is null)
        {
            return $"{state.Data.GetJob(e.JobId)?.Name} 不能直接转成 {state.Data.GetJob(jobId)?.Name ?? jobId}。";
        }

        string dim = TalentSystem.MainDimension(state, jobId);
        if (e.Skills.Get(dim) < route.Min)
        {
            return $"{e.Name} 的{TalentSystem.DimensionName(dim)}还不到 {route.Min}。";
        }

        if (DepartmentSystem.IsBusy(state, e.Id) || TalentSystem.IsOnContract(state, e.Id))
        {
            return $"{e.Name} 正在做工程包 / 外单。";
        }

        Team? team = state.GetTeam(e.TeamId);
        DepartmentDef? dept = team?.DepartmentTypeId is string type ? state.Data.GetDepartment(type) : null;
        if (dept is not null && !dept.Training && !dept.Jobs.Contains(jobId))
        {
            return $"{dept.Name}不收{state.Data.GetJob(jobId)?.Name}，先调出来。";
        }

        return null;
    }

    /// <summary>转职：工资按新职种重定（不降），定薪技能随之更新。</summary>
    public static void ChangeJob(GameState state, int employeeId, string jobId)
    {
        string? error = ValidateJobChange(state, employeeId, jobId);
        if (error is not null)
        {
            throw new ArgumentException(error);
        }

        Employee e = state.Employees.Find(x => x.Id == employeeId)!;
        e.JobId = jobId;
        e.WeeklySalary = Math.Max(e.WeeklySalary, EconomySystem.MarketSalary(state, e));
        e.SalarySkill = e.Skills.Get(TalentSystem.MainDimension(state, jobId));
        e.ReportedSkill = e.SalarySkill;
        e.PlateauNoted = false;
    }

    /// <summary>能转去的职种（界面用）。</summary>
    public static List<JobChangeDef> RoutesFrom(GameState state, Employee e) =>
        state.Data.Balance.Talent.JobChanges.FindAll(r => r.From == e.JobId);
}
