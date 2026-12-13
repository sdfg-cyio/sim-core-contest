using System;
using System.Collections.Generic;
using System.Linq;
using AnimeStudio.Core.Content;
using AnimeStudio.Core.Model;
using AnimeStudio.Core.Sim;
using UnityEngine.UIElements;
using static AnimeStudio.Unity.UiKit;

namespace AnimeStudio.Unity
{
    /// <summary>cilicili（评论区）与报表 / 调试。</summary>
    public sealed partial class GameUI
    {
        private int _ciliWorkId;
        private int _ciliEpisodeId;
        private string _fingerprint = string.Empty;

        private VisualElement BuildCilicili()
        {
            GameState s = _session.State;
            VisualElement page = Col();
            page.Add(Label("cilicili", "h1"));
            AnimeWork? work = PickWork(ref _ciliWorkId);
            var aired = work?.Episodes.Where(e => e.DeliveryStatus == DeliveryStatus.Aired).OrderBy(e => e.AirSlot).ToList();
            if (work == null || aired == null || aired.Count == 0)
            {
                page.Add(Label("还没有播出的话。开播后观众会在这里说话。", "dim"));
                return page;
            }

            if (s.Works.Count > 1)
            {
                page.Add(WorkPicker(work.Id, id => { _ciliWorkId = id; _ciliEpisodeId = 0; }));
            }

            VisualElement tabs = Row("wrap");
            foreach (Episode ep in aired)
            {
                int id = ep.EpisodeId;
                Button b = Button(ep.EpisodeNo == 0 ? "总集篇" : $"第{ep.EpisodeNo}话", () => { _ciliEpisodeId = id; Refresh(); });
                if (id == _ciliEpisodeId) b.AddToClassList("nav-active");
                tabs.Add(b);
            }

            if (work.Evaluated)
            {
                Button b = Button("全作讨论", () => { _ciliEpisodeId = -1; Refresh(); });
                if (_ciliEpisodeId == -1) b.AddToClassList("nav-active");
                tabs.Add(b);
            }

            page.Add(tabs);
            Episode? episode = aired.Find(e => e.EpisodeId == _ciliEpisodeId);
            if (episode == null && _ciliEpisodeId != -1)
            {
                episode = aired[aired.Count - 1];
                _ciliEpisodeId = episode.EpisodeId;
            }

            page.Add(episode != null ? BuildEpisodeFeed(s, work, episode) : BuildFeed(CommentGenerator.ForWork(s, work)));
            return page;
        }

        private VisualElement BuildFeed(CommentFeed feed)
        {
            VisualElement body = Row();
            body.style.alignItems = Align.FlexStart;
            VisualElement main = Col("grow");
            VisualElement video = Panel(feed.Scene.Length > 0 ? $"名场面：{feed.Scene}" : "视频");
            video.AddToClassList("video-panel");
            main.style.flexBasis = 0;
            video.Add(Player(NewDanmakuScreen()));
            VisualElement danmaku = Row("wrap");
            _danmakuSource = danmaku; // 首轮也从列表取
            foreach (Comment c in feed.Danmaku)
            {
                danmaku.Add(Label(c.Text, "danmaku"));
            }

            video.Add(danmaku);
            main.Add(video);
            VisualElement comments = Panel("评论");
            foreach (Comment c in feed.Comments)
            {
                comments.Add(Label($"▲{c.Likes}  {c.Text}", "comment"));
            }

            if (feed.Comments.Count == 0) comments.Add(Label("（还没有评论）", "dim"));
            main.Add(comments);
            body.Add(main);

            VisualElement side = AudienceRail(body, out VisualElement pulse);
            RenderPulse(pulse, feed.All().Select(item => (item.Channel, item.Text, item.Facts)), feed.Comments.FirstOrDefault());
            int rank = 1;
            foreach (Comment t in feed.Trends)
            {
                side.Add(Label($"{rank++}  {t.Text}", "trend", "wrap-text"));
            }

            return body;
        }

        private static VisualElement AudienceRail(VisualElement body, out VisualElement pulse)
        {
            VisualElement rail = Col("audience-rail");
            pulse = Col("panel", "pulse-panel");
            rail.Add(pulse);
            VisualElement trends = Panel("热搜");
            rail.Add(trends);
            body.Add(rail);
            return trends;
        }

        private void RenderPulse(VisualElement panel, IEnumerable<(string Channel, string Text, List<string> Facts)> source, Comment? top)
        {
            var items = source.ToList();
            panel.Clear();
            panel.Add(Label("观众声场   /   反馈条数", "panel-title"));
            var counts = new[] { 0, 0, 0 };
            var topics = new Dictionary<string, List<string>>();
            foreach (var item in items)
            {
                int channel = item.Channel switch { "danmaku" or "d" => 0, "comment" or "c" => 1, _ => 2 };
                counts[channel]++;
                foreach (string fact in item.Facts.Distinct())
                {
                    string name = RefLabel(fact);
                    if (name == fact || name == "作品" || name == "本话") continue;
                    if (!topics.TryGetValue(name, out var quotes)) topics[name] = quotes = new List<string>();
                    quotes.Add(item.Text);
                }
            }

            VisualElement header = Row("pulse-head");
            VisualElement ring = Col("pulse-ring");
            ring.Add(Label(items.Count.ToString(), "readout-number"));
            ring.generateVisualContent += context =>
            {
                var pen = context.painter2D;
                var center = new UnityEngine.Vector2(48, 48);
                void Arc(float radius, float width, float start, float end, UnityEngine.Color color)
                {
                    pen.BeginPath();
                    pen.strokeColor = color;
                    pen.lineWidth = width;
                    pen.Arc(center, radius, start, end);
                    pen.Stroke();
                }
                Arc(36, 9, 0, 360, new UnityEngine.Color32(45, 68, 96, 255));
                var colors = new UnityEngine.Color32[] { new(98,230,223,255), new(255,199,107,255), new(195,161,255,255) };
                float start = 0;
                for (int index = 0; index < counts.Length; index++)
                {
                    if (counts[index] == 0) continue;
                    float span = 360f * counts[index] / items.Count;
                    Arc(36, 9, start, start + span - Math.Min(3f, span / 4), colors[index]);
                    start += span;
                }
                for (int tick = 0; tick < 36; tick++) Arc(45, 2, tick * 10, tick * 10 + 3, new UnityEngine.Color32(108,147,180,255));
            };
            header.Add(ring);
            VisualElement legend = Col();
            legend.Add(Label($"弹幕   {counts[0]}", "pulse-blue"));
            legend.Add(Label($"评论   {counts[1]}", "pulse-gold"));
            legend.Add(Label($"热搜   {counts[2]}", "pulse-purple"));
            header.Add(legend);
            panel.Add(header);

            Label caption = Label(top != null && top.TemplateId != "ai" ? $"高赞评论   ▲ {top.Likes}" : "评论摘选", "plot-key");
            Label quote = Label(top?.Text ?? items.FirstOrDefault(item => item.Channel == "c").Text ?? "等待评论…", "comment");
            if (topics.Count > 0) panel.Add(Label("话题引用  /  点击切换原文", "small", "dim"));
            foreach (var topic in topics.OrderByDescending(pair => pair.Value.Count).Take(3))
            {
                int next = 0;
                var chip = new Button(() =>
                {
                    caption.text = $"{topic.Key}   {next + 1}/{topic.Value.Count}";
                    quote.text = topic.Value[next];
                    next = (next + 1) % topic.Value.Count;
                }) { text = $"{topic.Key}  ×{topic.Value.Count}" };
                chip.AddToClassList("pulse-chip");
                panel.Add(chip);
            }
            caption.AddToClassList("wrap-text");
            panel.Add(caption);
            panel.Add(quote);
        }

        /// <summary>
        /// 热度块（v0.23.2，看板 / 宣传页 / 报表 / 完结结算共用，数字同源）：
        /// 期待（从哪来）· 首话 → 现在 / 最终观众；宣传带来的首话观众；最近一话口碑为什么涨跌；破圈档位。
        /// 知名度、盘子、付费意愿这些中间量不出现。
        /// </summary>
        private VisualElement HeatBlock(GameState s, AnimeWork work)
        {
            VisualElement box = Col();
            string heat = ScoreText.Heat(s, work);
            if (heat.Length == 0)
            {
                return box;
            }

            string sources = ScoreText.HypeSources(s, work);
            box.Add(Label(heat + (sources.Length > 0 ? "（期待来自：" + sources + "）" : ""), "dim", "wrap-text"));
            string gain = ScoreText.PromotionGain(s, work);
            if (gain.Length > 0)
            {
                box.Add(Label(gain, "dim", "small"));
            }

            Episode? last = work.Episodes.Where(e => e.Viewers > 0).OrderByDescending(e => e.AirSlot).FirstOrDefault();
            if (last != null && !work.Evaluated)
            {
                string reasons = ScoreText.WomReasons(last);
                if (reasons.Length > 0)
                {
                    box.Add(Label($"口碑 → 下一话 {ScoreText.Pct(last.ViewerChange)}：{reasons}", last.ViewerChange >= 0 ? "good" : "bad", "small", "wrap-text"));
                }
            }

            string breakout = ScoreText.Breakout(work.Promotion?.Breakout ?? 0);
            if (breakout.Length > 0)
            {
                box.Add(Label("破圈：" + breakout, (work.Promotion?.Breakout ?? 0) >= 400 ? "good" : "dim", "small"));
            }

            // v0.27：同季排名（按首话观众，和本季所有对手新番比；只显示）。
            (int rank, int total) = CompetitionSystem.SeasonRank(s, work);
            if (total > 1)
            {
                box.Add(Label($"本季第 {rank} 名 / 共 {total} 部（按首话观众）", rank <= 3 ? "good" : "dim", "small"));
            }

            return box;
        }

        private int _heatPickEpisodeId;

        /// <summary>热度曲线（v0.20）：每话一根柱子，高度按本作最高观众归一，柱下写万人数。v0.23.2：点柱子看这一话口碑为什么涨跌。</summary>
        private VisualElement HeatCurve(List<Episode> aired)
        {
            VisualElement wrap = Col();
            wrap.Add(HeatBars(aired));
            Episode? picked = aired.Find(e => e.EpisodeId == _heatPickEpisodeId);
            if (picked != null)
            {
                string reasons = ScoreText.WomReasons(picked);
                string name = picked.EpisodeNo == 0 ? "总集篇" : $"第 {picked.EpisodeNo} 话";
                wrap.Add(Label($"{name} 观众 {ScoreText.Viewers(picked.Viewers)} · 口碑 → 下一话 {ScoreText.Pct(picked.ViewerChange)}" +
                    (reasons.Length > 0 ? "：" + reasons : "（旧存档没有记录原因）"), "small", "wrap-text"));
            }
            else
            {
                wrap.Add(Label("点柱子看这一话口碑为什么涨 / 跌。", "dim", "small"));
            }

            return wrap;
        }

        private VisualElement HeatBars(List<Episode> aired)
        {
            long peak = Math.Max(1, aired.Max(e => e.Viewers));
            VisualElement chart = Row("audience-plot");
            chart.style.alignItems = Align.FlexEnd;
            // v0.22.1：固定高度装不下「柱 + 两行字」，柱子往上溢出盖住上一行文字 → 高度放够、不许被压缩。
            chart.style.height = 150;
            chart.style.flexShrink = 0;
            chart.style.marginTop = 6;
            chart.style.marginLeft = 16;
            foreach (Episode e in aired)
            {
                VisualElement col = Col("audience-point");
                col.style.alignItems = Align.Center;
                col.style.justifyContent = Justify.FlexEnd;
                col.style.width = 54;
                col.style.flexGrow = 1;
                col.style.flexShrink = 0;
                col.tooltip = $"第 {e.EpisodeNo} 话 · {e.Viewers:N0} 人 · 点击查看口碑";
                VisualElement bar = new VisualElement();
                bar.style.width = 32;
                bar.style.height = (float)(94.0 * e.Viewers / peak) + 2;
                bar.style.backgroundColor = e.ViewerChange >= 0 ? new UnityEngine.Color(0.36f, 0.66f, 0.45f) : new UnityEngine.Color(0.75f, 0.42f, 0.38f);
                col.Add(bar);
                col.Add(Label($"{e.Viewers / 10000}", "small"));
                col.Add(Label(e.EpisodeNo == 0 ? "总" : $"#{e.EpisodeNo}", "small", "dim"));
                int eid = e.EpisodeId;
                col.name = $"heat-bar-{eid}";
                col.RegisterCallback<ClickEvent>(_ =>
                {
                    _heatPickEpisodeId = _heatPickEpisodeId == eid ? 0 : eid;
                    Refresh();
                });
                if (eid == _heatPickEpisodeId)
                {
                    bar.style.borderTopWidth = bar.style.borderBottomWidth = bar.style.borderLeftWidth = bar.style.borderRightWidth = 2;
                    bar.style.borderTopColor = bar.style.borderBottomColor = bar.style.borderLeftColor = bar.style.borderRightColor = UnityEngine.Color.white;
                }

                chart.Add(col);
            }

            var viewport = new ScrollView(ScrollViewMode.Horizontal) { verticalScrollerVisibility = ScrollerVisibility.Hidden };
            viewport.style.height = 182;
            viewport.style.flexShrink = 0;
            viewport.Add(chart);
            return viewport;
        }

        private VisualElement BuildReport()
        {
            GameState s = _session.State;
            VisualElement page = Col();
            page.Add(Label("报表", "h1"));
            VisualElement summary = Row("wrap");
            summary.Add(Readout("可用资金", $"¥{s.Funds:N0}万", s.Funds < 0 ? "bad" : "good"));
            summary.Add(Readout("每周工资", $"{s.Employees.Sum(employee => (long)employee.WeeklySalary):N0}万", ""));
            summary.Add(Readout("作品到账合计", $"{s.Works.Sum(work => work.Revenue):N0}万", "good"));
            summary.Add(Readout("完结作品", $"{s.Works.Count(work => work.Evaluated)} / {s.Works.Count}", ""));
            page.Add(summary);
            VisualElement credit = Panel("信贷与周转");
            string bank = EventText.Bank(s); // v0.29：信用评级 = 工作室星级
            if (bank.Length > 0)
            {
                credit.Add(Label(bank, BankSystem.OverLimit(s) ? "warn" : "dim", "wrap-text"));
                credit.Add(Label("钱不够时自动向银行透支（有钱进账先还）；欠款超出额度就不能立项、招人、下单，连续超额 " +
                    $"{s.Data.Balance.Bank.BankruptWeeks} 周破产。额度 = 资产（现金 + 待回款 + 在制作品投入 + 房间设施）× 星级比例。", "dim", "small", "wrap-text"));
            }
            if (bank.Length > 0) page.Add(credit);
            if (s.Works.Count == 0) page.Add(Label("立项后，这里会显示每部作品的投入、回款和收视表现。", "dim", "wrap-text"));
            foreach (AnimeWork w in s.Works)
            {
                VisualElement money = Panel($"《{w.Title}》" + (w.Evaluated ? $"    评价 {EventText.Grade(w.Evaluation)}（{w.Evaluation}）" : ""));
                page.Add(money);
                long profit = EconomySystem.ProjectedProfit(w);
                long scale = Math.Max(1L, Math.Max(w.Cost, w.Revenue));
                VisualElement finances = Row("wrap");
                finances.Add(Readout("累计成本", $"{w.Cost:N0}万", "", w.Cost, scale));
                finances.Add(Readout("实际到账", $"{w.Revenue:N0}万", "good", w.Revenue, scale));
                finances.Add(Readout("预计利润", $"{profit:N0}万", profit < 0 ? "bad" : "good"));
                money.Add(finances);
                money.Add(Label($"完结收益 {w.CompletionRevenueTotal:N0}万 · 已到 {w.CompletionRevenuePaid:N0}万", "dim", "wrap-text"));
                string heat = ScoreText.Heat(s, w);
                if (heat.Length > 0)
                {
                    // v0.20：热度、分渠道收入、每话观众曲线（万人）。v0.23.2：热度块与看板 / 宣传页同源。
                    VisualElement block = HeatBlock(s, w);
                    block.style.marginLeft = 16;
                    money.Add(block);
                    money.Add(Label("　" + ScoreText.Channels(w), "dim", "wrap-text"));
                    string audience = ScoreText.Audience(s, w); // v0.22
                    if (audience.Length > 0)
                    {
                        Label seen = Label("　" + audience, "dim", "wrap-text");
                        seen.style.flexShrink = 0;
                        money.Add(seen);
                    }
                    List<Episode> aired = w.Episodes.Where(e => e.Viewers > 0).OrderBy(e => e.AirSlot).ToList();
                    if (aired.Count > 0)
                    {
                        money.Add(Label("分话观众（万人）    /    点选柱子查看口碑变化", "plot-key"));
                        money.Add(HeatCurve(aired));
                    }
                }
            }

            var details = new Foldout { text = "制作明细与指纹验证", value = _reportDetails };
            details.RegisterValueChangedCallback(change => _reportDetails = change.newValue);
            VisualElement debug = Panel("每话每工序 已做/总量（点数）· 质量");
            foreach (AnimeWork w in s.Works.Where(w => !w.Evaluated))
            {
                debug.Add(Label($"《{w.Title}》", "panel-title"));
                foreach (Episode ep in w.Episodes.OrderBy(e => e.AirSlot))
                {
                    string cells = string.Join("  ", ep.Processes.Select(p => $"{s.Data.GetProcess(p.ProcessId)?.Name} 工作量 {p.WorkloadDone}/{p.WorkloadTotal} · 质量 {(p.IsCompleted ? p.Quality.ToString() : "－")}"));
                    debug.Add(Label($"#{ep.EpisodeNo} {cells}", "small", "wrap-text"));
                }
            }

            debug.Add(Button("计算黄金场景指纹（与控制台对照）", () =>
            {
                Fingerprints fp = GoldenScenario.Compute(GoldenScenario.Run(_session.Data));
                _fingerprint = $"rng {fp.Rng.Substring(0, 12)}… curves {fp.Curves.Substring(0, 12)}… snapshot {fp.Snapshot.Substring(0, 12)}…";
                Refresh();
            }));
            if (_fingerprint.Length > 0) debug.Add(Label(_fingerprint, "dim", "small"));
            debug.Add(Label($"种子 {s.WorldSeed} · 存档 {GameSession.SavePath}", "dim", "small"));
            details.Add(debug);
            page.Add(details);
            return page;
        }

        private bool _reportDetails;

        private static VisualElement Readout(string title, string value, string tone, long amount = 0, long scale = 0)
        {
            VisualElement tile = Col("readout");
            tile.Add(Label(title, "dim", "small"));
            tile.Add(Label(value, "readout-number", tone, "wrap-text"));
            if (scale > 0) tile.Add(Bar((int)(1000.0 * amount / scale), 150, tone == "good" ? "fill-good" : "fill-warn"));
            return tile;
        }
    }
}
