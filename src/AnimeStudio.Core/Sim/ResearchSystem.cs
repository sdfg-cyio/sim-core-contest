using System;
using System.Collections.Generic;
using AnimeStudio.Core.Common;
using AnimeStudio.Core.Data;
using AnimeStudio.Core.Model;

namespace AnimeStudio.Core.Sim;

/// <summary>
/// 研究（v0.34，设计 `研究设计.md`，数据 research.json + balance.research）。全程整数，周推进不抽三路随机流。
///
/// 开不开：GameState.Research 为 null = 这一局不开研究（测试场景、批量、生涯 bot、旧档）：题材全部可用，工艺不起作用。
///   NewGame.Create 开的新局才开（StartNew），旧档按 v33 迁移规则在 Restore 里补（SeedLegacy）。
/// 研究点：研究部（DepartmentDef.Research）在岗成员每周 = 部门水平（研究 70% + 管理 30%）× 速度 × 疲劳 × 士气 × pointsPerSkillPermille‰，全部门相加。
///   只进队列第一项；第一项还没付钱就先付（钱不够不推进）；满了完成，零头作废；做完队列空了、开了 AutoNext 就挑当前能研究、最短的那项。
/// 列表（Listed）：硬门槛年份前不出现；软门槛首次年份前 softGateYears 年进列表；minYear 之前都不出现；常年一直在。
/// 要研究部：研发组、部门组都要；题材在首次年份之前研究（先驱）要。
/// 进度条长度：题材按跟风缩短 = min(followCutMax, 近 followSeasons 季用这个题材的作品数 × followPerWork + 潮流强度 × followTrendPermille‰)，
///   先驱（首次年份之前）不缩；其余组不缩。
/// 工艺：业界按现实年份到第几代（craftYears）；作品立项时冻结业界那一代（AnimeWork.CraftEra），市场基准 × craftPermille[业界代]，
///   本社员工贡献 × craftPermille[自己的代]（第 1 代自带，研究了第 n 代就是第 n 代），外包贡献按业界那一代。
/// </summary>
public static class ResearchSystem
{
    public static bool Active(GameState state) => state.Research is not null && state.Data.Research.Count > 0;

    public static bool IsDone(GameState state, string researchId) =>
        state.Research is not null && state.Research.Done.Contains(researchId);

    /// <summary>这个题材的研究项（没有 = 不用研究）。</summary>
    public static ResearchDef? GenreItem(GameData data, string elementId) => data.GetGenreResearch(elementId);

    /// <summary>题材能不能用来立原创企划：不开研究 / 没有研究项 = 能；否则研究过才能。</summary>
    public static bool GenreAvailable(GameState state, string elementId)
    {
        if (!Active(state))
        {
            return true;
        }

        ResearchDef? item = GenreItem(state.Data, elementId);
        return item is null || IsDone(state, item.Id);
    }

    /// <summary>对手（不研究）能不能用这个题材：现实里已经有了（首次年份到了，且过了 minYear）。</summary>
    public static bool RealWorldAvailable(GameState state, string elementId)
    {
        ResearchDef? item = GenreItem(state.Data, elementId);
        int year = EraSystem.Year(state);
        return item is null || (item.Year <= year && item.MinYear <= year);
    }

    /// <summary>这一年现实里已经出现的题材数（v0.35：竞争平均撞车、饱和度按它摊，免得还没出现的题材把分母撑大）。至少 1。</summary>
    public static int RealWorldCount(GameState state)
    {
        int n = 0;
        foreach (ElementDef e in state.Data.Elements)
        {
            n += RealWorldAvailable(state, e.Id) ? 1 : 0;
        }

        return Math.Max(1, n);
    }

    // ---- 列表、门槛 ----

    /// <summary>这一年研究项在不在研究栏里（不管做没做过）。</summary>
    public static bool Listed(GameState state, ResearchDef item) => Listed(state.Data.Balance.Research, item, EraSystem.Year(state));

    public static bool Listed(ResearchBalanceDef b, ResearchDef item, int year)
    {
        if (item.MinYear > 0 && year < item.MinYear)
        {
            return false;
        }

        return item.Gate switch
        {
            ResearchGates.Hard => year >= item.Year,
            ResearchGates.Soft => year >= item.Year - b.SoftGateYears,
            _ => true,
        };
    }

    /// <summary>先驱：题材在它现实里的首次年份之前研究 / 立项。</summary>
    public static bool IsPioneer(ResearchDef item, int year) => item.Kind == ResearchKinds.Genre && item.Year > 0 && year < item.Year;

    /// <summary>要不要研究部：研究项本身要求的，或者题材做先驱。</summary>
    public static bool NeedsDepartment(GameState state, ResearchDef item) =>
        item.NeedsDepartment || IsPioneer(item, EraSystem.Year(state));

    public static bool HasDepartment(GameState state) => ResearchTeams(state).Count > 0;

    private static List<Team> ResearchTeams(GameState state)
    {
        var teams = new List<Team>();
        foreach (Team t in state.Teams)
        {
            if (t.DepartmentTypeId is string type && state.Data.GetDepartment(type) is { Research: true })
            {
                teams.Add(t);
            }
        }

        return teams;
    }

    /// <summary>进度条长度（研究点）：题材按跟风缩短（先驱不缩），最多缩 followCutMax‰。</summary>
    public static int Length(GameState state, ResearchDef item) => item.Points * (1000 - FollowCut(state, item)) / 1000;

    /// <summary>
    /// 跟风缩短‰：题材按业界作品数 + 潮流（先驱 0）；技法读年份曲线（对手不记技法：首次年份前 0，之后每年涨，techniqueFollowYears 年缩满）；
    /// 内核、工艺、工程、部门不缩。
    /// </summary>
    public static int FollowCut(GameState state, ResearchDef item)
    {
        ResearchBalanceDef b = state.Data.Balance.Research;
        if (item.Kind == ResearchKinds.Technique)
        {
            int years = EraSystem.Year(state) - item.Year;
            return item.Year <= 0 || years <= 0 ? 0 : Math.Min(b.FollowCutMax, b.FollowCutMax * years / Math.Max(1, b.TechniqueFollowYears));
        }

        if (item.Kind != ResearchKinds.Genre || IsPioneer(item, EraSystem.Year(state)))
        {
            return 0;
        }

        long cut = (long)RecentWorks(state, item.Target, b.FollowSeasons) * b.FollowPerWork
            + (long)FashionSystem.TrendStrength(state, item.Target, out _) * b.FollowTrendPermille / 1000;
        return (int)Math.Max(0, Math.Min(b.FollowCutMax, cut));
    }

    /// <summary>最近 seasons 季开播、用了这个题材（主副都算）的作品数：对手 + 玩家。</summary>
    public static int RecentWorks(GameState state, string elementId, int seasons)
    {
        int from = state.WeekIndex - seasons * RivalSystem.WeeksPerSeason;
        int count = 0;
        if (state.Market is not null)
        {
            foreach (RivalWork w in state.Market.Works)
            {
                if (w.AirStartWeek > from && w.AirStartWeek <= state.WeekIndex && w.ElementIds.Contains(elementId))
                {
                    count++;
                }
            }
        }

        foreach (AnimeWork w in state.Works)
        {
            if (w.AirStartWeekIndex > from && w.AirStartWeekIndex <= state.WeekIndex && w.ElementIds.Contains(elementId))
            {
                count++;
            }
        }

        return count;
    }

    /// <summary>费用（万日元，× 年代成本）。</summary>
    public static long Cost(GameState state, ResearchDef item) => EraSystem.Cost(state, item.Cost);

    /// <summary>能不能开始 / 排进队列。null = 能。</summary>
    public static string? CanResearch(GameState state, string researchId)
    {
        if (!Active(state))
        {
            return "这一局没有开研究。";
        }

        ResearchDef? item = state.Data.GetResearch(researchId);
        if (item is null)
        {
            return $"没有这个研究项：{researchId}";
        }

        if (IsDone(state, item.Id))
        {
            return $"{item.Name}已经研究过了。";
        }

        if (!Listed(state, item))
        {
            return item.Gate == ResearchGates.Hard ? $"{item.Name}要到 {item.Year} 年才能研究。" : $"{item.Name}现在还不在研究栏里。";
        }

        if (item.Previous.Length > 0 && !IsDone(state, item.Previous))
        {
            return $"要先研究{state.Data.GetResearch(item.Previous)?.Name ?? item.Previous}。";
        }

        if (NeedsDepartment(state, item) && !HasDepartment(state))
        {
            return IsPioneer(item, EraSystem.Year(state)) ? $"{item.Name}现在还没人做过，做先驱要有研究部。" : $"{item.Name}要有研究部。";
        }

        return null;
    }

    // ---- 命令入口 ----

    /// <summary>马上研究：放到队列最前（原来的第一项往后挪，进度保留）。</summary>
    public static void Start(GameState state, string researchId)
    {
        string id = Qualified(state, researchId);
        Throw(CanResearch(state, id));
        ResearchState r = state.Research!;
        r.Queue.Remove(id);
        r.Queue.Insert(0, id);
    }

    /// <summary>排到队尾。</summary>
    public static void Enqueue(GameState state, string researchId)
    {
        string id = Qualified(state, researchId);
        Throw(CanResearch(state, id));
        ResearchState r = state.Research!;
        if (!r.Queue.Contains(id))
        {
            r.Queue.Add(id);
        }
    }

    /// <summary>移出队列（进度和已付的钱保留）。</summary>
    public static void Remove(GameState state, string researchId)
    {
        if (!Active(state))
        {
            throw new ArgumentException("这一局没有开研究。");
        }

        state.Research!.Queue.Remove(Qualified(state, researchId));
    }

    private static string Qualified(GameState state, string id) => state.Data.GetResearch(id)?.Id ?? id;

    private static void Throw(string? error)
    {
        if (error is not null)
        {
            throw new ArgumentException(error);
        }
    }

    public static ResearchProgress ProgressOf(ResearchState r, string id)
    {
        ResearchProgress? p = r.Progress.Find(x => x.Id == id);
        if (p is null)
        {
            p = new ResearchProgress { Id = id };
            r.Progress.Add(p);
        }

        return p;
    }

    public static int PointsOf(GameState state, string id) => state.Research?.Progress.Find(x => x.Id == id)?.Points ?? 0;

    // ---- 每周 ----

    /// <summary>研究部成员一周的研究点（不在岗 = 0）。</summary>
    public static int MemberPoints(GameState state, DepartmentDef dept, Employee e)
    {
        if (e.LeaveWeeks > 0 || TalentSystem.IsOnContract(state, e.Id))
        {
            return 0;
        }

        BalanceDef balance = state.Data.Balance;
        long p = DepartmentSystem.MemberSkill(state, dept, e);
        p = p * Capacity.Interpolate(balance.SpeedCurve, e.Speed) / 1000;
        p = p * Capacity.Interpolate(balance.FatigueCurve, e.Fatigue) / 1000;
        if (balance.MoraleCurve.Count >= 2)
        {
            p = p * Capacity.Interpolate(balance.MoraleCurve, e.Morale) / 1000;
        }

        return (int)Math.Max(0, p * balance.Research.PointsPerSkillPermille / 1000);
    }

    /// <summary>全社每周研究点（研究部相加）。</summary>
    public static int WeeklyPoints(GameState state)
    {
        int total = 0;
        foreach (Team team in ResearchTeams(state))
        {
            DepartmentDef dept = state.Data.GetDepartment(team.DepartmentTypeId!)!;
            foreach (Employee e in state.Employees)
            {
                if (e.TeamId == team.Id)
                {
                    total += MemberPoints(state, dept, e);
                }
            }
        }

        return total;
    }

    /// <summary>研究部在岗成员（GrowthSystem 给他们记干活经验用）。</summary>
    public static List<(Employee Employee, DepartmentDef Department)> Researchers(GameState state)
    {
        var list = new List<(Employee, DepartmentDef)>();
        foreach (Team team in ResearchTeams(state))
        {
            DepartmentDef dept = state.Data.GetDepartment(team.DepartmentTypeId!)!;
            foreach (Employee e in state.Employees)
            {
                if (e.TeamId == team.Id && e.LeaveWeeks <= 0 && !TalentSystem.IsOnContract(state, e.Id))
                {
                    list.Add((e, dept));
                }
            }
        }

        return list;
    }

    /// <summary>每周（EconomySystem 之后、GrowthSystem 之前）：研究点进队列第一项。</summary>
    public static void RunWeek(GameState state)
    {
        if (!Active(state))
        {
            return;
        }

        ResearchState r = state.Research!;
        int points = WeeklyPoints(state);
        r.LastWeekPoints = points;
        DropInvalid(state);
        if (r.Queue.Count == 0 && r.AutoNext)
        {
            PickNext(state);
        }

        if (r.Queue.Count == 0 || points <= 0)
        {
            return;
        }

        string id = r.Queue[0];
        ResearchDef item = state.Data.GetResearch(id)!;
        ResearchProgress p = ProgressOf(r, id);
        if (!p.Paid)
        {
            long cost = Cost(state, item);
            if (state.Funds < cost)
            {
                return; // 钱不够：不推进（界面显示「等钱」）
            }

            state.Funds -= cost;
            p.Paid = true;
            state.PendingEvents.Add(new ResearchStartedEvent(state.WeekIndex, item.Id, item.Name, cost));
        }

        p.Points += points;
        if (p.Points < Length(state, item))
        {
            return;
        }

        Complete(state, item);
        if (r.Queue.Count == 0 && r.AutoNext)
        {
            PickNext(state);
        }
    }

    /// <summary>完成（零头作废）：记进 Done、出队列、发事件。</summary>
    public static void Complete(GameState state, ResearchDef item)
    {
        ResearchState r = state.Research!;
        if (!r.Done.Contains(item.Id))
        {
            r.Done.Add(item.Id);
        }

        r.Queue.Remove(item.Id);
        r.Progress.RemoveAll(x => x.Id == item.Id);
        state.PendingEvents.Add(new ResearchCompletedEvent(state.WeekIndex, item.Id, item.Name,
            IsPioneer(item, EraSystem.Year(state))));
    }

    /// <summary>队列里已经不能研究的项（做完了 / 前代被撤）拿掉，免得卡住。</summary>
    private static void DropInvalid(GameState state)
    {
        ResearchState r = state.Research!;
        r.Queue.RemoveAll(id => state.Data.GetResearch(id) is null || r.Done.Contains(id));
    }

    /// <summary>自动接下一项：当前能研究的里进度条最短的（同长按数据表顺序）；有研究部才挑要研究部的。</summary>
    public static void PickNext(GameState state)
    {
        ResearchDef? best = null;
        int bestLength = int.MaxValue;
        foreach (ResearchDef item in state.Data.Research)
        {
            if (CanResearch(state, item.Id) is not null)
            {
                continue;
            }

            int left = Length(state, item) - PointsOf(state, item.Id);
            if (left < bestLength)
            {
                best = item;
                bestLength = left;
            }
        }

        if (best is not null)
        {
            state.Research!.Queue.Add(best.Id);
        }
    }

    // ---- 开局 ----

    /// <summary>
    /// 新局开研究：常识年 ≤ 开局年的题材自带；另从「已在研究栏、不是先驱、要研究」的题材里随机送 startGiftMin～Max 个
    /// （本地 Rng(WorldSeed ^ 常数)，不消耗三路随机流）；开局擅长题材不在里面就直接给。
    /// 工艺第 1 代不是研究项，天然自带；解锁年 ≤ 开局年的第 2～4 代也自带。
    /// </summary>
    public static void StartNew(GameState state)
    {
        if (state.Data.Research.Count == 0)
        {
            return;
        }

        var r = new ResearchState();
        state.Research = r;
        int year = EraSystem.Year(state);
        var candidates = new List<ResearchDef>();
        foreach (ResearchDef item in state.Data.Research)
        {
            if (item.Kind == ResearchKinds.Craft && item.Year <= year)
            {
                r.Done.Add(item.Id); // 解锁年 ≤ 开局年的工艺自带（研究设计.md §三）
                continue;
            }

            if (item.Kind != ResearchKinds.Genre)
            {
                continue;
            }

            if (item.CommonYear > 0 && item.CommonYear <= year)
            {
                r.Done.Add(item.Id);
            }
            else if (Listed(state, item) && !IsPioneer(item, year))
            {
                candidates.Add(item);
            }
        }

        ResearchBalanceDef b = state.Data.Balance.Research;
        var rng = new Rng(state.WorldSeed ^ 0x5EA2C4u, 7717);
        int gifts = Math.Min(candidates.Count, rng.Next(b.StartGiftMin, b.StartGiftMax + 1));
        for (int i = 0; i < gifts; i++)
        {
            int k = rng.Next(candidates.Count);
            r.Done.Add(candidates[k].Id);
            candidates.RemoveAt(k);
        }

        if (state.SpecialtyGenre.Length > 0 && GenreItem(state.Data, state.SpecialtyGenre) is ResearchDef specialty && !r.Done.Contains(specialty.Id))
        {
            r.Done.Add(specialty.Id);
        }

        // v0.36：内核 / 技法按常识年自带（内核另随机送 startThemeGift 个；同一个本地 Rng 接着抽，不动上面题材的结果）。
        var themes = new List<ResearchDef>();
        foreach (ResearchDef item in SeedSellingPoints(state, year))
        {
            if (item.Kind == ResearchKinds.Theme)
            {
                themes.Add(item);
            }
        }

        int themeGifts = Math.Min(themes.Count, rng.Next(b.StartThemeGiftMin, b.StartThemeGiftMax + 1));
        for (int i = 0; i < themeGifts; i++)
        {
            int k = rng.Next(themes.Count);
            r.Done.Add(themes[k].Id);
            themes.RemoveAt(k);
        }
    }

    /// <summary>
    /// 看点自带（v0.36）：常识年 ≤ year 的内核 / 技法记为已研究（技法：常年 commonYear = 1、技术 = 门槛年份、创意 = 0 要研究）。
    /// 返回还没自带的内核 / 技法研究项（开局随机送内核用）。
    /// </summary>
    public static List<ResearchDef> SeedSellingPoints(GameState state, int year)
    {
        ResearchState r = state.Research!;
        var rest = new List<ResearchDef>();
        foreach (ResearchDef item in state.Data.Research)
        {
            if (!ResearchKinds.IsSellingPoint(item.Kind) || r.Done.Contains(item.Id))
            {
                continue;
            }

            if (item.CommonYear > 0 && item.CommonYear <= year)
            {
                r.Done.Add(item.Id);
            }
            else
            {
                rest.Add(item);
            }
        }

        return rest;
    }

    /// <summary>
    /// v32 及以前的新局（开了银行 = NewGame 开的）读档：按开局年补自带（常识题材、解锁年 ≤ 开局年的工艺，不随机送），
    /// 已经用过的题材算已研究，已建培养室算人力部已研究。
    /// 测试场景 / 批量的旧档（没开银行）保持不开研究。
    /// </summary>
    public static void SeedLegacy(GameState state)
    {
        if (!state.BankEnabled || state.Research is not null || state.Data.Research.Count == 0)
        {
            return;
        }

        var r = new ResearchState();
        state.Research = r;
        int startYear = GameClock.GetDate(0, state.StartYear).Year;
        foreach (ResearchDef item in state.Data.Research)
        {
            bool used = item.Kind == ResearchKinds.Genre && state.Works.Exists(w => w.ElementIds.Contains(item.Target));
            bool common = item.Kind == ResearchKinds.Genre && item.CommonYear > 0 && item.CommonYear <= startYear;
            bool specialty = item.Kind == ResearchKinds.Genre && item.Target == ContentIds.Qualify(state.SpecialtyGenre);
            bool craft = item.Kind == ResearchKinds.Craft && item.Year <= startYear;
            // 已建培养室记为人力部已研究（培养室 v0.40 并进人力部）
            bool hr = item.Kind == ResearchKinds.Department && item.Target == "hr-dept" && state.Teams.Exists(t => GrowthSystem.IsTrainingRoom(state, t));
            if (used || common || specialty || craft || hr)
            {
                r.Done.Add(item.Id);
            }
        }

        SeedSellingPoints(state, startYear);
    }

    // ---- 工艺 ----

    /// <summary>业界这一年到第几代（1 起）。</summary>
    public static int IndustryCraft(GameState state, int year)
    {
        List<int> years = state.Data.Balance.Research.CraftYears;
        int gen = 1;
        for (int i = 1; i < years.Count; i++)
        {
            if (years[i] > 0 && year >= years[i])
            {
                gen = i + 1;
            }
        }

        return gen;
    }

    /// <summary>这道工序有没有工艺（research.json 里有它的工艺项；剧本没有）。</summary>
    public static bool HasCraft(GameData data, string processId) =>
        data.Research.Exists(r => r.Kind == ResearchKinds.Craft && r.Target == processId);

    /// <summary>本社这道工序的工艺代：第 1 代自带；研究了第 n 代就是 n（取最高）。不开研究 = 业界当年那一代。</summary>
    public static int PlayerCraft(GameState state, string processId)
    {
        if (!Active(state))
        {
            return IndustryCraft(state, EraSystem.Year(state));
        }

        int gen = 1;
        foreach (string id in state.Research!.Done)
        {
            ResearchDef? item = state.Data.GetResearch(id);
            if (item is not null && item.Kind == ResearchKinds.Craft && item.Target == processId)
            {
                gen = Math.Max(gen, item.Generation);
            }
        }

        return gen;
    }

    public static int CraftPermille(GameState state, int generation)
    {
        List<int> table = state.Data.Balance.Research.CraftPermille;
        return table.Count == 0 ? 1000 : table[Math.Max(0, Math.Min(table.Count - 1, generation - 1))];
    }

    /// <summary>这部作品这道工序的市场基准倍率‰：作品立项时冻结的业界代（CraftEra 0 / 没有工艺 = 1000）。</summary>
    public static int BenchmarkCraftPermille(GameState state, AnimeWork work, string processId) =>
        work.CraftEra <= 0 || !HasCraft(state.Data, processId) ? 1000 : CraftPermille(state, work.CraftEra);

    /// <summary>这部作品这道工序本社贡献的倍率‰：自己的工艺代；外包按业界当年那一代（CraftEra 0 / 没有工艺 = 1000）。</summary>
    public static int ContributionCraftPermille(GameState state, AnimeWork work, string processId, bool outsourced)
    {
        if (work.CraftEra <= 0 || !HasCraft(state.Data, processId))
        {
            return 1000;
        }

        int gen = outsourced ? IndustryCraft(state, EraSystem.Year(state)) : PlayerCraft(state, processId);
        return CraftPermille(state, gen);
    }

    /// <summary>五道工序里工艺代最低的那道（研究页、标记用；没有工艺 = 1）。</summary>
    public static int LowestCraft(GameState state)
    {
        int low = int.MaxValue;
        foreach (ProcessDef p in state.Data.Processes)
        {
            if (HasCraft(state.Data, p.Id))
            {
                low = Math.Min(low, PlayerCraft(state, p.Id));
            }
        }

        return low == int.MaxValue ? 1 : low;
    }

    // ---- 立项标记 ----

    /// <summary>立项时（CreateWorkCommand）：冻结业界工艺代（开了研究才冻结），记先驱 / 跟风 / 工艺落后。</summary>
    public static void MarkWork(GameState state, AnimeWork work)
    {
        int year = EraSystem.Year(state);
        if (Active(state))
        {
            work.CraftEra = IndustryCraft(state, year);
            foreach (ProcessDef p in state.Data.Processes)
            {
                work.BehindCraft |= HasCraft(state.Data, p.Id) && PlayerCraft(state, p.Id) < work.CraftEra;
            }
        }

        foreach (string id in work.ElementIds)
        {
            if (GenreItem(state.Data, id) is ResearchDef item && IsPioneer(item, year))
            {
                work.Pioneer = true;
            }
        }

        if (work.ElementIds.Count > 0)
        {
            string main = work.ElementIds[0];
            ResearchDef? item = GenreItem(state.Data, main);
            bool popularWindow = item is not null && item.PopularYear > 0 && year >= item.PopularYear && year <= item.PopularYear + 2;
            work.TrendFollow = FashionSystem.TrendStrength(state, main, out _) > 0 || popularWindow;
        }
    }

    /// <summary>已研究的题材数（不开研究 = 全部题材数）。</summary>
    public static int GenresKnown(GameState state)
    {
        int n = 0;
        foreach (ElementDef e in state.Data.Elements)
        {
            n += GenreAvailable(state, e.Id) ? 1 : 0;
        }

        return n;
    }
}
