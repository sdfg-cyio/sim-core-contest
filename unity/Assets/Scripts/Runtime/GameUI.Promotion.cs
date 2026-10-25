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

            // v0.27 试玩反馈 F8：调性判定的依据要看得见（底色 + 按当前季构成到判定话时的预测），猜错不该是盲猜。
            string baseText = string.Join(" > ", PromotionSystem.BaseMoodTop(s, work).Select(m => $"{DemographicSystem.MoodName(m.Mood)} {m.Share / 10}%"));
            List<string> predicted = PromotionSystem.PredictJudgedMoods(s, work);
            string predictedText = string.Join("、", predicted.Select(DemographicSystem.MoodName));
            panel.Add(Label($"本作底色：{baseText}。按现在的季构成，第 {s.Data.Balance.Promotion.JudgeEpisode} 话判定时调性约为：{predictedText}（换卡会变）。",
                "small", "wrap-text"));
            if (plan.ClaimMood.Length > 0 && plan.Judgement.Length == 0)
            {
                bool fits = predicted.Contains(plan.ClaimMood);
                panel.Add(Label(fits ? $"宣传的「{DemographicSystem.MoodName(plan.ClaimMood)}」和预计调性对得上。"
                        : $"宣传的「{DemographicSystem.MoodName(plan.ClaimMood)}」不在预计调性里：这是在骗，真实内容不如宣传吸引人时第 {s.Data.Balance.Promotion.JudgeEpisode} 话口碑会掉。",
                    "small", "wrap-text", fits ? "good" : "bad"));
            }

            var cast = work.Cast.Select(m => s.GetCharacter(m.CharacterId)).Where(c => c != null).ToList();
            var names = new List<string> { "不指定" };
            names.AddRange(cast.Select(c => c!.Name));
            DropdownField featured = Dropdown("主推角色（主视觉）", names, System.Math.Max(0, cast.FindIndex(c => c!.Id == plan.FeaturedCharacterId) + 1),
                k => Save(featured: k == 0 ? 0 : cast[k - 1]!.Id));
            featured.SetEnabled(!locked);
            panel.Add(featured);
            panel.Add(Label("宣传定位可以和真实内容不一样：骗对了（真实内容反而更吸引人）有惊喜，骗错了判定那话口碑会掉一截。不确定就选「不说」：没有加成，也不会翻车。",
                "dim", "small", "wrap-text"));
            return panel;
        }

        private VisualElement BuildPromotionStatus(GameState s, AnimeWork work)
        {
            // v0.23.2：和看板同一个热度块（期待来源里的「宣传」一项、宣传带来的首话观众），不再单独显示宣传期待 / 知名度。
            VisualElement panel = Panel("效果");
            panel.Add(HeatBlock(s, work));
            PromotionPlan? plan = work.Promotion;
            if (plan == null || plan.Records.Count == 0)
            {
                panel.Add(Label("还没做任何宣传：只有本来就关注这类题材的人会知道它。", "dim"));
            }
            else
            {
                if (plan.Delays > 0) panel.Add(Label($"跳票 {plan.Delays} 次（期待下降）", "bad", "small"));
                foreach (PromoRecord r in plan.Records)
                {
                    string name = r.Kind == "announce" ? "制作公告（立项时自动发布，按 IP 名气）" : s.Data.GetPackage(r.PackageId)?.Name ?? r.Kind;
                    var notes = new List<string>();
                    if (r.Kind != "announce") notes.Add(ScoreText.PromoQuality(r.Power));
                    if (r.ActiveUntil > 0) notes.Add(r.ActiveUntil >= s.WeekIndex ? $"生效到 W{r.ActiveUntil}" : "已结束");
                    panel.Add(Label($"· W{r.Week} {name}" + (notes.Count > 0 ? $"（{string.Join("，", notes)}）" : ""), "dim", "small"));
                }

                panel.Add(Label("完成质量 = 做这件事的部门成员技能（100% = 平均水平；外包固定）。离开播越早做完，到开播时效果淡得越多。", "dim", "small", "wrap-text"));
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
                    panel.Add(Label($"{pkg.Name} · {DepartmentSystem.UnitCost(s, pkg)} 万 —— 要先建「{def?.Name}」", "dim", "small"));
                    continue;
                }

                VisualElement row = BuildPackageRow(s, team, work, pkg);
                row.Insert(1, PromoPreviewLabel(s, team, work, pkg));
                panel.Add(row);
            }

            panel.Add(Label("海报 / PV 交给画面部 / 作画部自己做：便宜，质量看部门成员（强人做出比正片还好的 PV，正片撑不住就是「PV 诈骗」）；没有这两个部门就外包，贵、质量固定。",
                "dim", "small", "wrap-text"));
            return panel;
        }

        /// <summary>
        /// 下单前的预估（v0.23.2，Core 的 PromotionSystem.Preview，不改状态）：
        /// 「现在下单、按这批成员的水平做完：首话 +2.1万人、期待 +4%」+ 开播后的持续效果。
        /// </summary>
        private Label PromoPreviewLabel(GameState s, Team team, AnimeWork work, PackageDef pkg)
        {
            var parts = new List<string>();
            int power = DepartmentSystem.ExpectedPower(s, team, pkg);
            if (!PromotionSystem.Aired(work) && power > 0)
            {
                PromotionSystem.PackagePreview p = PromotionSystem.Preview(s, work, pkg, power);
                if (p.Viewers != 0 || p.Hype != 0)
                {
                    parts.Add($"预计首话 {ScoreText.SignedViewers(p.Viewers)}、期待 {ScoreText.Pct(p.Hype)}（{ScoreText.PromoQuality(power)}）");
                }
            }

            PromoKindDef? kind = PromotionSystem.KindOf(s, pkg);
            string lasting = kind == null ? "" : ScoreText.PromoLasting(kind);
            if (lasting.Length > 0) parts.Add(lasting);
            Label label = Label(parts.Count > 0 ? "→ " + string.Join("；", parts) : "", "small", "wrap-text");
            label.name = "promo-preview";
            return label;
        }
    }
}
