using System;
using System.Collections.Generic;
using System.Linq;
using AnimeStudio.Core.Model;

namespace AnimeStudio.Core.Sim;

/// <summary>
/// Command 体系（W3 起第一批）：驱动层在 tick 之间调用 Simulation.ApplyCommand 立即应用并记录日志。
/// 命令对象只持参数、不持状态引用，可安全跨两局复用（守护测试的回放依赖这一点）。
/// </summary>
public abstract class Command
{
    public abstract string Name { get; }

    /// <summary>立即应用到状态。校验失败抛异常（由驱动层捕获展示）。</summary>
    public abstract void Apply(GameState state);
}

/// <summary>命令日志条目：第几周应用了哪条命令（调试回放用，不进快照）。</summary>
public sealed class CommandLogEntry
{
    public int WeekIndex { get; }

    public Command Command { get; }

    public CommandLogEntry(int weekIndex, Command command)
    {
        WeekIndex = weekIndex;
        Command = command;
    }
}

/// <summary>加班开关。Target 为员工 ID（整数）或工序 ID：员工级与工序级加班叠加判定。</summary>
public sealed class SetOvertimeCommand : Command
{
    public string Target { get; set; } = string.Empty;

    public bool On { get; set; }

    public override string Name => "set-overtime";

    public override void Apply(GameState state)
    {
        if (int.TryParse(Target, out int employeeId))
        {
            Employee? employee = state.Employees.FirstOrDefault(e => e.Id == employeeId);
            if (employee is null)
            {
                throw new ArgumentException($"员工不存在：{employeeId}");
            }

            employee.IsOvertime = On;
            return;
        }

        if (state.Data.GetProcess(Target) is null)
        {
            throw new ArgumentException($"工序不存在：{Target}");
        }

        if (On)
        {
            if (!state.OvertimeProcessIds.Contains(Target))
            {
                state.OvertimeProcessIds.Add(Target);
            }
        }
        else
        {
            state.OvertimeProcessIds.Remove(Target);
        }
    }
}

/// <summary>处理交片日落下的待决事项（三选一：延期 / 总集篇 / 未完成版）。</summary>
public sealed class ResolveDeadlineCommand : Command
{
    public int DecisionId { get; set; }

    public DropOption Option { get; set; }

    public override string Name => "resolve-deadline";

    public override void Apply(GameState state)
    {
        PendingDecision decision =
            state.PendingDecisions.FirstOrDefault(d => d.Id == DecisionId)
            ?? throw new ArgumentException($"待决事项不存在：{DecisionId}");
        ScheduleSystem.ResolveDrop(state, decision, Option);
    }
}

/// <summary>处理生产事件：选择 incidents.json 中该事件的某个选项。不处理则下次推进时走默认选项。</summary>
public sealed class ResolveIncidentCommand : Command
{
    public int IncidentId { get; set; }

    public string ChoiceId { get; set; } = string.Empty;

    public override string Name => "resolve-incident";

    public override void Apply(GameState state)
    {
        PendingIncident incident = state.PendingIncidents.FirstOrDefault(i => i.Id == IncidentId)
            ?? throw new ArgumentException($"事件实例不存在：{IncidentId}");
        IncidentSystem.Resolve(state, incident, ChoiceId, autoResolved: false);
    }
}

/// <summary>
/// 换卡（v0.8）：给脚本未开工的正片换话型卡和 / 或主角色。EpisodeTypeId 不带命名空间视为 core。
/// 已锁卡、总集篇、主角色人数不符 / 不是本作演员、与原卡相同时拒绝。代价见 CardSystem。
/// </summary>
public sealed class SwapEpisodeCardCommand : Command
{
    public int EpisodeId { get; set; }

    public string EpisodeTypeId { get; set; } = string.Empty;

    public int[] CharacterIds { get; set; } = new int[0];

    public override string Name => "swap-card";

    public override void Apply(GameState state)
    {
        if (!CardSystem.TryFind(state, EpisodeId, out AnimeWork work, out Episode episode))
        {
            throw new ArgumentException($"话不存在：EpisodeId = {EpisodeId}");
        }

        CardSystem.Swap(state, work, episode, EpisodeTypeId, CharacterIds ?? new int[0]);
    }
}

/// <summary>
/// 设置外包（v0.13）：把作品某道工序的 SharePermille‰ 交给外包公司。OutsourcerId 为空 = 取消该工序的外包。
/// 每道工序最多一张订单（再设就是改）。外包公司必须能做这道工序；比例 1～1000。已做完的进度不受影响。
/// </summary>
public sealed class SetOutsourcingCommand : Command
{
    public int WorkId { get; set; }

    public string ProcessId { get; set; } = string.Empty;

    public string OutsourcerId { get; set; } = string.Empty;

    public int SharePermille { get; set; }

    public override string Name => "set-outsourcing";

    public override void Apply(GameState state)
    {
        AnimeWork work = state.Works.FirstOrDefault(w => w.Id == WorkId)
            ?? throw new ArgumentException($"作品不存在：{WorkId}");
        if (state.Data.GetProcess(ProcessId) is null)
        {
            throw new ArgumentException($"工序不存在：{ProcessId}");
        }

        if (string.IsNullOrEmpty(OutsourcerId))
        {
            work.Outsourcing.RemoveAll(o => o.ProcessId == ProcessId);
            return;
        }

        Data.OutsourcerDef outsourcer = state.Data.GetOutsourcer(OutsourcerId)
            ?? throw new ArgumentException($"外包公司不存在：{OutsourcerId}");
        if (!outsourcer.Processes.Contains(ProcessId))
        {
            throw new ArgumentException($"{outsourcer.Name} 不接 {ProcessId} 的活。");
        }

        if (SharePermille is < 1 or > 1000)
        {
            throw new ArgumentException($"外包比例必须在 1～1000‰，当前 {SharePermille}。");
        }

        work.Outsourcing.RemoveAll(o => o.ProcessId == ProcessId);
        work.Outsourcing.Add(new OutsourcingOrder { ProcessId = ProcessId, OutsourcerId = outsourcer.Id, SharePermille = SharePermille });
    }
}

/// <summary>
/// 整话外包（グロス请け，v0.13）：该话由外包公司承接它能做的全部工序（本社团队不再参与这些工序）。
/// OutsourcerId 为空 = 收回。只能用于还在制作中的正片。已做的进度保留，由外包公司接着做。
/// </summary>
/// <summary>
/// v0.32 指定精修：让闲着的人优先修这一话（ProcessId 可选：只对能做这道工序的人生效）。On = false 取消。
/// 做完前也能先设，等这一话做完再生效；交片后自动精修不再修它，开关留着无害。
/// </summary>
public sealed class SetPolishPriorityCommand : Command
{
    public int EpisodeId { get; set; }

    public bool On { get; set; }

    /// <summary>工序 ID；空 = 不指定工序。</summary>
    public string ProcessId { get; set; } = string.Empty;

    public override string Name => "set-polish-priority";

    public override void Apply(GameState state)
    {
        if (!CardSystem.TryFind(state, EpisodeId, out AnimeWork _, out Episode episode))
        {
            throw new ArgumentException($"话不存在：EpisodeId = {EpisodeId}");
        }

        if (episode.EpisodeNo <= 0 || episode.DeliveryStatus != DeliveryStatus.InProduction)
        {
            throw new ArgumentException("只能给制作中的正片指定精修。");
        }

        if (!string.IsNullOrEmpty(ProcessId) && !episode.Processes.Exists(p => p.ProcessId == ProcessId))
        {
            throw new ArgumentException($"这一话没有工序：{ProcessId}");
        }

        episode.PolishPriority = On;
        episode.PolishProcessId = On && !string.IsNullOrEmpty(ProcessId) ? ProcessId : null;
    }
}

public sealed class GrossOutsourceEpisodeCommand : Command
{
    public int EpisodeId { get; set; }

    public string OutsourcerId { get; set; } = string.Empty;

    public override string Name => "gross-outsource";

    public override void Apply(GameState state)
    {
        if (!CardSystem.TryFind(state, EpisodeId, out AnimeWork _, out Episode episode))
        {
            throw new ArgumentException($"话不存在：EpisodeId = {EpisodeId}");
        }

        if (episode.EpisodeNo <= 0 || episode.DeliveryStatus != DeliveryStatus.InProduction)
        {
            throw new ArgumentException($"只能整话外包制作中的正片。");
        }

        if (string.IsNullOrEmpty(OutsourcerId))
        {
            episode.GrossOutsourcerId = null;
            return;
        }

        Data.OutsourcerDef outsourcer = state.Data.GetOutsourcer(OutsourcerId)
            ?? throw new ArgumentException($"外包公司不存在：{OutsourcerId}");
        episode.GrossOutsourcerId = outsourcer.Id;
    }
}

/// <summary>新建团队（开一间新房间）。新团队 Id = 现有最大 Id + 1，初始无成员、无作品。</summary>
public sealed class CreateTeamCommand : Command
{
    public string TeamName { get; set; } = string.Empty;

    public int RoomCapacity { get; set; }

    public override string Name => "create-team";

    public override void Apply(GameState state) => state.AddTeam(TeamName, RoomCapacity);
}

/// <summary>新建专业部门（v0.14）：一间新房间，类型为 departments.json 的某一种。部门不接作品，只做工程包。</summary>
public sealed class CreateDepartmentCommand : Command
{
    public string DepartmentTypeId { get; set; } = string.Empty;

    public string TeamName { get; set; } = string.Empty;

    public int RoomCapacity { get; set; }

    public override string Name => "create-department";

    public override void Apply(GameState state)
    {
        Data.DepartmentDef def = state.Data.GetDepartment(DepartmentTypeId)
            ?? throw new ArgumentException($"部门类型不存在：{DepartmentTypeId}");
        if (CoverageSystem.Unlock(state, def) is string locked)
        {
            throw new ArgumentException(locked); // v0.40：质量部 / 人力部要研究；开研究的局培训班要先有人力部
        }

        long cost = EraSystem.Cost(state, def.BuildCost); // v0.24.1：培养室要建造费
        string? error = BankSystem.CanSpend(state, cost, $"建{def.Name}"); // v0.29：可以用银行额度
        if (error is not null)
        {
            throw new ArgumentException(error);
        }

        Team team = state.AddTeam(TeamName, RoomCapacity);
        team.DepartmentTypeId = def.Id;
        state.Funds -= cost;
        if (def.Training)
        {
            team.Course = def.SkillDimension;
        }
    }
}

/// <summary>培养室的课程方向（v0.24.1）：技能维度，或 "refresher"（进修，给老员工抵消衰退）。</summary>
public sealed class SetCourseCommand : Command
{
    public int TeamId { get; set; }

    public string Course { get; set; } = string.Empty;

    public override string Name => "set-course";

    public override void Apply(GameState state) => GrowthSystem.SetCourse(state, TeamId, Course);
}

/// <summary>研究（v0.34）：马上研究 = 放到队列最前；不立即付钱，下次研究部出点时第一项没付才付（ResearchSystem.RunWeek）。</summary>
public sealed class StartResearchCommand : Command
{
    public string ResearchId { get; set; } = string.Empty;

    public override string Name => "start-research";

    public override void Apply(GameState state) => ResearchSystem.Start(state, ResearchId);
}

/// <summary>研究排到队尾（v0.34）。</summary>
public sealed class QueueResearchCommand : Command
{
    public string ResearchId { get; set; } = string.Empty;

    public override string Name => "queue-research";

    public override void Apply(GameState state) => ResearchSystem.Enqueue(state, ResearchId);
}

/// <summary>研究移出队列（v0.34）：进度和已付的钱保留，再排进来接着做。</summary>
public sealed class RemoveResearchCommand : Command
{
    public string ResearchId { get; set; } = string.Empty;

    public override string Name => "remove-research";

    public override void Apply(GameState state) => ResearchSystem.Remove(state, ResearchId);
}

/// <summary>做完自动接下一项（v0.34）。</summary>
public sealed class SetResearchAutoCommand : Command
{
    public bool On { get; set; }

    public override string Name => "set-research-auto";

    public override void Apply(GameState state)
    {
        if (!ResearchSystem.Active(state))
        {
            throw new ArgumentException("这一局没有开研究。");
        }

        state.Research!.AutoNext = On;
    }
}

/// <summary>培养室的档次（v0.27.4）：talent.trainingTiers 的 id（学费、经验倍率、周数）。</summary>
public sealed class SetCourseTierCommand : Command
{
    public int TeamId { get; set; }

    public string Tier { get; set; } = string.Empty;

    public override string Name => "set-course-tier";

    public override void Apply(GameState state) => GrowthSystem.SetCourseTier(state, TeamId, Tier);
}

/// <summary>转职（v0.24.1）：目标职种主维度技能达到门槛。工资按新职种重定（不降）。</summary>
public sealed class ChangeJobCommand : Command
{
    public int EmployeeId { get; set; }

    public string JobId { get; set; } = string.Empty;

    public override string Name => "change-job";

    public override void Apply(GameState state) => GrowthSystem.ChangeJob(state, EmployeeId, JobId);
}

/// <summary>团队 / 部门改名（v0.18）：名字去首尾空白后不能为空，不能与其他团队同名。</summary>
public sealed class RenameTeamCommand : Command
{
    public int TeamId { get; set; }

    public string TeamName { get; set; } = string.Empty;

    public override string Name => "rename-team";

    public override void Apply(GameState state)
    {
        Team team = state.GetTeam(TeamId) ?? throw new ArgumentException($"团队不存在：{TeamId}");
        string name = TeamName.Trim();
        if (name.Length == 0)
        {
            throw new ArgumentException("名字不能为空。");
        }

        if (state.Teams.Any(t => t.Id != TeamId && t.Name == name))
        {
            throw new ArgumentException($"已经有叫「{name}」的团队了。");
        }

        team.Name = name;
    }

    /// <summary>新建时的默认名：「作画部 1」「作画部 2」……取第一个没人用的编号。</summary>
    public static string NextFreeName(GameState state, string baseName)
    {
        for (int i = 1; ; i++)
        {
            string name = $"{baseName} {i}";
            if (!state.Teams.Any(t => t.Name == name))
            {
                return name;
            }
        }
    }
}

/// <summary>
/// 下单工程包（v0.14）：部门为作品做一件具体的活。付清预算（同题材有资产时打折）、占用部门成员若干周。
/// EpisodeIds：episodes 目标的包要指定 1～maxTargets 话；其余留空。CharacterId：character 目标（角色歌）选本作一个角色。
/// studio 目标的包（音效素材库、工作室品牌）WorkId 填任意作品或 0；ip 目标（粉丝社群运营）取 WorkId 那部作品的 IP。校验见 DepartmentSystem.Validate。
/// </summary>
public sealed class StartPackageCommand : Command
{
    public int TeamId { get; set; }

    public string PackageId { get; set; } = string.Empty;

    public int WorkId { get; set; }

    public int[] EpisodeIds { get; set; } = new int[0];

    public int CharacterId { get; set; }

    public override string Name => "start-package";

    public override void Apply(GameState state) =>
        DepartmentSystem.Start(state, TeamId, PackageId, WorkId, EpisodeIds ?? new int[0], CharacterId);
}

/// <summary>停掉常驻工程包（v0.39，粉丝社群运营）：成员放回来，不再扣费。</summary>
public sealed class StopPackageCommand : Command
{
    public int JobId { get; set; }

    public override string Name => "stop-package";

    public override void Apply(GameState state) => DepartmentSystem.Stop(state, JobId);
}

/// <summary>
/// 声优档期谈判（v0.16）：给作品里某个还没有声优的角色出价。同意概率见 VoiceSystem.Chance（抽 EventRng 一次）。
/// 失败后对这名声优冷却 cooldownWeeks 周；差一点时事务所还价（AcceptVoiceCounterCommand，当周有效）。
/// </summary>
public sealed class NegotiateVoiceCommand : Command
{
    public int WorkId { get; set; }

    public int CharacterId { get; set; }

    public string VoiceActorId { get; set; } = string.Empty;

    /// <summary>报价（万 / 话）。</summary>
    public int OfferFee { get; set; }

    public override string Name => "negotiate-voice";

    public override void Apply(GameState state) => VoiceSystem.Negotiate(state, WorkId, CharacterId, VoiceActorId, OfferFee);
}

/// <summary>接受声优事务所的还价（v0.16，还价当周有效）。</summary>
public sealed class AcceptVoiceCounterCommand : Command
{
    public string VoiceActorId { get; set; } = string.Empty;

    public override string Name => "accept-voice-counter";

    public override void Apply(GameState state) => VoiceSystem.AcceptCounter(state, VoiceActorId);
}

/// <summary>接外单（v0.15）：部门人手够就开工；预算由委托方出，完成时按成功度领报酬。不接就在到期后消失。</summary>
public sealed class AcceptOfferCommand : Command
{
    public int OfferId { get; set; }

    public override string Name => "accept-offer";

    public override void Apply(GameState state) => DepartmentSystem.AcceptOffer(state, OfferId);
}

/// <summary>拒绝外单（v0.15）：立刻移除（没有后果）。</summary>
public sealed class DeclineOfferCommand : Command
{
    public int OfferId { get; set; }

    public override string Name => "decline-offer";

    public override void Apply(GameState state)
    {
        if (state.ExternalOffers.RemoveAll(o => o.Id == OfferId) == 0)
        {
            throw new ArgumentException($"外单不存在或已过期：{OfferId}");
        }
    }
}

/// <summary>把作品交给某个团队。TeamId = 0 表示收回（未指派，全部工序 NoStaff）。已有进度保留。</summary>
public sealed class AssignWorkToTeamCommand : Command
{
    public int WorkId { get; set; }

    public int TeamId { get; set; }

    public override string Name => "assign-work";

    public override void Apply(GameState state)
    {
        AnimeWork work = state.Works.FirstOrDefault(w => w.Id == WorkId)
            ?? throw new ArgumentException($"作品不存在：{WorkId}");
        Team? team = TeamId == Team.NoTeam ? null : state.GetTeam(TeamId);
        if (TeamId != Team.NoTeam && team is null)
        {
            throw new ArgumentException($"团队不存在：{TeamId}");
        }

        if (team is not null && team.IsDepartment)
        {
            throw new ArgumentException($"{team.Name} 是专业部门，不接整部作品；请下单工程包（start-package）。");
        }

        work.TeamId = TeamId;
    }
}

/// <summary>把员工调到某个团队（TeamId = 0 = 待命，不排班）。目标房间满员时拒绝；调走班长会清空原团队班长。</summary>
public sealed class MoveEmployeeToTeamCommand : Command
{
    public int EmployeeId { get; set; }

    public int TeamId { get; set; }

    public override string Name => "move-employee";

    public override void Apply(GameState state)
    {
        Employee employee = state.Employees.FirstOrDefault(e => e.Id == EmployeeId)
            ?? throw new ArgumentException($"员工不存在：{EmployeeId}");
        if (employee.TeamId == TeamId)
        {
            return;
        }

        if (DepartmentSystem.IsBusy(state, employee.Id) || TalentSystem.IsOnContract(state, employee.Id))
        {
            throw new ArgumentException($"{employee.Name} 正在做工程包 / 外单，做完才能调动。");
        }

        if (TeamId != Team.NoTeam)
        {
            Team target = state.GetTeam(TeamId) ?? throw new ArgumentException($"团队不存在：{TeamId}");
            if (state.CountMembers(TeamId) >= target.RoomCapacity)
            {
                throw new ArgumentException($"团队 {TeamId}（{target.Name}）房间已满（容量 {target.RoomCapacity}）。");
            }

            Data.DepartmentDef? department = target.DepartmentTypeId is null ? null : state.Data.GetDepartment(target.DepartmentTypeId);
            if (department is not null && !department.Jobs.Contains(employee.JobId))
            {
                throw new ArgumentException($"{target.Name} 只收 {string.Join("、", department.Jobs)}，{employee.Name} 是 {employee.JobId}。");
            }

            if (department is null && TalentSystem.IsSpecialist(state, employee.JobId))
            {
                throw new ArgumentException($"{employee.Name} 是专业职种，不能进制作组。");
            }

            if (!GrowthSystem.InTraining(state, employee) && CoverageSystem.ValidateTrainee(state, target, employee.Id) is string trainee)
            {
                throw new ArgumentException(trainee); // v0.40：培训名额看人事人数
            }
        }

        Team? source = state.GetTeam(employee.TeamId);
        if (source is not null && source.LeaderId == employee.Id)
        {
            source.LeaderId = 0;
        }

        int from = employee.TeamId;
        employee.TeamId = TeamId;
        GrowthSystem.OnMoved(state, employee, from); // v0.24.1：进 / 出培养室
    }
}

/// <summary>任命班长（必须是本队成员）。EmployeeId = 0 表示撤销。班长效果见 QualitySystem.Pull / LeaderBonus（v0.33：只往上拉 + 超门槛加分）。</summary>
public sealed class SetTeamLeaderCommand : Command
{
    public int TeamId { get; set; }

    public int EmployeeId { get; set; }

    public override string Name => "set-leader";

    public override void Apply(GameState state)
    {
        Team team = state.GetTeam(TeamId) ?? throw new ArgumentException($"团队不存在：{TeamId}");
        if (EmployeeId != 0)
        {
            Employee employee = state.Employees.FirstOrDefault(e => e.Id == EmployeeId)
                ?? throw new ArgumentException($"员工不存在：{EmployeeId}");
            if (employee.TeamId != TeamId)
            {
                throw new ArgumentException($"员工 {EmployeeId} 不是团队 {TeamId} 的成员。");
            }
        }

        team.LeaderId = EmployeeId;
    }
}

/// <summary>立项时的一名角色（v0.17）：纯数据，命令里不持角色引用。</summary>
public sealed class CastSpec
{
    public string Name { get; set; } = string.Empty;

    /// <summary>人物设定（v0.38）。已有角色忽略这一项。</summary>
    public CharacterDesign Design { get; set; } = new();

    /// <summary>叙事定位（v0.38，本作字段）。</summary>
    public CastRole Role { get; set; }

    /// <summary>
    /// 已有角色（v0.21）：续作时从 IP 的角色里选，&gt; 0 时 Name / Design 取角色本身的（播出过就锁定），只用 Role。
    /// 原作角色已自动加入，这里写它的 Id = 改它在本作的定位。0 = 新建角色（归入这部作品的 IP）。
    /// </summary>
    public int CharacterId { get; set; }
}

/// <summary>
/// 立项（v0.17，W9 企划界面用）：一次性建好作品、题材、演员表与系列构成并定档、交给团队。
/// 先整体校验、再改状态——校验失败时状态不受影响。主角色按 ScenarioSetup.AssignFeatured 默认轮换，
/// 锁卡前可用 swap-card 调整。AirStartWeekIndex 必须晚于当前周（未开工的周才能定档）。
/// </summary>
public sealed class CreateWorkCommand : Command
{
    public string Title { get; set; } = string.Empty;

    public string[] ElementIds { get; set; } = new string[0];

    public CastSpec[] Cast { get; set; } = new CastSpec[0];

    public string[] EpisodeTypeIds { get; set; } = new string[0];

    public int AirStartWeekIndex { get; set; }

    public int TeamId { get; set; } = Team.StartingTeamId;

    /// <summary>
    /// 企划来源（v0.21）：两者都为 0 = 原创（新建自家 IP）；SourceIpId = 这个 IP 的续作（外部 IP 要按当前价重新买版权）；
    /// RightsOfferId = 买下版权池里的这部原作来改编。续作 / 改编的题材取 IP 的（忽略 ElementIds）；
    /// 原作角色自动出场、人物设定锁定（定位可以在 Cast 里按名字 / Id 改），可以再补原创角色。版权费立项时扣、计入作品成本，钱不够不能立项。
    /// </summary>
    public int SourceIpId { get; set; }

    public int RightsOfferId { get; set; }

    /// <summary>播出时段（v0.22，balance.audience.slots）。空 = 默认时段（深夜）。</summary>
    public string SlotId { get; set; } = string.Empty;

    /// <summary>
    /// 预算档（v0.31 整部作品一档，balance.budget.tiers）。空 = 默认档。立项后不能改。
    /// </summary>
    public string BudgetTier { get; set; } = string.Empty;

    /// <summary>
    /// 承包（v0.26）：接下公告板上的这张委托书（0 = 自主出资）。必须满足委托书的硬性要求（CommissionSystem.CheckPlan）；
    /// 委托方带原作时按改编处理（原作题材、原作角色锁定，不收版权费），不能再同时选续作 / 改编。IP 归委托方。
    /// </summary>
    public int CommissionId { get; set; }

    /// <summary>v0.36 内核（最多 2 个，第 1 个是主内核）。续作 / 改编 / 承包也能选。</summary>
    public string[] ThemeIds { get; set; } = new string[0];

    /// <summary>v0.36 技法（最多该预算档的栏位数）。使用价立项时付。</summary>
    public string[] TechniqueIds { get; set; } = new string[0];

    /// <summary>
    /// v0.38 关系类型声明（RelationIds）。空 = 改编取原作自带的、续作取上一部的、原创为无感情线。
    /// 开播观众按声明算，播出中不变；完结做名实检查（CpSystem.NameCheck）。
    /// </summary>
    public string Relation { get; set; } = string.Empty;

    public override string Name => "create-work";

    /// <summary>副题材上限（v0.18）。</summary>
    public const int MaxSubElements = 2;

    /// <summary>解析后的一名演员（原作模板角色在 Apply 时才生成，按名字对上）。</summary>
    private sealed class Member
    {
        public string Name = string.Empty;
        public CharacterDesign Design = new();
        public CastRole Role;
        public int CharacterId;
        public bool FromOffer;
    }

    /// <summary>解析来源：题材、最终演员表、版权费、关系类型声明。出错返回原因。</summary>
    private static string? Resolve(GameState state, CreateWorkCommand c, out List<string> elements, out List<Member> cast, out int fee, out string relation)
    {
        elements = new List<string>(c.ElementIds);
        cast = new List<Member>();
        fee = 0;
        relation = c.Relation ?? string.Empty;
        if (c.SourceIpId > 0 && c.RightsOfferId > 0)
        {
            return "续作和改编只能选一个。";
        }

        IpRecord? ip = null;
        RightsOffer? offer = null;
        if (c.CommissionId > 0)
        {
            Commission? commission = state.Commissions.FirstOrDefault(x => x.Id == c.CommissionId);
            if (commission is null)
            {
                return "这张委托已经撤了（委员会找了别家）。";
            }

            if (c.SourceIpId > 0 || c.RightsOfferId > 0)
            {
                return "承包作品的来源由委托书决定，不能再选续作或改编。";
            }

            offer = commission.Source; // 委托方带原作 = 改编（版权费 0）；原创企划 = null
        }

        if (offer is not null || c.RightsOfferId > 0)
        {
            offer ??= state.RightsOffers.FirstOrDefault(o => o.Id == c.RightsOfferId);
            if (offer is null)
            {
                return "这部原作已经下架（被别家买走了）。";
            }

            elements = new List<string>(offer.ElementIds);
            fee = offer.Price;
            relation = relation.Length > 0 ? relation : offer.Relation;
            foreach (RightsCharacter t in offer.Characters)
            {
                cast.Add(new Member { Name = t.Name, Design = t.Design, Role = t.Role, FromOffer = true });
            }
        }
        else if (c.SourceIpId > 0)
        {
            ip = state.GetIp(c.SourceIpId);
            if (ip is null)
            {
                return $"IP 不存在：{c.SourceIpId}";
            }

            if (ip.ClientOwned)
            {
                return $"《{ip.Name}》的版权在委托方手里，续作要等对方再来委托。";
            }

            elements = new List<string>(ip.ElementIds);
            fee = ip.IsExternal && !ip.RightsHeld ? IpSystem.RightsPrice(state.Data.Balance, ip.Source, ip.TotalFans) : 0;
            List<AnimeWork> previous = IpSystem.WorksOf(state, ip.Id);
            relation = relation.Length > 0 ? relation : previous.Count > 0 ? previous[previous.Count - 1].Relation : string.Empty;
            foreach (Character source in IpSystem.CharactersOf(state, ip.Id).Where(x => x.FromSource))
            {
                cast.Add(new Member { Name = source.Name, Design = source.Design, Role = IpSystem.SourceRole(state, source), CharacterId = source.Id });
            }
        }

        if (relation.Length == 0)
        {
            relation = Data.RelationIds.Ensemble;
        }

        foreach (CastSpec spec in c.Cast)
        {
            if (spec.CharacterId > 0)
            {
                Character? existing = state.GetCharacter(spec.CharacterId);
                if (existing is null || ip is null || existing.IpId != ip.Id)
                {
                    return $"角色 {spec.CharacterId} 不属于这个 IP。";
                }

                Member? auto = cast.Find(m => m.CharacterId == existing.Id);
                if (auto is not null)
                {
                    auto.Role = spec.Role; // 原作角色自动出场，定位每部可以重选
                    continue;
                }

                cast.Add(new Member { Name = existing.Name, Design = existing.Design, Role = spec.Role, CharacterId = existing.Id });
                continue;
            }

            Member? template = cast.Find(m => m.FromOffer && m.Name == spec.Name);
            if (template is not null)
            {
                template.Role = spec.Role; // 改编：原作角色按名字对上，只改定位，人物设定锁定
                continue;
            }

            cast.Add(new Member { Name = spec.Name, Design = spec.Design, Role = spec.Role });
        }

        // v0.29：版权费可以用银行额度；超额时不能立项（不管有没有版权费）。
        return BankSystem.CanSpend(state, fee, $"付版权费");
    }

    public static string? Validate(GameState state, CreateWorkCommand c)
    {
        if (string.IsNullOrWhiteSpace(c.Title))
        {
            return "作品名不能为空。";
        }

        if (state.Works.Any(w => w.Title == c.Title))
        {
            return $"已经有一部《{c.Title}》了。";
        }

        string? sourceError = Resolve(state, c, out List<string> resolvedElements, out List<Member> resolvedCast, out int fee, out string relation);
        if (sourceError is not null)
        {
            return sourceError;
        }

        // v0.36 看点：存在、研究过、栏位、互斥；版权费 + 使用价一起看钱够不够。
        string? sellingError = SellingPointSystem.Validate(state, c.ThemeIds, c.TechniqueIds, c.BudgetTier);
        if (sellingError is not null)
        {
            return sellingError;
        }

        long useCost = SellingPointSystem.UseCost(state, c.TechniqueIds);
        if (useCost > 0)
        {
            string? money = BankSystem.CanSpend(state, fee + useCost, "付版权费和技法使用价");
            if (money is not null)
            {
                return money;
            }
        }

        // v0.38：人数是立项硬限制 0～castMax；有角色时主角正好 1、搭档最多 1。
        int castMax = state.Data.Balance.Characters.CastMax;
        if (resolvedCast.Count > castMax)
        {
            return $"一部作品最多 {castMax} 个角色。";
        }

        if (resolvedCast.Count > 0 && resolvedCast.Count(m => m.Role == CastRole.Lead) != 1)
        {
            return "需要正好一名主角。";
        }

        if (resolvedCast.Count(m => m.Role == CastRole.Partner) > 1)
        {
            return "搭档最多一名。";
        }

        if (!Data.RelationIds.All.Contains(relation))
        {
            return $"未知关系类型：{relation}";
        }

        if (resolvedCast.Select(m => m.Name).Distinct().Count() != resolvedCast.Count)
        {
            return "角色重名。";
        }

        foreach (Member m in resolvedCast)
        {
            if (string.IsNullOrWhiteSpace(m.Name))
            {
                return "角色名不能为空。";
            }

            string? designError = m.CharacterId > 0 || m.FromOffer ? null : DesignError(state.Data, m.Design);
            if (designError is not null)
            {
                return $"{m.Name}：{designError}";
            }
        }

        if (resolvedElements.Count == 0)
        {
            return "至少需要一个题材。";
        }

        foreach (string elementId in resolvedElements)
        {
            if (state.Data.GetElement(elementId) is null)
            {
                return $"题材不存在：{elementId}";
            }

            // v0.34：原创企划只能用研究过的题材（续作 / 改编 / 承包的题材由 IP、原作、委托决定，不卡）。
            if (c.SourceIpId <= 0 && c.RightsOfferId <= 0 && c.CommissionId <= 0 && !ResearchSystem.GenreAvailable(state, elementId))
            {
                return $"题材「{state.Data.GetElement(elementId)!.Name}」还没研究，先在研究页研究。";
            }
        }

        if (resolvedElements.Distinct().Count() != resolvedElements.Count)
        {
            return "题材重复。";
        }

        // v0.18：ElementIds[0] 是主题材，其后最多 MaxSubElements 个副题材。
        if (resolvedElements.Count > 1 + MaxSubElements)
        {
            return $"题材最多 {1 + MaxSubElements} 个（主题材 1 个 + 副题材 {MaxSubElements} 个）。";
        }

        if (c.EpisodeTypeIds.Length == 0)
        {
            return "至少需要一话。";
        }

        foreach (string typeId in c.EpisodeTypeIds)
        {
            if (state.Data.GetEpisodeType(typeId) is null)
            {
                return $"话型卡不存在：{typeId}";
            }
        }

        // v0.37 专属卡：嵌入类自动放上，再查整季的摆放。
        string[] resolvedTypes = MechanismSystem.ResolveEpisodeTypes(state.Data, c.EpisodeTypeIds, c.TechniqueIds);
        string? placementError = MechanismSystem.PlacementError(state.Data, resolvedTypes, c.TechniqueIds);
        if (placementError is not null)
        {
            return placementError;
        }

        if (!string.IsNullOrEmpty(c.BudgetTier) && state.Data.Balance.Budget.Tiers.Find(t => t.Id == c.BudgetTier) is null)
        {
            return $"预算档不存在：{c.BudgetTier}";
        }

        if (c.AirStartWeekIndex <= state.WeekIndex)
        {
            return $"开播周 W{c.AirStartWeekIndex} 必须晚于本周 W{state.WeekIndex}。";
        }

        Team? team = state.GetTeam(c.TeamId);
        if (c.TeamId != Team.NoTeam && team is null)
        {
            return $"团队不存在：{c.TeamId}";
        }

        if (team is not null && team.IsDepartment)
        {
            return $"{team.Name} 是专业部门，不接整部作品。";
        }

        Commission? commission = c.CommissionId > 0 ? state.Commissions.FirstOrDefault(x => x.Id == c.CommissionId) : null;
        if (commission is not null)
        {
            string? planError = CommissionSystem.CheckPlan(state, commission, resolvedElements, resolvedTypes, c.SlotId, c.AirStartWeekIndex, c.BudgetTier);
            if (planError is not null)
            {
                return planError;
            }

            // 电视台自己指定的时段：好时段的门槛（评价）由委托方担保，不再卡。
            if (commission.SlotId.Length > 0)
            {
                return null;
            }
        }

        return DemographicSystem.SlotError(state, c.SlotId);
    }

    public override void Apply(GameState state)
    {
        string? error = Validate(state, this);
        if (error is not null)
        {
            throw new ArgumentException(error);
        }

        Resolve(state, this, out List<string> elements, out List<Member> cast, out int fee, out string relation);
        Commission? commission = CommissionId > 0 ? state.Commissions.First(x => x.Id == CommissionId) : null;
        IpRecord ip;
        if (commission?.Source is not null)
        {
            ip = IpSystem.Acquire(state, commission.Source);
        }
        else if (RightsOfferId > 0)
        {
            ip = IpSystem.Acquire(state, state.RightsOffers.First(o => o.Id == RightsOfferId));
        }
        else if (SourceIpId > 0)
        {
            ip = state.GetIp(SourceIpId)!;
        }
        else
        {
            ip = IpSystem.CreateIp(state, Title.Trim(), IpSource.Original, elements);
        }

        ip.RightsHeld = false; // 一部作品用掉一次改编权（原创 IP 本来就是 false）
        ip.ClientOwned |= commission is not null; // v0.26：承包作品的 IP 归委托方

        AnimeWork work = ProductionSetup.CreateWork(state, Title, AirStartWeekIndex, MechanismSystem.ResolveEpisodeTypes(state.Data, EpisodeTypeIds, TechniqueIds));
        work.TeamId = TeamId;
        work.IpId = ip.Id;
        work.SeasonNo = IpSystem.WorksOf(state, ip.Id).Count;
        work.ElementIds.AddRange(elements);
        work.Relation = relation; // v0.38：立项声明，播出中不变
        ResearchSystem.MarkWork(state, work); // v0.34：冻结业界工艺代、先驱 / 跟风 / 工艺落后标记
        work.SlotId = SlotId ?? string.Empty;
        if (!string.IsNullOrEmpty(BudgetTier))
        {
            BudgetSystem.ApplyTier(state, work, BudgetTier); // v0.31：整部一档，工作量和基准一起按档位缩放
        }

        // v0.36 看点：定分 / 修正进维度加成层，技法工作量乘进各话（先档位再技法），付使用价。
        SellingPointSystem.Apply(state, work, ThemeIds, TechniqueIds);
        MechanismSystem.Apply(state, work); // v0.37：抄袭的作画修正、ED 舞蹈的基准、一人原画指定、赞助费

        if (commission is not null)
        {
            CommissionSystem.Sign(state, work, commission); // v0.26：挂到作品上，付预付款
        }

        PromotionSystem.Announce(state, work); // v0.23.1：立项即公告，大 IP 自带知名度
        if (fee > 0)
        {
            work.RightsFee = fee;
            work.Cost += fee;
            state.Funds -= fee;
        }

        foreach (Member member in cast)
        {
            Character character;
            if (member.CharacterId > 0)
            {
                character = state.GetCharacter(member.CharacterId)!;
            }
            else if (member.FromOffer)
            {
                character = IpSystem.CharactersOf(state, ip.Id).First(x => x.Name == member.Name);
            }
            else
            {
                character = state.AddCharacter(member.Name, member.Design);
                character.IpId = ip.Id;
            }

            ProductionSetup.AddToCast(state, work, character.Id, member.Role);
        }

        ScenarioSetup.AssignFeatured(state, work);
    }

    /// <summary>
    /// 新角色的人物设定校验（v0.38）：性格、种族存在且类对；设定萌点 0～2 个、不重复；外貌每个部件槽最多 1 个；生日 MMDD 合法。
    /// </summary>
    public static string? DesignError(Data.GameData data, CharacterDesign d)
    {
        if (data.GetCharacterTag(d.PersonalityId)?.Kind != Data.CharacterTagKinds.Personality)
        {
            return $"性格不存在：{d.PersonalityId}";
        }

        if (data.GetCharacterTag(d.RaceId)?.Kind != Data.CharacterTagKinds.Race)
        {
            return $"种族不存在：{d.RaceId}";
        }

        if (d.TraitIds.Count > 2 || d.TraitIds.Distinct().Count() != d.TraitIds.Count)
        {
            return "设定萌点最多 2 个，不能重复。";
        }

        foreach (string id in d.TraitIds)
        {
            if (data.GetCharacterTag(id)?.Kind != Data.CharacterTagKinds.Trait)
            {
                return $"设定萌点不存在：{id}";
            }
        }

        var slots = new List<string>();
        foreach (string id in d.LookIds)
        {
            Data.CharacterTagDef? look = data.GetCharacterTag(id);
            if (look?.Kind != Data.CharacterTagKinds.Look)
            {
                return $"外貌部件不存在：{id}";
            }

            if (slots.Contains(look.Slot))
            {
                return $"同一个部件槽只能选一个：{look.Name}";
            }

            slots.Add(look.Slot);
        }

        int month = d.Birthday / 100, day = d.Birthday % 100;
        if (d.Birthday != 0 && (month is < 1 or > 12 || day is < 1 or > 31))
        {
            return $"生日不合法：{d.Birthday}";
        }

        return null;
    }
}

/// <summary>定官方 CP（v0.38，人物界面）：完结后任何时候都能选，定下不能撤销，归 IP。规则见 CpSystem.SetOfficialCp。</summary>
public sealed class SetOfficialCpCommand : Command
{
    public int CharacterA { get; set; }

    public int CharacterB { get; set; }

    public override string Name => "set-official-cp";

    public override void Apply(GameState state) => CpSystem.SetOfficialCp(state, CharacterA, CharacterB);
}

// v0.31：返工（RetakeCommand）取消——崩坏改由自动精修和质量部的修崩坏包处理（崩坏设计.md §四）。

/// <summary>做续作（v0.17，结算界面「做第二季」）：包装 ScenarioSetup.CreateSequel。声优合同不继承。</summary>
public sealed class CreateSequelCommand : Command
{
    public int PrequelWorkId { get; set; }

    public string Title { get; set; } = string.Empty;

    public int Preweeks { get; set; }

    public override string Name => "create-sequel";

    public override void Apply(GameState state)
    {
        AnimeWork prequel = state.Works.FirstOrDefault(w => w.Id == PrequelWorkId)
            ?? throw new ArgumentException($"作品不存在：{PrequelWorkId}");
        if (string.IsNullOrWhiteSpace(Title))
        {
            throw new ArgumentException("作品名不能为空。");
        }

        if (state.Works.Any(w => w.Title == Title))
        {
            throw new ArgumentException($"已经有一部《{Title}》了。");
        }

        if (Preweeks < 1)
        {
            throw new ArgumentException("开播前至少留 1 周。");
        }

        ScenarioSetup.CreateSequel(state, prequel, Title, Preweeks);
    }
}

/// <summary>
/// 宣传计划（v0.23）：目标人群（0～2 个）、宣传定位（关系 + 调性标签，可留空，可以和真实内容不一样）、主推角色。
/// 开播后不能再改（宣传已经放出去了）。宣传包本身用 StartPackageCommand 下单。
/// </summary>
public sealed class SetPromotionPlanCommand : Command
{
    public int WorkId { get; set; }

    public string[] TargetGroups { get; set; } = new string[0];

    public string ClaimRelation { get; set; } = string.Empty;

    public string ClaimMood { get; set; } = string.Empty;

    public int FeaturedCharacterId { get; set; }

    public override string Name => "set-promotion-plan";

    public static string? Validate(GameState state, SetPromotionPlanCommand c)
    {
        AnimeWork? work = state.Works.FirstOrDefault(w => w.Id == c.WorkId);
        if (work is null)
        {
            return $"作品不存在：{c.WorkId}";
        }

        if (work.Hype > 0)
        {
            return "已经开播了，宣传定位和目标人群改不了。";
        }

        if (c.TargetGroups.Length > 2 || c.TargetGroups.Distinct().Count() != c.TargetGroups.Length)
        {
            return "目标人群最多 2 个，不能重复。";
        }

        foreach (string g in c.TargetGroups)
        {
            if (!state.Data.Balance.Audience.Groups.Exists(x => x.Id == g))
            {
                return $"人群不存在：{g}";
            }
        }

        if (c.ClaimRelation.Length > 0 && !Data.RelationIds.All.Contains(c.ClaimRelation))
        {
            return $"未知关系标签：{c.ClaimRelation}";
        }

        if (c.ClaimMood.Length > 0 && !Data.MoodIds.All.Contains(c.ClaimMood))
        {
            return $"未知调性标签：{c.ClaimMood}";
        }

        if (c.FeaturedCharacterId > 0 && !work.Cast.Exists(m => m.CharacterId == c.FeaturedCharacterId))
        {
            return "主推角色不在这部作品的演员表里。";
        }

        return null;
    }

    public override void Apply(GameState state)
    {
        string? error = Validate(state, this);
        if (error is not null)
        {
            throw new ArgumentException(error);
        }

        PromotionPlan plan = PromotionSystem.PlanOf(state.Works.First(w => w.Id == WorkId));
        plan.TargetGroups = TargetGroups.ToList();
        plan.ClaimRelation = ClaimRelation ?? string.Empty;
        plan.ClaimMood = ClaimMood ?? string.Empty;
        plan.FeaturedCharacterId = FeaturedCharacterId;
    }
}

/// <summary>招聘（v0.24）：从人才市场签下一名候选人放进某个团队。Premium = 开 2 倍价钱（名气差一档时破例）。</summary>
public sealed class HireCommand : Command
{
    public int CandidateId { get; set; }

    public int TeamId { get; set; }

    public bool Premium { get; set; }

    public override string Name => "hire";

    public override void Apply(GameState state) => TalentSystem.Hire(state, CandidateId, TeamId, Premium);
}

/// <summary>解雇（v0.24）：付遣散费，同组士气下降。</summary>
public sealed class FireCommand : Command
{
    public int EmployeeId { get; set; }

    public override string Name => "fire";

    public override void Apply(GameState state) => TalentSystem.Fire(state, EmployeeId);
}

/// <summary>扩建房间（v0.24）：+roomExpandSeats 座。</summary>
public sealed class ExpandRoomCommand : Command
{
    public int TeamId { get; set; }

    public override string Name => "expand-room";

    public override void Apply(GameState state) => TalentSystem.ExpandRoom(state, TeamId);
}

/// <summary>建部门升级（v0.39，录音棚并入音响部；departments.json 的 upgrades）：付建造费，之后每周扣维护费。</summary>
public sealed class BuildUpgradeCommand : Command
{
    public int TeamId { get; set; }

    public string UpgradeId { get; set; } = string.Empty;

    public override string Name => "build-upgrade";

    public override void Apply(GameState state) => DepartmentSystem.BuildUpgrade(state, TeamId, UpgradeId);
}

/// <summary>质量部挂靠一部作品（v0.40；WorkId = 0 = 解除）：修这部已完工未交片各话的崩坏，元素属于历史 / 军事 / 职业时考证加口碑。</summary>
public sealed class AttachQualityCommand : Command
{
    public int TeamId { get; set; }

    public int WorkId { get; set; }

    public override string Name => "attach-quality";

    public override void Apply(GameState state) => CoverageSystem.Attach(state, TeamId, WorkId);
}

/// <summary>人力部下猎头单（v0.40）：指定职种和人才档次，费用当场付清，之后每周判一次找没找到。</summary>
public sealed class StartHeadhuntCommand : Command
{
    public int TeamId { get; set; }

    public string JobId { get; set; } = string.Empty;

    public string Tier { get; set; } = string.Empty;

    public override string Name => "start-headhunt";

    public override void Apply(GameState state) => CoverageSystem.StartHeadhunt(state, TeamId, JobId, Tier);
}

/// <summary>撤掉猎头单（v0.40，费用不退）。</summary>
public sealed class CancelHeadhuntCommand : Command
{
    public int TeamId { get; set; }

    public override string Name => "cancel-headhunt";

    public override void Apply(GameState state) => CoverageSystem.CancelHeadhunt(state, TeamId);
}

/// <summary>
/// 开周边线（v0.41，要市场部）：IP、类、印什么（角色 / 题材 / 底本作品）、数量、售价（日元）。
/// 一次付清 开线费 + 数量 × 单件成本，锁定 merch.lockWeeks 周。
/// </summary>
public sealed class OpenMerchLineCommand : Command
{
    public int IpId { get; set; }

    public string Kind { get; set; } = string.Empty;

    public string Target { get; set; } = string.Empty;

    public int[] CharacterIds { get; set; } = Array.Empty<int>();

    public string ElementId { get; set; } = string.Empty;

    public int BaseWorkId { get; set; }

    public int Quantity { get; set; }

    public int Price { get; set; }

    public override string Name => "open-merch-line";

    public MerchLine Draft()
    {
        var line = new MerchLine { IpId = IpId, Kind = Kind, Target = Target, ElementId = Data.ContentIds.Qualify(ElementId), BaseWorkId = BaseWorkId, Price = Price };
        line.CharacterIds.AddRange(CharacterIds);
        return line;
    }

    public override void Apply(GameState state) => MerchSystem.Open(state, Draft(), Quantity);
}

/// <summary>周边线锁定期过后追加数量 / 改价（v0.41；Price = 0 不改价）：付追加件数的成本，再锁一期。</summary>
public sealed class ChangeMerchLineCommand : Command
{
    public int LineId { get; set; }

    public int AddQuantity { get; set; }

    public int Price { get; set; }

    public override string Name => "change-merch-line";

    public override void Apply(GameState state) => MerchSystem.Change(state, LineId, AddQuantity, Price);
}

/// <summary>关周边线（v0.41，随时可以；没卖完的成本亏掉）。</summary>
public sealed class CloseMerchLineCommand : Command
{
    public int LineId { get; set; }

    public override string Name => "close-merch-line";

    public override void Apply(GameState state) => MerchSystem.Close(state, LineId);
}

/// <summary>签下一份版权合作邀约（v0.42）：授权金当场到账，之后每期分成。</summary>
public sealed class AcceptCollabOfferCommand : Command
{
    public int OfferId { get; set; }

    public override string Name => "accept-collab";

    public override void Apply(GameState state) => CollabSystem.Accept(state, OfferId);
}

/// <summary>拒绝一份版权合作邀约（v0.42）：从列表里拿掉。</summary>
public sealed class DeclineCollabOfferCommand : Command
{
    public int OfferId { get; set; }

    public override string Name => "decline-collab";

    public override void Apply(GameState state) => CollabSystem.Decline(state, OfferId);
}

/// <summary>选开局擅长题材（v0.27.2）：直接 1 档熟练度。只能在开局（还没有作品）选一次。</summary>
public sealed class SetSpecialtyCommand : Command
{
    public string ElementId { get; set; } = string.Empty;

    public override string Name => "set-specialty";

    public override void Apply(GameState state)
    {
        string? error = GenreMasterySystem.SetSpecialty(state, ElementId);
        if (error is not null)
        {
            throw new ArgumentException(error);
        }
    }
}

/// <summary>接别家的整话外包单（v0.24）：派制作班里技能最高的空闲成员去做。</summary>
public sealed class AcceptContractCommand : Command
{
    public int OfferId { get; set; }

    public int TeamId { get; set; }

    public override string Name => "accept-contract";

    public override void Apply(GameState state) => TalentSystem.AcceptContract(state, OfferId, TeamId);
}
