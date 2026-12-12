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
    /// 研究（v0.34）：每周研究点、队列（第一项在做）、自动接下一项；三栏（调研 / 研发 / 部门）列出这一年研究栏里的项，
    /// 灰掉的写原因。研究部在「专业部门」页建。
    /// </summary>
    public sealed partial class GameUI
    {
        private VisualElement BuildResearch()
        {
            GameState s = _session.State;
            VisualElement page = Col();
            page.Add(Label("研究", "h1"));
            if (!ResearchSystem.Active(s))
            {
                page.Add(Label("这一局没有开研究：题材全部能用，工艺不起作用。", "dim"));
                return page;
            }

            ResearchState r = s.Research!;
            int year = EraSystem.Year(s);
            string dept = ResearchSystem.HasDepartment(s) ? "" : " · 还没有研究部（专业部门页 200 万日元建），没人出研究点";
            page.Add(Label($"本周研究点 {r.LastWeekPoints}（预计下周 {ResearchSystem.WeeklyPoints(s)}）· 已研究题材 {ResearchSystem.GenresKnown(s)}/{s.Data.Elements.Count}" +
                $" · 工艺：业界第 {ResearchSystem.IndustryCraft(s, year)} 代，本社最低第 {ResearchSystem.LowestCraft(s)} 代{dept}", "dim", "wrap-text"));
            page.Add(Label("原创企划只能用研究过的题材（续作、改编、委托不限）；内核、技法都要研究过才能选。换项目进度保留，已付的钱不退。题材在现实首次出现之前研究算先驱，要研究部；" +
                "业界做的越多跟风越容易，最多缩一半（技法按出现后的年数缩，内核不缩）。技法都要研究部。", "dim", "small", "wrap-text"));

            page.Add(BuildResearchQueue(s, r));
            VisualElement cols = Row("wrap");
            cols.style.alignItems = Align.FlexStart;
            foreach (string group in ResearchGroups.All)
            {
                cols.Add(BuildResearchGroup(s, r, group));
            }

            page.Add(cols);
            return page;
        }

        private VisualElement BuildResearchQueue(GameState s, ResearchState r)
        {
            VisualElement panel = Panel($"队列（{r.Queue.Count}）");
            panel.Add(Toggle("做完自动接最短的一项", r.AutoNext, v => { _session.Apply(new SetResearchAutoCommand { On = v }); Refresh(); }));
            for (int i = 0; i < r.Queue.Count; i++)
            {
                ResearchDef? item = s.Data.GetResearch(r.Queue[i]);
                if (item == null) continue;
                ResearchProgress? p = r.Progress.Find(x => x.Id == item.Id);
                int length = ResearchSystem.Length(s, item);
                VisualElement row = Row();
                string state = i > 0 ? "排队" : p is { Paid: true } ? "进行中" : s.Funds < ResearchSystem.Cost(s, item) ? "等钱" : "下周开始";
                row.Add(Cell(state, 70, i == 0 ? "good" : "dim"));
                row.Add(Cell(item.Name, 160, "left"));
                row.Add(Cell($"{p?.Points ?? 0}/{length}", 90));
                row.Add(Cell(p is { Paid: true } ? "已付" : $"{ResearchSystem.Cost(s, item):N0}万", 80));
                string id = item.Id;
                if (i > 0) row.Add(Button("先做", () => { _session.Apply(new StartResearchCommand { ResearchId = id }); Refresh(); }));
                row.Add(Button("移出", () => { _session.Apply(new RemoveResearchCommand { ResearchId = id }); Refresh(); }));
                panel.Add(row);
            }

            if (r.Queue.Count == 0) panel.Add(Label("队列空着，研究点这周白白浪费。", "dim"));
            return panel;
        }

        private VisualElement BuildResearchGroup(GameState s, ResearchState r, string group)
        {
            string title = group switch { ResearchGroups.Survey => "调研（题材 / 内核）", ResearchGroups.Develop => "研发（技法 / 工艺 / 项目）", _ => "部门" };
            VisualElement panel = Panel(title);
            panel.style.width = 540; // 一行：名 130 + 点数 140 + 价 60 + 两个按钮，420 装不下会压到右边一栏
            panel.style.flexShrink = 0;
            panel.style.marginRight = 10;
            int year = EraSystem.Year(s);
            List<ResearchDef> items = s.Data.Research.Where(x => x.Group == group && !r.Done.Contains(x.Id) && ResearchSystem.Listed(s, x)).ToList();
            foreach (ResearchDef item in items)
            {
                string? invalid = ResearchSystem.CanResearch(s, item.Id);
                bool queued = r.Queue.Contains(item.Id);
                VisualElement node = Col("research-node");
                node.EnableInClassList("research-locked", invalid != null);
                node.EnableInClassList("research-queued", queued);
                panel.Add(node);
                ResearchDef? previous = s.Data.Research.FirstOrDefault(entry => entry.Id == item.Previous);
                if (previous != null)
                    node.Add(Label($"{previous.Name}  →  {item.Name}", "plot-key", "wrap-text"));
                VisualElement row = Row("wrap");
                if (invalid != null) row.AddToClassList("dim");
                string tag = ResearchSystem.IsPioneer(item, year) ? "先驱 " : "";
                int cut = ResearchSystem.FollowCut(s, item);
                row.Add(Cell(tag + item.Name, 130, "left", tag.Length > 0 ? "good" : ""));
                row.Add(Cell($"{ResearchSystem.Length(s, item)} 点" + (cut > 0 ? $"（跟风 -{cut / 10}%）" : ""), 140, "small"));
                row.Add(Cell($"{ResearchSystem.Cost(s, item):N0}万", 60, "small"));
                string id = item.Id;
                Button start = Button("开始研究", () => { _session.Apply(new StartResearchCommand { ResearchId = id }); Refresh(); }, "primary");
                Button queue = Button("排队", () => { _session.Apply(new QueueResearchCommand { ResearchId = id }); Refresh(); });
                start.SetEnabled(invalid == null && !(queued && r.Queue[0] == id));
                queue.SetEnabled(invalid == null && !queued);
                row.Add(start);
                row.Add(queue);
                node.Add(row);
                string note = string.Join(" · ", new[] { invalid ?? "", item.EffectVersion.Length > 0 ? $"效果 {item.EffectVersion} 接入，现在只记已研究" : "", item.Note }
                    .Where(x => x.Length > 0));
                if (note.Length > 0) node.Add(Label(note, "dim", "small", "wrap-text"));
            }

            int done = s.Data.Research.Count(x => x.Group == group && r.Done.Contains(x.Id));
            if (done > 0)
            {
                panel.Add(Label("已研究：" + string.Join("、", s.Data.Research.Where(x => x.Group == group && r.Done.Contains(x.Id)).Select(x => x.Name)), "dim", "small", "wrap-text"));
            }

            if (items.Count == 0 && done == 0) panel.Add(Label("这一年还没有能研究的。", "dim"));
            return panel;
        }
    }
}
