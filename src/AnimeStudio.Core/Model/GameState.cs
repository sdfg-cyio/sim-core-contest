using System;
using System.Collections.Generic;
using AnimeStudio.Core.Common;
using AnimeStudio.Core.Data;
using AnimeStudio.Core.Sim;

namespace AnimeStudio.Core.Model;

/// <summary>
/// 一局游戏的全部可变状态（聚合根）。
/// 存档读档以 <see cref="Capture"/> 快照为权威数据；Command 日志仅用于调试回放（不进快照、不承诺跨平台一致）。
/// 配置（GameData）不属于可变状态，不进快照，读档时重新加载。
/// 快照内禁止字典：所有集合都是有序 List。
/// </summary>
public sealed class GameState
{
    /// <summary>RNG 流编号：模拟主流程（产能、稳定性波动）。</summary>
    public const ulong StreamPipeline = 1;

    /// <summary>RNG 流编号：事件触发。</summary>
    public const ulong StreamEvents = 2;

    /// <summary>RNG 流编号：内容生成（评论、名场面、作品名）。只读模拟状态，绝不影响模拟结果。</summary>
    public const ulong StreamContent = 3;

    public int StartYear { get; }

    /// <summary>已推进的周数。0 = 开局第一周开始前。</summary>
    public int WeekIndex { get; internal set; }

    /// <summary>模拟主流程随机流（产能、W4 稳定性波动）。</summary>
    public Rng PipelineRng { get; private set; }

    /// <summary>事件触发随机流。</summary>
    public Rng EventRng { get; private set; }

    /// <summary>内容生成随机流。原则：内容层的任何改动都不能改变模拟结果。</summary>
    public Rng ContentRng { get; private set; }

    /// <summary>只读配置（话型卡、工序、职种、平衡数值）。</summary>
    public GameData Data { get; }

    /// <summary>本 tick 产生的事件。驱动层在 tick 结束后统一取走并清空。</summary>
    public List<GameEvent> PendingEvents { get; } = new();

    /// <summary>全部团队（一个团队对应一间房），按 Id 升序。新开局自动创建团队 1。</summary>
    public List<Team> Teams { get; } = new();

    /// <summary>全部在职员工。</summary>
    public List<Employee> Employees { get; } = new();

    /// <summary>全部作品（含进行中与完结）。</summary>
    public List<AnimeWork> Works { get; } = new();

    /// <summary>待决事项（交片日落下）。非空时 Simulation.AdvanceWeek 拒绝推进。</summary>
    public List<PendingDecision> PendingDecisions { get; } = new();

    /// <summary>开启加班的工序 ID 列表（工序级加班；员工级见 Employee.IsOvertime）。有序 List，无字典。</summary>
    public List<string> OvertimeProcessIds { get; } = new();

    /// <summary>待处理事件（v0.7）。不阻塞推进：推进时自动按 default 结算。</summary>
    public List<PendingIncident> PendingIncidents { get; } = new();

    /// <summary>
    /// 上一次 AdvanceWeek 的本周报告（v0.27，表现层只读）。不进快照：读档 / 新开局后为 null，直到推进一周。
    /// </summary>
    public WeekReport? LastWeekReport { get; internal set; }

    /// <summary>已处理事件记录（v0.7），按处理顺序。</summary>
    public List<PendingIncident> IncidentLog { get; } = new();

    /// <summary>事件冷却（v0.7）。</summary>
    public List<IncidentCooldown> IncidentCooldowns { get; } = new();

    /// <summary>资金（万日元，v0.9）。允许为负：跌破 0 时发 FundsNegativeEvent，破产结局待定。</summary>
    public long Funds { get; internal set; }

    /// <summary>角色（v0.8，跨作品保留），按 Id 升序。</summary>
    public List<Character> Characters { get; } = new();

    /// <summary>角色关系热度（v0.8），按 (A, B) 创建顺序；A &lt; B。</summary>
    public List<Relationship> Relationships { get; } = new();

    /// <summary>工程包订单（v0.14），含已完成的记录，按 Id 升序。</summary>
    public List<DepartmentJob> DepartmentJobs { get; } = new();

    /// <summary>部门资产（v0.14）。</summary>
    public List<DepartmentAsset> DepartmentAssets { get; } = new();

    /// <summary>待接的外单邀约（v0.15），按 Id 升序。</summary>
    public List<ExternalOffer> ExternalOffers { get; } = new();

    /// <summary>
    /// 存档种子（v0.16）：开局种子，进快照。用来派生「不消耗随机数」的世界状态（别家占用的声优档期），
    /// 这样查询、显示都不会推进任何随机流。
    /// </summary>
    public ulong WorldSeed { get; internal set; }

    /// <summary>声优状态（v0.16），第一次接触时才建立，按建立顺序。</summary>
    public List<VoiceActorState> VoiceActors { get; } = new();

    /// <summary>IP（v0.21），按 Id 升序。</summary>
    public List<IpRecord> Ips { get; } = new();

    /// <summary>版权池（v0.21），按 Id 升序。</summary>
    public List<RightsOffer> RightsOffers { get; } = new();

    /// <summary>版权池上次刷新的季（-1 = 还没生成过）。</summary>
    public int RightsSeason { get; set; } = -1;

    public int NextRightsOfferId { get; set; } = 1;

    /// <summary>委托公告板（v0.26），按 Id 升序。接下的委托挂到作品上（AnimeWork.Commission）。</summary>
    public List<Commission> Commissions { get; } = new();

    /// <summary>公告板上次刷新的季（-1 = 还没生成过）。</summary>
    public int CommissionSeason { get; set; } = -1;

    public int NextCommissionId { get; set; } = 1;

    // ---- v0.24 人才市场、外单、名气（见 TalentSystem） ----

    /// <summary>人才市场的候选人。</summary>
    public List<TalentCandidate> Candidates { get; } = new();

    /// <summary>上次刷新人才市场的「刷新期」序号（-1 = 还没刷过）。</summary>
    public int TalentPeriod { get; set; } = -1;

    public int NextCandidateId { get; set; } = 1;

    /// <summary>挂着的外单、正在做的外单。</summary>
    public List<ContractOffer> ContractOffers { get; } = new();

    public List<ContractJob> Contracts { get; } = new();

    public int NextContractId { get; set; } = 1;

    /// <summary>外单信誉（做得好 +、做砸 −；名气的一项来源）。</summary>
    public int ContractStanding { get; set; }

    /// <summary>开局自带的名气档（老牌工作室 = 2）。v0.27 起只用于评级没启用时、和旧存档换算星数。</summary>
    public int ReputationBonus { get; set; }

    /// <summary>工作室评级（v0.27）：星数（1 起；0 = 还没初始化，读档 / 第一次用时按旧名气换算）。只升不降。</summary>
    public int StudioStars { get; set; }

    /// <summary>当前这根进度条攒了多少点。</summary>
    public int StarProgress { get; set; }

    /// <summary>升到当前星数的那一周（每档至少待 minWeeksPerStar 周）。</summary>
    public int StarSinceWeek { get; set; }

    /// <summary>最近的评级进度（最多 studioRating.logSize 条，新的在后）。</summary>
    public List<StarGain> StarLog { get; } = new();

    /// <summary>v0.39 外单客户冷却（做砸被拒收的那种外单，这个部门一段时间不来单）。</summary>
    public List<ExternalCooldown> ExternalCooldowns { get; } = new();

    /// <summary>v0.39 工作室品牌等级（宣传部「工作室品牌」，0～brandMaxLevel）与上次做的周（brandDecayWeeks 周不续降一级）。</summary>
    public int StudioBrand { get; set; }

    public int StudioBrandWeek { get; set; }

    /// <summary>v0.39 音效素材库：以后所有作品配音 +N 十分之一点；建库时的配音工艺代（工艺换代后失效）。0 = 没建。</summary>
    public int SfxLibraryTenths { get; set; }

    public int SfxLibraryCraft { get; set; }

    /// <summary>v0.41 周边商品线（含已关的记录），按 Id 升序。</summary>
    public List<MerchLine> MerchLines { get; } = new();

    public int NextMerchLineId { get; set; } = 1;

    /// <summary>v0.41 市场部适配记录（覆盖率 20% 起完结时记，永久保留）。</summary>
    public List<AdaptationRecord> AdaptationRecords { get; } = new();

    /// <summary>v0.44 大事记（按写入顺序 = 周升序）。对手作品的条目随对手旧作品一起清，其余永久保留。见 ChronicleSystem。</summary>
    public List<ChronicleEntry> Chronicle { get; } = new();

    /// <summary>v0.42 版权合作：挂着的邀约、签下的合约（含到期的记录），按 Id 升序。</summary>
    public List<CollabDeal> CollabOffers { get; } = new();

    public List<CollabDeal> CollabDeals { get; } = new();

    public int NextCollabId { get; set; } = 1;

    /// <summary>邀约已刷到第几季（同 CommissionSeason）。</summary>
    public int CollabSeason { get; set; }

    /// <summary>商务拓展（市场部工程包）有效到这一周（不含）。</summary>
    public int BizDevUntilWeek { get; set; }

    /// <summary>业界（v0.27 对手工作室模拟）。null = 还没初始化（rivals.json 缺失、或旧存档读档后第一次推进前）。玩家数值不读它。</summary>
    public RivalMarket? Market { get; set; }

    /// <summary>题材熟练度（v0.27.2，见 GenreMasterySystem）：做过的题材 → 累计点数（按题材 ID 排序）。</summary>
    public List<GenreMastery> GenreMastery { get; } = new();

    /// <summary>开局选的擅长题材（直接 1 档；空 = 没选）。</summary>
    public string SpecialtyGenre { get; set; } = string.Empty;

    /// <summary>研究（v0.34）。null = 这一局不开研究（见 ResearchState）；NewGame.Create 开的新局才有。</summary>
    public ResearchState? Research { get; set; }

    // ---- v0.29 银行信用与声优池（见 BankSystem / VoicePoolSystem） ----

    /// <summary>
    /// 这一局开了银行（v0.29，NewGame.Create 开的新局 = true）。测试场景直接 new GameState、v28 及以前的旧存档 = false：
    /// 资金为负没有后果（同 v0.28），黄金场景和旧档行为不变。
    /// </summary>
    public bool BankEnabled { get; set; }

    /// <summary>试跑（ForecastSystem）用：照算利息和超额，但不破产（预估只看排期和钱，不该半路停）。不进快照。</summary>
    public bool NoBankruptcy { get; set; }

    /// <summary>
    /// v0.39 测试场景（ScenarioSetup 直接送部门）：工程包不看星级 / 研究解锁，批量对照只量机制、不量解锁门槛。
    /// 生涯模拟、玩家局为 false。不进快照。
    /// </summary>
    public bool IgnorePackageUnlocks { get; set; }

    /// <summary>连续超出透支额度的周数（回到额度内清零）。</summary>
    public int OverLimitWeeks { get; set; }

    /// <summary>最近几周周末的资产（新的在后，最多 bank.peakWeeks 条）：额度按其中最高值算。</summary>
    public List<long> RecentAssets { get; } = new();

    /// <summary>破产（游戏结束）：AdvanceWeek 拒绝推进。</summary>
    public bool Bankrupt { get; set; }

    /// <summary>出道的新声优（不在 voice_actors.json 里，按出道顺序）。查声优一律走 GetVoiceActor / AllVoiceActors。</summary>
    public List<VoiceActorDef> DebutVoiceActors { get; } = new();

    /// <summary>声优池上次年度更新的年份（0 = 还没跑过：第一次会先按开局年份清掉超龄的初始声优）。</summary>
    public int VoicePoolYear { get; set; }

    /// <summary>按 Id 查声优（初始声优 + 出道新人，含已引退的）。</summary>
    public VoiceActorDef? GetVoiceActor(string id)
    {
        VoiceActorDef? def = Data.GetVoiceActor(id);
        if (def is not null)
        {
            return def;
        }

        string qualified = ContentIds.Qualify(id);
        return DebutVoiceActors.Find(v => v.Id == qualified);
    }

    /// <summary>全部声优（初始 + 出道，含已引退的；名册 / 挑人用 VoiceSystem.Active）。</summary>
    public IEnumerable<VoiceActorDef> AllVoiceActors()
    {
        foreach (VoiceActorDef v in Data.VoiceActors)
        {
            yield return v;
        }

        foreach (VoiceActorDef v in DebutVoiceActors)
        {
            yield return v;
        }
    }

    /// <summary>按 Id 查 IP；不存在返回 null。</summary>
    public IpRecord? GetIp(int ipId)
    {
        foreach (IpRecord ip in Ips)
        {
            if (ip.Id == ipId)
            {
                return ip;
            }
        }

        return null;
    }

    /// <summary>本周外包费（v0.13，流水线结算时累加，EconomySystem.RunWeek 汇报后清零）。不进快照：每周内产生、当周清空。</summary>
    public long WeekOutsourceSpend { get; internal set; }

    /// <summary>本周谁在哪一维干了活（v0.24.1，流水线写、GrowthSystem 同周读）。不进快照：每周开头清空。</summary>
    public HashSet<(int EmployeeId, string Dimension)> WeekWork { get; } = new();

    /// <summary>v0.31 本周自动精修（流水线写、WeekReportBuilder 同周读）：谁在哪一话哪道工序修了几处、加了多少分。不进快照：每周开头清空。</summary>
    public List<(int EmployeeId, int WorkId, int EpisodeId, string ProcessId, int Repaired, int Score)> WeekPolish { get; } = new();

    /// <summary>命令日志（含周序号），调试回放用。不进快照。</summary>
    public List<CommandLogEntry> CommandLog { get; } = new();

    public GameState(int startYear, ulong seed, GameData data)
    {
        StartYear = startYear;
        Data = data ?? throw new ArgumentNullException(nameof(data));
        PipelineRng = new Rng(seed, StreamPipeline);
        EventRng = new Rng(seed, StreamEvents);
        ContentRng = new Rng(seed, StreamContent);
        Funds = data.Balance.StartingFunds;
        WorldSeed = seed;
        StudioStars = data.Balance.StudioRating.Enabled ? 1 : 0; // v0.27：新工作室 1★（开局类型由 NewGame 改）
        Teams.Add(new Team
        {
            Id = Team.StartingTeamId,
            Name = Team.StartingTeamName,
            RoomCapacity = data.Balance.StartingRoomCapacity,
        });
    }

    private GameState(int startYear, GameData data)
    {
        StartYear = startYear;
        Data = data;
        PipelineRng = null!;
        EventRng = null!;
        ContentRng = null!;
    }

    /// <summary>员工统一入口：职种必须存在于 jobs.json（校验器之外的运行时兜底）。</summary>
    public void AddEmployee(Employee employee)
    {
        if (employee is null)
        {
            throw new ArgumentNullException(nameof(employee));
        }

        if (Data.GetJob(employee.JobId) is null)
        {
            throw new ArgumentException($"未知职种：{employee.JobId}（jobs.json 无此条目）。", nameof(employee));
        }

        if (employee.TeamId != Team.NoTeam)
        {
            Team team = GetTeam(employee.TeamId)
                ?? throw new ArgumentException($"员工 {employee.Id} 指向不存在的团队 {employee.TeamId}。", nameof(employee));
            if (CountMembers(team.Id) >= team.RoomCapacity)
            {
                throw new ArgumentException(
                    $"团队 {team.Id}（{team.Name}）房间已满（容量 {team.RoomCapacity}），员工 {employee.Id} 无法入队。", nameof(employee));
            }
        }

        if (employee.WeeklySalary <= 0)
        {
            employee.WeeklySalary = EconomySystem.MarketSalary(this, employee);
        }

        // v0.24：没设天赋上限的员工（场景员工）按「已接近顶点」补；入行年份缺省 = 开局前 5 年。
        TalentSystem.DefaultPotential(employee);
        if (employee.CareerStartYear <= 0)
        {
            employee.CareerStartYear = EraSystem.Year(this) - 5;
        }

        if (employee.SalarySkill <= 0)
        {
            employee.SalarySkill = employee.Skills.Get(TalentSystem.MainDimension(this, employee.JobId)); // v0.24.1：涨了 raiseGap 会要求加薪
        }

        // v0.15：明星特质与签约金（普通员工两者都没有，行为与 v0.14 相同）。
        TraitSystem.AssignOnHire(this, employee);
        employee.Famous |= TraitSystem.IsStar(this, employee); // 明星一定是知名员工
        int fee = TraitSystem.SigningFee(this, employee);
        Employees.Add(employee);
        if (fee > 0)
        {
            Funds -= fee;
            PendingEvents.Add(new SigningFeeEvent(WeekIndex, employee.Id, employee.Name, fee));
        }
    }

    /// <summary>新建团队（新房间）。Id = 现有最大 Id + 1，保持 Teams 按 Id 升序。</summary>
    public Team AddTeam(string name, int roomCapacity)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new ArgumentException("团队名不能为空。", nameof(name));
        }

        if (roomCapacity <= 0)
        {
            throw new ArgumentException($"房间容量必须为正，当前 {roomCapacity}。", nameof(roomCapacity));
        }

        int nextId = Team.StartingTeamId;
        foreach (Team existing in Teams)
        {
            if (existing.Id >= nextId)
            {
                nextId = existing.Id + 1;
            }
        }

        var team = new Team { Id = nextId, Name = name, RoomCapacity = roomCapacity };
        Teams.Add(team);
        return team;
    }

    /// <summary>按 Id 查团队；不存在返回 null。</summary>
    public Team? GetTeam(int teamId)
    {
        foreach (Team team in Teams)
        {
            if (team.Id == teamId)
            {
                return team;
            }
        }

        return null;
    }

    /// <summary>团队当前人数（成员关系只存在 Employee.TeamId 上）。</summary>
    public int CountMembers(int teamId)
    {
        int count = 0;
        foreach (Employee employee in Employees)
        {
            if (employee.TeamId == teamId)
            {
                count++;
            }
        }

        return count;
    }

    /// <summary>新建角色（Id = 现有最大 + 1）。性格必须存在于 character_tags.json；设定会被复制。</summary>
    public Character AddCharacter(string name, CharacterDesign design)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new ArgumentException("角色名不能为空。", nameof(name));
        }

        if (Data.GetCharacterTag(design.PersonalityId)?.Kind != CharacterTagKinds.Personality)
        {
            throw new ArgumentException($"未知性格：{design.PersonalityId}（character_tags.json 无此条目）。", nameof(design));
        }

        CharacterDesign copy = design.Clone();
        copy.PersonalityId = ContentIds.Qualify(copy.PersonalityId);
        copy.RaceId = ContentIds.Qualify(copy.RaceId);
        copy.TraitIds = copy.TraitIds.ConvertAll(id => ContentIds.Qualify(id));
        copy.LookIds = copy.LookIds.ConvertAll(id => ContentIds.Qualify(id));

        int nextId = 1;
        foreach (Character existing in Characters)
        {
            if (existing.Id >= nextId)
            {
                nextId = existing.Id + 1;
            }
        }

        var character = new Character { Id = nextId, Name = name, Design = copy };
        Characters.Add(character);
        return character;
    }

    /// <summary>按 Id 查角色；不存在返回 null。</summary>
    public Character? GetCharacter(int characterId)
    {
        foreach (Character character in Characters)
        {
            if (character.Id == characterId)
            {
                return character;
            }
        }

        return null;
    }

    /// <summary>取两人的关系（顺序无关）；不存在且 create 为 true 时新建（热度 0）。</summary>
    public Relationship? GetRelationship(int a, int b, bool create)
    {
        int lo = Math.Min(a, b);
        int hi = Math.Max(a, b);
        foreach (Relationship relationship in Relationships)
        {
            if (relationship.CharacterA == lo && relationship.CharacterB == hi)
            {
                return relationship;
            }
        }

        if (!create)
        {
            return null;
        }

        var created = new Relationship { CharacterA = lo, CharacterB = hi };
        Relationships.Add(created);
        return created;
    }

    public GameSnapshot Capture()
    {
        return new GameSnapshot
        {
            SchemaVersion = SnapshotMigrations.CurrentVersion,
            WeekIndex = WeekIndex,
            StartYear = StartYear,
            PipelineRng = PipelineRng.Capture(),
            EventRng = EventRng.Capture(),
            ContentRng = ContentRng.Capture(),
            Teams = Teams,
            Employees = Employees,
            Works = Works,
            PendingDecisions = PendingDecisions,
            OvertimeProcessIds = OvertimeProcessIds,
            PendingIncidents = PendingIncidents,
            IncidentLog = IncidentLog,
            IncidentCooldowns = IncidentCooldowns,
            Characters = Characters,
            Relationships = Relationships,
            Funds = Funds,
            DepartmentJobs = DepartmentJobs,
            DepartmentAssets = DepartmentAssets,
            ExternalOffers = ExternalOffers,
            WorldSeed = WorldSeed,
            VoiceActors = VoiceActors,
            Ips = Ips,
            RightsOffers = RightsOffers,
            RightsSeason = RightsSeason,
            NextRightsOfferId = NextRightsOfferId,
            Commissions = Commissions,
            CommissionSeason = CommissionSeason,
            NextCommissionId = NextCommissionId,
            Candidates = Candidates,
            TalentPeriod = TalentPeriod,
            NextCandidateId = NextCandidateId,
            ContractOffers = ContractOffers,
            Contracts = Contracts,
            NextContractId = NextContractId,
            ContractStanding = ContractStanding,
            ReputationBonus = ReputationBonus,
            StudioStars = StudioStars,
            StarProgress = StarProgress,
            StarSinceWeek = StarSinceWeek,
            StarLog = StarLog,
            Market = Market,
            ExternalCooldowns = ExternalCooldowns,
            StudioBrand = StudioBrand,
            StudioBrandWeek = StudioBrandWeek,
            SfxLibraryTenths = SfxLibraryTenths,
            SfxLibraryCraft = SfxLibraryCraft,
            MerchLines = MerchLines,
            NextMerchLineId = NextMerchLineId,
            AdaptationRecords = AdaptationRecords,
            Chronicle = Chronicle,
            CollabOffers = CollabOffers,
            CollabDeals = CollabDeals,
            NextCollabId = NextCollabId,
            CollabSeason = CollabSeason,
            BizDevUntilWeek = BizDevUntilWeek,
            GenreMastery = GenreMastery,
            SpecialtyGenre = SpecialtyGenre,
            Research = Research,
            BankEnabled = BankEnabled,
            OverLimitWeeks = OverLimitWeeks,
            RecentAssets = RecentAssets,
            Bankrupt = Bankrupt,
            DebutVoiceActors = DebutVoiceActors,
            VoicePoolYear = VoicePoolYear,
        };
    }

    /// <summary>从快照恢复（快照通常来自 JSON 反序列化）。旧版本快照先经迁移链升到当前版本。</summary>
    public static GameState Restore(GameSnapshot snapshot, GameData data)
    {
        if (snapshot is null)
        {
            throw new ArgumentNullException(nameof(snapshot));
        }

        int loadedVersion = snapshot.SchemaVersion;
        SnapshotMigrations.Migrate(snapshot);

        var state = new GameState(snapshot.StartYear, data ?? throw new ArgumentNullException(nameof(data)))
        {
            WeekIndex = snapshot.WeekIndex,
            Funds = snapshot.Funds,
            WorldSeed = snapshot.WorldSeed,
            PipelineRng = Rng.FromState(snapshot.PipelineRng),
            EventRng = Rng.FromState(snapshot.EventRng),
            ContentRng = Rng.FromState(snapshot.ContentRng),
        };
        state.Teams.AddRange(snapshot.Teams);
        state.Employees.AddRange(snapshot.Employees);
        state.Works.AddRange(snapshot.Works);
        state.PendingDecisions.AddRange(snapshot.PendingDecisions);
        state.OvertimeProcessIds.AddRange(snapshot.OvertimeProcessIds);
        state.PendingIncidents.AddRange(snapshot.PendingIncidents);
        state.IncidentLog.AddRange(snapshot.IncidentLog);
        state.IncidentCooldowns.AddRange(snapshot.IncidentCooldowns);
        state.Characters.AddRange(snapshot.Characters);
        state.Relationships.AddRange(snapshot.Relationships);
        state.DepartmentJobs.AddRange(snapshot.DepartmentJobs);
        state.DepartmentAssets.AddRange(snapshot.DepartmentAssets);
        state.ExternalOffers.AddRange(snapshot.ExternalOffers);
        state.VoiceActors.AddRange(snapshot.VoiceActors);
        state.Ips.AddRange(snapshot.Ips);
        state.RightsOffers.AddRange(snapshot.RightsOffers);
        state.RightsSeason = snapshot.RightsSeason;
        state.NextRightsOfferId = snapshot.NextRightsOfferId;
        state.Commissions.AddRange(snapshot.Commissions);
        state.CommissionSeason = snapshot.CommissionSeason;
        state.NextCommissionId = snapshot.NextCommissionId;
        state.Candidates.AddRange(snapshot.Candidates);
        state.TalentPeriod = snapshot.TalentPeriod;
        state.NextCandidateId = snapshot.NextCandidateId;
        state.ContractOffers.AddRange(snapshot.ContractOffers);
        state.Contracts.AddRange(snapshot.Contracts);
        state.NextContractId = snapshot.NextContractId;
        state.ContractStanding = snapshot.ContractStanding;
        state.ReputationBonus = snapshot.ReputationBonus;
        state.StudioStars = snapshot.StudioStars;
        state.StarProgress = snapshot.StarProgress;
        state.StarSinceWeek = snapshot.StarSinceWeek;
        state.StarLog.AddRange(snapshot.StarLog);
        state.Market = snapshot.Market;
        state.ExternalCooldowns.AddRange(snapshot.ExternalCooldowns);
        state.StudioBrand = snapshot.StudioBrand;
        state.StudioBrandWeek = snapshot.StudioBrandWeek;
        state.SfxLibraryTenths = snapshot.SfxLibraryTenths;
        state.SfxLibraryCraft = snapshot.SfxLibraryCraft;
        state.MerchLines.AddRange(snapshot.MerchLines);
        state.NextMerchLineId = snapshot.NextMerchLineId;
        state.AdaptationRecords.AddRange(snapshot.AdaptationRecords);
        state.Chronicle.AddRange(snapshot.Chronicle);
        state.CollabOffers.AddRange(snapshot.CollabOffers);
        state.CollabDeals.AddRange(snapshot.CollabDeals);
        state.NextCollabId = snapshot.NextCollabId;
        state.CollabSeason = snapshot.CollabSeason;
        state.BizDevUntilWeek = snapshot.BizDevUntilWeek;
        state.GenreMastery.AddRange(snapshot.GenreMastery);
        state.SpecialtyGenre = snapshot.SpecialtyGenre ?? string.Empty;
        state.Research = snapshot.Research;
        state.BankEnabled = snapshot.BankEnabled;
        state.OverLimitWeeks = snapshot.OverLimitWeeks;
        state.RecentAssets.AddRange(snapshot.RecentAssets);
        state.Bankrupt = snapshot.Bankrupt;
        state.DebutVoiceActors.AddRange(snapshot.DebutVoiceActors);
        state.VoicePoolYear = snapshot.VoicePoolYear;
        Sim.StudioRatingSystem.EnsureInitialized(state); // v0.27：旧存档（v22 及以前）按旧名气换算星数
        if (loadedVersion < 30)
        {
            Sim.QualitySystem.MigrateFromAverage(state); // v0.31：平均制的分数换成累加制（要读数据表和员工技能）
        }

        if (loadedVersion < 33)
        {
            Sim.ResearchSystem.SeedLegacy(state); // v0.34：新局旧档补研究（按开局年自带 + 用过的题材，要读 research.json）；v0.36 起连看点一起补
        }
        else if (loadedVersion < 34 && state.Research is not null)
        {
            // v0.36：v33 的研究档还没有内核 / 技法研究项：按开局年补常识自带（不随机送）。
            Sim.ResearchSystem.SeedSellingPoints(state, GameClock.GetDate(0, state.StartYear).Year);
        }

        if (loadedVersion < 37)
        {
            Sim.DepartmentSystem.MigrateLegacy(state, snapshot.Rooms); // v0.39：录音棚并入音响部升级（要读 departments.json）
        }

        if (loadedVersion < 38)
        {
            Sim.CoverageSystem.MigrateLegacy(state); // v0.40：开研究的局已建培养室 → 人力部已研究、补建人力部
        }

        return state;
    }
}
