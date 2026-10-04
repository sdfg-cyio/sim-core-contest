using System.Collections.Generic;
using System.Linq;
using AnimeStudio.Core.Content;
using AnimeStudio.Core.Data;
using AnimeStudio.Core.Model;
using AnimeStudio.Core.Sim;
using UnityEngine.UIElements;
using static AnimeStudio.Unity.UiKit;

namespace AnimeStudio.Unity
{
    /// <summary>
    /// 宣传（v0.23）：每部作品一份宣传计划（目标人群、宣传定位、主推角色）+ 十个宣传包。
    /// 宣传包由宣传部做；PV / 海报可以交作画部 / 画面部自己做（看部门成员技能），也可以外包（贵、质量固定）。
    /// </summary>
    public sealed partial class GameUI
    {
        private int _promoWorkId;

        private static readonly string[] RelationOptions = { "", RelationIds.Ensemble, RelationIds.Harem, RelationIds.ReverseHarem, RelationIds.Yuri, RelationIds.Bl, RelationIds.Romance };
        private static readonly string[] MoodOptions = { "", MoodIds.Healing, MoodIds.Comedy, MoodIds.Passion, MoodIds.Heavy };

        private VisualElement BuildPromotion()
        {
            GameState s = _session.State;
            VisualElement page = Col();
            page.Add(Label("宣传", "h1"));
            AnimeWork? work = PickWork(ref _promoWorkId);
            if (work == null)
            {
                page.Add(Label("还没有作品。立项之后在这里安排宣传。", "dim"));
                return page;
            }

            if (s.Works.Count > 1)
            {
                page.Add(WorkPicker(work.Id, id => _promoWorkId = id));
            }

            page.Add(Label("宣传不产生质量，只把作品放大给更多人：好番更红，烂番被更多人骂。期待越高，观众心里「该有」的质量也越高。", "dim", "small", "wrap-text"));
            page.Add(BuildPromotionPlan(s, work));
            page.Add(BuildPromotionStatus(s, work));
            page.Add(BuildPromotionMenu(s, work));
            return page;
        }

        private VisualElement BuildPromotionPlan(GameState s, AnimeWork work)
        {
            PromotionPlan plan = work.Promotion ?? new PromotionPlan();
            bool locked = work.Hype > 0;
            VisualElement panel = Panel(locked ? "宣传计划（已开播，改不了了）" : "宣传计划");

            void Save(string[]? targets = null, string? relation = null, string? mood = null, int? featured = null)
            {
                _session.Apply(new SetPromotionPlanCommand
                {
                    WorkId = work.Id,
                    TargetGroups = targets ?? plan.TargetGroups.ToArray(),
                    ClaimRelation = relation ?? plan.ClaimRelation,
                    ClaimMood = mood ?? plan.ClaimMood,
                    FeaturedCharacterId = featured ?? plan.FeaturedCharacterId,
                });
                Refresh();
            }

            VisualElement groups = Row("wrap");
            groups.Add(Cell("目标人群（最多 2 个）", 170, "left", "dim"));
            foreach (AudienceGroupDef g in s.Data.Balance.Audience.Groups)
            {
                string id = g.Id;
                bool on = plan.TargetGroups.Contains(id);
                Toggle t = Toggle(g.Name, on, v =>
                {
                    var next = plan.TargetGroups.Where(x => x != id).ToList();
                    if (v) next.Add(id);
                    Save(targets: next.ToArray());
                });
                t.SetEnabled(!locked && (on || plan.TargetGroups.Count < 2));
                groups.Add(t);
            }

            panel.Add(groups);

            DropdownField relation = Dropdown("宣传成（关系）", RelationOptions.Select(r => r.Length == 0 ? "不说" : DemographicSystem.RelationName(r)).ToList(),
                System.Array.IndexOf(RelationOptions, plan.ClaimRelation), k => Save(relation: RelationOptions[k]));
            relation.SetEnabled(!locked);
            panel.Add(relation);
            DropdownField mood = Dropdown("宣传成（调性）", MoodOptions.Select(m => m.Length == 0 ? "不说" : DemographicSystem.MoodName(m)).ToList(),
                System.Array.IndexOf(MoodOptions, plan.ClaimMood), k => Save(mood: MoodOptions[k]));
            mood.SetEnabled(!locked);
            panel.Add(mood);

            var cast = work.Cast.Select(m => s.GetCharacter(m.CharacterId)).Where(c => c != null).ToList();
            var names = new List<string> { "不指定" };
            names.AddRange(cast.Select(c => c!.Name));
            DropdownField featured = Dropdown("主推角色（主视觉）", names, System.Math.Max(0, cast.FindIndex(c => c!.Id == plan.FeaturedCharacterId) + 1),
                k => Save(featured: k == 0 ? 0 : cast[k - 1]!.Id));
            featured.SetEnabled(!locked);
            panel.Add(featured);
            panel.Add(Label("宣传定位可以和真实内容不一样：骗对了（真实内容反而更吸引人）有惊喜，骗错了第 6 话前后口碑会崩。不说就没有加成也没有风险。",
                "dim", "small", "wrap-text"));
            return panel;
        }

        private VisualElement BuildPromotionStatus(GameState s, AnimeWork work)
        {
            VisualElement panel = Panel("效果");
            PromotionPlan? plan = work.Promotion;
            if (plan == null || plan.Records.Count == 0)
            {
                panel.Add(Label("还没做任何宣传。不宣传的番大约 60% 的潜在观众知道它。", "dim"));
            }
            else
            {
                int hype = PromotionSystem.HypeFactor(s, work);
                int awareness = PromotionSystem.AverageAwareness(s, work);
                panel.Add(Label($"宣传期待 {ScoreText.Pct(hype)} · 平均知名度 {awareness / 10}%" + (plan.Delays > 0 ? $" · 跳票 {plan.Delays} 次" : "")));
                foreach (PromoRecord r in plan.Records)
                {
                    string active = r.ActiveUntil > 0 ? (r.ActiveUntil >= s.WeekIndex ? $"，生效到 W{r.ActiveUntil}" : "，已结束") : "";
                    string name = r.Kind == "announce" ? "制作公告（立项时自动发布，按 IP 名气）" : s.Data.GetPackage(r.PackageId)?.Name ?? r.Kind;
                    panel.Add(Label($"· W{r.Week} {name}（效果 {r.Power / 10}%{active}）", "dim", "small"));
                }
            }

            if (work.Hype > 0 && plan != null)
            {
                string judged = plan.Judgement switch
                {
                    PromoJudgements.Match => "宣传定位：对得上",
                    PromoJudgements.DeceivedGood => "宣传定位：骗了，但观众觉得更好看",
                    PromoJudgements.DeceivedBad => "宣传定位：骗了，观众觉得被骗",
                    PromoJudgements.None => "",
                    _ => "宣传定位：还看不出来",
                };
                if (judged.Length > 0) panel.Add(Label(judged));
                if (plan.Breakout > 0) panel.Add(Label($"破圈度 {plan.Breakout / 10}%（平时不看动画的人开始来看了）", plan.Breakout >= 400 ? "good" : "dim"));
            }

            return panel;
        }

        private VisualElement BuildPromotionMenu(GameState s, AnimeWork work)
        {
            VisualElement panel = Panel("宣传包");
            foreach (PackageDef pkg in s.Data.Packages.Where(p => p.Promo.Length > 0))
            {
                DepartmentDef? def = s.Data.GetDepartment(pkg.Department);
                Team? team = s.Teams.Find(t => t.IsDepartment && t.DepartmentTypeId == def?.Id);
                if (team == null)
                {
                    panel.Add(Label($"{pkg.Name} · {pkg.Cost} 万 —— 要先建「{def?.Name}」", "dim", "small"));
                    continue;
                }

                VisualElement row = BuildPackageRow(s, team, work, pkg);
                panel.Add(row);
            }

            panel.Add(Label("海报 / PV 交给画面部 / 作画部自己做：便宜，质量看部门成员（强人做出比正片还好的 PV，正片撑不住就是「PV 诈骗」）；没有这两个部门就外包，贵、质量固定。",
                "dim", "small", "wrap-text"));
            return panel;
        }
    }
}
