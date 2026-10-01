using System.Collections.Generic;
using System.Linq;
using AnimeStudio.Core.Data;
using AnimeStudio.Core.Model;
using AnimeStudio.Core.Sim;
using UnityEngine.UIElements;
using static AnimeStudio.Unity.UiKit;

namespace AnimeStudio.Unity
{
    /// <summary>专业部门：新建部门、工程包菜单（投预算和周数给作品做专项）、外单。</summary>
    public sealed partial class GameUI
    {
        private int _pkgWorkId;
        private readonly List<int> _pkgEpisodes = new List<int>();

        private VisualElement BuildDepartment()
        {
            GameState s = _session.State;
            VisualElement page = Col();
            page.Add(Label("专业部门", "h1"));

            VisualElement create = Panel("新建部门");
            VisualElement row = Row("wrap");
            foreach (DepartmentDef def in s.Data.Departments)
            {
                string id = def.Id;
                string name = def.Name;
                row.Add(Button($"+ {name}", () =>
                {
                    _session.Apply(new CreateDepartmentCommand { DepartmentTypeId = id, TeamName = name, RoomCapacity = 6 });
                    Refresh();
                }));
            }

            create.Add(row);
            create.Add(Label("部门是一间独立的房间，只收对口职种（在「团队」页把人调进来）。部门不接整部作品，只接工程包和外单。", "dim", "small"));
            page.Add(create);

            foreach (Team team in s.Teams.Where(t => t.IsDepartment))
            {
                page.Add(BuildDepartmentPanel(s, team));
            }

            return page;
        }

        private VisualElement BuildDepartmentPanel(GameState s, Team team)
        {
            DepartmentDef? def = s.Data.GetDepartment(team.DepartmentTypeId!);
            List<Employee> members = s.Employees.Where(e => e.TeamId == team.Id).ToList();
            int free = DepartmentSystem.FreeMembers(s, team).Count;
            VisualElement panel = Panel($"{team.Name} · {members.Count}/{team.RoomCapacity} 人（空闲 {free}）· 口碑 {team.Reputation}");
            if (def != null)
            {
                panel.Add(Label($"收：{string.Join("、", def.Jobs.Select(j => s.Data.GetJob(j)?.Name ?? j))}", "dim", "small"));
            }

            foreach (DepartmentJob job in s.DepartmentJobs.Where(j => j.TeamId == team.Id && !j.Completed))
            {
                string target = job.IsExternal ? "外单" : $"《{_session.GetWork(job.WorkId)?.Title}》";
                panel.Add(Label($"▶ {s.Data.GetPackage(job.PackageId)?.Name} → {target}，还剩 {job.WeeksLeft} 周（{job.StaffIds.Count} 人）", "lv-Info"));
            }

            foreach (ExternalOffer offer in s.ExternalOffers.Where(o => o.TeamId == team.Id))
            {
                VisualElement row = Row();
                PackageDef? pkg = s.Data.GetPackage(offer.PackageId);
                row.Add(Label($"【外单】「{pkg?.Name}」×{offer.Units} 报酬 {offer.Payout}万 · W{offer.ExpiresWeek} 前答复" + (offer.BusySeason ? "（旺季）" : "")));
                int oid = offer.Id;
                row.Add(Button("接", () => { _session.Apply(new AcceptOfferCommand { OfferId = oid }); Refresh(); }, "primary"));
                row.Add(Button("拒", () => { _session.Apply(new DeclineOfferCommand { OfferId = oid }); Refresh(); }));
                panel.Add(row);
            }

            AnimeWork? work = PickWork(ref _pkgWorkId);
            if (work == null)
            {
                panel.Add(Label("没有作品可以下单工程包。", "dim"));
                return panel;
            }

            panel.Add(Label($"工程包菜单（给《{work.Title}》）", "panel-title"));
            if (s.Works.Count > 1)
            {
                panel.Add(WorkPicker(work.Id, id => { _pkgWorkId = id; _pkgEpisodes.Clear(); }));
            }

            foreach (PackageDef pkg in s.Data.Packages.Where(p => s.Data.GetDepartment(p.Department)?.Id == team.DepartmentTypeId))
            {
                panel.Add(BuildPackageRow(s, team, work, pkg));
            }

            return panel;
        }

        private VisualElement BuildPackageRow(GameState s, Team team, AnimeWork work, PackageDef pkg)
        {
            VisualElement box = Col();
            box.style.marginBottom = 6;
            VisualElement head = Row();
            int discount = DepartmentSystem.AssetDiscount(s, team.Id, pkg, work);
            string phase = pkg.Phase == PackagePhases.PostAir ? "播出后" : "制作期";
            head.Add(Cell(pkg.Name, 120, "left"));
            head.Add(Cell($"{pkg.Cost - discount}万" + (discount > 0 ? $"（资产减{discount}）" : ""), 150, "left"));
            head.Add(Cell($"{pkg.Weeks} 周 · {pkg.Staff} 人 · {phase}", 170, "left", "dim"));
            box.Add(head);

            var episodes = new List<int>();
            if (pkg.Target == PackageTargets.Episodes)
            {
                VisualElement picks = Row("wrap");
                picks.Add(Label($"选 1～{pkg.MaxTargets} 话：", "dim", "small"));
                foreach (Episode ep in work.Episodes.Where(e => e.EpisodeNo > 0))
                {
                    int eid = ep.EpisodeId;
                    picks.Add(Toggle(ep.EpisodeNo.ToString(), _pkgEpisodes.Contains(eid), on =>
                    {
                        _pkgEpisodes.Remove(eid);
                        if (on) _pkgEpisodes.Add(eid);
                        Refresh();
                    }));
                }

                box.Add(picks);
                episodes.AddRange(_pkgEpisodes.Where(id => work.Episodes.Exists(e => e.EpisodeId == id)));
            }

            string? invalid = DepartmentSystem.Validate(s, team.Id, pkg.Id, work.Id, episodes);
            VisualElement act = Row();
            Button order = Button("下单", () =>
            {
                if (_session.Apply(new StartPackageCommand { TeamId = team.Id, PackageId = pkg.Id, WorkId = work.Id, EpisodeIds = episodes.ToArray() }) == null)
                {
                    _pkgEpisodes.Clear();
                }

                Refresh();
            }, "primary");
            order.SetEnabled(invalid == null);
            act.Add(order);
            if (invalid != null)
            {
                act.Add(Label(invalid, "dim", "small"));
            }

            box.Add(act);
            return box;
        }
    }
}
