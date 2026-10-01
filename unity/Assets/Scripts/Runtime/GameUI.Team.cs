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
                _session.Apply(new CreateTeamCommand { TeamName = $"{(char)('A' + s.Teams.Count(t => !t.IsDepartment))} 班", RoomCapacity = 20 });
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
                Employee? leader = s.Employees.Find(e => e.Id == team.LeaderId);
                panel.Add(Label($"班长：{leader?.Name ?? "（无）"}", "dim"));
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
                VisualElement fatigue = Col();
                fatigue.style.width = 90;
                fatigue.Add(Bar(e.Fatigue, 80, e.Fatigue > 700 ? "fill-bad" : e.Fatigue > 400 ? "fill-warn" : "fill-good"));
                row.Add(fatigue);
                row.Add(Cell((e.Morale / 10).ToString(), 50, e.Morale < 300 ? "bad" : ""));
                row.Add(Cell((e.Loyalty / 10).ToString(), 50, e.Loyalty < 300 ? "bad" : ""));
                row.Add(Cell(e.WeeklySalary + "万", 54));
                row.Add(Cell(e.LeaveWeeks > 0 ? $"休假{e.LeaveWeeks}周" : string.Join(" ", e.Traits.Select(t => s.Data.GetTrait(t)?.Name ?? t)), 120, "left", "small"));
                int id = e.Id;
                row.Add(Toggle("加班", e.IsOvertime, on => { _session.Apply(new SetOvertimeCommand { Target = id.ToString(), On = on }); Refresh(); }));
                if (team != null && team.LeaderId != e.Id)
                {
                    row.Add(Button("当班长", () => { _session.Apply(new SetTeamLeaderCommand { TeamId = teamId, EmployeeId = id }); Refresh(); }));
                }

                int current = teamId == Team.NoTeam ? targets.Count : targets.FindIndex(t => t.Id == teamId);
                DropdownField move = Dropdown("", targetNames, current, k =>
                {
                    int to = k >= targets.Count ? Team.NoTeam : targets[k].Id;
                    _session.Apply(new MoveEmployeeToTeamCommand { EmployeeId = id, TeamId = to });
                    Refresh();
                });
                move.style.width = 150;
                row.Add(move);
                panel.Add(row);
            }

            if (members.Count == 0)
            {
                panel.Add(Label("没有成员。从其他团队调人进来。", "dim"));
            }

            return panel;
        }

        private static readonly (string, int)[] Columns =
        {
            ("姓名", 70), ("职种", 70), ("剧", 40), ("演", 40), ("画", 40), ("景", 40), ("音", 40),
            ("速度", 54), ("疲劳", 90), ("士气", 50), ("忠诚", 50), ("周薪", 54), ("特质 / 状态", 120),
        };
    }
}
