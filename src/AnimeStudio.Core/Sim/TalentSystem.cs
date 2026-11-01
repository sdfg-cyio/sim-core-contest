using System;
using System.Collections.Generic;
using AnimeStudio.Core.Common;
using AnimeStudio.Core.Data;
using AnimeStudio.Core.Model;

namespace AnimeStudio.Core.Sim;

/// <summary>
/// 人才市场、工作室名气、承接外包（v0.24，全程整数）。
///   刷新：refreshMonths 的第一周（及开局）按 Rng(WorldSeed ^ 刷新期) 生成一批候选人，不消耗三路随机流；旧的一批全部消失。
///   技能数字不随年份通胀（60 = 当时业界普通），年代差别在 EraSystem 的成本里。
///   天赋上限（Employee.Potential）隐藏：新人 / 中坚按 potentialBands 抽，骨干以上 = 当前 + 0～3。
///   名气（0～4）= 最好评价档 + IP 评级档 + 外单信誉档 + 开局自带，决定谁愿意来、外单来得多不多。
///   外单：制作班派人做别家的话（不进本社排班），做完按成功度结算报酬与信誉。
/// talent.tiers 为空时整个系统不做任何事。
/// </summary>
public static class TalentSystem
{
    public static bool Enabled(GameState state) => state.Data.Balance.Talent.Enabled;

    // ---- 每周 ----

    /// <summary>AdvanceWeek 开头调用：到刷新期就刷新人才市场；清掉到期的候选人与外单；可能来一张外单。</summary>
    public static void RunWeek(GameState state)
    {
        if (!Enabled(state))
        {
            return;
        }

        Refresh(state);
        state.Candidates.RemoveAll(c => c.ExpiresWeek <= state.WeekIndex);
        state.ContractOffers.RemoveAll(o => o.ExpiresWeek <= state.WeekIndex);
        MaybeOfferContract(state);
    }

    /// <summary>周末（DepartmentSystem 之后）：外单推进一周，做完的结算。</summary>
    public static void RunContracts(GameState state)
    {
        for (int i = state.Contracts.Count - 1; i >= 0; i--)
        {
            ContractJob job = state.Contracts[i];
            job.WeeksLeft--;
            if (job.WeeksLeft <= 0)
            {
                state.Contracts.RemoveAt(i);
                Settle(state, job);
            }
        }
    }

    // ---- 刷新 ----

    /// <summary>当前所在的刷新期序号（年 × 100 + 刷新月序号）。</summary>
    public static int Period(GameState state, out bool spring)
    {
        TalentBalanceDef talent = state.Data.Balance.Talent;
        GameDate date = GameClock.GetDate(Math.Max(0, state.WeekIndex), state.StartYear);
        int index = -1;
        int month = 0;
        for (int i = 0; i < talent.RefreshMonths.Count; i++)
        {
            if (talent.RefreshMonths[i] <= date.Month)
            {
                index = i;
                month = talent.RefreshMonths[i];
            }
        }

        if (index < 0)
        {
            // 年初还没到第一个刷新月：属于去年最后一期。
            spring = talent.RefreshMonths[talent.RefreshMonths.Count - 1] == talent.SpringMonth;
            return (date.Year - 1) * 100 + talent.RefreshMonths.Count - 1;
        }

        spring = month == talent.SpringMonth;
        return date.Year * 100 + index;
    }

    /// <summary>到了新的刷新期就换一批候选人（开局第一次多刷 firstRefreshFactor）。</summary>
    public static void Refresh(GameState state)
    {
        if (!Enabled(state))
        {
            return;
        }

        int period = Period(state, out bool spring);
        if (period <= state.TalentPeriod)
        {
            return;
        }

        bool first = state.TalentPeriod < 0;
        state.TalentPeriod = period;
        state.Candidates.RemoveAll(c => !c.Exclusive); // v0.40：猎头找来的专属候选人留到自己的期限
        TalentBalanceDef talent = state.Data.Balance.Talent;
        var rng = new Rng(state.WorldSeed ^ ((ulong)(uint)period * 0xD1B54A32D192ED03UL), 9301);
        int nextRefresh = NextRefreshWeek(state);
        foreach (TalentTierDef tier in talent.Tiers)
        {
            int count;
            if (tier.ChancePermille > 0)
            {
                count = rng.ChancePermille(tier.ChancePermille) ? 1 : 0;
            }
            else
            {
                bool useSpring = spring && tier.SpringMax > 0;
                count = useSpring ? rng.Next(tier.SpringMin, tier.SpringMax + 1) : rng.Next(tier.CountMin, tier.CountMax + 1);
                if (first)
                {
                    count = count * talent.FirstRefreshFactor / 1000;
                }
            }

            for (int i = 0; i < count; i++)
            {
                state.Candidates.Add(Generate(state, rng, tier, nextRefresh));
            }
        }

        // 每道制作工序至少有一名中坚可招（不至于整季招不到编剧 / 演出，一个职种卡死整部作品）。
        // v0.33：有部门收、又在 jobWeights 里的专业职种也保证有人（职种重修.md §五）：宣传营销、研究员，v0.40 起检查、人事；
        // 研究部什么职种都收，所以市场等 v0.41 市场部上线时再加进 jobWeights 才上市场。
        TalentTierDef? regular = talent.Tiers.Find(t => t.Id == talent.GuaranteeTier);
        if (regular is not null)
        {
            foreach (JobDef job in state.Data.Jobs)
            {
                // 「有人」= 名气 0 也招得到（骨干以上要名气，不算）。
                bool needed = job.Processes.Count > 0 || (job.IsSpecialist && HasDepartmentFor(state.Data, job.Id));
                if (needed && talent.JobWeights.ContainsKey(job.Id)
                    && !state.Candidates.Exists(c => !c.Exclusive && c.Employee.JobId == job.Id && c.MinReputation <= regular.MinReputation))
                {
                    state.Candidates.Add(Generate(state, rng, regular, nextRefresh, job.Id));
                }
            }
        }

        state.PendingEvents.Add(new TalentRefreshedEvent(state.WeekIndex, state.Candidates.Count, spring));
    }

    /// <summary>下一次刷新的周（候选人默认挂到那时）。</summary>
    public static int NextRefreshWeek(GameState state)
    {
        for (int w = state.WeekIndex + 1; w <= state.WeekIndex + GameClock.WeeksPerYear; w++)
        {
            GameDate d = GameClock.GetDate(w, state.StartYear);
            if (d.WeekOfMonth == 1 && state.Data.Balance.Talent.RefreshMonths.Contains(d.Month))
            {
                return w;
            }
        }

        return state.WeekIndex + GameClock.WeeksPerYear;
    }

    /// <summary>宣传营销（专业职种，只进宣传部；v0.33 前叫「宣传」）。</summary>
    public const string PromoterJob = "promoter";

    /// <summary>有没有收这个职种的部门（不算培养室）。</summary>
    public static bool HasDepartmentFor(GameData data, string jobId) =>
        data.Departments.Exists(d => !d.Training && d.Jobs.Contains(jobId));

    /// <summary>专业职种（v0.33）：只能进新部门、宣传部（和培养室），不能进制作组。</summary>
    public static bool IsSpecialist(GameState state, string jobId) => state.Data.GetJob(jobId)?.IsSpecialist == true;

    /// <summary>人才档次的显示名（新人 / 中坚 / 骨干 / 大佬 / 传说）。</summary>
    public static string TierName(GameState state, string tierId) =>
        state.Data.Balance.Talent.Tiers.Find(t => t.Id == tierId)?.Name ?? tierId;

    /// <summary>生成一名指定档次、职种的候选人（v0.40 猎头用，不加进市场）。</summary>
    internal static TalentCandidate GenerateCandidate(GameState state, Rng rng, TalentTierDef tier, int expires, string jobId) =>
        Generate(state, rng, tier, expires, jobId);

    private static TalentCandidate Generate(GameState state, Rng rng, TalentTierDef tier, int nextRefresh, string? fixedJob = null)
    {
        TalentBalanceDef talent = state.Data.Balance.Talent;
        string jobId = fixedJob ?? PickJob(state, rng);
        string main = MainDimension(state, jobId);
        int skill = rng.Next(tier.SkillMin, tier.SkillMax + 1);
        var e = new Employee
        {
            Id = 0,
            TeamId = Team.NoTeam,
            JobId = jobId,
            Name = rng.Pick(talent.FamilyNames) + " " + rng.Pick(talent.GivenNames),
            Stability = rng.Next(tier.StabilityMin, tier.StabilityMax + 1),
            Famous = rng.ChancePermille(tier.FamousPermille),
        };

        // v0.33 八项属性：主属性按档次；其余各项按副技能区间。专业职种的五项制作技能接近 0（0～specialistProductionMax），
        // 副属性（jobs.json subDimension）在副技能区间里取两次的大值。
        JobDef? jobDef = state.Data.GetJob(jobId);
        bool specialist = jobDef?.IsSpecialist == true;
        string sub = jobDef?.SubDimension ?? string.Empty;
        foreach (string dim in AllDimensions)
        {
            if (dim == main)
            {
                e.Skills.Set(dim, skill);
                int potential = tier.RollPotential ? Math.Max(skill, RollPotential(talent, rng)) : Math.Min(100, skill + rng.Next(0, 4));
                e.Potential.Set(dim, potential);
            }
            else
            {
                int off = specialist && Dimensions.IsValid(dim)
                    ? rng.Next(0, talent.SpecialistProductionMax + 1)
                    : rng.Next(talent.OffSkillMin, talent.OffSkillMax + 1);
                if (dim == sub)
                {
                    off = Math.Max(off, rng.Next(talent.OffSkillMin, talent.OffSkillMax + 1));
                }

                e.Skills.Set(dim, off);
                e.Potential.Set(dim, Math.Max(e.Skills.Get(dim), rng.Next(talent.OffPotentialMin, talent.OffPotentialMax + 1)));
            }
        }

        int year = EraSystem.Year(state);
        e.CareerStartYear = year - Math.Max(0, (skill - 25) / 5 + rng.Next(0, 3));

        // v0.24.1：骨干以上有一部分会带新人（当班长时，组员成长更快）。
        if (!tier.RollPotential && rng.ChancePermille(talent.MentorTraitPermille) && state.Data.GetTrait(talent.MentorTrait) is not null)
        {
            e.Traits.Add(talent.MentorTrait);
        }

        // v0.28：完美主义（事件「完美主义者的执念」的当事人）。概率为 0 时不抽随机数，旧数据结果不变。
        if (talent.PerfectionistTraitPermille > 0 && state.Data.GetTrait(talent.PerfectionistTrait) is not null
            && rng.ChancePermille(talent.PerfectionistTraitPermille))
        {
            e.Traits.Add(talent.PerfectionistTrait);
        }
        if (e.Famous && talent.CreditTitles.Count > 0)
        {
            e.Credits.Add($"《{rng.Pick(talent.CreditTitles)}》{CreditRole(jobId)}");
        }

        var candidate = new TalentCandidate
        {
            Id = state.NextCandidateId++,
            TierId = tier.Id,
            Employee = e,
            AskSalary = EconomySystem.MarketSalary(state, e),
            ExpiresWeek = tier.ListedWeeks > 0 ? Math.Min(nextRefresh, state.WeekIndex + tier.ListedWeeks) : nextRefresh,
            MinReputation = tier.MinReputation,
        };

        if (e.Famous)
        {
            candidate.ShownMin = candidate.ShownMax = skill;
        }
        else
        {
            int center = skill + rng.Next(-3, 4);
            candidate.ShownMin = Math.Max(0, center - talent.RangeHalfWidth);
            candidate.ShownMax = Math.Min(100, center + talent.RangeHalfWidth);
        }

        candidate.Impression = Grade(skill + rng.Next(-5, 6));
        candidate.Hint = Hint(rng, e, main, tier);
        return candidate;
    }

    private static IReadOnlyList<string> AllDimensions => Dimensions.AllEight;

    /// <summary>技能维度的显示名。</summary>
    public static string DimensionName(string dim) => dim switch
    {
        Dimensions.Script => "剧本",
        Dimensions.Direction => "演出",
        Dimensions.Animation => "作画",
        Dimensions.Visual => "画面",
        Dimensions.Sound => "声音",
        Dimensions.Research => "研究",
        Dimensions.Social => "交际",
        Dimensions.Management => "管理",
        GrowthSystem.Refresher => "进修",
        CoverageSystem.PotentialCourse => "潜力",
        _ => dim,
    };

    private static int RollPotential(TalentBalanceDef talent, Rng rng)
    {
        int total = 0;
        foreach (PotentialBandDef b in talent.PotentialBands)
        {
            total += b.Weight;
        }

        if (total <= 0)
        {
            return 60;
        }

        int roll = rng.Next(total);
        foreach (PotentialBandDef b in talent.PotentialBands)
        {
            if (roll < b.Weight)
            {
                return rng.Next(b.Min, b.Max + 1);
            }

            roll -= b.Weight;
        }

        return 60;
    }

    private static string PickJob(GameState state, Rng rng)
    {
        TalentBalanceDef talent = state.Data.Balance.Talent;
        int total = 0;
        foreach (JobDef job in state.Data.Jobs)
        {
            total += talent.JobWeights.TryGetValue(job.Id, out int w) ? w : 0;
        }

        int roll = rng.Next(Math.Max(1, total));
        foreach (JobDef job in state.Data.Jobs)
        {
            int w = talent.JobWeights.TryGetValue(job.Id, out int x) ? x : 0;
            if (roll < w)
            {
                return job.Id;
            }

            roll -= w;
        }

        return state.Data.Jobs[0].Id;
    }

    /// <summary>职种的主技能维度：jobs.json 的 dimension，没写就取第一道工序的维度。</summary>
    public static string MainDimension(GameState state, string jobId) => MainDimension(state.Data, jobId);

    public static string MainDimension(GameData data, string jobId)
    {
        JobDef? job = data.GetJob(jobId);
        if (job is null)
        {
            return Dimensions.Animation;
        }

        if (job.Dimension.Length > 0)
        {
            return job.Dimension;
        }

        foreach (string p in job.Processes)
        {
            ProcessDef? process = data.GetProcess(p);
            if (process is not null)
            {
                return process.SkillDimension;
            }
        }

        return Dimensions.Animation;
    }

    private static string CreditRole(string jobId) => jobId switch
    {
        "screenwriter" => "系列构成",
        "director" => "分镜·演出",
        "key-animator" => "作画监督",
        "inbetweener" => "原画",
        "artist" => "美术监督",
        "compositor" => "摄影监督",
        "sound-engineer" => "音响监督",
        "promoter" => "宣传统筹",
        "researcher" => "技术研究",
        "inspector" => "品质管理",
        "hr" => "人事",
        "marketer" => "市场企划",
        _ => "制作",
    };

    /// <summary>面试印象：技能（带误差）→ S A B C D。</summary>
    public static string Grade(int skill) => skill switch
    {
        >= 85 => "S",
        >= 72 => "A",
        >= 58 => "B",
        >= 42 => "C",
        _ => "D",
    };

    /// <summary>天赋暗示：只说个大概，有时什么也看不出来。</summary>
    private static string Hint(Rng rng, Employee e, string main, TalentTierDef tier)
    {
        int gap = e.Potential.Get(main) - e.Skills.Get(main);
        bool speak = rng.ChancePermille(650);
        if (!speak)
        {
            return string.Empty;
        }

        if (!tier.RollPotential)
        {
            return gap <= 1 ? "已经是成熟的手艺了" : string.Empty;
        }

        if (gap >= 30)
        {
            return "这孩子手感不一样";
        }

        if (gap >= 15)
        {
            return "学东西很快";
        }

        return gap <= 5 ? "线条很稳，但好像到顶了" : "踏实肯干";
    }

    /// <summary>
    /// 没设天赋上限（全 0）的员工：有技能的维度 = 当前 + 5（≤ 100），其余 45 —— 场景员工、旧档员工都按「已接近顶点」处理。
    /// </summary>
    public static void DefaultPotential(Employee e)
    {
        bool any = false;
        foreach (string dim in AllDimensions)
        {
            any |= e.Potential.Get(dim) > 0;
        }

        if (any)
        {
            return;
        }

        foreach (string dim in AllDimensions)
        {
            int s = e.Skills.Get(dim);
            e.Potential.Set(dim, s > 0 ? Math.Min(100, s + 5) : 45);
        }
    }

    // ---- 名气 ----

    /// <summary>
    /// 工作室名气 0～4（各系统的门槛用它）。v0.27 起 = 工作室评级星数 − 1（1★ = 0），只升不降；
    /// 评级没启用时用 v0.24 的旧公式（LegacyReputation）。
    /// </summary>
    public static int Reputation(GameState state) =>
        StudioRatingSystem.Enabled(state) ? StudioRatingSystem.Stars(state) - 1 : LegacyReputation(state);

    /// <summary>v0.24 旧公式：最好评价档 + IP 评级档 + 外单信誉档 + 开局加成，钳制 [0, 4]。旧存档换算星数也用它。</summary>
    public static int LegacyReputation(GameState state)
    {
        TalentBalanceDef talent = state.Data.Balance.Talent;
        int best = 0;
        foreach (AnimeWork w in state.Works)
        {
            best = w.Evaluated ? Math.Max(best, w.Evaluation) : best;
        }

        int rep = state.ReputationBonus;
        foreach (int t in talent.ReputationEvaluation)
        {
            rep += best >= t ? 1 : 0;
        }

        int ipRating = 0;
        foreach (IpRecord ip in state.Ips)
        {
            // v0.27：委托方持有的 IP（承包作品）不算——原作的读者是出版社的，不让工作室出名；作品本身的评价照样算。
            ipRating = ip.ClientOwned ? ipRating : Math.Max(ipRating, IpSystem.Rating(state.Data.Balance, ip.TotalFans));
        }

        foreach (int t in talent.ReputationIpRating)
        {
            rep += ipRating >= t ? 1 : 0;
        }

        foreach (int t in talent.ReputationContract)
        {
            rep += state.ContractStanding >= t ? 1 : 0;
        }

        return Math.Max(0, Math.Min(4, rep));
    }

    public static string ReputationName(GameState state)
    {
        if (StudioRatingSystem.Enabled(state))
        {
            return $"{StudioRatingSystem.Stars(state)}★「{StudioRatingSystem.Name(state)}」";
        }

        List<string> names = state.Data.Balance.Talent.ReputationNames;
        int rep = Reputation(state);
        return rep < names.Count ? names[rep] : rep.ToString();
    }

    // ---- 招聘 / 解雇 / 扩建 ----

    /// <summary>招聘的周薪：要价；加价破例 × premiumOffer。</summary>
    public static int OfferSalary(GameState state, TalentCandidate c, bool premium) =>
        premium ? (int)((long)c.AskSalary * PremiumPermille(state) / 1000) : c.AskSalary;

    /// <summary>
    /// 名气差一档时的加价倍率‰ = premiumOffer，v0.39 工作室品牌每级把加价部分减 brandPremiumCut‰（满级 = 不加价也肯来）。
    /// </summary>
    public static int PremiumPermille(GameState state)
    {
        int premium = state.Data.Balance.Talent.PremiumOffer;
        int cut = Math.Min(1000, state.StudioBrand * state.Data.Balance.Department.BrandPremiumCut);
        return premium - (int)((long)Math.Max(0, premium - 1000) * cut / 1000);
    }

    /// <summary>名气够不够：够 = 0；差一档、可以加价破例 = 1；差太多 = 2。</summary>
    public static int ReputationGap(GameState state, TalentCandidate c)
    {
        int gap = c.MinReputation - Reputation(state);
        return gap <= 0 ? 0 : gap == 1 ? 1 : 2;
    }

    /// <summary>招聘校验：通过返回 null。</summary>
    public static string? ValidateHire(GameState state, int candidateId, int teamId, bool premium)
    {
        TalentCandidate? c = state.Candidates.Find(x => x.Id == candidateId);
        if (c is null)
        {
            return "这名候选人已经不在市场上了。";
        }

        Team? team = state.GetTeam(teamId);
        if (team is null)
        {
            return "没有这个团队。";
        }

        if (state.CountMembers(team.Id) >= team.RoomCapacity)
        {
            return $"{team.Name} 的房间满了（{team.RoomCapacity} 人），先扩建。";
        }

        DepartmentDef? department = team.DepartmentTypeId is null ? null : state.Data.GetDepartment(team.DepartmentTypeId);
        if (department is not null && !department.Jobs.Contains(c.Employee.JobId))
        {
            return $"{department.Name}不收{state.Data.GetJob(c.Employee.JobId)?.Name}。";
        }

        if (department is null && IsSpecialist(state, c.Employee.JobId))
        {
            return $"{state.Data.GetJob(c.Employee.JobId)?.Name}是专业职种，只能进对应的部门。";
        }

        if (CoverageSystem.ValidateTrainee(state, team) is string trainee)
        {
            return trainee; // v0.40：培训名额看人事人数
        }

        int gap = ReputationGap(state, c);
        if (gap == 2 || (gap == 1 && !premium))
        {
            return gap == 1 ? "对你们没兴趣（名气差一档：可以开 2 倍价钱试试）。" : "对你们没兴趣（工作室名气不够）。";
        }

        // v0.29：签约金可以用银行额度；超额时不能招人。
        return BankSystem.CanSpend(state, SigningFee(state, c, premium), "付签约金 / 入职费");
    }

    /// <summary>签约金预估（界面用）。</summary>
    public static int SigningFee(GameState state, TalentCandidate c, bool premium)
    {
        Employee probe = Clone(c.Employee);
        probe.WeeklySalary = OfferSalary(state, c, premium);
        TraitSystem.AssignOnHire(state, probe);
        return TraitSystem.SigningFee(state, probe) + RecruitFee(state, c, premium);
    }

    /// <summary>中介 / 入职费（v0.24.1）：周薪 × 档位的 recruitFeeWeeks（新卒 0）。</summary>
    public static int RecruitFee(GameState state, TalentCandidate c, bool premium)
    {
        TalentTierDef? tier = state.Data.Balance.Talent.Tiers.Find(t => t.Id == c.TierId);
        return tier is null ? 0 : CoverageSystem.SigningFee(state, OfferSalary(state, c, premium) * tier.RecruitFeeWeeks); // v0.40 人力部 80% 打折
    }

    public static Employee Hire(GameState state, int candidateId, int teamId, bool premium)
    {
        string? error = ValidateHire(state, candidateId, teamId, premium);
        if (error is not null)
        {
            throw new ArgumentException(error);
        }

        TalentCandidate c = state.Candidates.Find(x => x.Id == candidateId)!;
        Employee e = Clone(c.Employee);
        int nextId = 1;
        foreach (Employee x in state.Employees)
        {
            nextId = Math.Max(nextId, x.Id + 1);
        }

        e.Id = nextId;
        e.TeamId = teamId;
        e.WeeklySalary = OfferSalary(state, c, premium);
        state.Funds -= RecruitFee(state, c, premium); // v0.24.1：中介 / 入职费（签约金在 AddEmployee 里扣）
        state.AddEmployee(e);
        // v0.24.1：直接招进培养室 = 先培养，结业去第一个制作班。
        GrowthSystem.OnMoved(state, e, state.Teams.Find(t => !t.IsDepartment)?.Id ?? Team.NoTeam);
        state.Candidates.Remove(c);
        state.PendingEvents.Add(new EmployeeHiredEvent(state.WeekIndex, e.Id, e.Name, e.WeeklySalary));
        return e;
    }

    /// <summary>解雇校验：通过返回 null。</summary>
    public static string? ValidateFire(GameState state, int employeeId)
    {
        Employee? e = state.Employees.Find(x => x.Id == employeeId);
        if (e is null)
        {
            return "没有这名员工。";
        }

        if (DepartmentSystem.IsBusy(state, employeeId) || IsOnContract(state, employeeId))
        {
            return $"{e.Name} 正在做工程包 / 外单，做完再说。";
        }

        if (state.PendingIncidents.Exists(p => p.EmployeeId == employeeId || p.OtherEmployeeId == employeeId || p.AffectedEmployeeIds.Contains(employeeId)))
        {
            return $"{e.Name} 牵扯到还没处理的事件，先处理事件。";
        }

        return null;
    }

    /// <summary>解雇：遣散费 severanceWeeks 周工资，同组成员士气 −fireMoraleHit。</summary>
    public static void Fire(GameState state, int employeeId)
    {
        string? error = ValidateFire(state, employeeId);
        if (error is not null)
        {
            throw new ArgumentException(error);
        }

        TalentBalanceDef talent = state.Data.Balance.Talent;
        Employee e = state.Employees.Find(x => x.Id == employeeId)!;
        long severance = (long)e.WeeklySalary * talent.SeveranceWeeks;
        state.Funds -= severance;
        int hit = CoverageSystem.FireMoraleHit(state, talent.FireMoraleHit); // v0.40：人力部满覆盖减半
        foreach (Employee peer in state.Employees)
        {
            if (peer.Id != e.Id && peer.TeamId == e.TeamId && e.TeamId != Team.NoTeam)
            {
                peer.Morale = Math.Max(0, peer.Morale - hit);
            }
        }

        foreach (Team team in state.Teams)
        {
            if (team.LeaderId == e.Id)
            {
                team.LeaderId = 0;
            }
        }

        state.Employees.Remove(e);
        state.PendingEvents.Add(new EmployeeFiredEvent(state.WeekIndex, e.Name, severance));
    }

    /// <summary>扩建费（万，随年代涨）。</summary>
    public static int ExpandCost(GameState state) => (int)EraSystem.Cost(state, state.Data.Balance.Talent.RoomExpandCost);

    public static void ExpandRoom(GameState state, int teamId)
    {
        Team team = state.GetTeam(teamId) ?? throw new ArgumentException("没有这个团队。");
        int cost = ExpandCost(state);
        string? error = BankSystem.CanSpend(state, cost, "扩建");
        if (error is not null)
        {
            throw new ArgumentException(error);
        }

        state.Funds -= cost;
        team.RoomCapacity += state.Data.Balance.Talent.RoomExpandSeats;
    }

    private static Employee Clone(Employee src)
    {
        var e = new Employee
        {
            Id = src.Id,
            TeamId = src.TeamId,
            Name = src.Name,
            JobId = src.JobId,
            Speed = src.Speed,
            Stability = src.Stability,
            Stamina = src.Stamina,
            Morale = src.Morale,
            Loyalty = src.Loyalty,
            WeeklySalary = src.WeeklySalary,
            Famous = src.Famous,
            CareerStartYear = src.CareerStartYear,
        };
        foreach (string dim in AllDimensions)
        {
            e.Skills.Set(dim, src.Skills.Get(dim));
            e.Potential.Set(dim, src.Potential.Get(dim));
        }

        e.Credits.AddRange(src.Credits);
        e.Traits.AddRange(src.Traits);
        e.StyleTags.AddRange(src.StyleTags);
        return e;
    }

    // ---- 外单 ----

    public static bool IsOnContract(GameState state, int employeeId) => state.Contracts.Exists(c => c.StaffIds.Contains(employeeId));

    /// <summary>本周在外单上的员工（流水线排班跳过他们）。</summary>
    public static HashSet<int> ContractStaff(GameState state)
    {
        var set = new HashSet<int>();
        foreach (ContractJob c in state.Contracts)
        {
            set.UnionWith(c.StaffIds);
        }

        return set;
    }

    private static void MaybeOfferContract(GameState state)
    {
        TalentBalanceDef talent = state.Data.Balance.Talent;
        if (talent.ContractChance <= 0 || state.ContractOffers.Count >= talent.ContractMax || !state.Teams.Exists(t => !t.IsDepartment && state.CountMembers(t.Id) > 0))
        {
            return;
        }

        var rng = new Rng(state.WorldSeed ^ ((ulong)(uint)state.WeekIndex * 0xA0761D6478BD642FUL), 9302);
        int chance = talent.ContractChance + Reputation(state) * talent.ContractChancePerRep;
        if (!rng.ChancePermille(chance))
        {
            return;
        }

        int staff = rng.Next(talent.ContractStaffMin, talent.ContractStaffMax + 1);
        int weeks = rng.Next(talent.ContractWeeksMin, talent.ContractWeeksMax + 1);
        state.ContractOffers.Add(new ContractOffer
        {
            Id = state.NextContractId++,
            Client = talent.ContractClients.Count > 0 ? rng.Pick(talent.ContractClients) : "别家工作室",
            Staff = staff,
            Weeks = weeks,
            Pay = (int)EraSystem.Cost(state, (long)staff * weeks * talent.ContractPayPerStaffWeek),
            ExpiresWeek = state.WeekIndex + talent.ContractOfferWeeks,
        });
    }

    /// <summary>能派去做外单的成员：制作班里、不休假、不在工程包 / 外单上的、会做制作工序的人，技能高的优先（别家要的是质量）。</summary>
    public static List<Employee> ContractCandidates(GameState state, Team team)
    {
        var list = new List<Employee>();
        foreach (Employee e in state.Employees)
        {
            JobDef? job = state.Data.GetJob(e.JobId);
            if (e.TeamId == team.Id && e.LeaveWeeks <= 0 && job is not null && job.Processes.Count > 0
                && !DepartmentSystem.IsBusy(state, e.Id) && !IsOnContract(state, e.Id))
            {
                list.Add(e);
            }
        }

        list.Sort((a, b) => a.Skills.Top() != b.Skills.Top() ? b.Skills.Top().CompareTo(a.Skills.Top()) : a.Id.CompareTo(b.Id));
        return list;
    }

    public static string? ValidateContract(GameState state, int offerId, int teamId)
    {
        ContractOffer? offer = state.ContractOffers.Find(o => o.Id == offerId);
        if (offer is null)
        {
            return "这张外单已经没了。";
        }

        Team? team = state.GetTeam(teamId);
        if (team is null || team.IsDepartment)
        {
            return "外单要派制作班去做。";
        }

        int free = ContractCandidates(state, team).Count;
        return free < offer.Staff ? $"{team.Name} 能派的人只有 {free} 个，这张单要 {offer.Staff} 人。" : null;
    }

    public static ContractJob AcceptContract(GameState state, int offerId, int teamId)
    {
        string? error = ValidateContract(state, offerId, teamId);
        if (error is not null)
        {
            throw new ArgumentException(error);
        }

        ContractOffer offer = state.ContractOffers.Find(o => o.Id == offerId)!;
        Team team = state.GetTeam(teamId)!;
        var job = new ContractJob { Id = offer.Id, Client = offer.Client, TeamId = team.Id, WeeksLeft = offer.Weeks, Pay = offer.Pay };
        foreach (Employee e in ContractCandidates(state, team).GetRange(0, offer.Staff))
        {
            job.StaffIds.Add(e.Id);
        }

        state.ContractOffers.Remove(offer);
        state.Contracts.Add(job);
        return job;
    }

    /// <summary>外单成功度‰ = 派去成员主技能平均 × 1000 ÷ 60（和工程包同口径，不抽波动）。</summary>
    public static int ContractPower(GameState state, ContractJob job)
    {
        long sum = 0;
        int n = 0;
        foreach (int id in job.StaffIds)
        {
            Employee? e = state.Employees.Find(x => x.Id == id);
            if (e is not null)
            {
                sum += e.Skills.Get(MainDimension(state, e.JobId));
                n++;
            }
        }

        return n == 0 ? 0 : (int)Math.Min(2000, sum * 1000 / (n * DepartmentSystem.BaselineSkill));
    }

    private static void Settle(GameState state, ContractJob job)
    {
        TalentBalanceDef talent = state.Data.Balance.Talent;
        int power = ContractPower(state, job);
        long pay = (long)job.Pay * (700 + power / 2) / 1000;
        if (power >= talent.ContractGoodPower)
        {
            state.ContractStanding += talent.ContractRepGain;
            StudioRatingSystem.OnContractGood(state, job.Client); // v0.27：评级进度
        }
        else if (power < talent.ContractBadPower)
        {
            state.ContractStanding = Math.Max(0, state.ContractStanding - talent.ContractRepLoss);
            pay /= 2;
        }

        state.Funds += pay;
        state.PendingEvents.Add(new ContractCompletedEvent(state.WeekIndex, job.Client, power, (int)pay));
    }
}
