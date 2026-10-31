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

        // v0.15 外单：先清掉过期邀约，再给有空闲成员的部门发新邀约（只消耗 EventRng；没有部门时不做任何事）。
        state.ExternalOffers.RemoveAll(o => o.ExpiresWeek < state.WeekIndex);
        GenerateOffers(state);
    }

    /// <summary>每季最后 busySeasonWeeks 周是旺季（别家赶开播，外单更多、更贵）。</summary>
    public static bool IsBusySeason(GameState state, int week)
    {
        int weeks = state.Data.Balance.BusySeasonWeeks;
        return weeks > 0 && (week - 1) % QuarterWeeks >= QuarterWeeks - weeks;
    }

    /// <summary>v0.29：包的单价 = packages.json 的 cost（2003 年物价）× 年代成本（和工资、外包、房租同口径）。</summary>
    public static long UnitCost(GameState state, PackageDef package) => EraSystem.Cost(state, package.Cost);

    /// <summary>一季 = 12 周（GameClock：1 月 4 周，一季 3 个月）。</summary>
    public const int QuarterWeeks = 12;

    private static void GenerateOffers(GameState state)
    {
        BalanceDef balance = state.Data.Balance;
        if (balance.ExternalOfferChance <= 0)
        {
            return;
        }

        bool busy = IsBusySeason(state, state.WeekIndex);
        foreach (Team team in state.Teams)
        {
            if (!team.IsDepartment || state.ExternalOffers.Exists(o => o.TeamId == team.Id))
            {
                continue; // 每个部门同时最多一张待接的邀约
            }

            // v0.23：宣传包不接外单（别家不会把宣传外包给你）。
            var menu = state.Data.Packages.FindAll(p => p.Department == team.DepartmentTypeId && p.Phase == PackagePhases.Production && p.Promo.Length == 0);
            int free = FreeMembers(state, team).Count;
            menu.RemoveAll(p => p.Staff > free);
            if (menu.Count == 0)
            {
                continue;
            }

            int chance = busy ? balance.ExternalOfferChance * balance.BusySeasonMultiplier / 1000 : balance.ExternalOfferChance;
            if (!state.EventRng.ChancePermille(chance))
            {
                continue;
            }

            PackageDef package = menu[state.EventRng.Next(menu.Count)];
            int units = package.Target == PackageTargets.Episodes ? state.EventRng.Next(1, package.MaxTargets + 1) : 1;
            long payout = UnitCost(state, package) * units * balance.ExternalMarkup / 1000
                * (1000 + (long)team.Reputation * balance.ExternalReputationPermille / 1000) / 1000;
            if (busy)
            {
                payout = payout * balance.BusySeasonMultiplier / 1000;
            }

            // 邀约 Id 从状态推导（不另存计数器）：待接邀约与已接单记录中的最大值 + 1。
            int nextId = 1;
            foreach (ExternalOffer o in state.ExternalOffers)
            {
                nextId = Math.Max(nextId, o.Id + 1);
            }

            foreach (DepartmentJob j in state.DepartmentJobs)
            {
                nextId = Math.Max(nextId, j.OfferId + 1);
            }

            var offer = new ExternalOffer
            {
                Id = nextId,
                TeamId = team.Id,
                PackageId = package.Id,
                Units = units,
                Payout = (int)payout,
                ExpiresWeek = state.WeekIndex + balance.ExternalOfferWeeks,
                BusySeason = busy,
            };
            state.ExternalOffers.Add(offer);
            state.PendingEvents.Add(new ExternalOfferEvent(state.WeekIndex, offer.Id, team.Name, package.Name, offer.Payout, package.Weeks, busy));
        }
    }

    /// <summary>接外单（v0.15）：人手够就开工，占用成员 package.weeks 周；预算由委托方出。不合法抛 ArgumentException。</summary>
    public static DepartmentJob AcceptOffer(GameState state, int offerId)
    {
        ExternalOffer offer = state.ExternalOffers.Find(o => o.Id == offerId)
            ?? throw new ArgumentException($"外单不存在或已过期：{offerId}");
        Team team = state.GetTeam(offer.TeamId) ?? throw new ArgumentException($"部门不存在：{offer.TeamId}");
        PackageDef package = state.Data.GetPackage(offer.PackageId) ?? throw new ArgumentException($"工程包不存在：{offer.PackageId}");
        List<Employee> free = FreeMembers(state, team);
        if (free.Count < package.Staff)
        {
            throw new ArgumentException($"{team.Name} 空闲成员 {free.Count} 人，这单需要 {package.Staff} 人。");
        }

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
            WorkId = 0,
            StartWeek = state.WeekIndex,
            WeeksLeft = package.Weeks,
            ExternalPayout = offer.Payout,
            OfferId = offer.Id,
        };
        foreach (Employee e in free.GetRange(0, package.Staff))
        {
            job.StaffIds.Add(e.Id);
        }

        state.DepartmentJobs.Add(job);
        state.ExternalOffers.Remove(offer);
        state.PendingEvents.Add(new PackageStartedEvent(state.WeekIndex, job.Id, package.Id, package.Name, team.Name, "外单", 0, package.Weeks));
        return job;
    }

    /// <summary>
    /// 外单交付：成功度 ≥ externalFullPayPower 拿全额，否则按比例；名声 + 成功度 ÷ 10，
    /// 低于 externalFailPower 时改为名声 −(externalFailPower − 成功度) ÷ 10（委托方不满）。
    /// </summary>
    private static void CompleteExternal(GameState state, DepartmentJob job, PackageDef package, Team team)
    {
        BalanceDef balance = state.Data.Balance;
        job.Power = Power(state, job, package);
        int paid = job.Power >= balance.ExternalFullPayPower
            ? job.ExternalPayout
            : (int)((long)job.ExternalPayout * job.Power / balance.ExternalFullPayPower);
        int reputation = job.Power >= balance.ExternalFailPower ? job.Power / 10 : -(balance.ExternalFailPower - job.Power) / 10;
        team.Reputation = Math.Max(0, Math.Min(1000, team.Reputation + reputation));
        state.Funds += paid;
        state.PendingEvents.Add(new ExternalContractCompletedEvent(state.WeekIndex, job.Id, team.Name, package.Name, job.Power, paid, reputation));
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

        // v0.23 宣传包：时机、前置（制作公告 / 声优）。
        string? promoError = PromotionSystem.Validate(state, package, work);
        if (promoError is not null)
        {
            return promoError;
        }

        int free = FreeMembers(state, team).Count;
        if (free < package.Staff)
        {
            return $"{team.Name} 空闲成员 {free} 人，{package.Name} 需要 {package.Staff} 人。";
        }

        // v0.29：超出银行额度时不能下单（钱不够可以透支，在额度内）。银行没启用时同 v0.28：不查资金。
        return BankSystem.Enabled(state) ? BankSystem.CanSpend(state, Cost(state, team, package, work, episodeIds.Count), $"下{package.Name}") : null;
    }

    /// <summary>下单实付（万）：单价 × 份数 × (1 − 资产折扣)。</summary>
    public static long Cost(GameState state, Team team, PackageDef package, AnimeWork work, int episodeCount)
    {
        int units = package.Target == PackageTargets.Episodes ? episodeCount : 1;
        return UnitCost(state, package) * units * (1000 - AssetDiscount(state, team.Id, package, work)) / 1000;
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

        int cost = (int)Cost(state, team, package, work, episodeIds.Count);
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

    /// <summary>外单能否接：通过返回 null。</summary>
    public static string? Validate(GameState state, ExternalOffer offer)
    {
        Team? team = state.GetTeam(offer.TeamId);
        PackageDef? package = state.Data.GetPackage(offer.PackageId);
        if (team is null || package is null)
        {
            return "部门或工程包不存在。";
        }

        int free = FreeMembers(state, team).Count;
        return free < package.Staff ? $"{team.Name} 空闲成员 {free} 人，这单需要 {package.Staff} 人。" : null;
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

        free.Sort((a, b) =>
        {
            int c = MemberSkill(state, def, b).CompareTo(MemberSkill(state, def, a));
            return c != 0 ? c : a.Id.CompareTo(b.Id);
        });
        return free;
    }

    /// <summary>
    /// 成员在这个部门的水平（v0.33）：有副属性的部门（宣传部、新部门）= 主 × departmentMainPermille‰ + 副 × 其余；
    /// 没有副属性 = 主维度技能。
    /// </summary>
    public static int MemberSkill(GameState state, DepartmentDef? def, Employee e)
    {
        string main = def?.SkillDimension ?? Dimensions.Animation;
        if (def is null || def.SubDimension.Length == 0)
        {
            return e.Skills.Get(main);
        }

        int permille = state.Data.Balance.DepartmentMainPermille;
        return (int)(((long)e.Skills.Get(main) * permille + (long)e.Skills.Get(def.SubDimension) * (1000 - permille)) / 1000);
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
        if (job.IsExternal && package is not null && team is not null)
        {
            CompleteExternal(state, job, package, team);
            return;
        }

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

        if (package.Promo.Length > 0)
        {
            PromotionSystem.OnPackageCompleted(state, work, package, job.Power); // v0.23
            applied++;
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
        if (package.FixedPower > 0)
        {
            return package.FixedPower; // v0.23：外包（PV / 海报）质量固定，不看成员、不抽随机数
        }

        int basePower = BasePower(state, package, job.StaffIds, out int stability, out int count);
        if (count == 0)
        {
            return 0;
        }

        int amplitude = (int)((1000 - stability / count) * package.VolatilityPermille / 2000);
        int power = basePower + state.PipelineRng.Next(-amplitude, amplitude + 1);
        return Math.Max(0, Math.Min(2000, power));
    }

    /// <summary>
    /// 预计成功度‰（v0.23.2，界面预估用，不抽随机数）：现在下单会派去的那批空闲成员的平均技能；外包为固定值。
    /// 空闲成员不够时返回 0。
    /// </summary>
    public static int ExpectedPower(GameState state, Team team, PackageDef package)
    {
        if (package.FixedPower > 0)
        {
            return package.FixedPower;
        }

        List<Employee> free = FreeMembers(state, team);
        if (free.Count < package.Staff || package.Staff <= 0)
        {
            return 0;
        }

        var ids = new List<int>();
        foreach (Employee e in free.GetRange(0, package.Staff))
        {
            ids.Add(e.Id);
        }

        return Math.Max(0, Math.Min(2000, BasePower(state, package, ids, out _, out _)));
    }

    /// <summary>平均技能 × 1000 ÷ BaselineSkill（波动之前）。</summary>
    private static int BasePower(GameState state, PackageDef package, List<int> staffIds, out int stabilitySum, out int count)
    {
        DepartmentDef? def = state.Data.GetDepartment(package.Department);
        long skill = 0;
        long stability = 0;
        count = 0;
        foreach (int id in staffIds)
        {
            Employee? e = state.Employees.Find(x => x.Id == id);
            if (e is not null)
            {
                skill += MemberSkill(state, def, e);
                stability += e.Stability;
                count++;
            }
        }

        stabilitySum = (int)stability;
        return count == 0 ? 0 : (int)(skill * 1000 / (count * BaselineSkill));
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

                    QualitySystem.AddBonus(state, work, p, (int)value); // v0.31：固定加点（百分比之后加），没完工的交片时一起算
                    count++;
                }

                return count;
            }

            case "revenue":
                AddRevenue(work, value);
                return value > 0 ? 1 : 0;

            case "soundtrack":
                // v0.27 原声碟：评价前记下比例，评价时按 BD / 商品收入折算（EconomySystem.OnWorkEvaluated）；
                // 已评价（完结后才做完）则按已定的 BD / 商品收入直接补。
                if (work.Evaluated)
                {
                    AddRevenue(work, work.AftermarketRevenue * value / 1000);
                }
                else
                {
                    work.SoundtrackPermille += (int)value;
                }

                return value > 0 ? 1 : 0;

            case "castingBonus":
                // v0.16 声优选角：本作之后的声优谈判同意概率 +N‰（取较大值，不叠加）。
                work.VoiceCastingBonus = Math.Max(work.VoiceCastingBonus, (int)Math.Min(1000, value));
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
