using System.Collections.Generic;
using System.Linq;
using AnimeStudio.Core.Common;
using AnimeStudio.Core.Data;
using AnimeStudio.Core.Model;
using AnimeStudio.Core.Sim;
using UnityEngine.UIElements;
using static AnimeStudio.Unity.UiKit;

namespace AnimeStudio.Unity
{
    /// <summary>
    /// v0.38 人物：捏人卡（性别、种族、性格、设定萌点、外貌槽、叙事定位、一键随机、命中的适配）、关系类型声明、CP 占比与官方 CP。
    /// 外貌槽暂时直接选外貌萌点（美术部件还没出，见 CharacterDesign.LookIds）。
    /// </summary>
    public sealed partial class GameUI
    {
        private static readonly string[] GenderNames = { "女", "男", "无", "不明" };
        private static readonly string[] GenderColors = { "#e25b8f", "#4a90e2", "#9b9b9b", "#777777" };
        private static readonly string[] SlotNames = { "发型", "发色", "眼睛", "配饰" };

        /// <summary>捏人卡的「一键随机」用的界面随机数（不进模拟、不影响存档）。</summary>
        private Rng _designRng = new Rng(20261101UL, 77);

        private static string TagName(GameData d, string id) =>
            CastRoles.Parse(id) is CastRole role ? CastRoles.Name(role) : d.GetCharacterTag(id)?.Name ?? d.GetElement(id)?.Name ?? id;

        /// <summary>性别色块（取代 v0.18 的定位色块）。</summary>
        private static VisualElement GenderSwatch(Gender g)
        {
            VisualElement swatch = El("swatch");
            swatch.style.backgroundColor = UnityEngine.ColorUtility.TryParseHtmlString(GenderColors[(int)g], out UnityEngine.Color c) ? c : UnityEngine.Color.gray;
            return swatch;
        }

        /// <summary>一行人设：「女 · 人类 · 天然呆 · 前辈 · 黑长直」。</summary>
        private static string DesignText(GameData d, CharacterDesign design)
        {
            var parts = new List<string> { GenderNames[(int)design.Gender], TagName(d, design.RaceId), TagName(d, design.PersonalityId) };
            parts.AddRange(design.TraitIds.Select(t => TagName(d, t)));
            parts.AddRange(design.LookIds.Select(t => TagName(d, t)));
            return string.Join(" · ", parts);
        }

        /// <summary>命中的适配：「傲娇 × 双马尾 经典」；反差没算的标「不算」。</summary>
        private static string HitsText(GameData d, List<FitHit> hits)
        {
            if (hits.Count == 0) return "没命中适配（不加不扣，适配度 1000‰）";
            int fit = CharacterFitSystem.FitOf(d, hits);
            return $"适配度 {fit}‰：" + string.Join("、", hits.Select(h =>
                $"{TagName(d, h.A)} × {TagName(d, h.B)}" + (h.Tier == FitTiers.Contrast ? " 反差" : h.Tier == FitTiers.Classic ? " 经典" : " 题材") + (h.Counted ? "" : "（不算）")));
        }

        /// <summary>标签当前是否流行、偏好人群（只列流行的）。</summary>
        private static string MarketText(GameData d, CharacterDesign design, int year)
        {
            var hot = new List<string>();
            foreach (string id in CharacterFitSystem.TagsOf(design))
            {
                CharacterTagDef? t = d.GetCharacterTag(id);
                if (t == null || !CharacterFitSystem.InTrend(t, year) || (t.Years.Count == 0 && !t.Evergreen)) continue;
                string who = string.Join("/", t.Audience.Select(a => d.Balance.Audience.Groups.Find(g => g.Id == a)?.Name ?? a));
                hot.Add(t.Evergreen ? $"{t.Name}（常青·{who}）" : $"{t.Name}（{year} 流行·{who}）");
            }

            return hot.Count == 0 ? "标签都不在流行期" : "流行：" + string.Join("、", hot);
        }

        /// <summary>下拉：某一类标签（可带「（无）」）。</summary>
        private static DropdownField TagDropdown(List<CharacterTagDef> options, string current, bool allowNone, int width, System.Action<string> set)
        {
            var names = new List<string>();
            if (allowNone) names.Add("（无）");
            names.AddRange(options.Select(t => t.Name));
            int index = options.FindIndex(t => t.Id == current);
            DropdownField field = Dropdown("", names, allowNone ? index + 1 : System.Math.Max(0, index), k =>
                set(allowNone && k == 0 ? string.Empty : options[allowNone ? k - 1 : k].Id));
            return Fixed(field, width);
        }

        /// <summary>固定宽度、不被行挤窄（下拉框的箭头和内边距约占 40px）。</summary>
        private static DropdownField Fixed(DropdownField field, int width)
        {
            field.style.width = width;
            field.style.minWidth = width;
            field.style.flexShrink = 0;
            return field;
        }

        /// <summary>
        /// 捏人卡：editable = 新角色（能改人设）；否则人设锁定只显示（播出过 / 原作角色），定位仍可改。
        /// lockRole = 定位也不能改（原作模板第一部的主角 / 搭档）。onRemove 为 null 时不显示删除按钮。
        /// </summary>
        private VisualElement CharacterCard(GameState s, PlanDraft p, CastSpec member, bool editable, bool lockRole, System.Action? onRemove, string? note = null)
        {
            GameData d = s.Data;
            CharacterDesign design = member.Design;
            VisualElement card = Col("character-card");
            VisualElement top = Row();
            top.Add(GenderSwatch(design.Gender));
            if (editable)
            {
                TextField name = Text("", member.Name, v => member.Name = v);
                name.style.width = 130;
                name.style.flexShrink = 0;
                top.Add(name);
                top.Add(Fixed(Dropdown("", GenderNames.ToList(), (int)design.Gender, k => { design.Gender = (Gender)k; Refresh(); }), 110));
                top.Add(TagDropdown(d.CharacterTagsOf(CharacterTagKinds.Race), design.RaceId, false, 125, v => { design.RaceId = v; Refresh(); }));
                top.Add(TagDropdown(d.CharacterTagsOf(CharacterTagKinds.Personality), design.PersonalityId, false, 150, v => { design.PersonalityId = v; Refresh(); }));
            }
            else
            {
                top.Add(Cell((note ?? "") + member.Name, 200, "left"));
                top.Add(Cell(DesignText(d, design), 380, "left", "small"));
            }

            if (lockRole)
            {
                top.Add(Cell(CastRoles.Name(member.Role), 90));
            }
            else
            {
                top.Add(Fixed(Dropdown("", CastRoles.All.Select(CastRoles.Name).ToList(), System.Array.IndexOf(CastRoles.All, member.Role),
                    k => { member.Role = CastRoles.All[k]; Refresh(); }), 135));
            }

            if (editable)
            {
                top.Add(Button("随机", () =>
                {
                    int year = GameClock.GetDate(s.WeekIndex, s.StartYear).Year;
                    member.Design = CharacterGenerator.RandomDesign(d, _designRng, p.Elements, year, design.Gender);
                    Refresh();
                }));
            }

            if (onRemove != null) top.Add(Button(editable ? "删除" : "不出场", onRemove));
            card.Add(top);

            if (editable)
            {
                VisualElement parts = Row("wrap");
                List<CharacterTagDef> traits = d.CharacterTagsOf(CharacterTagKinds.Trait);
                for (int i = 0; i < 2; i++)
                {
                    int at = i;
                    string current = at < design.TraitIds.Count ? design.TraitIds[at] : string.Empty;
                    var options = traits.Where(t => t.Id == current || !design.TraitIds.Contains(t.Id)).ToList();
                    parts.Add(Label($"萌点{at + 1}", "dim", "small"));
                    parts.Add(TagDropdown(options, current, true, 165, v =>
                    {
                        if (at < design.TraitIds.Count) design.TraitIds.RemoveAt(at);
                        if (v.Length > 0) design.TraitIds.Insert(System.Math.Min(at, design.TraitIds.Count), v);
                        Refresh();
                    }));
                }

                for (int i = 0; i < LookSlots.All.Count; i++)
                {
                    string slot = LookSlots.All[i];
                    var options = d.CharacterTags.Where(t => t.Kind == CharacterTagKinds.Look && t.Slot == slot).ToList();
                    string current = design.LookIds.FirstOrDefault(id => options.Any(o => o.Id == id)) ?? string.Empty;
                    parts.Add(Label(SlotNames[i], "dim", "small"));
                    parts.Add(TagDropdown(options, current, true, 140, v =>
                    {
                        design.LookIds.RemoveAll(id => options.Any(o => o.Id == id));
                        if (v.Length > 0) design.LookIds.Add(v);
                        Refresh();
                    }));
                }

                card.Add(parts);
                string suggest = string.Join("、", design.TraitIds.Select(id => d.GetCharacterTag(id)?.SuggestRace ?? "").Where(r => r.Length > 0 && r != design.RaceId).Select(r => TagName(d, r)));
                if (suggest.Length > 0) card.Add(Label($"萌点推荐种族部件：{suggest}（不强制）", "dim", "small"));
            }

            int airYear = GameClock.GetDate(s.WeekIndex + p.Preweeks + 1, s.StartYear).Year;
            card.Add(Label(HitsText(d, CharacterFitSystem.PreviewHits(d, design, member.Role, p.Elements)), "small", "wrap-text"));
            card.Add(Label(MarketText(d, design, airYear), "dim", "small", "wrap-text"));
            return card;
        }

        /// <summary>关系类型声明（立项后不能改；开播观众按声明算，完结做名实检查）。</summary>
        private VisualElement RelationPicker(PlanDraft p)
        {
            List<string> options = RelationIds.All.ToList();
            DropdownField field = Dropdown("关系类型", options.Select(DemographicSystem.RelationName).ToList(),
                System.Math.Max(0, options.IndexOf(p.Relation)), k => { p.Relation = options[k]; Refresh(); });
            field.name = "relation";
            return field;
        }

        /// <summary>
        /// 作品库 IP 下的 CP 面板：每个角色占比最高的两对（「62% 的人认为 A × B 是 CP」）、CP 之争、官方 CP；
        /// 有完结作品、还没定官方 CP 时，可以从热度最高的几对里定一对（定了不能撤）。
        /// </summary>
        private VisualElement BuildIpCp(GameState s, IpRecord ip)
        {
            VisualElement box = Col();
            List<Character> chars = IpSystem.CharactersByPopularity(s, ip.Id);
            var lines = new List<string>();
            foreach (Character c in chars)
            {
                var shares = CpSystem.SharesOf(s, c.Id).Take(2).ToList();
                if (shares.Count == 0) continue;
                string text = string.Join("；", shares.Select(x => $"{x.Share / 10}% 的人认为 {c.Name} × {s.GetCharacter(x.Other)?.Name} 是 CP"));
                if (CpSystem.InDispute(s, c)) text += "（CP 之争）";
                lines.Add(text);
            }

            if (lines.Count == 0) return box;
            box.Add(SubTitle("CP（热度跨作品累积；占比以前一个角色为准）"));
            foreach (string line in lines) box.Add(Label(line, "small"));

            if (ip.OfficialCpA != 0)
            {
                box.Add(Label($"官方 CP：{s.GetCharacter(ip.OfficialCpA)?.Name} × {s.GetCharacter(ip.OfficialCpB)?.Name}（续作、周边、版权合作都认它）", "good"));
                return box;
            }

            var pairs = s.Relationships.Where(r => r.Heat > 0 && s.GetCharacter(r.CharacterA)?.IpId == ip.Id && s.GetCharacter(r.CharacterB)?.IpId == ip.Id)
                .OrderByDescending(r => r.Heat).ThenBy(r => r.CharacterA).Take(3).ToList();
            VisualElement row = Row("wrap");
            foreach (Relationship r in pairs)
            {
                Relationship target = r;
                string? error = CpSystem.OfficialCpError(s, r.CharacterA, r.CharacterB);
                Button b = Button($"定为官方 CP：{s.GetCharacter(r.CharacterA)?.Name} × {s.GetCharacter(r.CharacterB)?.Name}", () =>
                {
                    _session.Apply(new SetOfficialCpCommand { CharacterA = target.CharacterA, CharacterB = target.CharacterB });
                    Refresh();
                });
                b.SetEnabled(error == null);
                row.Add(b);
            }

            box.Add(row);
            string? why = pairs.Count > 0 ? CpSystem.OfficialCpError(s, pairs[0].CharacterA, pairs[0].CharacterB) : null;
            box.Add(Label(why ?? "官方 CP 定下不能撤销；正在 CP 之争的话，落败的几对会掉粉。也可以永远不定。", "dim", "small", "wrap-text"));
            return box;
        }
    }
}