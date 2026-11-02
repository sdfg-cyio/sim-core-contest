using System.Collections.Generic;
using System.Linq;
using AnimeStudio.Core.Common;
using AnimeStudio.Core.Content;
using AnimeStudio.Core.Data;
using AnimeStudio.Core.Model;
using AnimeStudio.Core.Sim;
using UnityEngine.UIElements;
using static AnimeStudio.Unity.UiKit;

namespace AnimeStudio.Unity
{
    /// <summary>
    /// v0.41 市场部 + 周边：企划页的「市场情报」（人群盘子、题材匹配、适配记录、对手更远的企划）和「周边」页（IP → 商品线、开线）。
    /// </summary>
    public sealed partial class GameUI
    {
        // ---- 企划页：市场情报 ----

        /// <summary>企划页一块：没有市场部只给一句；20% 起查适配记录，40% 盘子，60% / 80% 匹配，80% 对手更远的企划。</summary>
        private VisualElement BuildMarketIntel(PlanDraft p, GameState s)
        {
            VisualElement panel = Panel("市场情报");
            panel.name = "market-intel";
            if (!MerchSystem.HasMarketDepartment(s) && s.AdaptationRecords.Count == 0)
            {
                panel.Add(Label("没有市场部：人群盘子、题材匹配、对手更远的企划都看不到；首话观众只给一个很宽的区间（见下面定档）。", "dim", "small", "wrap-text"));
                return panel;
            }

            int permille = CoverageSystem.Permille(s, CoverageSystem.Market);
            panel.Add(Label($"市场部覆盖率 {permille / 10}%（第 {CoverageSystem.Tier(s, CoverageSystem.Market)} 档）", "small"));
            int airWeek = s.WeekIndex + p.Preweeks + 1;
            int year = GameClock.GetDate(airWeek, s.StartYear).Year;
            if (MarketSystem.PoolVisible(s))
            {
                List<(AudienceGroupDef Group, long People)> groups = DemographicSystem.EstimateGroups(s.Data, p.Elements, p.SlotId, year);
                panel.Add(Label("人群盘子：" + string.Join("、", groups.Where(g => g.People > 0).Select(g => $"{g.Group.Name} {ScoreText.Viewers(g.People)}")), "small", "wrap-text"));
            }

            if (MarketSystem.PairingVisible(s))
            {
                string mark = MarketSystem.PairingMark(s, p.Elements);
                panel.Add(Label(mark.Length > 0 ? $"题材搭配：{mark}" : "题材搭配：没看出特别搭的组合", mark.Length > 0 ? "good" : "dim", "small"));
            }

            List<AdaptationRecord> records = MarketSystem.Lookup(s, p.Elements, p.SlotId, p.Relation);
            if (records.Count > 0)
            {
                panel.Add(Label("适配记录（我们做过的）：", "small"));
                foreach (AdaptationRecord r in records.Take(8))
                {
                    panel.Add(Label($"· {AdaptationText(s, r)}：《{r.WorkTitle}》评价 {EventText.Grade(r.Evaluation)}（{r.Evaluation}）、{ScoreText.Viewers(r.Viewers)}" +
                        (r.Times > 1 ? $"（做过 {r.Times} 次，记最好的一次）" : ""), "dim", "small", "wrap-text"));
                }
            }

            List<RivalWork> plans = MarketSystem.RivalPlans(s, FashionSystem.BelongSeason(s.WeekIndex) + 2);
            if (plans.Count > 0 && s.Market != null)
            {
                panel.Add(Label("对手更远的企划（下下季及以后）：" + string.Join("、", plans.Take(6).Select(w =>
                    $"{FashionSystem.SeasonName(s, FashionSystem.BelongSeason(w.AirStartWeek))} {RivalSystem.Find(s.Market, w.StudioId)?.Name}「{string.Join(" × ", w.ElementIds.Select(id => ElementName(s, id)))}」")),
                    "dim", "small", "wrap-text"));
            }

            return panel;
        }

        private static string AdaptationText(GameState s, AdaptationRecord r) => r.Kind switch
        {
            AdaptationKinds.GenreGenre => $"{ElementName(s, r.A)} × {ElementName(s, r.B)}",
            AdaptationKinds.GenreGroup => $"{ElementName(s, r.A)} × {s.Data.Balance.Audience.Groups.FirstOrDefault(g => g.Id == r.B)?.Name ?? r.B}",
            AdaptationKinds.GenreSlot => $"{ElementName(s, r.A)} × {DemographicSystem.GetSlot(s.Data, r.B)?.Name ?? r.B}",
            AdaptationKinds.RelationMood => $"{DemographicSystem.RelationName(r.A)} × {DemographicSystem.MoodName(r.B)}",
            _ => $"{r.A} × {r.B}",
        };

        // ---- 周边页 ----

        private int _merchIpId;
        private int _merchKind;
        private int _merchTarget;
        private int _merchChar1;
        private int _merchChar2 = 1;
        private int _merchElement;
        private int _merchBase;
        private int _merchQuantity = 2000;
        private int _merchPricePermille = 1000;

        private VisualElement BuildMerch()
        {
            GameState s = _session.State;
            VisualElement page = Col();
            page.Add(Label("周边", "h1"));
            page.Add(Label("周边不模拟生产和售卖，只算盈利：开线时定数量和售价，一次付清开线费 + 数量 × 单件成本；" +
                $"锁定 {s.Data.Balance.Merch.LockWeeks} 周（数量和价格不能改），之后可以追加或改价。同一个 IP 的线越多，粉丝的钱越分散。BD 不是周边，照旧在完结收入里。",
                "dim", "small", "wrap-text"));
            if (!MerchSystem.HasMarketDepartment(s))
            {
                page.Add(Label("出周边要先有市场部（研究「市场部」后在专业部门页建）。", "warn"));
            }
            else
            {
                page.Add(BuildMerchLines(s));
                page.Add(BuildMerchOpen(s));
            }

            page.Add(BuildCollab(s)); // v0.42 版权合作（没有市场部也有人上门）
            return page;
        }

        private VisualElement BuildMerchLines(GameState s)
        {
            VisualElement panel = Panel($"商品线（在售 {MerchSystem.OpenLines(s).Count}/{MerchSystem.LineCap(s)}）");
            if (s.MerchLines.Count == 0)
            {
                panel.Add(Label("还没有开过线。", "dim"));
                return panel;
            }

            foreach (MerchLine line in Enumerable.Reverse(s.MerchLines).Take(20))
            {
                VisualElement row = Row("wrap");
                string state = line.Closed ? "已关" : line.Stock <= 0 ? "断货" : s.WeekIndex < line.LockedUntilWeek ? $"锁定到 W{line.LockedUntilWeek}" : "可调整";
                row.Add(Cell($"「{s.GetIp(line.IpId)?.Name}」{MerchSystem.LineName(s, line)}", 320, "left"));
                row.Add(Cell($"{line.Price} 日元", 80));
                row.Add(Cell($"卖 {line.Sold}/{line.Produced}", 110));
                long profit = line.Revenue - line.Cost;
                row.Add(Cell($"利润 {profit} 万", 100, profit >= 0 ? "good" : "bad"));
                row.Add(Cell(state, 110, "dim"));
                if (!line.Closed)
                {
                    int id = line.Id;
                    int add = System.Math.Max(100, line.Produced / 2);
                    if (MerchSystem.ValidateChange(s, id, add, 0) == null)
                    {
                        row.Add(Button($"追加 {add} 件", () => { _session.Apply(new ChangeMerchLineCommand { LineId = id, AddQuantity = add }); Refresh(); }));
                    }

                    MerchKindDef? kind = s.Data.GetMerchKind(line.Kind);
                    if (kind != null && s.WeekIndex >= line.LockedUntilWeek)
                    {
                        int down = System.Math.Max(MerchSystem.PriceRange(s, kind).Min, line.Price * 9 / 10);
                        if (down != line.Price)
                        {
                            row.Add(Button($"降价到 {down}", () => { _session.Apply(new ChangeMerchLineCommand { LineId = id, Price = down }); Refresh(); }));
                        }
                    }

                    row.Add(Button("关线", () => { _session.Apply(new CloseMerchLineCommand { LineId = id }); Refresh(); }));
                }

                panel.Add(row);
            }

            return panel;
        }

        private VisualElement BuildMerchOpen(GameState s)
        {
            VisualElement panel = Panel("开新线");
            List<IpRecord> ips = MerchSystem.EligibleIps(s);
            if (ips.Count == 0)
            {
                panel.Add(Label("还没有能出周边的 IP：要我们自己出资、已经开播的作品（承包作品的 IP 归委托方）。", "dim", "wrap-text"));
                return panel;
            }

            int ipIndex = System.Math.Max(0, ips.FindIndex(i => i.Id == _merchIpId));
            IpRecord ip = ips[ipIndex];
            _merchIpId = ip.Id;
            panel.Add(Dropdown("IP", ips.Select(i => $"「{i.Name}」动画粉丝 {ScoreText.Viewers(i.Fans)}").ToList(), ipIndex, k => { _merchIpId = ips[k].Id; Refresh(); }));
            panel.Add(Label($"买家盘子约 {ScoreText.Viewers(MerchSystem.BuyerPool(s, ip))}（动画粉丝 + 播出中作品的一部分观众 × 周边付费意愿）" +
                (MerchGenreHint(s, ip) is string hint ? "；" + hint : ""), "dim", "small", "wrap-text"));

            List<MerchKindDef> kinds = s.Data.Balance.Merch.Kinds;
            _merchKind = System.Math.Min(_merchKind, kinds.Count - 1);
            MerchKindDef kind = kinds[_merchKind];
            panel.Add(Dropdown("类", kinds.Select(k => $"{k.Name}（参考价 {MerchSystem.ReferencePrice(s, k)} 日元）").ToList(), _merchKind, k => { _merchKind = k; _merchTarget = 0; Refresh(); }));
            _merchTarget = System.Math.Min(_merchTarget, kind.Targets.Count - 1);
            string target = kind.Targets[_merchTarget];
            panel.Add(Dropdown("印什么", kind.Targets.Select(MerchSystem.TargetName).ToList(), _merchTarget, k => { _merchTarget = k; Refresh(); }));

            var draft = new OpenMerchLineCommand { IpId = ip.Id, Kind = kind.Id, Target = target };
            List<Character> cast = IpSystem.CharactersByPopularity(s, ip.Id);
            if (target is MerchTargets.Character or MerchTargets.Pair or MerchTargets.CharacterElement)
            {
                if (cast.Count == 0)
                {
                    panel.Add(Label("这个 IP 没有角色。", "dim"));
                    return panel;
                }

                List<string> names = cast.Select(c => $"{c.Name}（人气 {c.Popularity}）").ToList();
                _merchChar1 = System.Math.Min(_merchChar1, cast.Count - 1);
                panel.Add(Dropdown("角色", names, _merchChar1, k => { _merchChar1 = k; Refresh(); }));
                var ids = new List<int> { cast[_merchChar1].Id };
                if (target == MerchTargets.Pair)
                {
                    _merchChar2 = System.Math.Min(_merchChar2, cast.Count - 1);
                    panel.Add(Dropdown("角色 2", names, _merchChar2, k => { _merchChar2 = k; Refresh(); }));
                    ids.Add(cast[_merchChar2].Id);
                }

                draft.CharacterIds = ids.ToArray();
            }

            if (target is MerchTargets.Element or MerchTargets.CharacterElement)
            {
                _merchElement = System.Math.Min(_merchElement, ip.ElementIds.Count - 1);
                panel.Add(Dropdown("题材", ip.ElementIds.Select(id => ElementName(s, id)).ToList(), _merchElement, k => { _merchElement = k; Refresh(); }));
                draft.ElementId = ip.ElementIds[System.Math.Max(0, _merchElement)];
            }

            if (kind.BaseDimension.Length > 0)
            {
                List<AnimeWork> bases = IpSystem.WorksOf(s, ip.Id).Where(w => MerchSystem.AiredQuality(w, kind.BaseDimension) >= 0).ToList();
                if (bases.Count == 0)
                {
                    panel.Add(Label("这个 IP 还没有播出过的作品可以当底本。", "dim"));
                    return panel;
                }

                _merchBase = System.Math.Min(_merchBase, bases.Count - 1);
                panel.Add(Dropdown("底本作品", bases.Select(w => $"《{w.Title}》{TalentSystem.DimensionName(kind.BaseDimension)} {MerchSystem.AiredQuality(w, kind.BaseDimension)}").ToList(),
                    _merchBase, k => { _merchBase = k; Refresh(); }));
                draft.BaseWorkId = bases[_merchBase].Id;
            }

            Label hint2 = Label("", "small", "wrap-text");
            Button? open = null;
            void Update()
            {
                int reference = MerchSystem.ReferencePrice(s, kind);
                (int min, int max) = MerchSystem.PriceRange(s, kind);
                draft.Price = System.Math.Max(min, System.Math.Min(max, reference * _merchPricePermille / 1000));
                draft.Quantity = _merchQuantity;
                MerchLine line = draft.Draft();
                string? invalid = MerchSystem.ValidateOpen(s, line, _merchQuantity);
                (long lo, long hi) = MerchSystem.ForecastRange(s, line, _merchQuantity);
                long cost = MerchSystem.OpenCost(s, kind, _merchQuantity);
                hint2.text = $"售价 {draft.Price} 日元 · 开线 {cost} 万（开线费 {EraSystem.Cost(s, kind.OpenFee)} 万 + 每件 {MerchSystem.UnitCostYen(s, kind)} 日元）" +
                    $" · 锁定期预计卖 {lo}～{hi} 件（约 {lo * draft.Price / 10000}～{hi * draft.Price / 10000} 万）" + (invalid != null ? $"（{invalid}）" : "");
                hint2.EnableInClassList("warn", invalid != null);
                open?.SetEnabled(invalid == null);
            }

            open = Button("开线", () =>
            {
                Update();
                string? error = _session.Apply(draft);
                if (error != null)
                {
                    hint2.text = error;
                    return;
                }

                Refresh();
            }, "primary");
            open.name = "open-merch-line";
            panel.Add(Slider("数量（件）", 100, 50000, _merchQuantity, v => { _merchQuantity = v; Update(); }));
            panel.Add(Slider("售价（参考价 ‰）", s.Data.Balance.Merch.PriceMinPermille, s.Data.Balance.Merch.PriceMaxPermille, _merchPricePermille, v => { _merchPricePermille = v; Update(); }));
            Update();
            panel.Add(hint2);
            panel.Add(open);
            panel.Add(Label("区间随市场部覆盖率变窄；卖爆了锁定期内补不了货，卖不完关线时成本就亏掉了。", "dim", "small", "wrap-text"));
            return panel;
        }

        /// <summary>IP 主题材适合哪些周边、偏好什么印法（merch_genres.json）。</summary>
        private static string? MerchGenreHint(GameState s, IpRecord ip)
        {
            MerchGenreDef? g = ip.ElementIds.Count > 0 ? s.Data.GetMerchGenre(ip.ElementIds[0]) : null;
            if (g == null)
            {
                return null;
            }

            string kinds = string.Join("、", g.Kinds.Select(k => s.Data.GetMerchKind(k)?.Name ?? k));
            return $"{ElementName(s, ip.ElementIds[0])}适合出{kinds}，印{MerchSystem.TargetName(g.Print)}更好卖";
        }
    }
}
