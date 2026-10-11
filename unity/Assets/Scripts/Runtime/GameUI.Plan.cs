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
    /// <summary>企划草稿：在界面上编辑，点「开工」时变成一条 CreateWorkCommand。</summary>
    public sealed class PlanDraft
    {
        public string Title = "放学后，霸王龙在天台等我";
        public List<string> Elements = new List<string>(ScenarioSetup.DefaultElements);
        public List<CastSpec> Cast = ScenarioSetup.DefaultCast
            .Select((c, i) => new CastSpec { Name = c.Name, ArchetypeId = c.ArchetypeId, Role = c.Role, Position = DefaultPositions[i % DefaultPositions.Length] }).ToList();

        /// <summary>默认演员表（纪子 / 黑羽学姐 / 小霸 / 阿绫）对应的定位。</summary>
        private static readonly CharacterPosition[] DefaultPositions =
        {
            CharacterPosition.FemaleLead, CharacterPosition.FemaleLead, CharacterPosition.Mascot, CharacterPosition.FemaleSupport,
        };

        public bool ShowForecastDetail;
        public List<string> Episodes = new List<string>(ScenarioSetup.PlayerSeason);
        public int Preweeks = 10;
        public int TeamId = Team.StartingTeamId;
        public ScheduleForecast? Forecast;
        public string? Error;

        /// <summary>企划来源（v0.21）：都为 0 = 原创；SourceIpId = 续作；RightsOfferId = 改编。</summary>
        public int SourceIpId;
        public int RightsOfferId;

        /// <summary>承包（v0.26）：公告板上接下的委托书 Id；0 = 自主出资。</summary>
        public int CommissionId;

        /// <summary>播出时段（v0.22）。空 = 默认（深夜档）。</summary>
        public string SlotId = string.Empty;

        /// <summary>每话预算档（v0.25，和 Episodes 一一对应；空串 = 默认档）。长度不够时按默认档补齐。</summary>
        public List<string> Budgets = new List<string>();

        /// <summary>把 Budgets 补齐 / 截到和话数一样长。</summary>
        public void SyncBudgets()
        {
            while (Budgets.Count < Episodes.Count) Budgets.Add(string.Empty);
            if (Budgets.Count > Episodes.Count) Budgets.RemoveRange(Episodes.Count, Budgets.Count - Episodes.Count);
        }

        public CreateWorkCommand ToCommand(int currentWeek)
        {
            SyncBudgets();
            return Build(currentWeek);
        }

        private CreateWorkCommand Build(int currentWeek) => new CreateWorkCommand
        {
            BudgetTiers = Budgets.All(string.IsNullOrEmpty) ? new string[0] : Budgets.ToArray(),
            SlotId = SlotId,
            Title = Title.Trim(),
            ElementIds = Elements.ToArray(),
            Cast = Cast.ToArray(),
            EpisodeTypeIds = Episodes.ToArray(),
            AirStartWeekIndex = currentWeek + Preweeks + 1,
            TeamId = TeamId,
            SourceIpId = SourceIpId,
            RightsOfferId = RightsOfferId,
            CommissionId = CommissionId,
        };

        /// <summary>续作草稿：沿用 IP 的题材，上一部的演员按原戏份出场（原作角色由命令自动加入）。</summary>
        public static PlanDraft Sequel(GameState s, IpRecord ip)
        {
            List<AnimeWork> works = IpSystem.WorksOf(s, ip.Id);
            AnimeWork? last = works.Count > 0 ? works[works.Count - 1] : null;
            var draft = new PlanDraft
            {
                Title = $"{ip.Name} 第{works.Count + 1}季",
                Elements = new List<string>(ip.ElementIds),
                SourceIpId = ip.Id,
                Cast = new List<CastSpec>(),
                SlotId = last?.SlotId ?? string.Empty,
            };
            if (last != null)
            {
                foreach (CastMember m in last.Cast)
                {
                    Character? c = s.GetCharacter(m.CharacterId);
                    if (c != null && !c.FromSource)
                    {
                        draft.Cast.Add(new CastSpec { CharacterId = c.Id, Name = c.Name, ArchetypeId = c.ArchetypeId, Position = c.Position, Role = m.Role });
                    }
                }
            }

            return draft;
        }

        /// <summary>
        /// 委托草稿（v0.26）：按委托书预填话数、时段、预算档下限、主题材；委托方带原作时按改编锁定。
        /// 开播前周数取能赶上「最晚开播」的最大值（不超过 16 周）。
        /// </summary>
        public static PlanDraft FromCommission(GameState s, Commission c)
        {
            PlanDraft draft = c.Source != null ? Adapt(c.Source) : new PlanDraft();
            draft.RightsOfferId = 0;
            draft.CommissionId = c.Id;
            draft.SlotId = c.SlotId;
            if (c.Source == null)
            {
                draft.Title = c.Title;
                draft.Elements.Remove(c.ElementId);
                draft.Elements.Insert(0, c.ElementId);
                while (draft.Elements.Count > 1 + CreateWorkCommand.MaxSubElements) draft.Elements.RemoveAt(draft.Elements.Count - 1);
            }

            draft.Episodes = new List<string>(c.Episodes == 24 ? ScenarioSetup.LongSeason : ScenarioSetup.PlayerSeason);
            string tier = c.MinTierRank > 1 ? s.Data.Balance.Budget.Tiers.Find(t => t.Rank == c.MinTierRank)?.Id ?? string.Empty : string.Empty;
            draft.Budgets = draft.Episodes.Select(_ => tier).ToList();
            draft.Preweeks = System.Math.Max(1, System.Math.Min(16, c.AirByWeek - s.WeekIndex - 1));
            return draft;
        }

        /// <summary>改编草稿：原作题材、原作角色锁定（命令自动加入），玩家只能加配角。</summary>
        public static PlanDraft Adapt(RightsOffer offer) => new PlanDraft
        {
            Title = offer.Name,
            Elements = new List<string>(offer.ElementIds),
            RightsOfferId = offer.Id,
            Cast = new List<CastSpec>(),
        };
    }

    /// <summary>企划：作品 + 角色 + 系列构成 → 交给团队 + 定档（含试跑预测）。</summary>
    public sealed partial class GameUI
    {
        private PlanDraft? _plan;
        private System.Action? _scheduleHint;

        private static readonly string[] RoleNames = { "主角", "主要角色", "配角" };

        /// <summary>定位显示名与色块颜色（顺序 = CharacterPosition，0 = 未指定）。</summary>
        private static readonly (string Name, string Color)[] Positions =
        {
            ("未指定", "#777777"), ("男主", "#4a90e2"), ("女主", "#e25b8f"), ("男配", "#7fa7d6"),
            ("女配", "#e0a0bd"), ("吉祥物", "#e2b84a"), ("反派", "#9b59b6"),
        };

        private static VisualElement Swatch(CharacterPosition position)
        {
            VisualElement swatch = El("swatch");
            swatch.style.backgroundColor = UnityEngine.ColorUtility.TryParseHtmlString(Positions[(int)position].Color, out UnityEngine.Color c) ? c : UnityEngine.Color.gray;
            return swatch;
        }

        private VisualElement BuildPlan()
        {
            GameState s = _session.State;
            GameData d = s.Data;
            if (_plan == null)
            {
                _plan = new PlanDraft { Preweeks = NewGame.SuggestedPreweeks(_session.StartType) };
                if (s.Works.Count > 0)
                {
                    _plan.Title = $"新企划 {s.Works.Count + 1}";
                }
            }

            PlanDraft p = _plan;
            VisualElement page = Col();
            page.Add(Label("企划", "h1"));
            page.Add(BuildSource(p, s));
            if (_showCommissions) page.Add(BuildCommissionBoard(s));

            Commission? commission = p.CommissionId > 0 ? s.Commissions.FirstOrDefault(c => c.Id == p.CommissionId) : null;
            if (p.CommissionId > 0 && commission == null)
            {
                page.Add(Label("这张委托已经撤了（委员会找了别家），请换一个企划来源。", "bad"));
                p.CommissionId = 0;
            }

            IpRecord? sourceIp = p.SourceIpId > 0 ? s.GetIp(p.SourceIpId) : null;
            RightsOffer? offer = commission?.Source ?? (p.RightsOfferId > 0 ? s.RightsOffers.FirstOrDefault(o => o.Id == p.RightsOfferId) : null);
            if (p.RightsOfferId > 0 && offer == null)
            {
                page.Add(Label("这部原作已经被别家买走了，请换一个企划来源。", "bad"));
                p.RightsOfferId = 0;
            }

            if (commission != null) page.Add(BuildCommissionCheck(p, s, commission));

            if (sourceIp != null || offer != null)
            {
                VisualElement fixedInfo = Panel("作品");
                fixedInfo.Add(Text("作品名", p.Title, v => p.Title = v));
                fixedInfo.Add(Label("题材（沿用 IP，不能改）：" + string.Join(" × ", p.Elements.Select(id => d.GetElement(id)?.Name ?? id))));
                page.Add(fixedInfo);
                page.Add(BuildSourceCast(p, s, sourceIp, offer));
                page.Add(BuildSeries(p, d));
                page.Add(BuildSchedule(p, s));
                return page;
            }

            VisualElement info = Panel("作品");
            info.Add(Text("作品名", p.Title, v => p.Title = v));
            // 主题材 = Elements[0]（必选）；副题材最多 MaxSubElements 个。
            if (p.Elements.Count == 0 && d.Elements.Count > 0) p.Elements.Add(d.Elements[0].Id);
            // 主题材也用勾选：单选，点已选中的不会取消（必须有一个主题材）。
            VisualElement mains = Row("wrap");
            mains.Add(Cell("主题材（选 1 个）", 170, "left", "dim"));
            foreach (ElementDef element in d.Elements)
            {
                string id = element.Id;
                Toggle t = Toggle(ElementWithTrend(s, element), id == p.Elements[0], on =>
                {
                    if (on && id != p.Elements[0])
                    {
                        // 原来作为副题材勾着的，升成主题材后从副题材里去掉
                        p.Elements.Remove(id);
                        p.Elements[0] = id;
                        p.Forecast = null;
                    }

                    Refresh();
                });
                t.name = "main-element-" + id;
                t.SetEnabled(commission == null || id == commission.ElementId); // v0.26：委托指定了主题材
                mains.Add(t);
            }

            info.Add(mains);
            VisualElement subs = Row("wrap");
            subs.Add(Cell($"副题材（最多 {CreateWorkCommand.MaxSubElements} 个）", 170, "left", "dim"));
            int subCount = p.Elements.Count - 1;
            foreach (ElementDef element in d.Elements.Where(e => e.Id != p.Elements[0]))
            {
                string id = element.Id;
                bool on0 = p.Elements.Contains(id);
                Toggle t = Toggle(ElementWithTrend(s, element), on0, on =>
                {
                    p.Elements.Remove(id);
                    if (on) p.Elements.Add(id);
                    p.Forecast = null;
                    Refresh();
                });
                t.SetEnabled(on0 || subCount < CreateWorkCommand.MaxSubElements);
                subs.Add(t);
            }

            info.Add(subs);
            info.Add(Label("主题材决定这部作品「是什么番」，副题材是调味。", "dim", "small"));
            // v0.27：题材风向（热 / 冷影响开播期待与企划分，按开播那一刻算）和同季已经官宣的同题材对手。
            info.Add(Label(SeasonRivalsText(s, p.Elements, s.WeekIndex + p.Preweeks + 1), "dim", "small", "wrap-text"));
            page.Add(info);

            VisualElement cast = Panel("角色");
            List<string> archetypeNames = d.Archetypes.Select(a => a.Name).ToList();
            List<string> positionNames = Positions.Skip(1).Select(x => x.Name).ToList();
            VisualElement castHdr = Row();
            foreach ((string n, int w) in new[] { ("", 16), ("名字", 160), ("定位", 140), ("人设", 130), ("戏份", 150) })
            {
                castHdr.Add(Cell(n, w, "hdr"));
            }

            cast.Add(castHdr);
            for (int i = 0; i < p.Cast.Count; i++)
            {
                CastSpec member = p.Cast[i];
                VisualElement row = Row();
                row.Add(Swatch(member.Position));
                TextField name = Text("", member.Name, v => member.Name = v);
                name.style.width = 160;
                row.Add(name);
                DropdownField position = Dropdown("", positionNames, (int)member.Position - 1, k =>
                {
                    member.Position = (CharacterPosition)(k + 1);
                    if (member.Role != CastRole.Lead) member.Role = CastSpec.DefaultRole(member.Position);
                    Refresh();
                });
                position.style.width = 140;
                row.Add(position);
                int archetype = d.Archetypes.FindIndex(a => a.Id == member.ArchetypeId);
                DropdownField arche = Dropdown("", archetypeNames, archetype, k => member.ArchetypeId = d.Archetypes[k].Id);
                arche.style.width = 130;
                row.Add(arche);
                DropdownField role = Dropdown("", RoleNames.ToList(), (int)member.Role, k => { member.Role = (CastRole)k; Refresh(); });
                role.style.width = 150;
                row.Add(role);
                int at = i;
                row.Add(Button("删除", () => { p.Cast.RemoveAt(at); Refresh(); }));
                cast.Add(row);
            }

            if (p.Cast.Count < 6)
            {
                cast.Add(Button("+ 角色", () =>
                {
                    p.Cast.Add(new CastSpec { Name = $"角色{p.Cast.Count + 1}", ArchetypeId = d.Archetypes[0].Id, Position = CharacterPosition.FemaleSupport, Role = CastRole.Support });
                    Refresh();
                }));
            }

            int leads = p.Cast.Count(m => m.Role == CastRole.Lead);
            if (leads != 1) cast.Add(Label($"需要正好 1 名主角（现在 {leads} 名）。", "warn"));
            cast.Add(Label("定位决定默认戏份：男主 / 女主默认是主要角色，其余是配角；戏份可以手动改。" +
                "主角和主要角色会轮流拿到角色回，配角不会。人设决定观众喜欢什么、哪位声优演得好。", "dim", "small", "wrap-text"));
            page.Add(cast);

            page.Add(BuildSeries(p, d));
            page.Add(BuildSchedule(p, s));
            return page;
        }

        /// <summary>企划来源（v0.21）：原创 / 某个 IP 的续作 / 版权池里的原作改编。</summary>
        private VisualElement BuildSource(PlanDraft p, GameState s)
        {
            VisualElement panel = Panel("企划来源");
            var labels = new List<string> { "原创（新 IP）" };
            var picks = new List<System.Func<PlanDraft>> { () => new PlanDraft { Preweeks = p.Preweeks, Title = $"新企划 {s.Works.Count + 1}" } };
            int current = 0;
            foreach (IpRecord ip in s.Ips)
            {
                if (ip.ClientOwned) continue; // v0.26：承包作品的版权在委托方手里，不能自己立续作
                IpRecord target = ip;
                if (ip.Id == p.SourceIpId) current = labels.Count;
                int fee = ip.IsExternal && !ip.RightsHeld ? IpSystem.RightsPrice(s.Data.Balance, ip.Source, ip.TotalFans) : 0;
                labels.Add($"续作：{ip.Name}（{IpSystem.RatingName(s.Data.Balance, ip.TotalFans)} 级 · 粉丝 {ScoreText.Viewers(ip.TotalFans)}{(fee > 0 ? $" · 版权 {fee} 万" : "")}）");
                picks.Add(() => PlanDraft.Sequel(s, target));
            }

            foreach (RightsOffer o in s.RightsOffers)
            {
                RightsOffer target = o;
                if (o.Id == p.RightsOfferId) current = labels.Count;
                labels.Add($"改编：{o.Name}（{SourceName(o.Source)} · 读者 {ScoreText.Viewers(o.Readers)} · 版权 {o.Price} 万）");
                picks.Add(() => PlanDraft.Adapt(target));
            }

            foreach (Commission c in s.Commissions)
            {
                Commission target = c;
                if (c.Id == p.CommissionId) current = labels.Count;
                labels.Add($"承包：{c.ClientName}《{c.Title}》（制作费 {c.Fee} 万）");
                picks.Add(() => PlanDraft.FromCommission(s, target));
            }

            panel.Add(Dropdown("来源", labels, current, k =>
            {
                PlanDraft next = picks[k]();
                if (next.CommissionId == 0) next.Preweeks = p.Preweeks;
                next.TeamId = p.TeamId;
                if (next.SourceIpId == 0 && next.CommissionId == 0) next.SlotId = p.SlotId;
                _plan = next;
                Refresh();
            }));
            panel.Add(Label("原创便宜但没人认识；续作有前作粉丝回流；改编要付版权费，换来原作读者，但原作党要求也高。原作题材与原作角色锁定。", "dim", "small", "wrap-text"));
            if (s.Data.Balance.Commission.Enabled)
            {
                panel.Add(Button(_showCommissions ? "收起委托公告板" : $"委托公告板（{s.Commissions.Count} 张）", () => { _showCommissions = !_showCommissions; Refresh(); }));
                panel.Add(Label("以上都是自主出资：成本自己扛，收入和版权全归自己，大赚大亏。承包 = 接委员会的委托：拿固定制作费，作品火了也是别人的，赚的是做得省。",
                    "dim", "small", "wrap-text"));
            }

            return panel;
        }

        private bool _showCommissions;

        /// <summary>委托公告板（v0.26）：每张委托书原样列出，名气够就能接。</summary>
        private VisualElement BuildCommissionBoard(GameState s)
        {
            VisualElement board = Panel("委托公告板");
            if (s.Commissions.Count == 0)
            {
                board.Add(Label("这一季没有委托。下一季会有新的。", "dim"));
                return board;
            }

            int reputation = TalentSystem.Reputation(s);
            foreach (Commission c in s.Commissions)
            {
                Commission target = c;
                VisualElement letter = Panel($"{c.ClientName}（{CommissionSystem.ClientOf(s, c)?.Kind}）·《{c.Title}》");
                foreach (string line in CommissionSystem.Letter(s, c))
                {
                    letter.Add(Label(line, line.StartsWith("对赌") ? "warn" : line.StartsWith("加分") ? "good" : "dim", "small", "wrap-text"));
                }

                letter.Add(Label($"挂到 {GameClock.GetDate(c.ExpiresWeek, s.StartYear)} 为止", "dim", "small"));
                bool able = c.MinReputation <= reputation;
                Button accept = Button(able ? "接下这单" : $"名气不够（要「{CommissionSystem.ReputationName(s, c.MinReputation)}」）", () =>
                {
                    PlanDraft next = PlanDraft.FromCommission(s, target);
                    next.TeamId = _plan?.TeamId ?? Team.StartingTeamId;
                    _plan = next;
                    _showCommissions = false;
                    Refresh();
                }, "primary");
                accept.name = $"accept-commission-{c.Id}";
                accept.SetEnabled(able);
                letter.Add(accept);
                board.Add(letter);
            }

            return board;
        }

        /// <summary>委托要求核对（v0.26）：现在的企划满足委托书没有（和开工时的校验同一个函数）。</summary>
        private VisualElement BuildCommissionCheck(PlanDraft p, GameState s, Commission c)
        {
            VisualElement panel = Panel($"承包：{c.ClientName}《{c.Title}》");
            p.SyncBudgets();
            List<string> elements = c.Source != null ? c.Source.ElementIds : p.Elements;
            string? error = CommissionSystem.CheckPlan(s, c, elements, p.Episodes, p.SlotId, s.WeekIndex + p.Preweeks + 1, p.Budgets);
            panel.Add(Label(error == null ? "委托要求：都满足了。" : "委托要求：" + error, error == null ? "good" : "warn", "wrap-text"));
            foreach (string line in CommissionSystem.Letter(s, c).Skip(1))
            {
                panel.Add(Label(line, "dim", "small", "wrap-text"));
            }

            return panel;
        }

        /// <summary>续作 / 改编的演员表：原作角色锁定；自家角色可选、可改戏份；可以加新角色（改编只能加配角）。</summary>
        private VisualElement BuildSourceCast(PlanDraft p, GameState s, IpRecord? ip, RightsOffer? offer)
        {
            GameData d = s.Data;
            VisualElement cast = Panel("角色");
            bool external = offer != null || (ip != null && ip.IsExternal);
            int leads = 0;
            if (offer != null)
            {
                foreach (RightsCharacter t in offer.Characters)
                {
                    cast.Add(Label($"［原作·锁定］{t.Name} · {Positions[(int)t.Position].Name} · {d.GetArchetype(t.ArchetypeId)?.Name} · {RoleNames[(int)t.Role]}"));
                    leads += t.Role == CastRole.Lead ? 1 : 0;
                }
            }
            else if (ip != null)
            {
                foreach (Character c in IpSystem.CharactersOf(s, ip.Id).Where(c => c.FromSource))
                {
                    CastRole role = IpSystem.SourceRole(s, c);
                    cast.Add(Label($"［原作·锁定］{c.Name} · {Positions[(int)c.Position].Name} · {d.GetArchetype(c.ArchetypeId)?.Name} · {RoleNames[(int)role]} · 人气 {c.Popularity}"));
                    leads += role == CastRole.Lead ? 1 : 0;
                }
            }

            for (int i = 0; i < p.Cast.Count; i++)
            {
                CastSpec member = p.Cast[i];
                int at = i;
                VisualElement row = Row();
                row.Add(Swatch(member.Position));
                if (member.CharacterId > 0)
                {
                    Character? c = s.GetCharacter(member.CharacterId);
                    row.Add(Cell($"{member.Name}（人气 {c?.Popularity ?? 0}）", 220, "left"));
                }
                else
                {
                    TextField name = Text("", member.Name, v => member.Name = v);
                    name.style.width = 160;
                    row.Add(name);
                    DropdownField arche = Dropdown("", d.Archetypes.Select(a => a.Name).ToList(), d.Archetypes.FindIndex(a => a.Id == member.ArchetypeId), k => member.ArchetypeId = d.Archetypes[k].Id);
                    arche.style.width = 130;
                    row.Add(arche);
                }

                if (external)
                {
                    row.Add(Cell("配角", 150));
                }
                else
                {
                    DropdownField role = Dropdown("", RoleNames.ToList(), (int)member.Role, k => { member.Role = (CastRole)k; Refresh(); });
                    role.style.width = 150;
                    row.Add(role);
                }

                row.Add(Button("不出场", () => { p.Cast.RemoveAt(at); Refresh(); }));
                cast.Add(row);
                leads += member.Role == CastRole.Lead ? 1 : 0;
            }

            if (ip != null)
            {
                VisualElement back = Row("wrap");
                foreach (Character c in IpSystem.CharactersOf(s, ip.Id).Where(c => !c.FromSource && p.Cast.All(m => m.CharacterId != c.Id)))
                {
                    Character target = c;
                    back.Add(Button($"+ {c.Name}", () =>
                    {
                        p.Cast.Add(new CastSpec { CharacterId = target.Id, Name = target.Name, ArchetypeId = target.ArchetypeId, Position = target.Position, Role = external ? CastRole.Support : CastSpec.DefaultRole(target.Position) });
                        Refresh();
                    }));
                }

                if (back.childCount > 0) cast.Add(back);
            }

            cast.Add(Button("+ 新角色", () =>
            {
                p.Cast.Add(new CastSpec { Name = $"新角色{p.Cast.Count + 1}", ArchetypeId = d.Archetypes[0].Id, Position = CharacterPosition.FemaleSupport, Role = CastRole.Support });
                Refresh();
            }));
            if (leads != 1) cast.Add(Label($"需要正好 1 名主角（现在 {leads} 名）。", "warn"));
            cast.Add(Label(external ? "改编：原作角色锁定出场、戏份不变；新角色只能是配角。" : "续作：前作角色带着人气回来，戏份可以改；换声优粉丝会不满。",
                "dim", "small", "wrap-text"));
            return cast;
        }

        /// <summary>时段的定性说明（不给数字：人群覆盖要玩家自己摸索）。</summary>
        private static string SlotHint(BroadcastSlotDef? slot) => slot?.Id switch
        {
            "daytime" => "全日档：小孩和普通观众都看得到，人最多，但每个观众掏的钱少；尺度最严，泳装回会被打码。",
            "late-night" => "深夜档：宅群的主场，人不多但肯花钱买碟买周边。",
            "web" => "网络配信：平台买断、授权费高，海外观众多；早年还不成气候，越往后越值钱。尺度最宽。",
            _ => slot?.Name ?? "",
        };

        private static string SourceName(IpSource source) => source switch
        {
            IpSource.Manga => "漫画",
            IpSource.LightNovel => "轻小说",
            IpSource.Game => "游戏",
            _ => "原创",
        };

        private VisualElement BuildSeries(PlanDraft p, GameData d)
        {
            p.SyncBudgets();
            VisualElement series = Panel($"系列构成（{p.Episodes.Count} 话）");
            VisualElement presets = Row();
            presets.Add(Button("套用通用模板（12 话）", () => { p.Episodes = new List<string>(ScenarioSetup.PlayerSeason); p.Forecast = null; Refresh(); }));
            presets.Add(Button("两季度（24 话）", () => { p.Episodes = new List<string>(ScenarioSetup.LongSeason); p.Forecast = null; Refresh(); }));
            presets.Add(Button("3 话短片", () => { p.Episodes = new List<string>(ScenarioSetup.ShortFilm); p.Forecast = null; Refresh(); }));
            series.Add(presets);

            // v0.25 预算档：整部一键设置 + 每话单独改。
            List<BudgetTierDef> tiers = d.Balance.Budget.Tiers;
            if (tiers.Count > 0)
            {
                VisualElement all = Row();
                all.Add(Label("整部预算档：", "dim"));
                foreach (BudgetTierDef tier in tiers)
                {
                    BudgetTierDef t = tier;
                    bool on = p.Budgets.All(b => (string.IsNullOrEmpty(b) ? d.Balance.Budget.DefaultTier : b) == t.Id);
                    all.Add(Button(t.Name, () =>
                    {
                        for (int i = 0; i < p.Budgets.Count; i++) p.Budgets[i] = t.Id == d.Balance.Budget.DefaultTier ? string.Empty : t.Id;
                        p.Forecast = null;
                        Refresh();
                    }, on ? "tier-on" : "tier"));
                }

                all.Add(Button("吃作画的话精良", () =>
                {
                    for (int i = 0; i < p.Episodes.Count; i++)
                    {
                        EpisodeTypeDef? type = d.GetEpisodeType(p.Episodes[i]);
                        if (type != null && BudgetSystem.SakugaShare(type) >= 333) p.Budgets[i] = "premium";
                    }

                    p.Forecast = null;
                    Refresh();
                }));
                series.Add(all);
            }

            List<EpisodeTypeDef> cards = d.EpisodeTypes.Where(t => t.Id != EpisodeTypeIds.Recap).ToList();
            List<string> cardNames = cards.Select(t => CardName(d, p.SlotId, t, $"（负担{t.Load}）")).ToList();
            List<string> tierNames = tiers.Select(t => t.Name).ToList();
            VisualElement grid = Row("wrap");
            for (int i = 0; i < p.Episodes.Count; i++)
            {
                int at = i;
                VisualElement slot = Col();
                slot.style.width = 210;
                slot.style.marginRight = 6;
                slot.Add(Label($"第 {i + 1} 话", "dim", "small"));
                slot.Add(Dropdown("", cardNames, cards.FindIndex(t => t.Id == p.Episodes[at]), k => { p.Episodes[at] = cards[k].Id; p.Forecast = null; Refresh(); }));
                // v0.27 试玩反馈 F2：放错位置当场就看得到（例：泳装回放后 1/3 −6%）。
                int fit = ScoreSystem.SlotFitPreview(_session.State, p.Episodes[at], at, p.Episodes.Count);
                if (fit != 0) slot.Add(Label($"放这里 {ScoreText.Pct(fit)}", "small", fit > 0 ? "good" : "bad"));
                if (tiers.Count > 0)
                {
                    string current = string.IsNullOrEmpty(p.Budgets[at]) ? d.Balance.Budget.DefaultTier : p.Budgets[at];
                    slot.Add(Dropdown("预算", tierNames, System.Math.Max(0, tiers.FindIndex(t => t.Id == current)), k =>
                    {
                        p.Budgets[at] = tiers[k].Id == d.Balance.Budget.DefaultTier ? string.Empty : tiers[k].Id;
                        p.Forecast = null;
                        Refresh();
                    }));
                }

                grid.Add(slot);
            }

            series.Add(grid);
            VisualElement edit = Row();
            edit.Add(Button("+ 一话", () => { p.Episodes.Add(EpisodeTypeIds.Daily); p.Forecast = null; Refresh(); }));
            if (p.Episodes.Count > 1)
            {
                edit.Add(Button("− 最后一话", () => { p.Episodes.RemoveAt(p.Episodes.Count - 1); p.Forecast = null; Refresh(); }));
            }

            series.Add(edit);
            if (tiers.Count > 0)
            {
                p.SyncBudgets();
                int extra = BudgetSystem.ExtraWorkloadPermille(_session.State, p.Episodes, p.Budgets);
                series.Add(Label(extra == 0 ? "预算：全部标准档。" : $"按这个预算，总工作量比全标准 {(extra > 0 ? "+" : "")}{extra / 10}%（主要是作画、画面）。人手不变就要多留前置、加班或外包——看下面的试跑。",
                    extra > 200 ? "warn" : "dim", "small", "wrap-text"));
                series.Add(Label(string.Join("  ", tiers.Select(t => $"{t.Name}：{t.Hint}")), "dim", "small", "wrap-text"));
                series.Add(Label("预算主要加在作画、画面上：战斗、泳装、演唱会这种吃作画的话加预算最值，文戏话加了也看不太出来。"
                    + "开播前精良以上占 2/3、宣传也花够了，会被当成「大制作」：期待更高，做砸了也骂得更狠。", "dim", "small", "wrap-text"));
            }

            series.Add(Label("默认是通用模板：起承转合齐全、不犯错，但不针对题材。按题材擅长的话型改，评价还能再高。", "dim", "small", "wrap-text"));
            series.Add(Label("负担越高的话越费工。分镜开工后这一话的卡和预算档就锁定了；开工前可以在看板上改。24 话占两季档期（声优也要两季都有空）。", "dim", "small", "wrap-text"));
            return series;
        }

        private VisualElement BuildSchedule(PlanDraft p, GameState s)
        {
            VisualElement schedule = Panel("交给团队 · 定档");
            List<Team> teams = s.Teams.Where(t => !t.IsDepartment).ToList();
            schedule.Add(Dropdown("团队", teams.Select(t => $"{t.Name}（{s.Employees.Count(e => e.TeamId == t.Id)} 人）").ToList(),
                teams.FindIndex(t => t.Id == p.TeamId), k => { p.TeamId = teams[k].Id; p.Forecast = null; }));

            int airWeek = s.WeekIndex + p.Preweeks + 1;
            Label airLabel = Label($"开播：{GameClock.GetDate(airWeek, s.StartYear)}（W{airWeek}）");
            schedule.Add(Slider("开播前周数", 1, 40, p.Preweeks, v =>
            {
                p.Preweeks = v;
                p.Forecast = null;
                int w = s.WeekIndex + v + 1;
                airLabel.text = $"开播：{GameClock.GetDate(w, s.StartYear)}（W{w}）";
                _scheduleHint?.Invoke();
            }));
            schedule.Add(airLabel);

            // v0.22 播出时段：决定能覆盖哪些观众、尺度上限。具体会吸引谁不明示，播出后看评论和报表。
            List<BroadcastSlotDef> slots = s.Data.Balance.Audience.Slots;
            Commission? commission = p.CommissionId > 0 ? s.Commissions.FirstOrDefault(c => c.Id == p.CommissionId) : null;
            if (commission != null && commission.SlotId.Length > 0)
            {
                // v0.26：委托指定的时段不能改（好时段的门槛由委托方担保）。
                schedule.Add(Label($"播出时段：{DemographicSystem.GetSlot(s.Data, commission.SlotId)?.Name}（委托指定）"));
                schedule.Add(Label(SlotHint(DemographicSystem.GetSlot(s.Data, commission.SlotId)), "dim", "small", "wrap-text"));
            }
            else if (slots.Count > 0)
            {
                int best = DemographicSystem.BestEvaluation(s);
                int currentSlot = System.Math.Max(0, slots.FindIndex(x => x.Id == (string.IsNullOrEmpty(p.SlotId) ? s.Data.Balance.Audience.DefaultSlot : p.SlotId)));
                schedule.Add(Dropdown("播出时段", slots.Select(x => x.Name + (x.MinEvaluation > best ? $"（需要评价 {x.MinEvaluation} 以上的旧作）" : "")).ToList(),
                    currentSlot, k => { p.SlotId = slots[k].Id; Refresh(); }));
                schedule.Add(Label(SlotHint(DemographicSystem.GetSlot(s.Data, p.SlotId)), "dim", "small", "wrap-text"));
            }

            // 粗略提示（总是显示，只给区间）：不看详细试跑的玩家也知道开播前大概能做完几话。
            Label hint = Label("");
            void UpdateHint()
            {
                if (p.Forecast == null) RunForecast(p);
                hint.RemoveFromClassList("good");
                hint.RemoveFromClassList("warn");
                if (p.Forecast == null)
                {
                    hint.text = "";
                    return;
                }

                int banked = System.Math.Max(0, p.Forecast.BankedAtAirStart);
                bool risky = p.Forecast.DroppedEpisodeNos.Count > 0 || p.Forecast.ForcedEpisodeNos.Count > 0;
                hint.text = $"按这个团队，开播前大约能做完 {System.Math.Max(0, banked - 1)}～{banked + 1} 话" + (risky ? "，播出途中可能赶不上" : "，节奏宽裕");
                hint.AddToClassList(risky ? "warn" : "good");
            }

            _scheduleHint = UpdateHint;
            UpdateHint();
            schedule.Add(hint);

            VisualElement buttons = Row();
            buttons.Add(Button(p.ShowForecastDetail ? "收起详细试跑" : "详细试跑", () => { p.ShowForecastDetail = !p.ShowForecastDetail; Refresh(); }));
            buttons.Add(Button("开工！", () =>
            {
                string? error = _session.Apply(p.ToCommand(s.WeekIndex));
                if (error == null)
                {
                    _boardWorkId = s.Works[s.Works.Count - 1].Id;
                    _plan = null;
                    Go(Page.Board);
                    return;
                }

                p.Error = error;
                Refresh();
            }, "primary"));
            schedule.Add(buttons);

            if (p.Error != null)
            {
                schedule.Add(Label(p.Error, "bad"));
            }

            if (p.Forecast != null && p.ShowForecastDetail)
            {
                schedule.Add(BuildForecast(p.Forecast, p.Preweeks));
            }

            return schedule;
        }

        /// <summary>在状态副本上立项并试跑（不影响本局、不推进本局随机流）。</summary>
        private void RunForecast(PlanDraft p)
        {
            GameState clone = ForecastSystem.Clone(_session.State);
            var sim = new Simulation(clone);
            p.Error = sim.TryApplyCommand(p.ToCommand(clone.WeekIndex));
            p.Forecast = p.Error == null ? ForecastSystem.Run(clone, clone.Works[clone.Works.Count - 1].Id) : null;
        }

        private static VisualElement BuildForecast(ScheduleForecast f, int preweeks)
        {
            VisualElement box = Col();
            box.style.marginTop = 8;
            string List(List<int> eps) => eps.Count == 0 ? "无" : "第 " + string.Join("、", eps) + " 话";
            box.Add(Label("详细试跑", "panel-title"));
            box.Add(Label($"在存档副本上按现在的团队真跑一遍：开播前 {preweeks} 周 + 播出到收尾，共 {f.WeeksSimulated} 周" +
                $"{(f.Completed ? "" : "（没播完）")}。不加班、不外包、不发生事件。", "dim", "small", "wrap-text"));
            box.Add(Label($"开播时存稿约 {System.Math.Max(0, f.BankedAtAirStart)} 话", f.BankedAtAirStart >= 3 ? "good" : "warn"));
            box.Add(Label($"会落下：{List(f.DroppedEpisodeNos)}", f.DroppedEpisodeNos.Count == 0 ? "good" : "bad"));
            box.Add(Label($"强行交片：{List(f.ForcedEpisodeNos)}", f.ForcedEpisodeNos.Count == 0 ? "good" : "warn"));
            box.Add(Label($"预计评价 {AnimeStudio.Core.Content.EventText.Grade(f.Evaluation)}（{f.Evaluation}）"));
            box.Add(Label($"预计成本 ¥{f.Cost:N0}万 · 预计利润 ¥{f.ProjectedProfit:N0}万 · 资金最低 ¥{f.LowestFunds:N0}万",
                f.LowestFunds < 0 ? "warn" : "dim"));
            box.Add(Label("预测不含之后的事件和你的操作（加班、外包、声优），只是参考。", "dim", "small"));
            return box;
        }
    }
}
