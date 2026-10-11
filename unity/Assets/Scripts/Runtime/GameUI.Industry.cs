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

            page.Add(Label("对手工作室各自立项、出作品、赚赔、兴衰。现在只是看看行情，它们还不会和我们抢观众。", "dim", "wrap-text"));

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

            // 本季新番。
            List<RivalWork> airing = RivalSystem.AiringThisSeason(s);
            VisualElement season = Panel($"本季对手新番（{airing.Count} 部）");
            if (airing.Count == 0)
            {
                season.Add(Label("这一季还没有对手开播。", "dim"));
            }

            foreach (RivalWork w in airing.OrderByDescending(w => w.Viewers))
            {
                RivalStudio? st = RivalSystem.Find(s.Market, w.StudioId);
                VisualElement row = Row();
                row.Add(Cell($"《{w.Title}》", 230, "left"));
                row.Add(Cell(st?.Name ?? "", 120, "dim"));
                row.Add(Cell(string.Join(" × ", w.ElementIds.Select(id => s.Data.GetElement(id)?.Name ?? id)), 140));
                row.Add(Cell(DemographicSystem.GetSlot(s.Data, w.SlotId)?.Name ?? w.SlotId, 90, "dim"));
                row.Add(Cell($"{w.Episodes} 话", 60, "dim"));
                row.Add(Cell(ScoreText.Viewers(w.Viewers), 90));
                row.Add(Cell(EventText.Grade(w.Evaluation), 50, w.Evaluation >= 60 ? "good" : w.Evaluation < 40 ? "bad" : "dim"));
                season.Add(row);
            }

            page.Add(season);

            // 题材风向（对手选题用；这一版不影响我们的观众）。
            VisualElement trends = Panel("题材风向（对手跟风选题的依据）");
            VisualElement trendRow = Row("wrap");
            foreach (ElementDef e in s.Data.Elements)
            {
                int t = s.Market.Trends.TryGetValue(e.Id, out int v) ? v : 0;
                string mark = t >= 650 ? "热" : t <= 380 ? "冷" : "平";
                trendRow.Add(Cell($"{e.Name} {mark}", 90, t >= 650 ? "good" : t <= 380 ? "bad" : "dim"));
            }

            trends.Add(trendRow);
            page.Add(trends);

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

        /// <summary>题材名 + 风向（热 / 冷才标，平的不标，免得满屏字）。</summary>
        private static string ElementWithTrend(GameState s, ElementDef element)
        {
            string mark = CompetitionSystem.TrendMark(s, element.Id);
            return mark == "平" ? element.Name : $"{element.Name}·{mark}";
        }

        /// <summary>企划页一行：开播那一季已经官宣的同题材对手（v0.27 竞争轻度接入）。</summary>
        private static string SeasonRivalsText(GameState s, IReadOnlyList<string> elementIds, int airWeek)
        {
            const string trend = "题材后面的「热 / 冷」是现在的风向：热门题材开播期待高、冷门的低；风向会变，按开播那一刻算。";
            if (s.Market is null || elementIds.Count == 0)
            {
                return trend;
            }

            List<RivalWork> rivals = CompetitionSystem.Rivals(s, elementIds, RivalSystem.Season(airWeek));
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
