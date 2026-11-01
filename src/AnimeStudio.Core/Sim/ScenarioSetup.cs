using System;
using System.Collections.Generic;
using System.Linq;
using AnimeStudio.Core.Data;
using AnimeStudio.Core.Model;

namespace AnimeStudio.Core.Sim;

/// <summary>
/// W3 验收场景（Console / Tools / 测试共用，保证三处跑的是同一份数值）。
///   最小团队 8 人：1 编剧、1 演出、3 原画、2 动画、1 摄影·CG，配音外包 —— 必须做不完一季。
///   标准团队 19 人（前置 StandardPreweeks 周）—— 必须刚好做得完（存稿 2～5、0～1 话强行交片）。
/// </summary>
public static class ScenarioSetup
{
    /// <summary>12 话季构成（数值锚点用；混入日常回控制平均负担）。
    /// 负担为 v0.4 设计值（v0.4.2 恢复，不再为凑锚点改话型卡）。</summary>
    public static readonly string[] DefaultSeason =
    {
        EpisodeTypeIds.Intro,        // 1  引入（load 2）
        EpisodeTypeIds.Daily,        // 2  日常（load 1）
        EpisodeTypeIds.Event,        // 3  事件（load 2）
        EpisodeTypeIds.Character,    // 4  角色回（load 2）
        EpisodeTypeIds.Daily,        // 5  日常（load 1）
        EpisodeTypeIds.Relationship, // 6  关系回（load 2）
        EpisodeTypeIds.Event,        // 7  事件（load 2）
        EpisodeTypeIds.Turning,      // 8  转折（load 3）
        EpisodeTypeIds.Swimsuit,     // 9  泳装回（load 2）
        EpisodeTypeIds.Climax,       // 10 高潮（load 4）
        EpisodeTypeIds.Character,    // 11 角色回（load 2）
        EpisodeTypeIds.Finale,       // 12 收尾（load 2）
    };

    /// <summary>v0.19 校准用「随手企划」：日常扎堆、高潮放太早、泳装回放后段、最终话是日常。</summary>
    public static readonly string[] CarelessSeason =
    {
        EpisodeTypeIds.Daily, EpisodeTypeIds.Daily, EpisodeTypeIds.Daily, EpisodeTypeIds.Climax,
        EpisodeTypeIds.Daily, EpisodeTypeIds.Swimsuit, EpisodeTypeIds.Daily, EpisodeTypeIds.Event,
        EpisodeTypeIds.Daily, EpisodeTypeIds.Daily, EpisodeTypeIds.Swimsuit, EpisodeTypeIds.Daily,
    };

    /// <summary>v0.19 校准用「懂行企划」：与默认季负担相同，泳装回挪到中段、高潮前有转折、收尾压轴。</summary>
    public static readonly string[] ThoughtfulSeason =
    {
        EpisodeTypeIds.Intro, EpisodeTypeIds.Daily, EpisodeTypeIds.Event, EpisodeTypeIds.Character,
        EpisodeTypeIds.Swimsuit, EpisodeTypeIds.Relationship, EpisodeTypeIds.Event, EpisodeTypeIds.Turning,
        EpisodeTypeIds.Daily, EpisodeTypeIds.Climax, EpisodeTypeIds.Character, EpisodeTypeIds.Finale,
    };

    /// <summary>
    /// v0.27 玩家默认季构成（立项页初始值 / 「套用通用模板」/ 委托草案）：照默认走不吃位置扣分（试玩反馈 F2），即懂行企划。
    /// DefaultSeason 仍是数值锚点与批量基线，不跟着改。
    /// </summary>
    public static string[] PlayerSeason => ThoughtfulSeason;

    /// <summary>场景员工默认技能（v0.6）：职种能做的工序对应维度取此值，其余维度 0。</summary>
    public const int DefaultSkill = 60;

    /// <summary>按职种创建场景员工：职种 → 工序 → 技能维度，设为 DefaultSkill。</summary>
    public static Employee CreateEmployee(GameState state, int id, string name, string jobId)
    {
        var employee = new Employee { Id = id, Name = name, JobId = jobId };
        Data.JobDef? job = state.Data.GetJob(jobId);
        if (job is not null)
        {
            foreach (string processId in job.Processes)
            {
                Data.ProcessDef? process = state.Data.GetProcess(processId);
                if (process is not null)
                {
                    employee.Skills.Set(process.SkillDimension, DefaultSkill);
                }
            }
        }

        return employee;
    }

    /// <summary>W2 数值锚点团队（最小团队 8 人），配音外包。</summary>
    public static void AddMinimumTeam(GameState state)
    {
        int id = 1;
        void Add(string name, string jobId) =>
            state.AddEmployee(CreateEmployee(state, id++, name, jobId));

        Add("宫森", "screenwriter");
        Add("铃木", "director");
        Add("小林", "key-animator");
        Add("佐佐木", "key-animator");
        Add("田中", "key-animator");
        Add("山本", "inbetweener");
        Add("中村", "inbetweener");
        Add("井上", "compositor");
    }

    /// <summary>标准团队默认前置周数（v0.4.2 sweep 校准：存稿 5、强行 1）。</summary>
    public const int StandardPreweeks = 10;

    /// <summary>
    /// 标准团队 19 人：编剧 1、演出 1、原画 9、动画 4、画面 4。
    /// v0.4.2 恢复话型负担后 sweep 结论：原 12 人配置在任何前置下都 ≥3 话强行，
    /// 内部团队需扩到约 19 人才能"刚好做得完"；W5 作画外包上线后再评估缩回小团队 + 外包。
    /// </summary>
    public static void AddStandardTeam(GameState state)
    {
        int id = 1;
        void Add(string name, string jobId) =>
            state.AddEmployee(CreateEmployee(state, id++, name, jobId));

        Add("宫森", "screenwriter");
        Add("铃木", "director");
        Add("小林", "key-animator");
        Add("佐佐木", "key-animator");
        Add("田中", "key-animator");
        Add("藤原", "key-animator");
        Add("渡边", "key-animator");
        Add("伊藤", "key-animator");
        Add("加藤", "key-animator");
        Add("吉田", "key-animator");
        Add("山田", "key-animator");
        Add("山本", "inbetweener");
        Add("中村", "inbetweener");
        Add("松本", "inbetweener");
        Add("木村", "inbetweener");
        // 画面组 4 人 = 美术 1 + 摄影·CG 3（v0.33 仕上、CG 合并；开局阵容留给统一平衡版再调）。
        Add("井上", "compositor");
        Add("阿部", "artist");
        Add("清水", "compositor");
        Add("林", "compositor");
        ScaleForEra(state);
    }

    /// <summary>
    /// 小作坊 6 人（v0.13）：编剧、演出、原画 2、动画 1、摄影·CG 1。靠外包才做得完一季（见 ApplyTinyStudioOutsourcing）。
    /// </summary>
    public static void AddTinyStudio(GameState state)
    {
        int id = 1;
        void Add(string name, string jobId) =>
            state.AddEmployee(CreateEmployee(state, id++, name, jobId));

        Add("宫森", "screenwriter");
        Add("铃木", "director");
        Add("小林", "key-animator");
        Add("田中", "key-animator");
        Add("山本", "inbetweener");
        Add("井上", "compositor");
        ScaleForEra(state);
    }

    /// <summary>小作坊默认前置周数（v0.13 批量校准）。</summary>
    public const int TinyPreweeks = 16;

    /// <summary>中等工作室默认前置周数、房间座位（v0.24）。</summary>
    public const int MidPreweeks = 16;

    public const int MidRoom = 15;

    /// <summary>资金开局：资金（万）与座位（v0.24）。</summary>
    public const long RichFunds = 10000;

    public const int RichRoom = 30;

    /// <summary>老牌工作室（原标准开局）自带的名气档（v0.24）。</summary>
    public const int VeteranReputation = 2;

    /// <summary>
    /// 中等工作室 8 人（v0.24 新默认，另有 2 人宣传部）：编剧、演出、原画 2、动画 2、美术、摄影·CG。
    /// 中坚为主（技能 52～64），其中 1 名动画师是新人（38，天赋不低）。员工 Id 1～8。
    /// 自己做不完一季：要外包（ApplyMidStudioOutsourcing）、先做短片、接外单，慢慢招人。
    /// </summary>
    public static void AddMidStudio(GameState state)
    {
        state.Teams[0].RoomCapacity = MidRoom;
        int id = 1;
        void Add(string name, string jobId, int skill, int potential)
        {
            Employee e = CreateEmployee(state, id++, name, jobId);
            string dim = TalentSystem.MainDimension(state, jobId);
            e.Skills.Set(dim, skill);
            TalentSystem.DefaultPotential(e);
            e.Potential.Set(dim, potential);
            state.AddEmployee(e);
        }

        Add("宫森", "screenwriter", 60, 66);
        Add("铃木", "director", 62, 68);
        Add("小林", "key-animator", 64, 70);
        Add("田中", "key-animator", 56, 63);
        Add("山本", "inbetweener", 52, 60);
        Add("中村", "inbetweener", 38, 74);
        Add("阿部", "artist", 58, 64);
        Add("井上", "compositor", 55, 61);
        ScaleForEra(state);
    }

    /// <summary>年代放大编制的职种（编剧、演出各一人管全局，不跟着加）。</summary>
    private static readonly string[] EraScaledJobs = { "key-animator", "inbetweener", "artist", "compositor" };

    /// <summary>年代加人的姓氏（同名会让测试和界面难认，所以单独一组）。</summary>
    private static readonly string[] EraNames = { "高桥", "斋藤", "森", "池田", "桥本", "石川", "前田", "冈田", "长谷川", "后藤", "近藤", "村上", "远藤", "青木", "坂本", "福田" };

    /// <summary>
    /// v0.27.8 开局编制随年代工作量放大：预设班底是按 2003 年的张数配的，后期开局同样的「中等工作室」人要多一些，
    /// 不然一开局就做不完（对手每部作品要的人数也同样 × 年代工作量）。
    /// 原画、动画、美术、摄影·CG 每职种按人数 × (倍率 − 1) 四舍五入加人，复制该职种中间那个人的技能 / 天赋；房间不够就加座。
    /// 基准年（倍率 1000）什么都不做。
    /// </summary>
    public static void ScaleForEra(GameState state)
    {
        int factor = EraSystem.WorkloadFactor(state);
        if (factor <= 1000)
        {
            return;
        }

        Team team = state.Teams[0];
        int nextId = state.Employees.Count == 0 ? 1 : state.Employees.Max(e => e.Id) + 1;
        int name = 0;
        foreach (string job in EraScaledJobs)
        {
            var members = state.Employees.Where(e => e.TeamId == team.Id && e.JobId == job)
                .OrderBy(e => e.Skills.Get(TalentSystem.MainDimension(state, job))).ThenBy(e => e.Id).ToList();
            int extra = (int)(((long)members.Count * (factor - 1000) + 500) / 1000);
            for (int i = 0; i < extra && members.Count > 0; i++)
            {
                Employee template = members[members.Count / 2];
                Employee e = CreateEmployee(state, nextId++, EraNames[name++ % EraNames.Length] + (name > EraNames.Length ? name.ToString() : string.Empty), job);
                foreach (string dim in Dimensions.All)
                {
                    e.Skills.Set(dim, template.Skills.Get(dim));
                    e.Potential.Set(dim, template.Potential.Get(dim));
                }

                e.TeamId = template.TeamId;
                team.RoomCapacity = Math.Max(team.RoomCapacity, state.CountMembers(team.Id) + 1);
                state.AddEmployee(e);
            }
        }
    }

    /// <summary>中等工作室的外包方案：作画 60%、画面 50% 交给海外外包。</summary>
    public static void ApplyMidStudioOutsourcing(GameState state, AnimeWork work)
    {
        new SetOutsourcingCommand { WorkId = work.Id, ProcessId = "animation", OutsourcerId = "core:overseas", SharePermille = 600 }.Apply(state);
        new SetOutsourcingCommand { WorkId = work.Id, ProcessId = "visual", OutsourcerId = "core:overseas", SharePermille = 500 }.Apply(state);
    }

    /// <summary>资金开局（v0.24）：1 亿、30 座空办公室，没有员工（第 0 周人才市场开放）。</summary>
    public static void SetupRichStart(GameState state)
    {
        state.Funds = RichFunds;
        state.Teams[0].RoomCapacity = RichRoom;
    }

    /// <summary>小作坊的外包方案：作画 80%、画面 70% 交给海外外包（便宜、产能大、质量偏低）。</summary>
    public static void ApplyTinyStudioOutsourcing(GameState state, AnimeWork work)
    {
        new SetOutsourcingCommand { WorkId = work.Id, ProcessId = "animation", OutsourcerId = "core:overseas", SharePermille = 800 }.Apply(state);
        new SetOutsourcingCommand { WorkId = work.Id, ProcessId = "visual", OutsourcerId = "core:overseas", SharePermille = 700 }.Apply(state);
    }

    /// <summary>
    /// 测试场景直接送一个部门（v0.29：专业部门有建造费了，场景里送的不收钱，批量对照数值不变）。返回团队 Id。
    /// 玩家 / 生涯 bot 走 CreateDepartmentCommand 照常付钱。
    /// </summary>
    public static int AddFreeDepartment(GameState state, string type, string name, int capacity)
    {
        Data.DepartmentDef def = state.Data.GetDepartment(type) ?? throw new ArgumentException($"部门类型不存在：{type}");
        state.IgnorePackageUnlocks = true; // v0.39：送部门的测试场景不看工程包解锁（生涯模拟在 setup 之后关掉）
        Team team = state.AddTeam(name, capacity);
        team.DepartmentTypeId = def.Id;
        if (def.Training)
        {
            team.Course = def.SkillDimension;
        }

        return team.Id;
    }

    /// <summary>
    /// 三个专业部门（v0.14）：作画部 3 人（原画）、画面部 2 人（美术 + 摄影·CG）、音响部 2 人。成员技能 60。
    /// 员工 Id 从 200 起，避免与团队场景冲突。返回（作画部, 画面部, 音响部）的团队 Id。
    /// </summary>
    public static (int Animation, int Visual, int Sound) AddStandardDepartments(GameState state)
    {
        int Create(string type, string name, int capacity) => AddFreeDepartment(state, type, name, capacity);

        int animation = Create("animation-dept", "作画部", 6);
        int visual = Create("visual-dept", "画面部", 4);
        int sound = Create("sound-dept", "音响部", 4);
        int id = 200;
        void Add(int teamId, string name, string jobId)
        {
            Employee e = CreateEmployee(state, id++, name, jobId);
            e.TeamId = teamId;
            if (jobId == "sound-engineer")
            {
                e.Skills.Set(Dimensions.Sound, DefaultSkill); // 音响职种没有流水线工序，技能单独设
            }

            state.AddEmployee(e);
        }

        Add(animation, "大塚", "key-animator");
        Add(animation, "金田", "key-animator");
        Add(animation, "井上俊", "key-animator");
        Add(visual, "小林七", "artist");
        Add(visual, "荒牧", "compositor");
        Add(sound, "鹤冈", "sound-engineer");
        Add(sound, "菅野", "sound-engineer");
        return (animation, visual, sound);
    }

    /// <summary>
    /// 质量部（v0.40）：开局送 count 名检查（管理、研究各 skill）。返回部门 Id。workId &gt; 0 时同时挂靠这部作品。
    /// </summary>
    public static int AddQualityDepartment(GameState state, int count, int skill, int workId = 0)
    {
        int team = AddFreeDepartment(state, "quality-dept", "质量部", Math.Max(4, count));
        for (int i = 0; i < count; i++)
        {
            Employee e = CreateEmployee(state, 400 + i, $"检查{i + 1}", "inspector");
            e.TeamId = team;
            e.Skills.Set(Dimensions.Management, skill);
            e.Skills.Set(Dimensions.Research, skill);
            state.AddEmployee(e);
        }

        if (workId > 0)
        {
            CoverageSystem.Attach(state, team, workId);
        }

        return team;
    }

    /// <summary>市场部（v0.41）：开局送 count 名市场（交际、研究各 skill）。返回部门 Id。</summary>
    public static int AddMarketDepartment(GameState state, int count, int skill)
    {
        int team = AddFreeDepartment(state, "market-dept", "市场部", Math.Max(4, count));
        for (int i = 0; i < count; i++)
        {
            Employee e = CreateEmployee(state, 420 + i, $"市场{i + 1}", "marketer");
            e.TeamId = team;
            e.Skills.Set(Dimensions.Social, skill);
            e.Skills.Set(Dimensions.Research, skill);
            state.AddEmployee(e);
        }

        return team;
    }

    /// <summary>宣传部（v0.23）：开局送 2 名宣传营销（交际、管理各 55）。返回部门 Id；数据里没有宣传部时返回 0。</summary>
    public static int AddPromotionDepartment(GameState state, int firstId = 400)
    {
        if (state.Data.GetDepartment("promo-dept") is null)
        {
            return 0;
        }

        int teamId = AddFreeDepartment(state, "promo-dept", "宣传部", 4);
        string[] names = { "宣传·森", "宣传·早川" };
        for (int i = 0; i < names.Length; i++)
        {
            Employee e = CreateEmployee(state, firstId + i, names[i], "promoter");
            e.Skills.Set(Dimensions.Social, 55);
            e.Skills.Set(Dimensions.Management, 55);
            e.TeamId = teamId;
            state.AddEmployee(e);
        }

        return teamId;
    }

    /// <summary>
    /// 默认工程包方案（v0.14 批量用）：开工时下单美术设定集、原创配乐、名场面冲刺（高潮回），
    /// 以及精修画面（高潮回、最终话）。
    /// </summary>
    public static void ApplyStandardPackages(GameState state, AnimeWork work, (int Animation, int Visual, int Sound) depts)
    {
        new StartPackageCommand { TeamId = depts.Visual, PackageId = "art-settings", WorkId = work.Id }.Apply(state);
        new StartPackageCommand { TeamId = depts.Sound, PackageId = "original-soundtrack", WorkId = work.Id }.Apply(state);
        Episode climax = work.Episodes.Find(e => e.EpisodeTypeId == EpisodeTypeIds.Climax)!;
        new StartPackageCommand { TeamId = depts.Animation, PackageId = "sakuga-push", WorkId = work.Id, EpisodeIds = new[] { climax.EpisodeId } }.Apply(state);
    }

    /// <summary>
    /// 最小版续作（v0.16，完整续作链在 W10）：沿用前作的演员表（角色本体、定位）和题材，默认季构成，开播周 = 当前周 + preweeks + 1。
    /// 声优合同不继承：每个角色都要重新谈。上一部的声优记在角色身上，换人会有粉丝反弹。
    /// </summary>
    public static AnimeWork CreateSequel(GameState state, AnimeWork prequel, string title, int preweeks)
    {
        AnimeWork sequel = ProductionSetup.CreateWork(state, title, state.WeekIndex + preweeks + 1, DefaultSeason);
        foreach (CastMember member in prequel.Cast)
        {
            ProductionSetup.AddToCast(state, sequel, member.CharacterId, member.Role);
        }

        sequel.ElementIds.AddRange(prequel.ElementIds);
        sequel.SlotId = prequel.SlotId; // v0.22：续作沿用时段
        // v0.21：续作归入前作的 IP（第几季按 IP 下作品数）。外部 IP 的版权在 CreateWorkCommand 里处理，这里是测试 / 批量用的快捷方式。
        IpSystem.EnsureIps(state);
        IpRecord? ip = state.GetIp(prequel.IpId);
        if (ip is not null)
        {
            sequel.IpId = ip.Id;
            sequel.SeasonNo = IpSystem.WorksOf(state, ip.Id).Count;
            PromotionSystem.Announce(state, sequel); // v0.23.1：续作公告带着前作粉丝的知名度
        }

        AssignFeatured(state, sequel);
        return sequel;
    }

    /// <summary>
    /// 批量 / 测试用（v0.21）：把一部刚建好的作品改成「买下版权池里读者最多、买得起的原作」的改编：
    /// 付版权费（计入成本），换成原作的题材与原作角色（原来的默认演员删掉）。没有买得起的原作返回 false。
    /// </summary>
    public static bool AdaptBestAffordable(GameState state, AnimeWork work, long budget)
    {
        IpSystem.RunWeek(state);
        // v0.22：挑「预计首话观众」最多的（题材放在这个时段的盘子 + 原作读者来看的人），不是只看读者数。
        int year = DemographicSystem.AirYear(state, work);
        long Expected(RightsOffer o) =>
            DemographicSystem.EstimatePool(state.Data, o.ElementIds, work.SlotId, year) + o.Readers * state.Data.Balance.Ip.ReaderTurnout / 1000;
        RightsOffer? best = null;
        foreach (RightsOffer o in state.RightsOffers)
        {
            // 批量用：只看预算，不看当前资金（全明星的签约金先扣掉了，玩家这时会先买版权再签人）。
            if (o.Price <= budget && (best is null || Expected(o) > Expected(best)))
            {
                best = o;
            }
        }

        if (best is null)
        {
            return false;
        }

        var oldIds = new List<int>();
        foreach (CastMember m in work.Cast)
        {
            oldIds.Add(m.CharacterId);
        }

        work.Cast.Clear();
        state.Characters.RemoveAll(c => oldIds.Contains(c.Id));
        IpRecord oldIp = state.GetIp(work.IpId)!;
        if (oldIp is not null && IpSystem.WorksOf(state, oldIp.Id).Count == 1)
        {
            state.Ips.Remove(oldIp);
        }

        int price = best.Price;
        IpRecord ip = IpSystem.Acquire(state, best);
        ip.RightsHeld = false;
        work.IpId = ip.Id;
        work.SeasonNo = 1;
        work.ElementIds.Clear();
        work.ElementIds.AddRange(ip.ElementIds);
        work.RightsFee = price;
        work.Cost += price;
        state.Funds -= price;
        PromotionSystem.Announce(state, work); // v0.23.1：改编公告带着原作读者的知名度
        foreach (Character c in IpSystem.CharactersOf(state, ip.Id))
        {
            ProductionSetup.AddToCast(state, work, c.Id, IpSystem.SourceRole(state, c));
        }

        foreach (Episode e in work.Episodes)
        {
            e.CharacterIds.Clear();
        }

        AssignFeatured(state, work);
        return true;
    }

    /// <summary>
    /// 批量 / 测试用的选角策略（v0.16）：每名演员依次找 tier 档（rookie 名气 &lt; 200 / mid / top 名气 ≥ 600）里演技最高、
    /// 有档期、不在冷却中的声优，按 要价 × offerPermille‰ 出价；谈不成换下一位，最多 attempts 次。返回谈成的人数。
    /// </summary>
    public static int CastVoices(GameState state, AnimeWork work, string tier, int offerPermille, int attempts = 4)
    {
        int signed = 0;
        foreach (CastMember member in work.Cast)
        {
            signed += CastMember(state, work, member, tier, offerPermille, attempts) ? 1 : 0;
        }

        return signed;
    }

    /// <summary>主角请一线声优（要价 × 1.3），其余演员请中坚（按要价）。现实中常见的阵容。</summary>
    public static int CastLeadStar(GameState state, AnimeWork work)
    {
        int signed = 0;
        foreach (CastMember member in work.Cast)
        {
            bool isLead = member.Role == CastRole.Lead;
            signed += CastMember(state, work, member, isLead ? "top" : "mid", isLead ? 1300 : 1000, 4) ? 1 : 0;
        }

        return signed;
    }

    /// <summary>给一名演员选角：tier 档里按演技降序（Id 兜底）逐个谈，谈成即停。</summary>
    private static bool CastMember(GameState state, AnimeWork work, CastMember member, string tier, int offerPermille, int attempts)
    {
        var candidates = new List<VoiceActorDef>();
        foreach (VoiceActorDef def in VoicePoolSystem.Active(state)) // v0.29：声优池会变
        {
            int fame = VoiceSystem.Fame(state, def);
            bool inTier = tier switch
            {
                "rookie" => fame < 200,
                "top" => fame >= 600,
                _ => fame >= 200 && fame < 600,
            };
            if (inTier)
            {
                candidates.Add(def);
            }
        }

        candidates.Sort((a, b) =>
        {
            int c = VoiceSystem.Acting(state, b).CompareTo(VoiceSystem.Acting(state, a));
            return c != 0 ? c : string.CompareOrdinal(a.Id, b.Id);
        });

        int tries = 0;
        foreach (VoiceActorDef def in candidates)
        {
            if (tries >= attempts)
            {
                break;
            }

            int offer = Math.Max(1, VoiceSystem.Ask(state, def) * offerPermille / 1000);
            if (VoiceSystem.Validate(state, work.Id, member.CharacterId, def.Id, offer) is not null)
            {
                continue;
            }

            tries++;
            if (VoiceSystem.Negotiate(state, work.Id, member.CharacterId, def.Id, offer))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>3 话短片（v0.13）：引入、角色回、收尾。第一局教程用。</summary>
    public static readonly string[] ShortFilm = { EpisodeTypeIds.Intro, EpisodeTypeIds.Character, EpisodeTypeIds.Finale };

    /// <summary>
    /// v0.25 两季度（24 话）通用模板：前半季照通用模板走到第 12 话的阶段高潮，后半季再起一轮（新事件 → 转折 → 最终高潮 → 收尾）。
    /// 不犯软规则（第 3 话不是日常、没有连续 3 话日常、高潮前有转折）。
    /// </summary>
    public static readonly string[] LongSeason =
    {
        EpisodeTypeIds.Intro, EpisodeTypeIds.Daily, EpisodeTypeIds.Event, EpisodeTypeIds.Character,
        EpisodeTypeIds.Daily, EpisodeTypeIds.Relationship, EpisodeTypeIds.Event, EpisodeTypeIds.Swimsuit,
        EpisodeTypeIds.Character, EpisodeTypeIds.Daily, EpisodeTypeIds.Turning, EpisodeTypeIds.Climax,
        EpisodeTypeIds.Event, EpisodeTypeIds.Daily, EpisodeTypeIds.Character, EpisodeTypeIds.Relationship,
        EpisodeTypeIds.Daily, EpisodeTypeIds.Event, EpisodeTypeIds.Character, EpisodeTypeIds.Relationship,
        EpisodeTypeIds.Turning, EpisodeTypeIds.Event, EpisodeTypeIds.Climax, EpisodeTypeIds.Finale,
    };

    /// <summary>
    /// v0.27.8 自动玩家（批量 / 生涯）的前置周数随年代工作量变长：张数多了，同样的班底要更早开工（向上取整）。
    /// 现实里也是这样：后期的番普遍提前一两年开工。玩家自己定档不受影响。
    /// </summary>
    public static int EraPreweeks(GameState state, int preweeks) =>
        (int)(((long)preweeks * EraSystem.WorkloadFactor(state) + 999) / 1000);

    /// <summary>
    /// 按季构成创建 12 话作品；开播周 = preweeks + 1。
    /// 数据里有人物标签时同时建立默认演员表（DefaultCastSpecs，关系类型声明百合），并按 AssignFeatured 规则给角色回 / 关系回指定主角色。
    /// </summary>
    public static AnimeWork CreateSeason(
        GameState state, string title, int preweeks, string[]? episodeTypeIds = null)
    {
        string[] season = episodeTypeIds ?? DefaultSeason;
        AnimeWork work = ProductionSetup.CreateWork(state, title, preweeks + 1, season);
        if (state.Data.CharacterTags.Count > 0)
        {
            AddDefaultCast(state, work);
            work.Relation = DefaultRelation;
            AssignFeatured(state, work);
        }

        // v0.10：默认题材「JK × 恐龙」（与作品名《放学后，霸王龙在天台等我》一致），数据里没有时跳过。
        foreach (string elementId in DefaultElements)
        {
            if (state.Data.GetElement(elementId) is not null)
            {
                work.ElementIds.Add(elementId);
            }
        }

        return work;
    }

    /// <summary>默认题材元素（v0.10）。</summary>
    public static readonly string[] DefaultElements = { "core:jk", "core:dinosaur" };

    /// <summary>
    /// 新局（开研究）企划页的默认题材：开局年份 1995～2015 都自带的两个（恐龙要研究了）。
    /// v0.35 换成校园日常 × 美食：两个都是日常调性，不吃调性冲突（v0.34 的 × 机甲吃 −80‰）。
    /// 黄金场景、批量、测试场景不开研究，仍用 DefaultElements。
    /// </summary>
    public static readonly string[] NewGameElements = { "core:jk", "core:cooking" };

    public const string NewGameTitle = "放学后的料理研究部";

    /// <summary>默认作品的关系类型声明（v0.38）：纪子 × 学姐是百合向。</summary>
    public const string DefaultRelation = RelationIds.Yuri;

    /// <summary>
    /// 默认演员表（v0.38 人物设定）：纪子（主角，天然呆）、黑羽学姐（搭档，三无 · 前辈 · 黑长直）、
    /// 小霸（吉祥物，天然呆 · 龙人）、阿绫（配角，元气）。核心演员仍是纪子和学姐两人（同 v0.8）。每次调用给新的实例（CastSpec 可以被改）。
    /// </summary>
    public static CastSpec[] DefaultCastSpecs() => new[]
    {
        new CastSpec { Name = "纪子", Role = CastRole.Lead, Design = Design("core:airhead", Gender.Female, looks: new[] { "core:ahoge", "core:brown-hair" }) },
        new CastSpec { Name = "黑羽学姐", Role = CastRole.Partner, Design = Design("core:kuudere", Gender.Female, new[] { "core:senpai" }, new[] { "core:long-black-straight", "core:black-hair" }) },
        new CastSpec { Name = "小霸", Role = CastRole.Mascot, Design = Design("core:airhead", Gender.Unknown, race: "core:dragonkin", looks: new[] { "core:short-hair", "core:green-hair" }) },
        new CastSpec { Name = "阿绫", Role = CastRole.Support, Design = Design("core:genki", Gender.Female, looks: new[] { "core:ponytail", "core:red-hair" }) },
    };

    /// <summary>拼一份人物设定（种族默认人类）。</summary>
    public static CharacterDesign Design(string personality, Gender gender, string[]? traits = null, string[]? looks = null, string race = CharacterFitSystem.HumanRaceId)
    {
        var d = new CharacterDesign { PersonalityId = personality, Gender = gender, RaceId = race };
        d.TraitIds.AddRange(traits ?? new string[0]);
        d.LookIds.AddRange(looks ?? new string[0]);
        return d;
    }

    public static void AddDefaultCast(GameState state, AnimeWork work)
    {
        foreach (CastSpec spec in DefaultCastSpecs())
        {
            Character character = state.AddCharacter(spec.Name, spec.Design);
            ProductionSetup.AddToCast(state, work, character.Id, spec.Role);
        }
    }

    /// <summary>
    /// 默认主角色安排：角色回依次轮给核心角色（主角、主要角色……），关系回给前两名核心角色。
    /// 默认季：第 4 话纪子、第 6 话纪子 × 学姐、第 11 话学姐——两名核心角色都有自己的角色回。
    /// </summary>
    public static void AssignFeatured(GameState state, AnimeWork work)
    {
        List<CastMember> core = PopularitySystem.CoreCast(work);
        if (core.Count == 0)
        {
            return;
        }

        int next = 0;
        foreach (Episode episode in work.Episodes)
        {
            Data.EpisodeTypeDef? type = state.Data.GetEpisodeType(episode.EpisodeTypeId);
            if (type is null)
            {
                continue;
            }

            if (type.RequiredCharacters == 1)
            {
                ProductionSetup.SetFeatured(state, work, episode, core[next % core.Count].CharacterId);
                next++;
            }
            else if (type.RequiredCharacters == 2 && core.Count >= 2)
            {
                ProductionSetup.SetFeatured(state, work, episode, core[0].CharacterId, core[1].CharacterId);
            }
        }
    }
}
