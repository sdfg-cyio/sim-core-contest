using System;
using System.Collections.Generic;
using AnimeStudio.Core.Data;
using AnimeStudio.Core.Model;

namespace AnimeStudio.Core.Sim;

/// <summary>
/// 专业部门与工程包（v0.14，设计 §4.4.1）。部门不给作品提供产能，而是交付「工程包」：
///   下单（StartPackageCommand）：付清预算（同题材有部门资产时打折）、按技能从高到低锁定空闲成员；
///   每周（Simulation：流水线之后、档期之前）：进行中的包剩余周数 −1，归零那周结算；
///   结算：成功度‰ = 参与成员该部门维度平均技能 × 1000 ÷ 60，± 按平均稳定性的波动（× volatilityPermille），抽 PipelineRng；
///         效果 × 成功度 ÷ 1000 作用到作品（见 PackageEffects）；部门名声 + 成功度 ÷ 10；留资产的包资产等级 +1。
///   目标话在结算前已交片的，效果落空（时间就是代价）。
/// 部门成员不进流水线人员池，工资照发（计入工作室开销）；工程包预算计入作品成本。
/// </summary>
public static class DepartmentSystem
{
    /// <summary>成员技能 60 = 成功度 1000‰。</summary>
    public const int BaselineSkill = 60;

    /// <summary>每级资产的预算折扣‰，封顶 MaxAssetDiscount。</summary>
    public const int AssetDiscountPerLevel = 100;

    public const int MaxAssetDiscount = 300;

    public static void RunWeek(GameState state)
    {
        foreach (DepartmentJob job in state.DepartmentJobs)
        {
            if (job.Completed || job.StartWeek >= state.WeekIndex)
            {
                continue; // 下单当周不算一周
            }

            job.WeeksLeft--;
            if (job.WeeksLeft <= 0)
            {
                Complete(state, job);
            }
        }
    }

    /// <summary>下单校验。通过返回 null，否则返回原因。</summary>
    public static string? Validate(GameState state, int teamId, string packageId, int workId, IReadOnlyList<int> episodeIds)
    {
        Team? team = state.GetTeam(teamId);
        PackageDef? package = state.Data.GetPackage(packageId);
        AnimeWork? work = state.Works.Find(w => w.Id == workId);
        if (team is null || !team.IsDepartment)
        {
            return $"团队 {teamId} 不是专业部门。";
        }

        if (package is null)
        {
            return $"工程包不存在：{packageId}";
        }

        if (work is null)
        {
            return $"作品不存在：{workId}";
        }

        if (package.Department != team.DepartmentTypeId)
        {
            return $"{package.Name} 要由 {state.Data.GetDepartment(package.Department)?.Name ?? package.Department} 来做。";
        }

        if (package.Phase == PackagePhases.PostAir ? !work.Evaluated : work.Evaluated)
        {
            return package.Phase == PackagePhases.PostAir ? $"{package.Name} 只能在作品完结后下单。" : "作品已经完结。";
        }

        if (package.BeforeProcess.Length > 0 && StartedProcess(work, package.BeforeProcess))
        {
            return $"{package.Name} 必须在 {state.Data.GetProcess(package.BeforeProcess)?.Name ?? package.BeforeProcess} 开工前下单。";
        }

        if (state.DepartmentJobs.Exists(j => !j.Completed && j.PackageId == package.Id && j.WorkId == work.Id))
        {
            return $"《{work.Title}》的 {package.Name} 已经在做了。";
        }

        if (package.Target == PackageTargets.Episodes)
        {
            if (episodeIds.Count < 1 || episodeIds.Count > package.MaxTargets)
            {
                return $"{package.Name} 要指定 1～{package.MaxTargets} 话，当前 {episodeIds.Count} 话。";
            }

            for (int i = 0; i < episodeIds.Count; i++)
            {
                Episode? ep = work.Episodes.Find(e => e.EpisodeId == episodeIds[i]);
                if (ep is null || ep.EpisodeNo <= 0 || ep.DeliveryStatus != DeliveryStatus.InProduction)
                {
                    return $"EpisodeId {episodeIds[i]} 不是《{work.Title}》制作中的正片。";
                }

                for (int j = 0; j < i; j++)
                {
                    if (episodeIds[j] == episodeIds[i])
                    {
                        return $"重复指定了 EpisodeId {episodeIds[i]}。";
                    }
                }
            }
        }
        else if (episodeIds.Count > 0)
        {
            return $"{package.Name} 作用于整部作品，不用指定话。";
        }

        int free = FreeMembers(state, team).Count;
        return free < package.Staff ? $"{team.Name} 空闲成员 {free} 人，{package.Name} 需要 {package.Staff} 人。" : null;
    }

    /// <summary>下单（校验失败抛 ArgumentException）：付预算、锁定成员、发 PackageStartedEvent。</summary>
    public static DepartmentJob Start(GameState state, int teamId, string packageId, int workId, IReadOnlyList<int> episodeIds)
    {
        string? error = Validate(state, teamId, packageId, workId, episodeIds);
        if (error is not null)
        {
            throw new ArgumentException(error);
        }

        Team team = state.GetTeam(teamId)!;
        PackageDef package = state.Data.GetPackage(packageId)!;
        AnimeWork work = state.Works.Find(w => w.Id == workId)!;
        List<Employee> staff = FreeMembers(state, team).GetRange(0, package.Staff);

        int units = package.Target == PackageTargets.Episodes ? episodeIds.Count : 1;
        int cost = (int)((long)package.Cost * units * (1000 - AssetDiscount(state, team.Id, package, work)) / 1000);
        int nextId = 1;
        foreach (DepartmentJob existing in state.DepartmentJobs)
        {
            nextId = Math.Max(nextId, existing.Id + 1);
        }

        var job = new DepartmentJob
        {
            Id = nextId,
            PackageId = package.Id,
            TeamId = team.Id,
            WorkId = work.Id,
            StartWeek = state.WeekIndex,
            WeeksLeft = package.Weeks,
            Cost = cost,
        };
        job.EpisodeIds.AddRange(episodeIds);
        foreach (Employee e in staff)
        {
            job.StaffIds.Add(e.Id);
        }

        state.DepartmentJobs.Add(job);
        long before = state.Funds;
        state.Funds -= cost;
        work.Cost += cost;
        if (before >= 0 && state.Funds < 0)
        {
            state.PendingEvents.Add(new FundsNegativeEvent(state.WeekIndex, state.Funds));
        }

        state.PendingEvents.Add(new PackageStartedEvent(state.WeekIndex, job.Id, package.Id, package.Name, team.Name, work.Title, cost, package.Weeks));
        return job;
    }

    /// <summary>部门的空闲成员（在队、未休假、没有被进行中的包占用），按该部门维度技能降序、Id 升序。</summary>
    public static List<Employee> FreeMembers(GameState state, Team team)
    {
        DepartmentDef? def = team.DepartmentTypeId is null ? null : state.Data.GetDepartment(team.DepartmentTypeId);
        var free = new List<Employee>();
        foreach (Employee e in state.Employees)
        {
            if (e.TeamId == team.Id && e.LeaveWeeks == 0 && !IsBusy(state, e.Id))
            {
                free.Add(e);
            }
        }

        string dimension = def?.SkillDimension ?? Dimensions.Animation;
        free.Sort((a, b) =>
        {
            int c = b.Skills.Get(dimension).CompareTo(a.Skills.Get(dimension));
            return c != 0 ? c : a.Id.CompareTo(b.Id);
        });
        return free;
    }

    public static bool IsBusy(GameState state, int employeeId) =>
        state.DepartmentJobs.Exists(j => !j.Completed && j.StaffIds.Contains(employeeId));

    /// <summary>资产折扣‰：本作任一题材下，这个部门做过这个包的资产等级 × 100，封顶 300。</summary>
    public static int AssetDiscount(GameState state, int teamId, PackageDef package, AnimeWork work)
    {
        if (package.Asset.Length == 0)
        {
            return 0;
        }

        int best = 0;
        foreach (DepartmentAsset asset in state.DepartmentAssets)
        {
            if (asset.TeamId == teamId && asset.PackageId == package.Id && work.ElementIds.Contains(asset.ElementId))
            {
                best = Math.Max(best, asset.Level);
            }
        }

        return Math.Min(MaxAssetDiscount, best * AssetDiscountPerLevel);
    }

    private static void Complete(GameState state, DepartmentJob job)
    {
        job.Completed = true;
        PackageDef? package = state.Data.GetPackage(job.PackageId);
        AnimeWork? work = state.Works.Find(w => w.Id == job.WorkId);
        Team? team = state.GetTeam(job.TeamId);
        if (package is null || work is null || team is null)
        {
            return; // 配置或作品已不存在（读旧档）：只归档
        }

        job.Power = Power(state, job, package);
        int applied = 0;
        foreach (string text in package.Effects)
        {
            if (PackageEffects.TryParse(text, out PackageEffects.Parsed effect, out _))
            {
                applied += Apply(state, work, job, package, effect);
            }
        }

        team.Reputation = Math.Min(1000, team.Reputation + job.Power / 10);
        if (package.Asset.Length > 0)
        {
            foreach (string elementId in work.ElementIds)
            {
                DepartmentAsset? asset = state.DepartmentAssets.Find(a => a.TeamId == team.Id && a.PackageId == package.Id && a.ElementId == elementId);
                if (asset is null)
                {
                    asset = new DepartmentAsset { TeamId = team.Id, PackageId = package.Id, ElementId = elementId };
                    state.DepartmentAssets.Add(asset);
                }

                asset.Level++;
            }
        }

        state.PendingEvents.Add(new PackageCompletedEvent(state.WeekIndex, job.Id, package.Id, package.Name, team.Name, work.Title, job.Power, applied));
    }

    /// <summary>成功度‰：平均技能 × 1000 ÷ 60，波动 ±(1000 − 平均稳定性) × volatility ÷ 2000（抽 PipelineRng 一次）。</summary>
    private static int Power(GameState state, DepartmentJob job, PackageDef package)
    {
        DepartmentDef? def = state.Data.GetDepartment(package.Department);
        string dimension = def?.SkillDimension ?? Dimensions.Animation;
        long skill = 0;
        long stability = 0;
        int count = 0;
        foreach (int id in job.StaffIds)
        {
            Employee? e = state.Employees.Find(x => x.Id == id);
            if (e is not null)
            {
                skill += e.Skills.Get(dimension);
                stability += e.Stability;
                count++;
            }
        }

        if (count == 0)
        {
            return 0;
        }

        int basePower = (int)(skill * 1000 / (count * BaselineSkill));
        int amplitude = (int)((1000 - stability / count) * package.VolatilityPermille / 2000);
        int power = basePower + state.PipelineRng.Next(-amplitude, amplitude + 1);
        return Math.Max(0, Math.Min(2000, power));
    }

    /// <summary>应用一条效果，返回实际生效的话数（revenue 类为 1 / 0）。</summary>
    private static int Apply(GameState state, AnimeWork work, DepartmentJob job, PackageDef package, PackageEffects.Parsed effect)
    {
        long value = (long)effect.Value * job.Power / 1000;
        switch (effect.Verb)
        {
            case "workload":
            {
                int count = 0;
                foreach (Episode ep in Targets(work, job, package))
                {
                    ProcessState? p = ep.Processes.Find(x => x.ProcessId == effect.ProcessId);
                    if (p is not null && p.WorkloadDone == 0)
                    {
                        p.WorkloadTotal = Math.Max(1, (int)(p.WorkloadTotal + p.WorkloadTotal * Math.Max(-500, value) / 1000));
                        count++;
                    }
                }

                return count;
            }

            case "quality":
            {
                int count = 0;
                foreach (Episode ep in Targets(work, job, package))
                {
                    ProcessState? p = ep.Processes.Find(x => x.ProcessId == effect.ProcessId);
                    if (p is null || value <= 0)
                    {
                        continue;
                    }

                    if (p.IsCompleted)
                    {
                        p.Quality = Math.Min(100, p.Quality + (int)value);
                    }
                    else
                    {
                        p.PendingQualityBonus += (int)value;
                    }

                    count++;
                }

                return count;
            }

            case "revenue":
                AddRevenue(work, value);
                return value > 0 ? 1 : 0;

            case "breakdownFix":
            {
                int broken = work.Episodes.FindAll(e => e.EpisodeNo > 0 && e.Breakdown).Count;
                AddRevenue(work, value * broken);
                return broken;
            }

            default:
                return 0;
        }
    }

    /// <summary>目标话：episodes 目标 = 指定的话；work 目标 = 本作所有制作中的正片。已交片的话落空。</summary>
    private static IEnumerable<Episode> Targets(AnimeWork work, DepartmentJob job, PackageDef package)
    {
        foreach (Episode ep in work.Episodes)
        {
            bool targeted = package.Target == PackageTargets.Work ? ep.EpisodeNo > 0 : job.EpisodeIds.Contains(ep.EpisodeId);
            if (targeted && ep.DeliveryStatus == DeliveryStatus.InProduction)
            {
                yield return ep;
            }
        }
    }

    /// <summary>额外完结收益：未评价时累积到 PackageRevenueBonus（评价时并入）；已评价则并入完结收益继续分期。</summary>
    private static void AddRevenue(AnimeWork work, long amount)
    {
        if (amount <= 0)
        {
            return;
        }

        if (!work.Evaluated)
        {
            work.PackageRevenueBonus += amount;
            return;
        }

        work.CompletionRevenueTotal += amount;
        if (work.CompletionWeeksLeft <= 0)
        {
            work.CompletionWeeksLeft = 1;
        }
    }

    private static bool StartedProcess(AnimeWork work, string processId)
    {
        foreach (Episode ep in work.Episodes)
        {
            if (ep.EpisodeNo <= 0)
            {
                continue;
            }

            ProcessState? p = ep.Processes.Find(x => x.ProcessId == processId);
            if (p is not null && p.WorkloadDone > 0)
            {
                return true;
            }
        }

        return false;
    }
}
