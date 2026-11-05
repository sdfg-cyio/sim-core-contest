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
    /// 业界（v0.27）：对手工作室排名、本季新番、业界动态。只读——对手工作室只在模拟它们自己，
    /// 这一版不影响玩家的任何数值（同季竞争、题材热度接入玩家见 v0.27.1）。
    /// </summary>
    public sealed partial class GameUI
    {
        private static readonly string[] IndustryDims = { Dimensions.Script, Dimensions.Direction, Dimensions.Animation, Dimensions.Visual, Dimensions.Sound };

        private VisualElement BuildIndustry()
        {
            GameState s = _session.State;
            VisualElement page = Col();
            page.Add(Label("业界", "h1"));
            if (s.Market is null)
            {
                page.Add(Label("业界资料还没整理好（推进一周后出现）。", "dim"));
                return page;
            }

            page.Add(BuildAdvisorPanel());

            page.Add(Label("对手工作室各自立项、出作品、赚赔、兴衰。同季撞题材的对手会分走观众；本年潮流、题材饱和、霸权都在这里看。", "dim", "wrap-text"));

            // 排名：按市值（含我们，同一个公式）。
            List<RivalSystem.Ranked> ranking = RivalSystem.Ranking(s, _session.StudioName);
            VisualElement table = Panel($"工作室排名（在营业 {RivalSystem.Active(s.Market)} 家 · 每季结算一次市值）");
            VisualElement hdr = Row();
            foreach ((string n, int w) in new[] { ("#", 36), ("工作室", 150), ("分档", 70), ("市值", 110), ("人数", 60), ("名气", 60), ("擅长", 90), ("剧/演/画/面/音", 150), ("性格", 60), ("在做", 60), ("完结 / 爆款", 100) })
            {
                hdr.Add(Cell(n, w, "hdr"));
            }

            table.Add(hdr);
            foreach (RivalSystem.Ranked r in ranking)
            {
                VisualElement row = Row();
                if (r.IsPlayer)
                {
                    row.AddToClassList("selected");
                }

                row.Add(Cell(r.Rank.ToString(), 36));
                row.Add(Cell(r.Name + (r.IsPlayer ? "（我们）" : ""), 150, "left"));
                row.Add(Cell(r.Tier, 70));
                row.Add(Cell(Money(r.Value), 110));
                RivalStudio? st = r.Studio;
                if (st is null)
                {
                    row.Add(Cell(s.Employees.Count.ToString(), 60));
                    row.Add(Cell(RivalSystem.PlayerReputation(s).ToString(), 60));
                    row.Add(Cell("", 90));
                    row.Add(Cell("", 150));
                    row.Add(Cell("", 60));
                    row.Add(Cell(s.Works.Count(w => !w.Evaluated).ToString(), 60));
                    row.Add(Cell($"{s.Works.Count(w => w.Evaluated)}", 100));
                }
                else
                {
                    row.Add(Cell(st.Staff.ToString(), 60));
                    row.Add(Cell(st.Reputation.ToString(), 60));
                    row.Add(Cell(TalentSystem.DimensionName(RivalSystem.BestDimension(st)), 90));
                    row.Add(Cell(string.Join("/", IndustryDims.Select(d => st.Skills.TryGetValue(d, out int v) ? v : 0)), 150, "dim"));
                    row.Add(Cell(s.Data.Rivals.Personalities.TryGetValue(st.Personality, out RivalPersonalityDef? p) ? p.Name : st.Personality, 60, "dim"));
                    row.Add(Cell(s.Market.Works.Count(w => w.StudioId == st.Id && !w.Finished).ToString(), 60));
                    row.Add(Cell($"{st.WorksDone} / {st.Hits}", 100, "dim"));
                }

                table.Add(row);
            }

            table.Add(Label("市值 = 资金 + 人员 + 作品库 + 近一年利润 × 名气倍数。大手 / 中坚按市值排名，其余成立不满 6 年的算新锐。", "dim", "small", "wrap-text"));
            page.Add(table);

            // v0.27.10 每周排行榜 + 季度榜。
            page.Add(BuildWeeklyChart(s));
            if (s.Market.SeasonCharts is { Count: > 0 })
            {
                page.Add(BuildSeasonChart(s));
            }

            // v0.27.2 新番发行表（本季 + 下季已定档）。
            int now = FashionSystem.BelongSeason(s.WeekIndex);
            page.Add(BuildReleaseTable(s, now, $"{FashionSystem.SeasonName(s, now)}季新番"));
            List<CompetitionSystem.ReleaseRow> next = CompetitionSystem.ReleaseTable(s, now + 1);
            if (next.Count > 0)
            {
                page.Add(BuildReleaseTable(s, now + 1, $"下季已定档：{FashionSystem.SeasonName(s, now + 1)}季"));
            }

            // v0.41 市场部 80%：对手下下季及以后已立项的企划。
            foreach (int season in MarketSystem.RivalPlans(s, now + 2).Select(w => FashionSystem.BelongSeason(w.AirStartWeek)).Distinct())
            {
                page.Add(BuildReleaseTable(s, season, $"市场部打听到：{FashionSystem.SeasonName(s, season)}季的企划"));
            }

            // 本年潮流 + 题材饱和。
            VisualElement trends = Panel("潮流与饱和");
            Fashion? f = s.Market.Fashion;
            if (f is not null && FashionSystem.Enabled(s))
            {
                string reshaped = f.ReshapedBy.Length > 0 ? $"（被《{f.ReshapedBy}》带起来的）" : "";
                trends.Add(Label($"{f.Year}年潮流：「{ElementName(s, f.Explicit)}」{reshaped}、{DemographicSystem.RelationName(f.Relation)}番；" +
                    $"{(f.Cold.Length > 0 ? $"「{ElementName(s, f.Cold)}」遇冷。" : "")}" +
                    // v0.41 市场部 100%：年初就知道隐性潮流。
                    (MarketSystem.HiddenTrend(s) is { Length: > 0 } hidden ? $"市场部打听到：今年真正的风口是「{ElementName(s, hidden)}」。" : "据说还有一个没人注意到的风口，年底见分晓。"), "wrap-text"));
                trends.Add(Label("潮流题材开播期待 +8%、观众盘子 +20%（本来不看这类题材的人也来看；副题材减半），冷淡题材期待 −8%；" +
                    "去年的潮流在新年头半年还有余热（从七成慢慢退掉）。宣传标了潮流片类型 +6%，没标但播出来正好是 → 口碑一次。" +
                    "饱和 = 最近一年开播的同题材比平均多：只放大评价偏离——做得好的更好、做得差的更差。季初（每季第 1～2 周）开播有新番导视 +5%，错季开播撞车少。",
                    "dim", "small", "wrap-text"));
            }

            VisualElement trendRow = Row("wrap");
            foreach (ElementDef e in s.Data.Elements)
            {
                string mark = CompetitionSystem.TrendMark(s, e.Id);
                string stars = GenreMasterySystem.Stars(GenreMasterySystem.Tier(s, e.Id));
                string cls = mark == "潮" || mark == "余热" ? "good" : mark == "冷" ? "bad" : mark == "饱和" || mark == "偏多" ? "warn" : "dim";
                trendRow.Add(Cell($"{e.Name}{stars} {(mark == "平" ? "" : mark)}", 110, cls));
            }

            trends.Add(trendRow);
            trends.Add(Label("★ = 我们的题材熟练度（立项 1 档，做满 12 个月 2 档、再 30 个月 3 档）：做熟的题材员工发挥更好、更稳。", "dim", "small", "wrap-text"));
            page.Add(trends);

            // 历季霸权。
            if (s.Market.Hegemons.Count > 0)
            {
                VisualElement hegemons = Panel("历季霸权");
                foreach (Hegemon h in Enumerable.Reverse(s.Market.Hegemons).Take(8))
                {
                    VisualElement row = Row();
                    if (h.IsPlayer)
                    {
                        row.AddToClassList("selected");
                    }

                    row.Add(Cell($"{FashionSystem.SeasonName(s, h.Season)}季", 100, "dim"));
                    row.Add(Cell($"《{h.Title}》", 230, "left"));
                    row.Add(Cell(h.IsPlayer ? "本社" : h.StudioName, 120, h.IsPlayer ? "good" : "dim"));
                    row.Add(Cell(ElementName(s, h.ElementId), 90));
                    row.Add(Cell(ScoreText.Viewers(h.Viewers), 90));
                    row.Add(Cell(EventText.Grade(h.Evaluation), 50, "good"));
                    row.Add(Cell(h.Reshaped ? "带起了潮流" : "", 100, "good"));
                    hegemons.Add(row);
                }

                page.Add(hegemons);
            }

            // 业界动态。
            VisualElement news = Panel("业界动态");
            if (s.Market.News.Count == 0)
            {
                news.Add(Label("最近没什么大新闻。", "dim"));
            }

            foreach (RivalNews item in Enumerable.Reverse(s.Market.News).Take(15))
            {
                VisualElement row = Row();
                row.Add(Cell(GameClock.GetDate(item.WeekIndex, s.StartYear).ToString(), 150, "dim"));
                row.Add(Cell(item.Text, 560, "left"));
                news.Add(row);
            }

            page.Add(news);
            return page;
        }

        /// <summary>新番发行表（v0.27.2）：开播（月 / 周）、时段、作品、工作室、题材 × 类型、话数、首话、当前、评价、名次。</summary>
        private VisualElement BuildReleaseTable(GameState s, int season, string title)
        {
            List<CompetitionSystem.ReleaseRow> rows = CompetitionSystem.ReleaseTable(s, season);
            CompetitionSystem.ReleaseRow? top = rows.Where(r => r.Rank == 1).FirstOrDefault();
            Hegemon? hegemon = FashionSystem.HegemonOf(s, season);
            string head = $"{title}（{rows.Count} 部）";
            if (hegemon is not null)
            {
                head += $" · 本季霸权：《{hegemon.Title}》{(hegemon.IsPlayer ? "本社" : hegemon.StudioName)}";
            }
            else if (top is not null)
            {
                head += $" · 当前最高：《{top.Title}》{top.StudioName} {ScoreText.Viewers(top.Premiere)}";
            }

            VisualElement panel = Panel(head);
            panel.name = "release-table";
            if (rows.Count == 0)
            {
                panel.Add(Label("这一季还没有新番定档。", "dim"));
                return panel;
            }

            VisualElement hdr = Row();
            foreach ((string n, int w) in new[] { ("开播", 100), ("时段", 70), ("作品", 200), ("工作室", 110), ("题材 × 类型", 210), ("话", 36), ("首话", 80), ("当前", 80), ("评价", 46), ("名次", 46) })
            {
                hdr.Add(Cell(n, w, "hdr"));
            }

            panel.Add(hdr);
            foreach (CompetitionSystem.ReleaseRow r in rows)
            {
                VisualElement row = Row();
                if (r.IsPlayer)
                {
                    row.AddToClassList("selected");
                }

                GameDate date = GameClock.GetDate(r.AirWeek, s.StartYear);
                row.Add(Cell($"{date.Month}月第{date.WeekOfMonth}周{(r.OffSeason ? " 变则" : "")}", 100, r.OffSeason ? "warn" : "dim"));
                row.Add(Cell(DemographicSystem.GetSlot(s.Data, r.SlotId)?.Name ?? r.SlotId, 70, "dim"));
                row.Add(Cell((r.IsPlayer ? "★" : "") + $"《{r.Title}》", 200, "left"));
                row.Add(Cell(r.StudioName, 110, r.IsPlayer ? "good" : "dim"));
                string genres = string.Join(" × ", r.ElementIds.Select(id => ElementName(s, id) + FashionMarkShort(s, id)));
                string relation = r.Relation.Length > 0 ? " · " + DemographicSystem.RelationName(r.Relation) : "";
                row.Add(Cell(genres + relation, 210));
                row.Add(Cell(r.Episodes.ToString(), 36, "dim"));
                row.Add(Cell(r.Aired ? ScoreText.Viewers(r.Premiere) : "—", 80));
                row.Add(Cell(r.Aired ? ScoreText.Viewers(r.Current) : "未开播", 80, r.Aired ? "" : "dim"));
                row.Add(Cell(r.Aired && r.Evaluation > 0 ? EventText.Grade(r.Evaluation) : "—", 46,
                    r.Evaluation >= 60 ? "good" : r.Evaluation > 0 && r.Evaluation < 40 ? "bad" : "dim"));
                row.Add(Cell(r.Rank > 0 ? r.Rank.ToString() : "", 46, r.Rank == 1 ? "good" : "dim"));
                panel.Add(row);
            }

            panel.Add(Label("按开播周排；名次按首话观众。对手作品不逐话模拟，「当前」就是首话。归属：离开播周最近的季初（3 月下旬开播算春番）。", "dim", "small", "wrap-text"));
            return panel;
        }

        /// <summary>季度榜下拉选的季号（-1 = 最新一季）。</summary>
        private int _chartSeason = -1;

        /// <summary>每周排行榜（v0.27.10）：这一周播出的作品按当周观众排，播完撤出。</summary>
        private VisualElement BuildWeeklyChart(GameState s)
        {
            List<ChartSystem.WeeklyRow> rows = ChartSystem.Weekly(s, s.WeekIndex);
            GameDate date = GameClock.GetDate(s.WeekIndex, s.StartYear);
            VisualElement panel = Panel($"每周排行榜（{date.Year}年{date.Month}月第{date.WeekOfMonth}周 · 播出中 {rows.Count} 部）");
            panel.name = "weekly-chart";
            if (rows.Count == 0)
            {
                panel.Add(Label("这一周没有作品在播。", "dim"));
                return panel;
            }

            VisualElement hdr = Row();
            foreach ((string n, int w) in new[] { ("#", 36), ("升降", 56), ("作品", 220), ("工作室", 120), ("话", 70), ("本周观众", 90) })
            {
                hdr.Add(Cell(n, w, "hdr"));
            }

            panel.Add(hdr);
            foreach (ChartSystem.WeeklyRow r in rows)
            {
                VisualElement row = Row();
                if (r.IsPlayer)
                {
                    row.AddToClassList("selected");
                }

                string move = r.LastRank == 0 ? "新" : r.LastRank > r.Rank ? $"↑{r.LastRank - r.Rank}" : r.LastRank < r.Rank ? $"↓{r.Rank - r.LastRank}" : "—";
                row.Add(Cell(r.Rank.ToString(), 36, r.Rank <= 3 ? "good" : "dim"));
                row.Add(Cell(move, 56, r.LastRank == 0 ? "warn" : r.LastRank > r.Rank ? "good" : r.LastRank < r.Rank ? "bad" : "dim"));
                row.Add(Cell((r.IsPlayer ? "★" : "") + $"《{r.Title}》", 220, "left"));
                row.Add(Cell(r.StudioName, 120, r.IsPlayer ? "good" : "dim"));
                row.Add(Cell((r.EpisodeNo == 0 ? "总集篇" : $"{r.EpisodeNo}/{r.Episodes}") + (r.Final ? " 终" : ""), 70, "dim"));
                row.Add(Cell(ScoreText.Viewers(r.Viewers), 90));
                panel.Add(row);
            }

            panel.Add(Label("对手作品不逐话模拟：榜上的逐话观众是按评价画出来的走势（评价高越播越涨），整部平均就是它的观众数；季度榜和霸权按整部平均算。", "dim", "small", "wrap-text"));
            return panel;
        }

        /// <summary>季度榜（v0.27.10）：上一季播完的作品按平均观众排，前十 + 十名开外的本社作品；第一名过门槛才是霸权。</summary>
        private VisualElement BuildSeasonChart(GameState s)
        {
            List<SeasonChart> charts = s.Market!.SeasonCharts!;
            int index = charts.FindIndex(c => c.Season == _chartSeason);
            index = index < 0 ? charts.Count - 1 : index;
            SeasonChart chart = charts[index];
            string verdict = chart.Verdict switch
            {
                "hegemon" => "第一名成了本季霸权",
                "weak" => "第一名没到霸权门槛：本季无霸权",
                "gap" => "第一名的工作室两季内刚拿过霸权：本季无霸权",
                "few" => "参评作品太少，不评霸权",
                _ => "",
            };
            if (chart.Contenders >= 2)
            {
                verdict += $"（过了霸权门槛的有 {chart.Contenders} 部，高手如云）";
            }

            VisualElement panel = Panel($"{FashionSystem.SeasonName(s, chart.Season)}季度榜（播完 {chart.Count} 部）· {verdict}");
            panel.name = "season-chart";
            if (charts.Count > 1)
            {
                List<SeasonChart> newest = Enumerable.Reverse(charts).ToList();
                panel.Add(Dropdown("季度", newest.Select(c => $"{FashionSystem.SeasonName(s, c.Season)}季").ToList(), newest.IndexOf(chart),
                    k => { _chartSeason = newest[k].Season; Refresh(); }));
            }

            VisualElement hdr = Row();
            foreach ((string n, int w) in new[] { ("#", 46), ("作品", 220), ("工作室", 120), ("平均观众", 90), ("评价", 46), ("本社所得", 200) })
            {
                hdr.Add(Cell(n, w, "hdr"));
            }

            panel.Add(hdr);
            foreach (ChartEntry e in chart.Entries)
            {
                VisualElement row = Row();
                if (e.IsPlayer)
                {
                    row.AddToClassList("selected");
                }

                bool hegemon = e.Rank == 1 && chart.Verdict == "hegemon";
                row.Add(Cell(e.Rank > FashionSystem.ChartSize ? $"第{e.Rank}" : e.Rank.ToString(), 46, e.Rank == 1 ? "good" : "dim"));
                row.Add(Cell((e.IsPlayer ? "★" : "") + $"《{e.Title}》" + (hegemon ? " 霸权" : ""), 220, "left"));
                row.Add(Cell(e.IsPlayer ? "本社" : e.StudioName, 120, e.IsPlayer ? "good" : "dim"));
                row.Add(Cell(ScoreText.Viewers(e.Viewers), 90));
                row.Add(Cell(EventText.Grade(e.Evaluation), 46, e.Evaluation >= 70 ? "good" : "dim"));
                // v0.27.13：本社上了前十却没拿到点，写明是评价太低（免得以为出 bug）。
                bool lowRated = e.IsPlayer && e.Points == 0 && e.Rank <= FashionSystem.ChartSize && e.Evaluation < s.Data.Balance.StudioRating.ChartMinEvaluation;
                // v0.27.14：按评价打了折、承包打了折都写出来（「+48（评价95%·承包60%）」），免得以为说明里的满额写错了。
                int permille = hegemon ? 1000 : StudioRatingSystem.ChartEvaluationPermille(s.Data.Balance.StudioRating, e.Evaluation);
                bool commissioned = e.IsPlayer && s.Works.Find(w => w.Id == e.WorkId)?.Commission is not null;
                var cuts = new List<string>();
                if (permille < 1000)
                {
                    cuts.Add($"评价{permille / 10}%");
                }

                if (commissioned)
                {
                    cuts.Add($"承包{s.Data.Balance.StudioRating.CommissionedPermille / 10}%");
                }

                string discount = cuts.Count > 0 ? $"（{string.Join("·", cuts)}）" : "";
                row.Add(Cell(e.Points > 0 ? $"评级 +{e.Points}{discount}" : lowRated ? "评价太低，不加" : "", 200, lowRated ? "dim" : "good"));
                panel.Add(row);
            }

            StudioRatingDef def = s.Data.Balance.StudioRating;
            string pts = def.ChartPoints.Count >= 4 ? $"第 1 名 +{def.ChartPoints[0]}、2～3 名 +{def.ChartPoints[1]}、4～10 名 +{def.ChartPoints[3]}" : "";
            string byEval = def.ChartEvaluationCurve.Count >= 2
                ? $"榜单按人气排，加多少看评价：低于 {def.ChartMinEvaluation} 分不加，{def.ChartEvaluationCurve[0].X} 分拿 {StudioRatingSystem.ChartEvaluationPermille(def, def.ChartEvaluationCurve[0].X) / 10}%，" +
                  $"{def.ChartEvaluationCurve[^1].X} 分以上拿满。"
                : def.ChartMinEvaluation > 0 ? $"评价低于 {def.ChartMinEvaluation} 不加。" : "";
            panel.Add(Label($"季度交替时结算上一季播完的作品。本社上榜加评级进度：{pts}；{byEval}成了霸权的拿 +{def.HegemonPoints}（不叠加），承包作品打折。" +
                $"霸权 = 第一名评价 ≥ {s.Data.Rivals.Fashion.HegemonEvaluation}、平均观众 ≥ 参评中位数 {s.Data.Rivals.Fashion.HegemonMedianPermille / 1000.0:0.#} 倍，" +
                $"同一家两次霸权至少隔 {s.Data.Rivals.Fashion.HegemonGapSeasons} 季。", "dim", "small", "wrap-text"));
            return panel;
        }

        private static string ElementName(GameState s, string id) => s.Data.GetElement(id)?.Name ?? id;

        /// <summary>题材后的潮流小标：[潮] / [冷]，其余不标。</summary>
        private static string FashionMarkShort(GameState s, string id)
        {
            string mark = FashionSystem.Mark(s, id);
            return mark.Length > 0 ? $"[{mark}]" : "";
        }

        /// <summary>企划页题材下拉的一项（v0.35）：「大类 · 题材名★·风向」。</summary>
        private static string ElementChoice(GameState s, ElementDef element) =>
            (element.Category.Length > 0 ? ElementCategories.NameOf(element.Category) + " · " : "") + ElementWithTrend(s, element);

        /// <summary>大类在 ElementCategories.All 里的顺序（没分类的排最后）。</summary>
        private static int CategoryOrder(string category)
        {
            for (int i = 0; i < ElementCategories.All.Count; i++)
            {
                if (ElementCategories.All[i].Id == category) return i;
            }

            return ElementCategories.All.Count;
        }

        /// <summary>题材名 + 熟练度星 + 风向（平的不标，免得满屏字）。</summary>
        private static string ElementWithTrend(GameState s, ElementDef element)
        {
            string mark = CompetitionSystem.TrendMark(s, element.Id);
            string stars = GenreMasterySystem.Stars(GenreMasterySystem.Tier(s, element.Id));
            return element.Name + stars + (mark == "平" ? "" : $"·{mark}");
        }

        /// <summary>企划页一行：开播那一季已经官宣的同题材对手（v0.27 竞争轻度接入）。</summary>
        private static string SeasonRivalsText(GameState s, IReadOnlyList<string> elementIds, int airWeek)
        {
            string trend = FashionSystem.Enabled(s)
                ? "题材后的 ★ 是熟练度；「潮」是本年潮流（期待 +8%、观众盘子 +20%），「余热」是去年的潮流（年初还剩一部分），「冷」期待 −8%；" +
                  "「饱和 / 偏多」是最近开播多（只放大评价偏离）；季初第 1～2 周开播 +5% 导视。"
                : "题材后面的「热 / 冷」是现在的风向：热门题材开播期待高、冷门的低；风向会变，按开播那一刻算。";
            if (s.Market is null || elementIds.Count == 0)
            {
                return trend;
            }

            List<RivalWork> rivals = CompetitionSystem.Rivals(s, elementIds, RivalSystem.Season(airWeek));
            if (FashionSystem.Enabled(s) && FashionSystem.OffSeason(s, airWeek))
            {
                trend += $" 这个开播周不在季初（{FashionSystem.SeasonName(s, FashionSystem.BelongSeason(airWeek))}季的变则开播）：没有导视加成，但避开了别家的前几话。";
            }
            if (rivals.Count == 0)
            {
                return trend + " 开播那一季还没有对手官宣同题材的作品。";
            }

            string list = string.Join("、", rivals.Take(4).Select(w => $"{RivalSystem.Find(s.Market, w.StudioId)?.Name}《{w.Title}》"));
            return trend + $" 开播那一季已官宣的同题材对手 {rivals.Count} 部：{list}{(rivals.Count > 4 ? " 等" : "")}——撞车多、对手强，开播期待会低一些。";
        }

        /// <summary>万 → 「3.2 亿」/「8500 万」。</summary>
        private static string Money(long wan) => wan >= 10000 ? $"{wan / 10000}.{wan % 10000 / 1000} 亿" : $"{wan} 万";
    }
}
