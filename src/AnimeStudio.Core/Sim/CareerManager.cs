using System;
using System.Collections.Generic;
using System.Linq;
using AnimeStudio.Core.Model;

namespace AnimeStudio.Core.Sim;

/// <summary>
/// v0.27.6 「会经营」的生涯 bot（测试用，不是对手 AI）：每周推进前看一眼钱和人，像认真的玩家那样
/// 招满编制、换掉最弱的人、开培养室、扩建、随人数减外包、随钱加宣传和预算。
/// 只看玩家看得到的东西（技能、暗示、标价），不看隐藏的天赋上限。全部走 Command，跟玩家同一条路。
/// </summary>
public static class CareerManager
{
    /// <summary>一号班 15 座的目标编制；扩建多出来的座位按 2:1 加原画 / 动画。</summary>
    private static readonly (string Job, int Count)[] BaseTarget =
    {
        ("screenwriter", 1), ("director", 1), ("key-animator", 6), ("inbetweener", 3),
        ("artist", 2), ("compositor", 2),
    };

    private const int BaseSeats = 15;

    /// <summary>换人 / 培养结业顶替：比同职种最弱的人主技能高这么多才换。</summary>
    public const int SwapGap = 8;

    /// <summary>两次换人至少隔几周（辞人伤同组士气，不能每周换）。</summary>
    public const int SwapEveryWeeks = 4;

    public const long TrainingRoomFunds = 6000;

    public const long ExpandFunds = 8000;

    public const int MaxSeats = 25;

    private static readonly string[] AnimationJobs = { "key-animator", "inbetweener" };

    private static readonly string[] VisualJobs = { "artist", "compositor" };

    /// <summary>每周推进前（CareerStrategy.Manage）。</summary>
    public static void Weekly(GameState state, Simulation sim)
    {
        Team? first = state.GetTeam(Team.StartingTeamId);
        if (first is null)
        {
            return;
        }

        PlaceGraduates(state, sim, first);
        Hire(state, sim, first);
        if (state.WeekIndex % SwapEveryWeeks == 0)
        {
            Swap(state, sim, first);
        }

        Training(state, sim, first);
        if (state.CountMembers(first.Id) >= first.RoomCapacity && first.RoomCapacity < MaxSeats
            && state.Funds >= ExpandFunds + TalentSystem.ExpandCost(state))
        {
            sim.TryApplyCommand(new ExpandRoomCommand { TeamId = first.Id });
        }
    }

    /// <summary>目标编制（按座位数）。顺序固定。</summary>
    public static List<(string Job, int Count)> Target(int seats)
    {
        var target = BaseTarget.ToList();
        int extra = Math.Max(0, seats - BaseSeats);
        int key = extra - extra / 3;
        int inb = extra / 3;
        for (int i = 0; i < target.Count; i++)
        {
            target[i] = target[i].Job switch
            {
                "key-animator" => (target[i].Job, target[i].Count + key),
                "inbetweener" => (target[i].Job, target[i].Count + inb),
                _ => target[i],
            };
        }

        return target;
    }

    /// <summary>招人至少留的现金：12 周工资，最低 1500 万。</summary>
    public static long Reserve(GameState state) => Math.Max(1500, state.Employees.Sum(e => (long)e.WeeklySalary) * 12);

    private static int Skill(GameState state, Employee e) => e.Skills.Get(TalentSystem.MainDimension(state, e.JobId));

    private static int Skill(GameState state, TalentCandidate c) => c.Employee.Skills.Get(TalentSystem.MainDimension(state, c.Employee.JobId));

    private static List<Employee> Members(GameState state, int teamId, string job) =>
        state.Employees.Where(e => e.TeamId == teamId && e.JobId == job).OrderBy(e => e.Id).ToList();

    /// <summary>市场上这个职种请得起的最好的人（名气差一档、钱又多时开 2 倍价钱）；没有 = null。</summary>
    private static (TalentCandidate C, bool Premium)? Best(GameState state, string job, int teamId, long budget)
    {
        (TalentCandidate C, bool Premium)? best = null;
        foreach (TalentCandidate c in state.Candidates.Where(c => c.Employee.JobId == job && c.TierId != "rookie").OrderBy(c => c.Id))
        {
            bool premium = TalentSystem.ReputationGap(state, c) == 1;
            if ((premium && state.Funds < budget * 2) || TalentSystem.ValidateHire(state, c.Id, teamId, premium) is not null
                || state.Funds - TalentSystem.SigningFee(state, c, premium) < budget)
            {
                continue;
            }

            if (best is null || Skill(state, c) > Skill(state, best.Value.C))
            {
                best = (c, premium);
            }
        }

        return best;
    }

    /// <summary>招满编制：每个缺口挑请得起的最好的人。</summary>
    private static void Hire(GameState state, Simulation sim, Team first)
    {
        foreach ((string job, int count) in Target(first.RoomCapacity))
        {
            while (Members(state, first.Id, job).Count < count && state.CountMembers(first.Id) < first.RoomCapacity)
            {
                if (Best(state, job, first.Id, Reserve(state)) is not { } pick
                    || sim.TryApplyCommand(new HireCommand { CandidateId = pick.C.Id, TeamId = first.Id, Premium = pick.Premium }) is not null)
                {
                    break;
                }
            }
        }
    }

    /// <summary>换人：编制满的职种里，市场上有比最弱的人高 SwapGap 以上、请得起的，就辞掉最弱的、招他（一次只换一个）。</summary>
    private static void Swap(GameState state, Simulation sim, Team first)
    {
        foreach ((string job, int count) in Target(first.RoomCapacity))
        {
            List<Employee> members = Members(state, first.Id, job);
            if (members.Count < count)
            {
                continue;
            }

            Employee? weakest = members.Where(e => TalentSystem.ValidateFire(state, e.Id) is null)
                .OrderBy(e => Skill(state, e)).ThenBy(e => e.Id).FirstOrDefault();
            if (weakest is null)
            {
                continue;
            }

            long severance = (long)weakest.WeeklySalary * state.Data.Balance.Talent.SeveranceWeeks;
            // 先腾座位才能验招人；钱按「辞掉之后」算。
            int from = weakest.TeamId;
            weakest.TeamId = Team.NoTeam;
            (TalentCandidate C, bool Premium)? pick = Best(state, job, first.Id, Reserve(state) + severance);
            weakest.TeamId = from;
            if (pick is null || Skill(state, pick.Value.C) < Skill(state, weakest) + SwapGap)
            {
                continue;
            }

            sim.ApplyCommand(new FireCommand { EmployeeId = weakest.Id });
            sim.TryApplyCommand(new HireCommand { CandidateId = pick.Value.C.Id, TeamId = first.Id, Premium = pick.Value.Premium });
            return;
        }
    }

    /// <summary>
    /// 培养室：资金 6000 以上就建（作画课），档次按钱定（1.5 万以上名师班、6000 以上进阶班、其余基础班）；
    /// 有空座就招看着有灵气的新人动画师进去练（练成了顶替最弱的人，见 PlaceGraduates）。
    /// </summary>
    private static void Training(GameState state, Simulation sim, Team first)
    {
        Team? room = state.Teams.Find(t => GrowthSystem.IsTrainingRoom(state, t));
        if (room is null)
        {
            if (state.Funds < TrainingRoomFunds)
            {
                return;
            }

            if (sim.TryApplyCommand(new CreateDepartmentCommand { DepartmentTypeId = "training-room", TeamName = "培养室", RoomCapacity = 4 }) is not null)
            {
                return;
            }

            room = state.Teams.Find(t => GrowthSystem.IsTrainingRoom(state, t))!;
        }

        string tier = state.Funds >= 15000 ? "master" : state.Funds >= TrainingRoomFunds ? "advanced" : "basic";
        if (room.CourseTier != tier && state.Data.Balance.Talent.TrainingTiers.Exists(t => t.Id == tier))
        {
            sim.ApplyCommand(new SetCourseTierCommand { TeamId = room.Id, Tier = tier });
        }

        if (state.Funds < Reserve(state) + 1000)
        {
            return;
        }

        int Promise(TalentCandidate c) => (c.Hint == "这孩子手感不一样" ? 300 : c.Hint == "学东西很快" ? 200 : c.Hint.Length == 0 ? 100 : 0) + c.ShownMax;
        var rookies = state.Candidates.Where(c => c.TierId == "rookie" && AnimationJobs.Contains(c.Employee.JobId))
            .OrderByDescending(Promise).ThenBy(c => c.Id).ToList();
        foreach (TalentCandidate c in rookies)
        {
            if (state.CountMembers(room.Id) >= room.RoomCapacity)
            {
                break;
            }

            if (TalentSystem.ValidateHire(state, c.Id, room.Id, false) is null)
            {
                sim.ApplyCommand(new HireCommand { CandidateId = c.Id, TeamId = room.Id });
            }
        }
    }

    /// <summary>
    /// 培养结业回到待命的人（一号班满了就回不去）：有空位就上岗；比同职种最弱的人高 SwapGap 以上就顶替他；
    /// 都不行就辞掉（不白养）。
    /// </summary>
    private static void PlaceGraduates(GameState state, Simulation sim, Team first)
    {
        foreach (Employee e in state.Employees.Where(e => e.TeamId == Team.NoTeam && e.JobId != "promoter").OrderBy(e => e.Id).ToList())
        {
            if (state.CountMembers(first.Id) < first.RoomCapacity)
            {
                sim.ApplyCommand(new MoveEmployeeToTeamCommand { EmployeeId = e.Id, TeamId = first.Id });
                continue;
            }

            Employee? weakest = Members(state, first.Id, e.JobId).Where(x => TalentSystem.ValidateFire(state, x.Id) is null)
                .OrderBy(x => Skill(state, x)).ThenBy(x => x.Id).FirstOrDefault();
            Employee drop = weakest is not null && Skill(state, e) >= Skill(state, weakest) + SwapGap ? weakest : e;
            if (TalentSystem.ValidateFire(state, drop.Id) is not null)
            {
                continue;
            }

            sim.ApplyCommand(new FireCommand { EmployeeId = drop.Id });
            if (drop != e)
            {
                sim.ApplyCommand(new MoveEmployeeToTeamCommand { EmployeeId = e.Id, TeamId = first.Id });
            }
        }
    }

    /// <summary>
    /// 立项时（CareerStrategy.Setup）：外包比例随自己的人数减——作画按原画 + 动画（开局 4 人 = 60%，满 9 人 = 15%），
    /// 画面按美术 + 摄影·CG（开局 2 人 = 50%，满 4 人 = 10%）；资金 5000 以上作画外包给老牌作画工作室（质量 70）。
    /// </summary>
    public static void Outsource(GameState state, AnimeWork work)
    {
        int Count(string[] jobs) => state.Employees.Count(e => e.TeamId == work.TeamId && jobs.Contains(e.JobId));
        int animation = Math.Max(150, 600 - Math.Max(0, Count(AnimationJobs) - 4) * 90);
        int visual = Math.Max(100, 500 - Math.Max(0, Count(VisualJobs) - 2) * 200);
        string animator = state.Funds >= 5000 ? "core:veteran" : "core:overseas";
        new SetOutsourcingCommand { WorkId = work.Id, ProcessId = "animation", OutsourcerId = animator, SharePermille = animation }.Apply(state);
        new SetOutsourcingCommand { WorkId = work.Id, ProcessId = "visual", OutsourcerId = "core:overseas", SharePermille = visual }.Apply(state);
    }

    /// <summary>
    /// v0.29：开局不送宣传部了。要宣传的生涯 bot 在资金 ≥ PromoDeptFunds 时自己建（4 座），
    /// 并从人才市场招宣传（2 人，请得起的最好的；名气不够的不开高价）。已有宣传部就只补人。
    /// </summary>
    public static void EnsurePromotionDepartment(GameState state, Simulation sim)
    {
        Team? dept = state.Teams.Find(t => t.DepartmentTypeId == "core:promo-dept");
        if (dept is null)
        {
            if (state.Funds < PromoDeptFunds
                || sim.TryApplyCommand(new CreateDepartmentCommand { DepartmentTypeId = "promo-dept", TeamName = "宣传部", RoomCapacity = 4 }) is not null)
            {
                return;
            }

            dept = state.Teams[state.Teams.Count - 1];
        }

        while (state.CountMembers(dept.Id) < PromoStaff)
        {
            TalentCandidate? pick = state.Candidates.Where(c => c.Employee.JobId == "promoter"
                    && TalentSystem.ValidateHire(state, c.Id, dept.Id, false) is null
                    && state.Funds - TalentSystem.SigningFee(state, c, false) >= Reserve(state))
                .OrderByDescending(c => DepartmentSystem.MemberSkill(state, state.Data.GetDepartment("promo-dept"), c.Employee)).ThenBy(c => c.Id).FirstOrDefault();
            if (pick is null || sim.TryApplyCommand(new HireCommand { CandidateId = pick.Id, TeamId = dept.Id }) is not null)
            {
                return;
            }
        }
    }

    /// <summary>建宣传部至少要有的资金（建造费 + 两人签约 + 留够工资）。</summary>
    public const long PromoDeptFunds = 2500;

    public const int PromoStaff = 2;

    /// <summary>宣传档随钱：8000 以上顶格，3000 以上中档，其余低档。</summary>
    public static BatchSimulation.PromoTier PromoTier(GameState state) =>
        state.Funds >= 8000 ? BatchSimulation.PromoTier.Top : state.Funds >= 3000 ? BatchSimulation.PromoTier.Mid : BatchSimulation.PromoTier.Low;
}
