using System.Collections.Generic;
using System.Linq;
using AnimeStudio.Core.Data;
using AnimeStudio.Core.Model;
using AnimeStudio.Core.Sim;
using UnityEngine.UIElements;
using static AnimeStudio.Unity.UiKit;

namespace AnimeStudio.Unity
{
    /// <summary>团队：成员能力与状态、班长、加班、调动、新开房间。</summary>
    public sealed partial class GameUI
    {
        private VisualElement BuildTeam()
        {
            GameState s = _session.State;
            VisualElement page = Col();
            page.Add(Label("团队", "h1"));
            foreach (Team team in s.Teams)
            {
                page.Add(BuildTeamPanel(s, team.Id, team.Name, team));
            }

            if (s.Employees.Any(e => e.TeamId == Team.NoTeam))
            {
                page.Add(BuildTeamPanel(s, Team.NoTeam, "待命（不排班）", null));
            }

            VisualElement create = Panel("新开房间");
            create.Add(Button("新团队（容量 20）", () =>
            {
                _session.Apply(new CreateTeamCommand { TeamName = RenameTeamCommand.NextFreeName(s, "制作班"), RoomCapacity = 20 });
                Refresh();
            }));
            create.Add(Label("专业部门在「专业部门」页新建。", "dim", "small"));
            page.Add(create);
            return page;
        }

        private VisualElement BuildTeamPanel(GameState s, int teamId, string title, Team? team)
        {
            List<Employee> members = s.Employees.Where(e => e.TeamId == teamId).ToList();
            string extra = team == null ? "" : $" · {members.Count}/{team.RoomCapacity} 人" +
                (team.IsDepartment ? $" · {s.Data.GetDepartment(team.DepartmentTypeId!)?.Name}" : "");
            VisualElement panel = Panel(title + extra);
            if (team != null)
            {
                panel.Add(RenameRow(team));
                if (TalentSystem.Enabled(s))
                {
                    // v0.24：扩建房间（+5 座，房租按座位算）。
                    int cost = TalentSystem.ExpandCost(s);
                    int tid = team.Id;
                    Button expand = Button($"扩建 +{s.Data.Balance.Talent.RoomExpandSeats} 座（{cost} 万）", () => { _session.Apply(new ExpandRoomCommand { TeamId = tid }); Refresh(); });
                    expand.SetEnabled(s.Funds >= cost);
                    panel.Add(expand);
                }
                Employee? leader = s.Employees.Find(e => e.Id == team.LeaderId);
                panel.Add(Label($"班长：{leader?.Name ?? "（无）"}", "dim"));
                if (!team.IsDepartment)
                {
                    panel.Add(Label($"班长的作用：本队作品每道工序的质量，向班长最强那项技能拉近 {s.Data.Balance.LeaderPull / 10}%（外包的部分只拉一半）。" +
                        "找一个强人当班长，能把新人的质量拉上来。", "dim", "small", "wrap-text"));
                }
            }

            VisualElement hdr = Row();
            foreach ((string name, int width) in Columns)
            {
                hdr.Add(Cell(name, width, "hdr"));
            }

            panel.Add(hdr);
            List<Team> targets = s.Teams.ToList();
            var targetNames = targets.Select(t => t.Name).ToList();
            targetNames.Add("待命");
            foreach (Employee e in members)
            {
                VisualElement row = Row();
                row.Add(Cell(e.Name, 70, "left"));
                row.Add(Cell(s.Data.GetJob(e.JobId)?.Name ?? e.JobId, 70));
                foreach (string dim in Dimensions.All)
                {
                    row.Add(Cell(e.Skills.Get(dim).ToString(), 40));
                }

                row.Add(Cell(e.Speed / 10 + "%", 54));
                VisualElement fatigue = Row();
                fatigue.style.width = 110;
                fatigue.style.minWidth = 110;
                fatigue.Add(Bar(e.Fatigue, 70, e.Fatigue > 700 ? "fill-bad" : e.Fatigue > 400 ? "fill-warn" : "fill-good"));
                fatigue.Add(Cell((e.Fatigue / 10).ToString(), 36, e.Fatigue > 700 ? "bad" : ""));
                row.Add(fatigue);
                row.Add(Cell(e.Morale.ToString(), 50, e.Morale < 30 ? "bad" : ""));
                row.Add(Cell((e.Loyalty / 10).ToString(), 50, e.Loyalty < 300 ? "bad" : ""));
                row.Add(Cell(e.WeeklySalary + "万", 54));
                string status = e.LeaveWeeks > 0 ? $"休假{e.LeaveWeeks}周"
                    : TalentSystem.IsOnContract(s, e.Id) ? "外单中"
                    : GrowthSystem.IsTrainee(s, e) ? $"培养中 {e.TrainingWeeks}/{GrowthSystem.TrainingWeeks(s, s.GetTeam(e.TeamId))}周"
                    : string.Join(" ", e.Traits.Select(t => s.Data.GetTrait(t)?.Name ?? t));
                row.Add(Cell(status, 120, "left", "small"));
                int id = e.Id;

                // 加班只在看板按工序开；这里只显示状态。事件会单独让某人加班（如「全队开始加班」），那种可以在这里停掉。
                VisualElement overtime = Row();
                overtime.style.width = 110;
                overtime.style.minWidth = 110;
                if (e.IsOvertime)
                {
                    overtime.Add(Cell("加班中", 50, "warn"));
                    overtime.Add(Button("停", () => { _session.Apply(new SetOvertimeCommand { Target = id.ToString(), On = false }); Refresh(); }));
                }
                else if (s.OvertimeProcessIds.Any(pid => s.Data.GetJob(e.JobId)?.Processes.Contains(pid) == true))
                {
                    overtime.Add(Cell("加班中（工序）", 110, "warn", "small"));
                }

                row.Add(overtime);

                VisualElement leaderCell = Row();
                leaderCell.style.width = 80;
                leaderCell.style.minWidth = 80;
                if (team != null && team.LeaderId == e.Id)
                {
                    leaderCell.Add(Cell("（班长）", 80, "good"));
                }
                else if (team != null)
                {
                    leaderCell.Add(Button("当班长", () => { _session.Apply(new SetTeamLeaderCommand { TeamId = teamId, EmployeeId = id }); Refresh(); }));
                }

                row.Add(leaderCell);

                int current = teamId == Team.NoTeam ? targets.Count : targets.FindIndex(t => t.Id == teamId);
                DropdownField move = Dropdown("", targetNames, current, k =>
                {
                    int to = k >= targets.Count ? Team.NoTeam : targets[k].Id;
                    _session.Apply(new MoveEmployeeToTeamCommand { EmployeeId = id, TeamId = to });
                    Refresh();
                });
                move.style.width = 150;
                move.AddToClassList("move");
                row.Add(move);

                // v0.24.1：转职（技能够了才亮）。
                foreach (JobChangeDef route in GrowthSystem.RoutesFrom(s, e))
                {
                    string to = route.To;
                    string? invalid = GrowthSystem.ValidateJobChange(s, id, to);
                    if (invalid != null && invalid.Contains("还不到"))
                    {
                        continue; // 还没到门槛的路线不显示，免得一排灰按钮
                    }

                    Button change = Button($"转{s.Data.GetJob(to)?.Name}", () => { _session.Apply(new ChangeJobCommand { EmployeeId = id, JobId = to }); Refresh(); });
                    change.SetEnabled(invalid == null);
                    row.Add(change);
                }

                // v0.24：解雇（遣散费 = 几周工资，同组士气下降）。
                Button fire = Button("解雇", () => { _session.Apply(new FireCommand { EmployeeId = id }); Refresh(); });
                fire.SetEnabled(TalentSystem.ValidateFire(s, id) == null);
                row.Add(fire);
                panel.Add(row);
            }

            if (members.Count == 0)
            {
                panel.Add(Label("没有成员。从其他团队调人进来。", "dim"));
            }

            return panel;
        }

        private readonly Dictionary<int, string> _renameDraft = new Dictionary<int, string>();

        /// <summary>改名一行：输入框 + 「改名」（同名会被拒绝，原因写进日志）。</summary>
        private VisualElement RenameRow(Team team)
        {
            VisualElement row = Row();
            int tid = team.Id;
            TextField field = Text("", _renameDraft.TryGetValue(tid, out string? draft) ? draft : team.Name, v => _renameDraft[tid] = v);
            field.style.width = 200;
            row.Add(field);
            row.Add(Button("改名", () =>
            {
                if (_renameDraft.TryGetValue(tid, out string? name) && _session.Apply(new RenameTeamCommand { TeamId = tid, TeamName = name }) == null)
                {
                    _renameDraft.Remove(tid);
                }

                Refresh();
            }));
            return row;
        }

        private static readonly (string, int)[] Columns =
        {
            ("姓名", 70), ("职种", 70), ("剧", 40), ("演", 40), ("画", 40), ("景", 40), ("音", 40),
            ("速度", 54), ("疲劳", 110), ("士气", 50), ("忠诚", 50), ("周薪", 54), ("特质 / 状态", 120), ("加班", 110), ("班长", 80), ("调到", 150),
        };
    }
}
