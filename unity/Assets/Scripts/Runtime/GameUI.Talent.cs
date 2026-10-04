using System.Collections.Generic;
using System.Linq;
using AnimeStudio.Core.Data;
using AnimeStudio.Core.Model;
using AnimeStudio.Core.Sim;
using UnityEngine.UIElements;
using static AnimeStudio.Unity.UiKit;

namespace AnimeStudio.Unity
{
    /// <summary>
    /// 人才市场（v0.24）：每季刷新的候选人（无名的只给技能区间和面试印象，知名的准确 + 履历；天赋上限不显示），
    /// 招聘（名气差一档可以开 2 倍价钱）、别家发来的整话外包单。
    /// </summary>
    public sealed partial class GameUI
    {
        private int _talentTeamId = Team.StartingTeamId;

        private VisualElement BuildTalent()
        {
            GameState s = _session.State;
            VisualElement page = Col();
            page.Add(Label("人才市场", "h1"));
            if (!TalentSystem.Enabled(s))
            {
                page.Add(Label("人才市场没有启用。", "dim"));
                return page;
            }

            int next = TalentSystem.NextRefreshWeek(s);
            page.Add(Label($"业界名气：{TalentSystem.ReputationName(s)} · 下次刷新 {GameClock.GetDate(next, s.StartYear)}（每年 1 / 4 / 7 / 10 月，4 月是新卒季）",
                "dim", "wrap-text"));
            page.Add(Label("面试只看得出大概：无名的人只给技能区间和印象，招进来才知道准数；知名的人作品摆在那里，技能是准的但价钱高。" +
                "能成长到哪一步谁也说不准。骨干和大佬只考虑有名气的工作室。", "dim", "small", "wrap-text"));

            // 招到哪个团队
            List<Team> teams = s.Teams.ToList();
            int index = System.Math.Max(0, teams.FindIndex(t => t.Id == _talentTeamId));
            _talentTeamId = teams[index].Id;
            Team target = teams[index];
            page.Add(Dropdown("招进", teams.Select(t => $"{t.Name}（{s.CountMembers(t.Id)}/{t.RoomCapacity}）").ToList(), index, k => { _talentTeamId = teams[k].Id; Refresh(); }));

            page.Add(BuildCandidates(s, target));
            page.Add(BuildContracts(s));
            return page;
        }

        private VisualElement BuildCandidates(GameState s, Team target)
        {
            VisualElement panel = Panel($"候选人（{s.Candidates.Count}）");
            VisualElement hdr = Row();
            foreach ((string name, int width) in new[] { ("姓名", 110), ("职种", 80), ("档", 50), ("主技能", 120), ("印象", 50), ("周薪", 60), ("签约金", 70), ("挂到", 70), ("", 360) })
            {
                hdr.Add(Cell(name, width, "hdr"));
            }

            panel.Add(hdr);
            var tierOrder = s.Data.Balance.Talent.Tiers.Select(t => t.Id).ToList();
            foreach (TalentCandidate c in s.Candidates.OrderByDescending(c => tierOrder.IndexOf(c.TierId)).ThenBy(c => c.Employee.JobId).ThenBy(c => c.Id))
            {
                Employee e = c.Employee;
                string dim = TalentSystem.MainDimension(s, e.JobId);
                int gap = TalentSystem.ReputationGap(s, c);
                VisualElement row = Row();
                if (gap == 2) row.AddToClassList("dim");
                row.Add(Cell(e.Name + (e.Famous ? " ★" : ""), 110, "left", e.Famous ? "good" : ""));
                row.Add(Cell(s.Data.GetJob(e.JobId)?.Name ?? e.JobId, 80));
                row.Add(Cell(s.Data.Balance.Talent.Tiers.Find(t => t.Id == c.TierId)?.Name ?? c.TierId, 50));
                string dimName = DimensionName(dim);
                row.Add(Cell(c.ShownMin == c.ShownMax ? $"{dimName} {c.ShownMin}" : $"{dimName} {c.ShownMin}～{c.ShownMax}", 120));
                row.Add(Cell(c.Impression, 50));
                row.Add(Cell(c.AskSalary + "万", 60));
                int fee = TalentSystem.SigningFee(s, c, false);
                row.Add(Cell(fee > 0 ? fee + "万" : "－", 70));
                row.Add(Cell($"W{c.ExpiresWeek}", 70, "small"));

                VisualElement act = Row();
                act.style.width = 360;
                int id = c.Id;
                if (gap == 2)
                {
                    act.Add(Label("对你们没兴趣（名气不够）", "dim", "small"));
                }
                else
                {
                    bool premium = gap == 1;
                    string? invalid = TalentSystem.ValidateHire(s, id, target.Id, premium);
                    Button hire = Button(premium ? $"开 2 倍价钱招（{TalentSystem.OfferSalary(s, c, true)}万/周）" : "招聘", () =>
                    {
                        _session.Apply(new HireCommand { CandidateId = id, TeamId = target.Id, Premium = premium });
                        Refresh();
                    }, premium ? "" : "primary");
                    hire.SetEnabled(invalid == null);
                    act.Add(hire);
                    if (invalid != null) act.Add(Label(invalid, "dim", "small"));
                }

                row.Add(act);
                panel.Add(row);
                string notes = string.Join(" · ", new[] { e.Credits.Count > 0 ? "履历：" + string.Join("、", e.Credits) : "", c.Hint }.Where(x => x.Length > 0));
                if (notes.Length > 0) panel.Add(Label("　　" + notes, "dim", "small"));
            }

            if (s.Candidates.Count == 0) panel.Add(Label("这一季的人都被签走了，等下次刷新。", "dim"));
            return panel;
        }

        private VisualElement BuildContracts(GameState s)
        {
            VisualElement panel = Panel("别家的整话外包（グロス請け）");
            panel.Add(Label("派制作班里技能最高的几个空闲成员去做别家的活：这几周他们不做本社作品。按完成质量结算，做得好名气上涨、以后来单更多，做砸了只拿一半。" +
                "最适合自己的作品交完片、人手闲着的时候。", "dim", "small", "wrap-text"));
            Team? production = s.Teams.Find(t => !t.IsDepartment && t.Id == _talentTeamId) ?? s.Teams.Find(t => !t.IsDepartment);
            foreach (ContractOffer o in s.ContractOffers)
            {
                VisualElement row = Row();
                row.Add(Cell(o.Client, 120, "left"));
                row.Add(Cell($"{o.Staff} 人 × {o.Weeks} 周", 110));
                row.Add(Cell($"满额 {o.Pay}万", 100));
                row.Add(Cell($"挂到 W{o.ExpiresWeek}", 90, "small"));
                int id = o.Id;
                string? invalid = production == null ? "没有制作班" : TalentSystem.ValidateContract(s, id, production.Id);
                Button accept = Button("接单", () =>
                {
                    _session.Apply(new AcceptContractCommand { OfferId = id, TeamId = production!.Id });
                    Refresh();
                });
                accept.SetEnabled(invalid == null);
                row.Add(accept);
                if (invalid != null) row.Add(Label(invalid, "dim", "small"));
                panel.Add(row);
            }

            foreach (ContractJob j in s.Contracts)
            {
                string names = string.Join("、", j.StaffIds.Select(id => s.Employees.Find(e => e.Id == id)?.Name ?? "?"));
                panel.Add(Label($"进行中：{j.Client}（{names}）还剩 {j.WeeksLeft} 周", "small"));
            }

            if (s.ContractOffers.Count == 0 && s.Contracts.Count == 0) panel.Add(Label("现在没有外单。名气越高来得越多。", "dim"));
            return panel;
        }

        private static string DimensionName(string dim) => dim switch
        {
            Dimensions.Script => "剧本",
            Dimensions.Direction => "演出",
            Dimensions.Animation => "作画",
            Dimensions.Visual => "画面",
            Dimensions.Sound => "声音",
            Dimensions.Promotion => "宣传",
            _ => dim,
        };
    }
}
