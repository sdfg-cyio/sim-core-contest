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

            CommentFeed feed = episode != null ? CommentGenerator.ForEpisode(s, work, episode) : CommentGenerator.ForWork(s, work);
            page.Add(BuildFeed(feed));
            return page;
        }

        private static VisualElement BuildFeed(CommentFeed feed)
        {
            VisualElement body = Row();
            body.style.alignItems = Align.FlexStart;
            VisualElement main = Col("grow");
            VisualElement video = Panel(feed.Scene.Length > 0 ? $"名场面：{feed.Scene}" : "视频");
            VisualElement danmaku = Row("wrap");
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

            VisualElement side = Panel("热搜");
            side.style.width = 260;
            side.style.marginLeft = 10;
            int rank = 1;
            foreach (Comment t in feed.Trends)
            {
                side.Add(Label($"{rank++}  {t.Text}", "trend", "wrap-text"));
            }

            body.Add(side);
            return body;
        }

        private VisualElement BuildReport()
        {
            GameState s = _session.State;
            VisualElement page = Col();
            page.Add(Label("报表", "h1"));
            VisualElement money = Panel("收支");
            money.Add(Label($"资金 ¥{s.Funds:N0}万 · 每周工资合计 {s.Employees.Sum(e => (long)e.WeeklySalary)}万"));
            foreach (AnimeWork w in s.Works)
            {
                money.Add(Label($"《{w.Title}》 成本 {w.Cost}万 · 已到账 {w.Revenue}万 · 完结收益 {w.CompletionRevenueTotal}万（已到 {w.CompletionRevenuePaid}）· 预计利润 {EconomySystem.ProjectedProfit(w)}万" +
                    (w.Evaluated ? $" · 评价 {EventText.Grade(w.Evaluation)}（{w.Evaluation}）" : "")));
            }

            page.Add(money);

            VisualElement debug = Panel("调试：每话每工序 已做/总量（点数）· 质量");
            foreach (AnimeWork w in s.Works.Where(w => !w.Evaluated))
            {
                debug.Add(Label($"《{w.Title}》", "panel-title"));
                foreach (Episode ep in w.Episodes.OrderBy(e => e.AirSlot))
                {
                    string cells = string.Join("  ", ep.Processes.Select(p => $"{s.Data.GetProcess(p.ProcessId)?.Name} 工作量 {p.WorkloadDone}/{p.WorkloadTotal} · 质量 {(p.IsCompleted ? p.Quality.ToString() : "－")}"));
                    debug.Add(Label($"#{ep.EpisodeNo} {cells}", "small"));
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
            page.Add(debug);
            return page;
        }
    }
}
