using System.Collections.Generic;
using System.Linq;
using AnimeStudio.Core.Data;
using AnimeStudio.Core.Model;
using AnimeStudio.Core.Sim;
using UnityEngine.UIElements;
using static AnimeStudio.Unity.UiKit;

namespace AnimeStudio.Unity
{
    /// <summary>声优：选角色 → 看名册 → 出价谈判（同意概率逐项列出）→ 接受还价。</summary>
    public sealed partial class GameUI
    {
        private int _voiceWorkId;
        private int _voiceCharacterId;
        private string _voiceActorId = string.Empty;
        private int _offerFee;

        /// <summary>出价上限：要价的 300%（玩家硬挖人）；报价曲线 200% 以后基本不再涨。</summary>
        private const int MaxOfferPermille = 3000;

        private VisualElement BuildVoice()
        {
            GameState s = _session.State;
            VisualElement page = Col();
            page.Add(Label("声优", "h1"));
            AnimeWork? work = PickWork(ref _voiceWorkId);
            if (work == null)
            {
                page.Add(Label("先立项，再给角色找声优。", "dim"));
                return page;
            }

            if (s.Works.Count > 1)
            {
                page.Add(WorkPicker(work.Id, id => { _voiceWorkId = id; _voiceCharacterId = 0; }));
            }

            bool aired = CardSystem.HasAired(work);
            VisualElement cast = Panel($"《{work.Title}》演员表" + (aired ? "（已开播，不能再签）" : ""));
            foreach (CastMember m in work.Cast)
            {
                Character c = s.GetCharacter(m.CharacterId)!;
                VisualElement row = Row();
                if (m.CharacterId == _voiceCharacterId) row.AddToClassList("selected");
                row.Add(Cell(c.Name, 100, "left"));
                row.Add(Cell(CastRoles.Name(m.Role), 80));
                row.Add(Cell($"{GenderNames[(int)c.Design.Gender]} · {TagName(s.Data, c.Design.PersonalityId)}", 100));
                row.Add(Cell(Stars(StarRatings.Character(s.Data.Balance, c)), 90));
                string va = m.VoiceActorId == null ? "未签" : $"{s.GetVoiceActor(m.VoiceActorId)?.Name}（{m.ContractFee}万/话）";
                row.Add(Cell(va, 220, "left", m.VoiceActorId == null ? "dim" : "good"));
                if (c.LastVoiceActorId != null && c.LastVoiceActorId != m.VoiceActorId)
                {
                    row.Add(Label($"前作：{s.GetVoiceActor(c.LastVoiceActorId)?.Name}（换人粉丝会不满）", "warn", "small"));
                }

                if (!aired && m.VoiceActorId == null)
                {
                    int cid = m.CharacterId;
                    row.Add(Button("选角", () => { _voiceCharacterId = cid; Refresh(); }));
                }

                cast.Add(row);
            }

            page.Add(cast);
            if (_voiceCharacterId != 0 && !aired)
            {
                page.Add(BuildNegotiation(s, work));
            }

            page.Add(BuildRoster(s, work));
            return page;
        }

        private VisualElement BuildRoster(GameState s, AnimeWork work)
        {
            int season = VoiceSystem.SeasonOf(s, work);
            VisualElement panel = Panel("声优名册（本作播出季的档期）");
            VisualElement hdr = Row();
            foreach ((string n, int w) in new[] { ("姓名", 110), ("事务所", 120), ("年龄", 46), ("演技", 70), ("星级", 90), ("名气", 54), ("要价/话", 70), ("档期", 60), ("合作", 46), ("擅长", 180) })
            {
                hdr.Add(Cell(n, w, "hdr"));
            }

            panel.Add(hdr);
            foreach (VoiceActorView v in VoiceSystem.Roster(s, season))
            {
                VisualElement row = Row();
                if (v.Id == _voiceActorId) row.AddToClassList("selected");
                bool revealed = v.ActingMin == v.ActingMax;
                bool full = v.Booked >= v.Slots;
                row.Add(Cell(v.Name, 110, "left", "clickable"));
                row.Add(Cell(v.Agency, 120, "left", "dim"));
                row.Add(Cell(v.Age.ToString(), 46));
                row.Add(Cell(revealed ? v.ActingMin.ToString() : $"{v.ActingMin}～{v.ActingMax}", 70));
                row.Add(Cell(revealed ? Stars(v.Stars) : "？", 90));
                row.Add(Cell(v.Fame.ToString(), 54));
                row.Add(Cell(v.Ask + "万", 70));
                row.Add(Cell($"{v.Booked}/{v.Slots}", 60, full ? "bad" : v.Booked == 0 ? "good" : ""));
                row.Add(Cell(v.Relation.ToString(), 46));
                row.Add(Cell($"{GenderNames[(int)v.Gender]} · " + string.Join("、", v.Personalities.Select(a => TagName(s.Data, a))), 180, "left", "small"));
                if (v.CooldownUntilWeek > s.WeekIndex)
                {
                    row.Add(Label($"冷却到 W{v.CooldownUntilWeek}", "warn", "small"));
                }

                string id = v.Id;
                row.RegisterCallback<ClickEvent>(_ => { _voiceActorId = id; _offerFee = 0; Refresh(); });
                panel.Add(row);
            }

            panel.Add(Label("演技显示范围的是没合作过的新人：合作过、名气够大或有音响部才看得清。点一行选中。", "dim", "small"));
            return panel;
        }

        private VisualElement BuildNegotiation(GameState s, AnimeWork work)
        {
            Character c = s.GetCharacter(_voiceCharacterId)!;
            VisualElement panel = Panel($"给 {c.Name} 谈声优");
            var def = s.GetVoiceActor(_voiceActorId);
            if (def == null)
            {
                panel.Add(Label("在下面的名册里点一位声优。", "dim"));
                return panel;
            }

            // 出价直接按「万/话」选（片酬是整数万）：70%～300% 要价之间的每一个整数万都能选，
            // 显示的百分比 = 实际出价 ÷ 要价，和同意概率的计算完全一致（v0.17 按百分比取整会把 120% 抹回 100%）。
            int ask = VoiceSystem.Ask(s, def);
            VoiceBalanceDef vb = s.Data.Balance.Voice;
            int minOffer = System.Math.Max(1, (ask * 700 + 999) / 1000);
            int maxOffer = System.Math.Max(minOffer + 1, ask * MaxOfferPermille / 1000);
            if (_offerFee < minOffer || _offerFee > maxOffer) _offerFee = ask;
            panel.Add(Label($"{def.Name} · 要价 {ask} 万/话", "panel-title"));
            // v0.38：性别不符也能签（只提示）；擅长性格含角色性格时人气和演技有加成。
            if (def.Gender != c.Design.Gender && !CpSystem.IsWildcard(c.Design.Gender))
                panel.Add(Label($"{def.Name}是{GenderNames[(int)def.Gender]}声优，{c.Name}是{GenderNames[(int)c.Design.Gender]}性角色：能签，反串看演技。", "warn", "small"));
            panel.Add(Label(def.Personalities.Contains(c.Design.PersonalityId) ? $"擅长{TagName(s.Data, c.Design.PersonalityId)}：人气和演技有加成。" : "不擅长这个性格。", "dim", "small"));
            VisualElement live = Col();
            void UpdateLive()
            {
                live.Clear();
                int offer = _offerFee;
                live.Add(Label($"出价 {offer} 万/话（要价的 {offer * 100 / ask}%）· 一季 12 话约 {offer * 12} 万"));
                string? invalid = VoiceSystem.Validate(s, work.Id, c.Id, def.Id, offer);
                if (invalid != null)
                {
                    live.Add(Label(invalid, "bad"));
                    return;
                }

                (int chance, List<ChanceFactor> factors) = VoiceSystem.Chance(s, work.Id, c.Id, def.Id, offer);
                live.Add(Label($"同意概率 {chance / 10}%", chance >= 700 ? "good" : chance >= 400 ? "warn" : "bad"));
                foreach (ChanceFactor f in factors)
                {
                    live.Add(Label($"  {f.Label}  {(f.Value >= 0 ? "+" : "")}{f.Value / 10}%", f.Value >= 0 ? "dim" : "warn"));
                }

                string Bonus(int ratio) => $"{(Capacity.Interpolate(vb.PriceCurve, ratio) - 500) / 10:+0;-0}%";
                live.Add(Label($"加钱有用但越加越不划算：报价 130% {Bonus(1300)}，200% {Bonus(2000)}，300% {Bonus(3000)}。" +
                    $"谈不成这位声优 {vb.CooldownWeeks} 周内不再接你的电话；出价低于要价 {vb.LowballPermille / 10}% 会伤关系。", "dim", "small", "wrap-text"));
            }

            panel.Add(Slider("出价（万/话）", minOffer, maxOffer, _offerFee, v => { _offerFee = v; UpdateLive(); }));
            UpdateLive();
            panel.Add(live);
            panel.Add(Button("开谈", () =>
            {
                _session.Apply(new NegotiateVoiceCommand { WorkId = work.Id, CharacterId = c.Id, VoiceActorId = def.Id, OfferFee = _offerFee });
                if (work.Cast.Exists(m => m.CharacterId == c.Id && m.VoiceActorId != null))
                {
                    _voiceCharacterId = 0;
                }

                Refresh();
            }, "primary"));

            VoiceActorState? st = VoiceSystem.GetState(s, def.Id, create: false);
            if (st != null && st.CounterFee > 0 && st.CounterWeek == s.WeekIndex && st.CounterWorkId == work.Id && st.CounterCharacterId == c.Id)
            {
                panel.Add(Button($"接受还价 {st.CounterFee}万/话", () =>
                {
                    _session.Apply(new AcceptVoiceCounterCommand { VoiceActorId = def.Id });
                    _voiceCharacterId = 0;
                    Refresh();
                }, "primary"));
            }

            return panel;
        }
    }
}
