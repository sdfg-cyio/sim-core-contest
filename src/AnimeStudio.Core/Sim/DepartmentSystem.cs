using System;
using System.Collections.Generic;
using AnimeStudio.Core.Data;
using AnimeStudio.Core.Model;

namespace AnimeStudio.Core.Sim;

/// <summary>
/// 专业部门与工程包（v0.14，v0.39 按 docs/设计稿/专业部门工程重修.md 重修）。部门不给作品提供产能，而是交付「工程包」：
///   下单（StartPackageCommand）：付清预算（同题材有部门资产时打折）、按技能从高到低锁定空闲成员；
///     解锁：工作室星级 ≥ minStars（评级没启用时不查）、研究完 research 那一项（不开研究的局看不到这类包）；
///   每周（Simulation：流水线之后、档期之前）：进行中的包剩余周数 −1，归零那周结算；
///   结算：成功度‰ = 参与成员该部门维度平均技能 × 1000 ÷ 60，± 按平均稳定性的波动（× volatilityPermille），抽 PipelineRng；
///         效果 × 成功度 ÷ 1000 作用到作品（见 PackageEffects）；留资产的包资产等级 +1。
///   目标话在结算前已交片的，效果落空（时间就是代价）；全作 % 只给之后才交片的话。
///   占人到播完（fullSeason）：效果生效后成员继续占着，作品评价那周放人。常驻（ongoing）：下单时定成功度，每 weeks 周扣一次费。
/// 外单（v0.39）：每个部门有具名外单（departments.json externalJobs），来单频率、报酬看工作室星级 × 年代成本；
///   做砸（成功度 &lt; externalFailPower）被拒收，这种外单 clientCooldownWeeks 周不来。部门名声删掉。
/// 部门升级（v0.39，录音棚并入音响部）：建在部门上（Team.Upgrades），每周维护费和房租一起扣。
/// 部门成员不进流水线人员池，工资照发（计入工作室开销）；工程包预算计入作品成本（工作室 / IP 目标的包计入工作室开销）。
/// </summary>
public static class DepartmentSystem
{
    /// <summary>成员技能 60 = 成功度 1000‰。</summary>
    public const int BaselineSkill = 60;

    /// <summary>每级资产的预算折扣‰，封顶 MaxAssetDiscount。</summary>
    public const int AssetDiscountPerLevel = 100;

    public const int MaxAssetDiscount = 300;

    /// <summary>一季 = 12 周（GameClock：1 月 4 周，一季 3 个月）。</summary>
    public const int QuarterWeeks = 12;

    public static void RunWeek(GameState state)
    {
        foreach (DepartmentJob job in state.DepartmentJobs)
        {
            if (job.Completed || job.StartWeek >= state.WeekIndex)
            {
                continue; // 下单当周不算一周
            }

            if (job.Holding)
            {
                // 占人到播完：作品评价了（或作品已不存在）就放人。
                AnimeWork? held = state.Works.Find(w => w.Id == job.WorkId);
                if (held is null || held.Evaluated)
                {
                    job.Holding = false;
                    job.Completed = true;
                }

                continue;
            }

            job.WeeksLeft--;
            if (job.WeeksLeft > 0)
            {
                continue;
            }

            if (job.Ongoing)
            {
                Renew(state, job);
            }
            else
            {
                Complete(state, job);
            }
        }

        // v0.15 外单：先清掉过期邀约，再给有空闲成员的部门发新邀约（只消耗 EventRng；没有部门时不做任何事）。
        state.ExternalOffers.RemoveAll(o => o.ExpiresWeek < state.WeekIndex);
        state.ExternalCooldowns.RemoveAll(c => c.UntilWeek <= state.WeekIndex);
        GenerateOffers(state);
        DecayBrand(state);
        Remind(state);
    }

    /// <summary>每季最后 busySeasonWeeks 周是旺季（别家赶开播，外单更多、更贵）。</summary>
    public static bool IsBusySeason(GameState state, int week)
    {
        int weeks = state.Data.Balance.BusySeasonWeeks;
        return weeks > 0 && (week - 1) % QuarterWeeks >= QuarterWeeks - weeks;
    }

    /// <summary>v0.29：包的单价 = packages.json 的 cost（2003 年物价）× 年代成本（和工资、外包、房租同口径）。</summary>
    public static long UnitCost(GameState state, PackageDef package) => EraSystem.Cost(state, package.Cost);

    // ---- 外单（v0.39 具名外单，看工作室星级） ----

    /// <summary>这个部门现在可能来的外单种类（星级够、没在冷却）。</summary>
    public static List<ExternalJobDef> OfferMenu(GameState state, Team team)
    {
        var menu = new List<ExternalJobDef>();
        DepartmentDef? def = team.DepartmentTypeId is null ? null : state.Data.GetDepartment(team.DepartmentTypeId);
        if (def is null)
        {
            return menu;
        }

        int stars = StudioRatingSystem.Stars(state);
        foreach (ExternalJobDef x in def.ExternalJobs)
        {
            if (x.MinStars <= stars && !state.ExternalCooldowns.Exists(c => c.TeamId == team.Id && c.JobId == x.Id))
            {
                menu.Add(x);
            }
        }

        return menu;
    }

    private static void GenerateOffers(GameState state)
    {
        BalanceDef balance = state.Data.Balance;
        if (balance.ExternalOfferChance <= 0)
        {
            return;
        }

        bool busy = IsBusySeason(state, state.WeekIndex);
        int stars = StudioRatingSystem.Stars(state);
        foreach (Team team in state.Teams)
        {
            if (!team.IsDepartment || state.ExternalOffers.Exists(o => o.TeamId == team.Id))
            {
                continue; // 每个部门同时最多一张待接的邀约
            }

            List<ExternalJobDef> menu = OfferMenu(state, team);
            int free = FreeMembers(state, team).Count;
            menu.RemoveAll(x => x.Staff > free);
            if (menu.Count == 0)
            {
                continue;
            }

            int chance = balance.ExternalOfferChance + (stars - 1) * balance.Department.OfferChancePerStar;
            if (busy)
            {
                chance = chance * balance.BusySeasonMultiplier / 1000;
            }

            if (!state.EventRng.ChancePermille(chance))
            {
                continue;
            }

            ExternalJobDef job = menu[state.EventRng.Next(menu.Count)];
            int weeks = state.EventRng.Next(job.MinWeeks, job.MaxWeeks + 1);
            long payout = EraSystem.Cost(state, (long)job.PayPerStaffWeek * job.Staff * weeks)
                * (1000 + (long)(stars - 1) * balance.Department.PayPerStar) / 1000;
            if (busy)
            {
                payout = payout * balance.BusySeasonMultiplier / 1000;
            }

            var offer = new ExternalOffer
            {
                Id = NextOfferId(state),
                TeamId = team.Id,
                JobId = job.Id,
                Weeks = weeks,
                Staff = job.Staff,
                Payout = (int)Math.Min(int.MaxValue, payout),
                ExpiresWeek = state.WeekIndex + balance.ExternalOfferWeeks,
                BusySeason = busy,
            };
            state.ExternalOffers.Add(offer);
            state.PendingEvents.Add(new ExternalOfferEvent(state.WeekIndex, offer.Id, team.Name, job.Name, offer.Payout, weeks, busy));
        }
    }

    /// <summary>邀约 Id 从状态推导（不另存计数器）：待接邀约与已接单记录中的最大值 + 1。</summary>
    private static int NextOfferId(GameState state)
    {
        int nextId = 1;
        foreach (ExternalOffer o in state.ExternalOffers)
        {
            nextId = Math.Max(nextId, o.Id + 1);
        }

        foreach (DepartmentJob j in state.DepartmentJobs)
        {
            nextId = Math.Max(nextId, j.OfferId + 1);
        }

        return nextId;
    }

    private static int NextJobId(GameState state)
    {
        int nextId = 1;
        foreach (DepartmentJob existing in state.DepartmentJobs)
        {
            nextId = Math.Max(nextId, existing.Id + 1);
        }

        return nextId;
    }

    /// <summary>外单的名字（界面、事件用）。</summary>
    public static string OfferName(GameState state, Team team, string jobId)
    {
        DepartmentDef? def = team.DepartmentTypeId is null ? null : state.Data.GetDepartment(team.DepartmentTypeId);
        return def?.ExternalJobs.Find(x => x.Id == jobId)?.Name ?? jobId;
    }

    /// <summary>接外单：人手够就开工，占用成员若干周；预算由委托方出。不合法抛 ArgumentException。</summary>
    public static DepartmentJob AcceptOffer(GameState state, int offerId)
    {
        ExternalOffer offer = state.ExternalOffers.Find(o => o.Id == offerId)
            ?? throw new ArgumentException($"外单不存在或已过期：{offerId}");
        string? error = Validate(state, offer);
        if (error is not null)
        {
            throw new ArgumentException(error);
        }

        Team team = state.GetTeam(offer.TeamId)!;
        List<Employee> free = FreeMembers(state, team);
        var job = new DepartmentJob
        {
            Id = NextJobId(state),
            TeamId = team.Id,
            WorkId = 0,
            StartWeek = state.WeekIndex,
            WeeksLeft = offer.Weeks,
            ExternalPayout = offer.Payout,
            OfferId = offer.Id,
            ExternalJobId = offer.JobId,
        };
        foreach (Employee e in free.GetRange(0, offer.Staff))
        {
            job.StaffIds.Add(e.Id);
        }

        state.DepartmentJobs.Add(job);
        state.ExternalOffers.Remove(offer);
        string name = OfferName(state, team, offer.JobId);
        state.PendingEvents.Add(new PackageStartedEvent(state.WeekIndex, job.Id, string.Empty, name, team.Name, "外单", 0, offer.Weeks));
        return job;
    }

    /// <summary>外单能否接：通过返回 null。</summary>
    public static string? Validate(GameState state, ExternalOffer offer)
    {
        Team? team = state.GetTeam(offer.TeamId);
        if (team is null || offer.JobId.Length == 0 || offer.Staff < 1)
        {
            return "部门或外单不存在。";
        }

        int free = FreeMembers(state, team).Count;
        return free < offer.Staff ? $"{team.Name} 空闲成员 {free} 人，这单需要 {offer.Staff} 人。" : null;
    }

    /// <summary>
    /// 外单交付：成功度 ≥ externalFullPayPower 拿全额；externalFailPower 以上按比例；再低被拒收（不给钱、这种外单 clientCooldownWeeks 周不来）。
    /// 旧档（v36）接下的外单按被买走的工程包算成功度和名字。
    /// </summary>
    private static void CompleteExternal(GameState state, DepartmentJob job, Team team)
    {
        BalanceDef balance = state.Data.Balance;
        PackageDef? legacy = job.ExternalJobId.Length == 0 ? state.Data.GetPackage(job.PackageId) : null;
        string name = legacy?.Name ?? OfferName(state, team, job.ExternalJobId);
        job.Power = Power(state, job, team.DepartmentTypeId ?? string.Empty, legacy?.VolatilityPermille ?? 1000, 0);
        bool rejected = job.Power < balance.ExternalFailPower;
        int paid = rejected ? 0
            : job.Power >= balance.ExternalFullPayPower ? job.ExternalPayout
            : (int)((long)job.ExternalPayout * job.Power / balance.ExternalFullPayPower);
        if (rejected && job.ExternalJobId.Length > 0 && balance.Department.ClientCooldownWeeks > 0)
        {
            state.ExternalCooldowns.RemoveAll(c => c.TeamId == team.Id && c.JobId == job.ExternalJobId);
            state.ExternalCooldowns.Add(new ExternalCooldown { TeamId = team.Id, JobId = job.ExternalJobId, UntilWeek = state.WeekIndex + balance.Department.ClientCooldownWeeks });
        }

        state.Funds += paid;
        state.PendingEvents.Add(new ExternalContractCompletedEvent(state.WeekIndex, job.Id, team.Name, name, job.Power, paid, rejected));
    }

    // ---- 下单 ----

    /// <summary>
    /// 解锁（v0.39）：研究包要开研究的局且研究完；星级包要评级 ≥ minStars（评级没启用时不查）。通过返回 null。
    /// 界面用它决定显示「要 2★」还是能下单。
    /// </summary>
    public static string? Unlock(GameState state, PackageDef package)
    {
        if (state.IgnorePackageUnlocks)
        {
            return null;
        }

        if (package.Research.Length > 0 && !ResearchSystem.IsDone(state, ContentIds.Qualify(package.Research)))
        {
            string name = state.Data.GetResearch(package.Research)?.Name ?? package.Research;
            return ResearchSystem.Active(state) ? $"{package.Name} 要先研究「{name}」。" : $"{package.Name} 要开研究才有（这一局没开研究）。";
        }

        if (StudioRatingSystem.Enabled(state) && StudioRatingSystem.Stars(state) < package.MinStars)
        {
            return $"{package.Name} 要工作室 {package.MinStars}★（现在 {StudioRatingSystem.Stars(state)}★）。";
        }

        return null;
    }

    /// <summary>研究包在不开研究的局里不显示（看得到也永远做不了）。</summary>
    public static bool Visible(GameState state, PackageDef package) =>
        package.Research.Length == 0 || ResearchSystem.Active(state) || state.IgnorePackageUnlocks;

    /// <summary>下单校验。通过返回 null，否则返回原因。characterId 只给角色目标的包（角色歌）。</summary>
    public static string? Validate(GameState state, int teamId, string packageId, int workId, IReadOnlyList<int> episodeIds, int characterId = 0)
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

        if (package.Department != team.DepartmentTypeId)
        {
            return $"{package.Name} 要由 {state.Data.GetDepartment(package.Department)?.Name ?? package.Department} 来做。";
        }

        string? locked = Unlock(state, package);
        if (locked is not null)
        {
            return locked;
        }

        bool studio = package.Target == PackageTargets.Studio;
        if (!studio && work is null)
        {
            return $"作品不存在：{workId}";
        }

        if (studio)
        {
            if (state.DepartmentJobs.Exists(j => !j.Completed && j.PackageId == package.Id))
            {
                return $"{package.Name} 已经在做了。";
            }
        }
        else if (package.Target == PackageTargets.Ip)
        {
            if (work!.IpId <= 0 || state.GetIp(work.IpId) is null)
            {
                return $"《{work.Title}》还没有 IP。";
            }

            if (state.DepartmentJobs.Exists(j => !j.Completed && j.PackageId == package.Id && j.IpId == work.IpId))
            {
                return $"这个 IP 的 {package.Name} 已经开着了。";
            }
        }
        else
        {
            string? workError = ValidateWork(state, package, work!, episodeIds, characterId);
            if (workError is not null)
            {
                return workError;
            }
        }

        if (package.Target != PackageTargets.Episodes && episodeIds.Count > 0)
        {
            return $"{package.Name} 不用指定话。";
        }

        int free = FreeMembers(state, team).Count;
        if (free < package.Staff)
        {
            return $"{team.Name} 空闲成员 {free} 人，{package.Name} 需要 {package.Staff} 人。";
        }

        // v0.29：超出银行额度时不能下单（钱不够可以透支，在额度内）。银行没启用时同 v0.28：不查资金。
        return BankSystem.Enabled(state) ? BankSystem.CanSpend(state, Cost(state, team, package, work, episodeIds.Count), $"下{package.Name}") : null;
    }

    /// <summary>作品目标（work / episodes / character）的校验。</summary>
    private static string? ValidateWork(GameState state, PackageDef package, AnimeWork work, IReadOnlyList<int> episodeIds, int characterId)
    {
        if (package.Phase == PackagePhases.PostAir ? !work.Evaluated : work.Evaluated)
        {
            return package.Phase == PackagePhases.PostAir ? $"{package.Name} 只能在作品完结后下单。" : "作品已经完结。";
        }

        if (package.BeforeProcess.Length > 0 && StartedProcess(work, package.BeforeProcess))
        {
            return $"{package.Name} 必须在 {state.Data.GetProcess(package.BeforeProcess)?.Name ?? package.BeforeProcess} 开工前下单。";
        }

        // 同一部作品同一个包：进行中不能重复下；BD 修正一部只能做一次。
        if (state.DepartmentJobs.Exists(j => j.PackageId == package.Id && j.WorkId == work.Id && (!j.Completed || package.Phase == PackagePhases.PostAir)))
        {
            return $"《{work.Title}》的 {package.Name} 已经{(package.Phase == PackagePhases.PostAir ? "做过" : "在做")}了。";
        }

        if (package.ElementTags.Count > 0 && !MatchesElements(state, package, work))
        {
            return $"{package.Name} 只给 {string.Join(" / ", package.ElementTags)} 类题材的作品做。";
        }

        if (package.EpisodeTypes.Count > 0 && !work.Episodes.Exists(e => e.EpisodeNo > 0 && e.DeliveryStatus == DeliveryStatus.InProduction && TypeMatches(package.EpisodeTypes, e)))
        {
            return $"《{work.Title}》没有还在制作中的 {TypeNames(state, package.EpisodeTypes)}。";
        }

        bool spotlight = PromotionSystem.KindOf(state, package)?.Spotlight > 0;
        if (package.Target == PackageTargets.Episodes)
        {
            if (episodeIds.Count < 1 || episodeIds.Count > package.MaxTargets)
            {
                return $"{package.Name} 要指定 1～{package.MaxTargets} 话，当前 {episodeIds.Count} 话。";
            }

            for (int i = 0; i < episodeIds.Count; i++)
            {
                Episode? ep = work.Episodes.Find(e => e.EpisodeId == episodeIds[i]);
                // 关键话造势是播前宣传：交了片、还没播的话也能选。
                bool open = ep is not null && (spotlight ? ep.DeliveryStatus != DeliveryStatus.Aired : ep.DeliveryStatus == DeliveryStatus.InProduction);
                if (ep is null || ep.EpisodeNo <= 0 || !open)
                {
                    return $"EpisodeId {episodeIds[i]} 不是《{work.Title}》{(spotlight ? "还没播" : "制作中")}的正片。";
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

        if (package.Target == PackageTargets.Character)
        {
            if (characterId <= 0 || !work.Cast.Exists(m => m.CharacterId == characterId))
            {
                return $"{package.Name} 要选《{work.Title}》里的一个角色。";
            }
        }
        else if (characterId > 0)
        {
            return $"{package.Name} 不用选角色。";
        }

        // v0.23 宣传包：时机、前置（声优）。
        return PromotionSystem.Validate(state, package, work);
    }

    /// <summary>作品的题材里有没有带这些标签（或属于这些分类）的。</summary>
    private static bool MatchesElements(GameState state, PackageDef package, AnimeWork work)
    {
        foreach (string id in work.ElementIds)
        {
            ElementDef? element = state.Data.GetElement(id);
            if (element is null)
            {
                continue;
            }

            foreach (string tag in package.ElementTags)
            {
                if (element.Category == tag || element.Tags.Contains(tag))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static bool TypeMatches(List<string> types, Episode episode)
    {
        foreach (string t in types)
        {
            if (ContentIds.Qualify(t) == episode.EpisodeTypeId)
            {
                return true;
            }
        }

        return false;
    }

    private static string TypeNames(GameState state, List<string> types)
    {
        var names = new List<string>();
        foreach (string t in types)
        {
            names.Add(state.Data.GetEpisodeType(t)?.Name ?? t);
        }

        return string.Join(" / ", names);
    }

    /// <summary>下单实付（万）：单价 × 份数 × (1 − 资产折扣)。工作室 / IP 目标的包没有作品，不打折。</summary>
    public static long Cost(GameState state, Team team, PackageDef package, AnimeWork? work, int episodeCount)
    {
        int units = package.Target == PackageTargets.Episodes ? episodeCount : 1;
        int discount = work is null ? 0 : AssetDiscount(state, team.Id, package, work);
        return UnitCost(state, package) * units * (1000 - discount) / 1000;
    }

    /// <summary>下单（校验失败抛 ArgumentException）：付预算、锁定成员、发 PackageStartedEvent。</summary>
    public static DepartmentJob Start(GameState state, int teamId, string packageId, int workId, IReadOnlyList<int> episodeIds, int characterId = 0)
    {
        string? error = Validate(state, teamId, packageId, workId, episodeIds, characterId);
        if (error is not null)
        {
            throw new ArgumentException(error);
        }

        Team team = state.GetTeam(teamId)!;
        PackageDef package = state.Data.GetPackage(packageId)!;
        AnimeWork? work = state.Works.Find(w => w.Id == workId);
        List<Employee> staff = FreeMembers(state, team).GetRange(0, package.Staff);
        bool workless = package.Target is PackageTargets.Studio or PackageTargets.Ip;

        int cost = (int)Cost(state, team, package, workless ? null : work, episodeIds.Count);
        var job = new DepartmentJob
        {
            Id = NextJobId(state),
            PackageId = package.Id,
            TeamId = team.Id,
            WorkId = workless ? 0 : work!.Id,
            IpId = package.Target == PackageTargets.Ip ? work!.IpId : 0,
            CharacterId = characterId,
            StartWeek = state.WeekIndex,
            WeeksLeft = package.Weeks,
            Cost = cost,
            Ongoing = package.Ongoing,
        };
        job.EpisodeIds.AddRange(episodeIds);
        foreach (Employee e in staff)
        {
            job.StaffIds.Add(e.Id);
        }

        state.DepartmentJobs.Add(job);
        if (job.Ongoing)
        {
            job.Power = Power(state, job, package); // 常驻包：下单时定成功度（之后每周照这个效果）
        }

        long before = state.Funds;
        state.Funds -= cost;
        if (!workless)
        {
            work!.Cost += cost;
        }

        if (before >= 0 && state.Funds < 0)
        {
            state.PendingEvents.Add(new FundsNegativeEvent(state.WeekIndex, state.Funds));
        }

        string title = package.Target == PackageTargets.Studio ? "工作室" : package.Target == PackageTargets.Ip ? state.GetIp(job.IpId)?.Name ?? "IP" : work!.Title;
        state.PendingEvents.Add(new PackageStartedEvent(state.WeekIndex, job.Id, package.Id, package.Name, team.Name, title, cost, package.Weeks));
        return job;
    }

    /// <summary>常驻包到了扣费周：钱够（在银行额度内）就续，不够就停。</summary>
    private static void Renew(GameState state, DepartmentJob job)
    {
        PackageDef? package = state.Data.GetPackage(job.PackageId);
        if (package is null || state.GetIp(job.IpId) is null)
        {
            Stop(state, job, "IP 或工程包已不存在");
            return;
        }

        long cost = UnitCost(state, package);
        if (BankSystem.Enabled(state) && BankSystem.CanSpend(state, cost, $"续{package.Name}") is not null)
        {
            Stop(state, job, "钱不够续费");
            return;
        }

        state.Funds -= cost;
        job.Cost = (int)Math.Min(int.MaxValue, job.Cost + cost);
        job.WeeksLeft = package.Weeks;
    }

    /// <summary>停掉常驻包（StopPackageCommand，或续费失败）。</summary>
    public static void Stop(GameState state, DepartmentJob job, string reason)
    {
        job.Completed = true;
        state.PendingEvents.Add(new PackageStoppedEvent(state.WeekIndex, job.Id, state.Data.GetPackage(job.PackageId)?.Name ?? job.PackageId, reason));
    }

    /// <summary>玩家停常驻包；不是进行中的常驻包抛 ArgumentException。</summary>
    public static void Stop(GameState state, int jobId)
    {
        DepartmentJob job = state.DepartmentJobs.Find(j => j.Id == jobId && j.Ongoing && !j.Completed)
            ?? throw new ArgumentException($"没有进行中的常驻工程包：{jobId}");
        Stop(state, job, "停掉了");
    }

    // ---- 成员 ----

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

    /// <summary>被进行中的包占用（含占人到播完、常驻包）。</summary>
    public static bool IsBusy(GameState state, int employeeId) =>
        state.DepartmentJobs.Exists(j => !j.Completed && j.StaffIds.Contains(employeeId));

    /// <summary>资产折扣‰：本作任一题材下，这个部门做过这个包的资产等级 × 100，封顶 300。</summary>
    public static int AssetDiscount(GameState state, int teamId, PackageDef package, AnimeWork work)
    {
        DepartmentAsset? best = BestAsset(state, teamId, package, work);
        return best is null ? 0 : Math.Min(MaxAssetDiscount, best.Level * AssetDiscountPerLevel);
    }

    /// <summary>折扣来自哪条资产（界面显示「画面部·机甲 2 级，−20%」）；没有为 null。</summary>
    public static DepartmentAsset? BestAsset(GameState state, int teamId, PackageDef package, AnimeWork work)
    {
        if (package.Asset.Length == 0)
        {
            return null;
        }

        DepartmentAsset? best = null;
        foreach (DepartmentAsset asset in state.DepartmentAssets)
        {
            if (asset.TeamId == teamId && asset.PackageId == package.Id && work.ElementIds.Contains(asset.ElementId)
                && (best is null || asset.Level > best.Level))
            {
                best = asset;
            }
        }

        return best;
    }

    // ---- 结算 ----

    private static void Complete(GameState state, DepartmentJob job)
    {
        job.Completed = true;
        Team? team = state.GetTeam(job.TeamId);
        if (job.IsExternal)
        {
            if (team is not null)
            {
                CompleteExternal(state, job, team);
            }

            return;
        }

        PackageDef? package = state.Data.GetPackage(job.PackageId);
        AnimeWork? work = state.Works.Find(w => w.Id == job.WorkId);
        bool workless = package?.Target is PackageTargets.Studio or PackageTargets.Ip;
        if (package is null || team is null || (work is null && !workless))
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

        if (package.Promo.Length > 0 && work is not null)
        {
            PromotionSystem.OnPackageCompleted(state, work, package, job.Power, job.EpisodeIds); // v0.23
            applied++;
        }

        if (package.Asset.Length > 0 && work is not null)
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

        // v0.39 占人到播完：效果已经生效，成员继续占着，作品评价那周放人。
        if (package.FullSeason && work is not null && !work.Evaluated)
        {
            job.Completed = false;
            job.Holding = true;
        }

        string title = package.Target == PackageTargets.Studio ? "工作室" : work?.Title ?? string.Empty;
        state.PendingEvents.Add(new PackageCompletedEvent(state.WeekIndex, job.Id, package.Id, package.Name, team.Name, title, job.Power, applied));
    }

    /// <summary>工程包的成功度（外包固定值，或按成员技能抽一次波动）。</summary>
    private static int Power(GameState state, DepartmentJob job, PackageDef package) =>
        Power(state, job, package.Department, package.VolatilityPermille, package.FixedPower);

    /// <summary>成功度‰：平均技能 × 1000 ÷ 60，波动 ±(1000 − 平均稳定性) × volatility ÷ 2000（抽 PipelineRng 一次）。</summary>
    private static int Power(GameState state, DepartmentJob job, string departmentId, int volatility, int fixedPower)
    {
        if (fixedPower > 0)
        {
            return fixedPower; // v0.23：外包（PV / 海报）质量固定，不看成员、不抽随机数
        }

        int basePower = BasePower(state, departmentId, job.StaffIds, out int stability, out int count);
        if (count == 0)
        {
            return 0;
        }

        int amplitude = (int)((1000 - stability / count) * volatility / 2000);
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

        return Math.Max(0, Math.Min(2000, BasePower(state, package.Department, ids, out _, out _)));
    }

    /// <summary>平均技能 × 1000 ÷ BaselineSkill（波动之前）。</summary>
    private static int BasePower(GameState state, string departmentId, List<int> staffIds, out int stabilitySum, out int count)
    {
        DepartmentDef? def = state.Data.GetDepartment(departmentId);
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

    /// <summary>应用一条效果，返回实际生效的份数（话数；作品 / 工作室级效果为 1 / 0）。</summary>
    private static int Apply(GameState state, AnimeWork? work, DepartmentJob job, PackageDef package, PackageEffects.Parsed effect)
    {
        long value = (long)effect.Value * job.Power / 1000;
        switch (effect.Verb)
        {
            // ---- 工作室级 ----
            case "sfxLibrary":
                if (value > state.SfxLibraryTenths)
                {
                    state.SfxLibraryTenths = (int)value;
                    state.SfxLibraryCraft = ResearchSystem.PlayerCraft(state, SfxProcess);
                }

                return value > 0 ? 1 : 0;

            case "brand":
                if (job.Power <= 0)
                {
                    return 0;
                }

                state.StudioBrand = Math.Min(state.Data.Balance.Department.BrandMaxLevel, state.StudioBrand + effect.Value);
                state.StudioBrandWeek = state.WeekIndex;
                return 1;

            case "fanDecay":
                return 1; // 常驻：IpSystem 每周读 FanDecayCut

            case "bizDev":
                // v0.42 商务拓展：有效期不乘成功度（做成了就有），续做从现在起算、不叠加。
                if (job.Power <= 0)
                {
                    return 0;
                }

                state.BizDevUntilWeek = Math.Max(state.BizDevUntilWeek, state.WeekIndex + effect.Value);
                return 1;
        }

        if (work is null)
        {
            return 0;
        }

        switch (effect.Verb)
        {
            case "workload":
            {
                int count = 0;
                foreach (Episode ep in Targets(state, work, job, package))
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
                foreach (Episode ep in Targets(state, work, job, package))
                {
                    ProcessState? p = ep.Processes.Find(x => x.ProcessId == effect.ProcessId);
                    if (p is null || value <= 0)
                    {
                        continue;
                    }

                    // v0.39 插入曲：高潮话、最终话、演唱会话翻倍。
                    long points = package.DoubleOn.Count > 0 && TypeMatches(package.DoubleOn, ep) ? value * 2 : value;
                    QualitySystem.AddBonus(state, work, p, (int)points); // v0.31：固定加点（百分比之后加），没完工的交片时一起算
                    count++;
                }

                return count;
            }

            case "percent":
                // v0.39 全作包：进维度加成层（和看点一起软钳）；之后交片的话才吃得到。
                if (value != 0)
                {
                    work.DimensionBonuses.Add(new DimensionBonus { Source = package.Id, Dimension = effect.ProcessId, Permille = (int)value });
                }

                return value > 0 ? 1 : 0;

            case "calm":
                work.NoiseCut[effect.ProcessId] = (int)Math.Min(900, (work.NoiseCut.TryGetValue(effect.ProcessId, out int cut) ? cut : 0) + value);
                return value > 0 ? 1 : 0;

            case "stability":
                work.StabilityBonus = (int)Math.Min(100, work.StabilityBonus + value);
                return value > 0 ? 1 : 0;

            case "acting":
                work.ActingBonusPermille = (int)Math.Min(1000, work.ActingBonusPermille + value);
                return value > 0 ? 1 : 0;

            case "castingWaiver":
                // 次数不乘成功度（做成了就有）。
                if (job.Power <= 0)
                {
                    return 0;
                }

                work.CastingWaivers = Math.Max(work.CastingWaivers, effect.Value);
                work.CastingWaiverUntil = state.WeekIndex + state.Data.Balance.Department.CastingWaiverWeeks;
                return 1;

            case "insertSong":
            {
                int count = 0;
                foreach (Episode ep in Targets(state, work, job, package))
                {
                    ep.InsertSong = true;
                    count++;
                }

                return count;
            }

            case "affection":
            {
                Character? c = state.GetCharacter(job.CharacterId);
                if (c is null || value <= 0)
                {
                    return 0;
                }

                c.Affection += (int)value;
                return 1;
            }

            case "merchRecord":
            {
                // v0.41 角色歌对周边的那一半：记在角色身上（跨续作），唱片线读底本作品演员表里的角色（MerchSystem.Attraction）。
                Character? c = state.GetCharacter(job.CharacterId);
                if (c is null || value <= 0)
                {
                    return 0;
                }

                c.RecordBonus += (int)value;
                return 1;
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

            case "breakdownFix":
                return FixBreakdowns(state, work, effect.Value, job.Power);

            default:
                return 0;
        }
    }

    /// <summary>音效素材库算哪道工序的工艺（配音）。</summary>
    private const string SfxProcess = "dubbing";

    /// <summary>
    /// v0.39 BD 修正：每个有崩坏的正片修掉 N × 成功度 处（至少 1 处），重算 BD 用的质量（Episode.BdQuality，只给 BD）；
    /// BD / 商品收入 × (1 + 全作平均质量提升 × bdFixPerQuality‰)。播出时的评价、人气、口碑都不变。返回修了几话。
    /// </summary>
    private static int FixBreakdowns(GameState state, AnimeWork work, int spots, int power)
    {
        int fix = power <= 0 ? 0 : Math.Max(1, (int)((long)spots * power / 1000));
        int fixedEpisodes = 0;
        long gain = 0;
        int regular = 0;
        foreach (Episode ep in work.Episodes)
        {
            if (ep.EpisodeNo <= 0 || ep.Quality.Count == 0)
            {
                continue;
            }

            regular++;
            if (fix <= 0 || ep.BreakdownCount <= 0)
            {
                continue;
            }

            ep.BdQuality = QualitySystem.BdQuality(state, work, ep, fix);
            gain += Math.Max(0, ep.BdQuality - ep.OverallQuality);
            fixedEpisodes++;
        }

        if (regular > 0 && gain > 0)
        {
            AddRevenue(work, work.AftermarketRevenue * gain * state.Data.Balance.Department.BdFixPerQuality / regular / 1000);
        }

        return fixedEpisodes;
    }

    /// <summary>
    /// 目标话：episodes 目标 = 指定的话；work 目标 = 本作所有制作中的正片（有 episodeTypes 时只算这些话型）。已交片的话落空。
    /// </summary>
    private static IEnumerable<Episode> Targets(GameState state, AnimeWork work, DepartmentJob job, PackageDef package)
    {
        foreach (Episode ep in work.Episodes)
        {
            bool targeted = package.Target == PackageTargets.Episodes ? job.EpisodeIds.Contains(ep.EpisodeId) : ep.EpisodeNo > 0;
            if (targeted && package.EpisodeTypes.Count > 0 && !TypeMatches(package.EpisodeTypes, ep))
            {
                targeted = false;
            }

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

    // ---- 工作室级的常驻效果 ----

    /// <summary>粉丝社群运营：这个 IP 没有新作时粉丝衰减减少的‰（多个相加，封顶 1000）。</summary>
    public static int FanDecayCut(GameState state, int ipId)
    {
        long cut = 0;
        foreach (DepartmentJob job in state.DepartmentJobs)
        {
            if (!job.Ongoing || job.Completed || job.IpId != ipId)
            {
                continue;
            }

            PackageDef? package = state.Data.GetPackage(job.PackageId);
            if (package is null)
            {
                continue;
            }

            foreach (string text in package.Effects)
            {
                if (PackageEffects.TryParse(text, out PackageEffects.Parsed e, out _) && e.Verb == "fanDecay")
                {
                    cut += (long)e.Value * job.Power / 1000;
                }
            }
        }

        return (int)Math.Min(1000, cut);
    }

    /// <summary>音效素材库给配音的十分之一点（配音工艺换代后失效 = 0）。</summary>
    public static int SfxLibraryTenths(GameState state) =>
        state.SfxLibraryTenths > 0 && ResearchSystem.PlayerCraft(state, SfxProcess) == state.SfxLibraryCraft ? state.SfxLibraryTenths : 0;

    /// <summary>工作室品牌：brandDecayWeeks 周没续做降一级。</summary>
    private static void DecayBrand(GameState state)
    {
        int weeks = state.Data.Balance.Department.BrandDecayWeeks;
        if (state.StudioBrand > 0 && state.WeekIndex - state.StudioBrandWeek >= weeks)
        {
            state.StudioBrand--;
            state.StudioBrandWeek = state.WeekIndex;
        }
    }

    /// <summary>防漏单：开播前 reminderWeeks 周、本作还没下过任何制作类工程包（宣传包不算），提醒一次。没有部门时不提醒。</summary>
    private static void Remind(GameState state)
    {
        int weeks = state.Data.Balance.Department.ReminderWeeks;
        if (weeks <= 0 || !state.Teams.Exists(t => t.IsDepartment && !GrowthSystem.IsTrainingRoom(state, t) && state.Data.GetDepartment(t.DepartmentTypeId!)?.Research != true))
        {
            return;
        }

        foreach (AnimeWork work in state.Works)
        {
            if (work.Evaluated || work.AirStartWeekIndex - state.WeekIndex != weeks)
            {
                continue;
            }

            bool ordered = state.DepartmentJobs.Exists(j => j.WorkId == work.Id && state.Data.GetPackage(j.PackageId)?.Promo.Length == 0);
            if (!ordered)
            {
                state.PendingEvents.Add(new PackageReminderEvent(state.WeekIndex, work.Id, work.Title, weeks));
            }
        }
    }

    // ---- 部门升级（v0.39，录音棚并入音响部） ----

    public static DepartmentUpgradeDef? UpgradeOf(GameState state, Team team, string upgradeId)
    {
        DepartmentDef? def = team.DepartmentTypeId is null ? null : state.Data.GetDepartment(team.DepartmentTypeId);
        return def?.Upgrades.Find(u => u.Id == upgradeId);
    }

    /// <summary>有没有哪个部门建了这个升级。</summary>
    public static bool HasUpgrade(GameState state, string upgradeId) =>
        state.Teams.Exists(t => t.IsDepartment && t.Upgrades.Contains(upgradeId));

    /// <summary>建升级校验：部门有这个升级、没建过、钱够（可以用银行额度）。返回 null = 可以建。</summary>
    public static string? ValidateUpgrade(GameState state, int teamId, string upgradeId)
    {
        Team? team = state.GetTeam(teamId);
        if (team is null || !team.IsDepartment)
        {
            return $"团队 {teamId} 不是专业部门。";
        }

        DepartmentUpgradeDef? def = UpgradeOf(state, team, upgradeId);
        if (def is null)
        {
            return $"{team.Name} 没有这种升级：{upgradeId}";
        }

        if (HasUpgrade(state, upgradeId))
        {
            return $"{def.Name}已经建好了。";
        }

        return BankSystem.CanSpend(state, EraSystem.Cost(state, def.BuildCost), $"建{def.Name}");
    }

    public static void BuildUpgrade(GameState state, int teamId, string upgradeId)
    {
        string? error = ValidateUpgrade(state, teamId, upgradeId);
        if (error is not null)
        {
            throw new ArgumentException(error);
        }

        Team team = state.GetTeam(teamId)!;
        DepartmentUpgradeDef def = UpgradeOf(state, team, upgradeId)!;
        state.Funds -= EraSystem.Cost(state, def.BuildCost);
        team.Upgrades.Add(def.Id);
    }

    /// <summary>所有已建升级（部门还在、定义还在）。</summary>
    private static IEnumerable<DepartmentUpgradeDef> BuiltUpgrades(GameState state)
    {
        foreach (Team team in state.Teams)
        {
            if (!team.IsDepartment)
            {
                continue;
            }

            foreach (string id in team.Upgrades)
            {
                DepartmentUpgradeDef? def = UpgradeOf(state, team, id);
                if (def is not null)
                {
                    yield return def;
                }
            }
        }
    }

    /// <summary>本周所有已建升级的维护费（年代成本）。</summary>
    public static long UpgradeUpkeep(GameState state)
    {
        long total = 0;
        foreach (DepartmentUpgradeDef def in BuiltUpgrades(state))
        {
            total += def.WeeklyUpkeep;
        }

        return EraSystem.Cost(state, total);
    }

    /// <summary>已建升级的建造费之和（2003 年物价；银行算设施资产用）。</summary>
    public static long UpgradeValue(GameState state)
    {
        long total = 0;
        foreach (DepartmentUpgradeDef def in BuiltUpgrades(state))
        {
            total += def.BuildCost;
        }

        return total;
    }

    /// <summary>纯外包工序的每话外包费倍率‰（多个升级相乘；没有 = 1000）。</summary>
    public static int OutsourceCostPermille(GameState state, string processId)
    {
        long permille = 1000;
        foreach (DepartmentUpgradeDef def in BuiltUpgrades(state))
        {
            if (def.OutsourceCostPermille.TryGetValue(processId, out int p))
            {
                permille = permille * p / 1000;
            }
        }

        return (int)permille;
    }

    /// <summary>声音维度加成（已建升级之和；只加在自家音響監督身上）。</summary>
    public static int SoundSkillBonus(GameState state)
    {
        int bonus = 0;
        foreach (DepartmentUpgradeDef def in BuiltUpgrades(state))
        {
            bonus += def.SoundSkillBonus;
        }

        return bonus;
    }

    /// <summary>
    /// 读 v36 及以前的档（GameState.Restore）：已建的特殊房间换成部门升级——有能建它的部门就记到第一个上，没有就退建造费（年代成本）。
    /// （旧外单邀约在快照迁移里清掉。）
    /// </summary>
    public static void MigrateLegacy(GameState state, List<string> rooms)
    {
        foreach (string room in rooms)
        {
            string id = room.IndexOf(':') >= 0 ? room.Substring(room.IndexOf(':') + 1) : room;
            Team? owner = null;
            DepartmentUpgradeDef? def = null;
            foreach (Team team in state.Teams)
            {
                def = team.IsDepartment ? UpgradeOf(state, team, id) : null;
                if (def is not null)
                {
                    owner = team;
                    break;
                }
            }

            if (owner is not null && def is not null)
            {
                if (!owner.Upgrades.Contains(def.Id))
                {
                    owner.Upgrades.Add(def.Id);
                }

                continue;
            }

            // 没有能建它的部门：退建造费（在所有部门定义里找这个升级的价格）。
            foreach (DepartmentDef dept in state.Data.Departments)
            {
                DepartmentUpgradeDef? u = dept.Upgrades.Find(x => x.Id == id);
                if (u is not null)
                {
                    state.Funds += EraSystem.Cost(state, u.BuildCost);
                    break;
                }
            }
        }
    }
}
