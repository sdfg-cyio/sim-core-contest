using System.Collections.Generic;
using System.Linq;
using AnimeStudio.Core.Content;
using AnimeStudio.Core.Model;
using AnimeStudio.Core.Sim;
using UnityEngine.UIElements;
using static AnimeStudio.Unity.UiKit;

namespace AnimeStudio.Unity
{
    /// <summary>作品库（v0.21）：往日作品按 IP 归组 + 版权市场。续作 / 改编从这里跳到企划页。</summary>
    public sealed partial class GameUI
    {
        /// <summary>改编立项：企划页预选这部原作（截图脚本也用）。</summary>
        public void StartAdaptation(RightsOffer offer)
        {
            _plan = PlanDraft.Adapt(offer);
            _plan.Preweeks = NewGame.SuggestedPreweeks(_session.StartType);
            Go(Page.Plan);
        }

        /// <summary>收起的 IP（默认全部展开）。</summary>
        private readonly HashSet<int> _libraryCollapsed = new HashSet<int>();

        private static Label SubTitle(string text)
        {
            Label l = Label(text, "dim");
            l.style.marginLeft = 24;
            l.style.marginTop = 6;
            return l;
        }

        /// <summary>
        /// IP 的角色表（v0.22.2）：按人气排序。人气 = 当前关注（播出时涨、每周衰减）+ 长期喜爱（只涨不掉），
        /// 星级按人气门槛；出场履历列出每部作品的戏份和声优。
        /// </summary>
        private VisualElement BuildIpCharacters(GameState s, IpRecord ip)
        {
            VisualElement box = Col();
            List<Character> chars = IpSystem.CharactersByPopularity(s, ip.Id);
            box.Add(SubTitle($"角色（{chars.Count} 名）· 人气 = 当前关注 + 长期喜爱；没有新作时关注会慢慢掉，喜爱不会"));
            if (chars.Count == 0)
            {
                return box;
            }

            VisualElement hdr = Row();
            hdr.style.marginLeft = 24;
            foreach ((string n, int w) in new[] { ("", 16), ("角色", 150), ("人设", 260), ("星级", 90), ("人气", 70), ("关注 / 喜爱", 110), ("主角色回", 80), ("出场", 300) })
            {
                hdr.Add(Cell(n, w, "hdr"));
            }

            box.Add(hdr);
            foreach (Character c in chars)
            {
                VisualElement row = Row();
                row.style.marginLeft = 24;
                row.Add(GenderSwatch(c.Design.Gender));
                row.Add(Cell(c.Name + (c.FromSource ? "（原作）" : ""), 150, "left"));
                row.Add(Cell(DesignText(s.Data, c.Design), 260, "left", "small"));
                row.Add(Cell(Stars(StarRatings.Character(s.Data.Balance, c)), 90));
                row.Add(Cell(c.Popularity.ToString(), 70));
                row.Add(Cell($"{c.Attention} / {c.Affection}", 110, "dim"));
                row.Add(Cell($"{c.FeaturedEpisodes} 话", 80, "dim"));
                string history = string.Join("；", IpSystem.AppearancesOf(s, c).Select(a =>
                    $"第 {a.Work.SeasonNo} 部 {CastRoles.Name(a.Role)}" + (a.VoiceActorId == null ? "" : $"（{s.GetVoiceActor(a.VoiceActorId)?.Name}）")));
                row.Add(Cell(history.Length == 0 ? "还没出场" : history, 300, "left", "small"));
                box.Add(row);
            }

            return box;
        }

        private VisualElement BuildLibrary()
        {
            GameState s = _session.State;
            VisualElement page = Col();
            page.Add(Label("作品库", "h1"));

            VisualElement ips = Panel($"IP（{s.Ips.Count}）");
            if (s.Ips.Count == 0)
            {
                ips.Add(Label("还没有作品。立项第一部作品时会同时建立它的 IP。", "dim"));
            }

            foreach (IpRecord ip in s.Ips.OrderByDescending(i => i.TotalFans).ThenBy(i => i.Id))
            {
                IpRecord target = ip;
                VisualElement head = Row();
                head.Add(Label(IpSystem.RatingName(s.Data.Balance, ip.TotalFans), "grade"));
                VisualElement info = Col();
                info.Add(Label($"《{ip.Name}》 · {SourceName(ip.Source)} · {string.Join(" × ", ip.ElementIds.Select(id => s.Data.GetElement(id)?.Name ?? id))}", "panel-title"));
                info.Add(Label($"动画粉丝 {ScoreText.Viewers(ip.Fans)}" + (ip.IsExternal ? $" · 原作读者 {ScoreText.Viewers(ip.Readers)}" : "") +
                    $" · 角色 {IpSystem.CharactersOf(s, ip.Id).Count} 名" + (IpSystem.IsActive(s, ip.Id) ? " · 制作 / 播出中" : " · 没有新作，粉丝在慢慢流失"), "dim"));
                head.Add(info);
                head.Add(Spacer());
                int fee = ip.IsExternal && !ip.RightsHeld ? IpSystem.RightsPrice(s.Data.Balance, ip.Source, ip.TotalFans) : 0;
                bool open = !_libraryCollapsed.Contains(ip.Id);
                head.Add(Button(open ? "收起" : "展开", () =>
                {
                    if (!_libraryCollapsed.Remove(target.Id)) _libraryCollapsed.Add(target.Id);
                    Refresh();
                }));
                if (ip.ClientOwned)
                {
                    head.Add(Label("  版权在委托方（承包作品）", "dim")); // v0.26：续作要等对方再来委托
                }
                else
                {
                    head.Add(Button(fee > 0 ? $"做续作（版权 {fee} 万）" : "做续作", () => { _plan = PlanDraft.Sequel(s, target); _plan.Preweeks = NewGame.SuggestedPreweeks(_session.StartType); Go(Page.Plan); }));
                }
                ips.Add(head);
                if (!open)
                {
                    continue;
                }

                List<AnimeWork> works = IpSystem.WorksOf(s, ip.Id);
                int finished = works.Count(w => w.Evaluated);
                ips.Add(SubTitle($"作品（{works.Count} 部，已完结 {finished} 部）"));
                foreach (AnimeWork w in works)
                {
                    VisualElement row = Row();
                    row.style.marginLeft = 40;
                    row.Add(Cell($"第 {w.SeasonNo} 部《{w.Title}》", 284, "left"));
                    row.Add(Cell(w.AirStartWeekIndex > 0 ? GameClock.GetDate(w.AirStartWeekIndex, s.StartYear).ToString() : "未定档", 150));
                    if (w.Evaluated)
                    {
                        row.Add(Cell($"{EventText.Grade(w.Evaluation)}（{w.Evaluation}）", 90));
                        row.Add(Cell($"首话 {ScoreText.Viewers(w.PremiereViewers)} · 最高 {ScoreText.Viewers(w.PeakViewers)}", 260));
                        row.Add(Cell($"核心粉丝 {ScoreText.Viewers(w.CoreFans)}", 160));
                    }
                    else
                    {
                        row.Add(Cell("制作 / 播出中", 90));
                        row.Add(Cell(w.Hype > 0 ? $"现在 {ScoreText.Viewers(w.Viewers)}" : "", 260));
                        row.Add(Cell("", 160));
                    }

                    long profit = EconomySystem.ProjectedProfit(w);
                    row.Add(Cell($"利润 {profit}万", 120, profit >= 0 ? "good" : "bad"));
                    ips.Add(row);
                    string audience = ScoreText.Audience(s, w); // v0.22：完结后揭晓「观众眼中」
                    if (w.Evaluated && audience.Length > 0)
                    {
                        Label seen = Label(audience, "dim", "small", "wrap-text");
                        seen.style.marginLeft = 48;
                        ips.Add(seen);
                    }
                }

                ips.Add(BuildIpCharacters(s, ip));
                ips.Add(BuildIpCp(s, ip));
            }

            page.Add(ips);

            VisualElement market = Panel("版权市场（每季刷新；热门原作很快会被别家买走）");
            if (s.RightsOffers.Count == 0)
            {
                market.Add(Label("这一季没有可买的原作了，下一季再来看看。", "dim"));
            }

            foreach (RightsOffer o in s.RightsOffers)
            {
                RightsOffer target = o;
                VisualElement row = Row();
                row.Add(Label(IpSystem.RatingName(s.Data.Balance, o.Readers), "grade"));
                VisualElement info = Col();
                info.Add(Label($"《{o.Name}》 · {SourceName(o.Source)} · {string.Join(" × ", o.ElementIds.Select(id => s.Data.GetElement(id)?.Name ?? id))}", "panel-title"));
                info.Add(Label($"原作读者 {ScoreText.Viewers(o.Readers)} · 版权 {o.Price} 万（一部）· 还剩 {System.Math.Max(0, o.ExpiresWeek - s.WeekIndex)} 周", "dim"));
                info.Add(Label($"原作是{DemographicSystem.RelationName(o.Relation)}向。原作角色：" + string.Join("、", o.Characters.Select(c => $"{c.Name}（{CastRoles.Name(c.Role)} · {DesignText(s.Data, c.Design)}）")), "dim", "small", "wrap-text"));
                row.Add(info);
                row.Add(Spacer());
                Button adapt = Button("改编立项", () => { _plan = PlanDraft.Adapt(target); _plan.Preweeks = NewGame.SuggestedPreweeks(_session.StartType); Go(Page.Plan); });
                adapt.SetEnabled(s.Funds >= o.Price);
                row.Add(adapt);
                market.Add(row);
            }

            market.Add(Label("版权按一部作品买：改编作品做续作要按当时的价格重新买。把原作捧红了，续作版权也会变贵。", "dim", "small", "wrap-text"));
            page.Add(market);
            return page;
        }
    }
}
