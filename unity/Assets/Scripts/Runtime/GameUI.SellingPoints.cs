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
    /// 企划页「看点」（v0.36，看点设计.md）：内核两栏（下拉）、技法栏位按预算档（一行一个，下拉加）。
    /// 只列研究过、这一版能用的；和已选的互斥的不进下拉。立项后不能改。
    /// </summary>
    public sealed partial class GameUI
    {
        private VisualElement BuildSellingPoints(PlanDraft p, GameState s)
        {
            GameData d = s.Data;
            VisualElement panel = Panel("看点");
            if (d.SellingPoints.Count == 0)
            {
                panel.Add(Label("没有看点数据。", "dim"));
                return panel;
            }

            // 内核：第 1 个是主内核，第 2 个的「内核与题材」加成打折。
            List<SellingPointDef> themes = d.SellingPoints.Where(x => x.Kind == SellingPointKinds.Theme && SellingPointSystem.Available(s, x)).ToList();
            int themeSlots = SellingPointSystem.ThemeSlots(s);
            p.Themes.RemoveAll(id => themes.All(t => t.Id != id));
            for (int slot = 0; slot < themeSlots; slot++)
            {
                int at = slot;
                string current = at < p.Themes.Count ? p.Themes[at] : "";
                var choices = themes.Where(t => t.Id == current || !p.Themes.Contains(t.Id)).ToList();
                var names = new List<string> { "（无）" };
                names.AddRange(choices.Select(t => $"{t.Name}（{t.Direction}）{ThemeHint(s, p, t)}"));
                int index = current.Length == 0 ? 0 : choices.FindIndex(t => t.Id == current) + 1;
                DropdownField field = Dropdown(at == 0 ? "主内核" : "副内核", names, index, k =>
                {
                    if (at < p.Themes.Count) p.Themes.RemoveAt(at);
                    if (k > 0) p.Themes.Insert(System.Math.Min(at, p.Themes.Count), choices[k - 1].Id);
                    p.Forecast = null;
                    Refresh();
                });
                field.name = at == 0 ? "main-theme" : "sub-theme";
                field.SetEnabled(at <= p.Themes.Count);
                panel.Add(field);
            }

            int lockedThemes = d.SellingPoints.Count(x => x.Kind == SellingPointKinds.Theme) - themes.Count;
            panel.Add(Label("内核 = 作品想说什么。和题材对味、两个内核相辅会加企划分；两个内核相冲会扣。第 2 个内核和题材的加成打六折（什么都想表达）。" +
                (lockedThemes > 0 ? $" 还有 {lockedThemes} 个内核没研究。" : ""), "dim", "small", "wrap-text"));

            // 技法：栏位按预算档。
            int slots = SellingPointSystem.TechniqueSlots(s, p.Budget);
            List<SellingPointDef> picked = p.Techniques.Select(id => d.GetSellingPoint(id)).Where(x => x != null).Select(x => x!).ToList();
            panel.Add(Label($"技法 {picked.Count}/{slots} 栏（预算档越高栏越多）", "panel-title"));
            if (picked.Count > slots) panel.Add(Label($"这个预算档只有 {slots} 栏，多出来的开工时会被拒绝。", "warn"));
            foreach (SellingPointDef t in picked)
            {
                SellingPointDef target = t;
                VisualElement row = Row();
                row.Add(Cell($"{TalentSystem.DimensionName(t.Dimension)}·{t.Name}", 150, "left"));
                row.Add(Label(SellingPointText.Describe(s, t, p.Elements), "small", "wrap-text"));
                row.Add(Button("去掉", () => { p.Techniques.Remove(target.Id); p.Forecast = null; Refresh(); }));
                panel.Add(row);
            }

            if (picked.Count < slots)
            {
                // 下拉：研究过、这一版能用、没选过、和已选的不互斥；按维度、形态排。
                var options = d.SellingPoints
                    .Where(x => x.Kind == SellingPointKinds.Technique && SellingPointSystem.Selectable(x) && SellingPointSystem.Available(s, x)
                        && !p.Techniques.Contains(x.Id) && SellingPointSystem.Clash(x, picked) == null)
                    .OrderBy(x => Dimensions.All.ToList().IndexOf(x.Dimension)).ThenBy(x => TechniqueForms.All.ToList().IndexOf(x.Form))
                    .ToList();
                var names = new List<string> { "+ 加一个技法" };
                names.AddRange(options.Select(x => $"{TalentSystem.DimensionName(x.Dimension)}·{x.Name}　{SellingPointText.Describe(s, x, p.Elements)}"));
                DropdownField add = Dropdown("", names, 0, k =>
                {
                    if (k <= 0) return;
                    p.Techniques.Add(options[k - 1].Id);
                    p.Forecast = null;
                    Refresh();
                });
                add.name = "add-technique";
                panel.Add(add);
            }

            int lockedTechniques = d.SellingPoints.Count(x => x.Kind == SellingPointKinds.Technique && SellingPointSystem.Selectable(x) && !SellingPointSystem.Available(s, x));
            long cost = SellingPointSystem.UseCost(s, p.Techniques);
            int pairing = PairingPreview(s, p);
            panel.Add(Label($"使用价合计 {cost:N0} 万（立项时付）· 搭配加成 {ScoreText.Pct(pairing)}（题材搭配 + 内核与题材 + 内核搭配）", pairing > 0 ? "good" : pairing < 0 ? "warn" : "dim"));
            panel.Add(Label("定分 = 直接加质量点，弱队划算；修正 = 按百分比放大，强队划算；换分 / 豪华要多干活，排期有余才划算；省工省时间，分跟着少。" +
                "主题材适合这个技法时强度高一档。工作量的加减不进基准。" +
                "机制技法会在系列构成里多出专属话（或把第 3 话 / 最终话固定成专属话），播出时按前后铺垫判成败。" +
                (lockedTechniques > 0 ? $" 还有 {lockedTechniques} 个技法没研究。" : ""),
                "dim", "small", "wrap-text"));
            return panel;
        }

        /// <summary>内核下拉里的提示：和现在的主题材对味就标出来。</summary>
        private static string ThemeHint(GameState s, PlanDraft p, SellingPointDef theme) =>
            p.Elements.Count > 0 && s.Data.PairingTier(PairingKinds.ThemeGenre, theme.Id, p.Elements[0]) > 0 ? " · 和主题材对味" : "";

        /// <summary>搭配加成预估（按草稿的题材和内核，套一部空作品算）。</summary>
        private static int PairingPreview(GameState s, PlanDraft p)
        {
            var work = new AnimeWork();
            work.ElementIds.AddRange(p.Elements);
            work.ThemeIds.AddRange(p.Themes);
            return SellingPointSystem.PairingBonus(s, work);
        }
    }
}
