using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using AnimeStudio.Core.Ai;
using AnimeStudio.Core.Content;
using AnimeStudio.Core.Model;
using UnityEngine;
using UnityEngine.UIElements;
using static AnimeStudio.Unity.UiKit;

namespace AnimeStudio.Unity
{
    /// <summary>
    /// cilicili 的 AI 观众：点「让 AI 观众看这一话」后，模型回复按行流式刷进评论区。
    /// 线程：网络回调在后台线程，只往队列里放；Tick（主线程）取出来再改界面。
    /// 每话只生成一次，结果留在内存里（不进存档），切页回来还在。
    /// </summary>
    public sealed partial class GameUI
    {
        private sealed class AiRun
        {
            public readonly List<AiLine> Lines = new List<AiLine>();
            public readonly ConcurrentQueue<AiLine> Incoming = new ConcurrentQueue<AiLine>();
            public volatile bool Done;
            public AiFeedResult? Result;
            public string Status = "AI 观众正在看这一话…";
            public float Elapsed;
        }

        private const string ResetMarker = "reset";

        private readonly Dictionary<int, AiRun> _aiRuns = new Dictionary<int, AiRun>();
        private AiAudience? _aiAudience;
        private IChatClient? _aiClient;
        private string _aiModel = string.Empty;
        private string _aiProblem = string.Empty;
        private string _aiSource = string.Empty;
        private bool _aiInit;

        // 正在显示的那一话的界面元素：新行直接追加，不整页重建
        private VisualElement? _aiDanmakuBox;
        private VisualElement? _aiCommentBox;
        private VisualElement? _aiTrendBox;
        private VisualElement? _aiPulse;
        private bool _resultShown;
        private Label? _aiStatusLabel;
        private VisualElement? _aiThinkBox;
        private int _aiShownEpisode;
        private readonly List<(VisualElement Node, VisualElement? Link)> _aiPhaseNodes = new List<(VisualElement, VisualElement?)>();

        private void InitAi()
        {
            if (_aiInit)
            {
                return;
            }

            _aiInit = true;
            string dataDir = GameSession.DataPath;
            // 编辑器里读仓库根的 .env，录制结果写回仓库 data/ai/replay（可以提交）；打包版读 exe 旁边的 .env
            string projectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
            string repoRoot = Path.GetFullPath(Path.Combine(projectRoot, ".."));
            AiConfig config = AiConfig.FromEnvironment(dataDir, Path.Combine(repoRoot, ".env"), Path.Combine(projectRoot, ".env"));
            if (Application.isEditor && Environment.GetEnvironmentVariable("STUDIO_AI_CACHE") == null)
            {
                config.CacheDir = Path.Combine(repoRoot, "data", "ai", "replay");
            }

            if (config.Mode == "off" && Directory.Exists(config.CacheDir))
            {
                config.Mode = "replay"; // 没有配置时默认回放：评委机器开箱即可看到录好的 AI 观众
            }

            IChatClient? client = config.CreateClient(out string? problem);
            _aiProblem = problem ?? string.Empty;
            _aiClient = client;
            _aiModel = config.Model;
            if (client != null)
            {
                _aiSource = client.Source;
                _aiAudience = new AiAudience(client, config.Model, AiAudience.LoadSystemPrompt(dataDir));
            }
        }

        /// <summary>评论区：已经让 AI 看过的话显示 AI 结果，否则显示模板评论 + 「让 AI 观众看」按钮。</summary>
        private VisualElement BuildEpisodeFeed(GameState s, AnimeWork work, Episode episode)
        {
            InitAi();
            VisualElement page = Col();
            _aiShownEpisode = episode.EpisodeId;
            _aiDanmakuBox = _aiCommentBox = _aiTrendBox = _aiThinkBox = null;
            _aiStatusLabel = null;

            if (!_aiRuns.TryGetValue(episode.EpisodeId, out AiRun? run))
            {
                VisualElement bar = Row();
                if (_aiAudience != null)
                {
                    bar.Add(Button("让 AI 观众看这一话", () => StartAi(s, work, episode), "primary"));
                    bar.Add(Label($"  {_aiSource}：模型只根据本话的模拟事实写弹幕，每条都标注依据", "dim", "small"));
                }
                else
                {
                    bar.Add(Label($"AI 观众未启用（{_aiProblem}）。下面是模板评论。", "dim", "small"));
                }

                page.Add(bar);
                page.Add(BuildFeed(CommentGenerator.ForEpisode(s, work, episode)));
                return page;
            }

            _aiStatusLabel = Label(run.Status, "dim", "small");
            page.Add(_aiStatusLabel);

            page.Add(BuildAudienceSignal(s, work, episode));
            page.Add(BuildAiPipeline());

            _aiThinkBox = Panel("AI 思考");
            page.Add(_aiThinkBox);

            VisualElement body = Row();
            body.style.alignItems = Align.FlexStart;
            VisualElement main = Col("grow");
            string scene = CommentGenerator.SceneFor(s, work, episode);
            VisualElement video = Panel(scene.Length > 0 ? $"名场面：{scene}" : "视频");
            video.AddToClassList("video-panel");
            // 演示：弹幕在画面里从右往左飘，下面再按到达顺序列一遍（悬停看依据）
            main.style.flexBasis = 0;
            video.Add(Player(NewDanmakuScreen()));
            _aiDanmakuBox = Row("wrap");
            _danmakuSource = _aiDanmakuBox;
            video.Add(_aiDanmakuBox);
            main.Add(video);
            _aiCommentBox = Panel("评论");
            main.Add(_aiCommentBox);
            body.Add(main);
            _aiTrendBox = AudienceRail(body, out _aiPulse);
            _resultShown = false;
            page.Add(body);

            foreach (AiLine line in run.Lines)
            {
                AppendAiLine(line);
            }

            RefreshPulse(run);

            return page;
        }

        private void RefreshPulse(AiRun run)
        {
            if (_aiPulse == null) return;
            if (run.Done && run.Incoming.IsEmpty && run.Result != null)
            {
                ShowAiResult(run);
                _resultShown = true;
                var feed = run.Result.Feed;
                RenderPulse(_aiPulse, feed.All().Select(item => (item.Channel, item.Text, item.Facts)), feed.Comments.FirstOrDefault());
                return;
            }
            RenderPulse(_aiPulse, run.Lines.Where(line => line.Channel != AiLine.Mood)
                .Select(line => (line.Channel, line.Text, line.Refs)), null);
        }

        private VisualElement BuildAiPipeline()
        {
            _aiPhaseNodes.Clear();
            VisualElement panel = Panel("观众分析流程");
            panel.AddToClassList("ai-pipeline-panel");
            VisualElement track = Row("wrap", "ai-pipeline");
            string[] phases = { "事实读取", "观众采样", "观点归纳", "结论生成" };
            for (int index = 0; index < phases.Length; index++)
            {
                VisualElement node = Col("ai-phase");
                node.Add(Label("●", "ai-phase-dot"));
                node.Add(Label(phases[index], "ai-phase-label"));
                track.Add(node);
                VisualElement? link = index < phases.Length - 1 ? El("ai-phase-link") : null;
                if (link != null) track.Add(link);
                _aiPhaseNodes.Add((node, link));
            }

            panel.Add(track);
            panel.Add(Label("流式结果会按证据进入顺序点亮，不代表模型修改游戏数值。", "dim", "small"));
            UpdateAiPipeline(0, false);
            return panel;
        }

        private void UpdateAiPipeline(int lineCount, bool done)
        {
            if (_aiPhaseNodes.Count == 0)
            {
                return;
            }

            int active = done ? 4 : lineCount == 0 ? 1 : lineCount < 3 ? 2 : 3;
            for (int i = 0; i < _aiPhaseNodes.Count; i++)
            {
                var (node, link) = _aiPhaseNodes[i];
                bool complete = i < active - 1 || done;
                node.EnableInClassList("phase-done", complete);
                link?.EnableInClassList("phase-done", complete);
                node.EnableInClassList("phase-active", !done && i == active - 1);
            }
        }

        private VisualElement BuildAudienceSignal(GameState s, AnimeWork work, Episode episode)
        {
            VisualElement panel = Panel("实时观众信号");
            panel.AddToClassList("ai-signal-panel");
            VisualElement cards = Row("wrap", "ai-signal-cards");
            int viewers = Mathf.Clamp((int)Math.Min(episode.Viewers / 1000L, 1000L), 0, 1000);
            int quality = Mathf.Clamp(episode.OverallQuality, 0, 100);
            int hype = Mathf.Clamp(work.Hype / 10, 0, 100);
            AddAudienceSignal(cards, "本话收视", episode.Viewers > 0 ? ScoreText.Viewers(episode.Viewers) : "等待播出", viewers, "fill-accent");
            AddAudienceSignal(cards, "期待温度", $"{hype}%", hype, "fill-good");
            AddAudienceSignal(cards, "制作质量", quality > 0 ? $"{quality} / 100" : "未结算", quality, quality >= 70 ? "fill-good" : "fill-warn");
            panel.Add(cards);
            panel.Add(Label("AI 会把这些信号与弹幕、热搜和剧情事实交叉比对，不直接修改模拟结果。", "dim", "small", "wrap-text"));
            return panel;
        }

        private static void AddAudienceSignal(VisualElement parent, string title, string value, int amount, string fill)
        {
            VisualElement card = Col("ai-signal-card");
            card.Add(Label(title, "dim", "small"));
            card.Add(Label(value, "ai-signal-value", "wrap-text"));
            card.Add(Bar(amount * 10, 180, fill));
            parent.Add(card);
        }

        private void StartAi(GameState s, AnimeWork work, Episode episode)
        {
            if (_aiAudience == null || _aiRuns.ContainsKey(episode.EpisodeId))
            {
                return;
            }

            var run = new AiRun();
            _aiRuns[episode.EpisodeId] = run;
            AiAudience audience = _aiAudience;
            // 读状态在主线程做完；后台线程只跑网络和解析，不碰 GameState，时间线照常走也安全
            AiJob job = audience.Prepare(s, work, episode);
            System.Threading.Tasks.Task.Run(async () =>
            {
                try
                {
                    run.Result = await audience.RunAsync(job, line => run.Incoming.Enqueue(line), CancellationToken.None,
                        () => run.Incoming.Enqueue(new AiLine { Channel = ResetMarker })); // 断流重试：主线程收到标记后清屏
                }
                catch (Exception e)
                {
                    run.Result = AiFeedResult.Fallback(job.Templates, job.Request.Key, e.Message);
                }
                finally
                {
                    run.Done = true;
                }
            });
            Refresh();
            if (_danmakuScreen != null) Cue(_danmakuScreen, "ON AIR", "观众信号接入", .5f);
        }

        /// <summary>主线程每帧：把后台收到的行搬进界面。</summary>
        private void TickAi(float dt)
        {
            if (_page == Page.Cilicili)
            {
                TickFlyingDanmaku(dt); // 模板页和 AI 页都飘
            }

            if (_aiPulse?.panel == null || !_aiRuns.TryGetValue(_aiShownEpisode, out AiRun? run) || _page != Page.Cilicili)
            {
                return;
            }

            UpdateAiPipeline(run.Lines.Count, run.Done);

            bool changed = false;
            while (run.Incoming.TryDequeue(out AiLine? line))
            {
                if (line.Channel == ResetMarker)
                {
                    run.Lines.Clear();
                    changed = true;
                    _aiThinkBox?.Clear();
                    _aiDanmakuBox?.Clear();
                    ClearFlyingDanmaku();
                    _aiCommentBox?.Clear();
                    _aiTrendBox?.Clear();
                    _aiTrendBox?.Add(Label("热搜", "panel-title"));
                    _aiThinkBox?.Add(Label("（上一次输出被截断，正在重新生成）", "warn", "small"));
                    continue;
                }

                run.Lines.Add(line);
                AppendAiLine(line);
                UpdateAiPipeline(run.Lines.Count, false);
                changed = true;
            }

            if (!run.Done)
            {
                run.Elapsed += dt;
                run.Status = $"AI 观众正在看这一话…（{run.Elapsed:0.0} 秒，已收到 {run.Lines.Count} 条）";
                if (_aiStatusLabel != null) _aiStatusLabel.text = run.Status;
            }
            if (changed || (run.Done && !_resultShown)) RefreshPulse(run);
        }

        private void AppendAiLine(AiLine line)
        {
            string refs = string.Join("、", line.Refs.Select(RefLabel));
            switch (line.Channel)
            {
                case AiLine.Mood:
                    _aiThinkBox?.Add(Label(line.Text, "wrap-text"));
                    break;
                case AiLine.Danmaku:
                    Label d = Label(line.Text, "danmaku");
                    d.tooltip = "依据：" + refs;
                    _aiDanmakuBox?.Add(d);
                    _danmakuWaiting.Enqueue((line.Text, false));
                    break;
                case AiLine.Comment:
                    VisualElement c = Col("comment");
                    c.Add(Label(line.Text, "wrap-text"));
                    c.Add(Label("依据：" + refs, "dim", "small"));
                    _aiCommentBox?.Add(c);
                    break;
                default:
                    _aiTrendBox?.Add(Label($"{_aiTrendBox.childCount}  {line.Text}", "trend", "wrap-text"));
                    break;
            }
        }

        private const float DanmakuSpeed = 170f;  // px/秒
        private const float DanmakuSpawnGap = 0.29f;
        private VisualElement? _danmakuScreen;
        private readonly List<(Label Label, float X)> _danmakuFlying = new List<(Label, float)>();
        private readonly Queue<(string Text, bool Template)> _danmakuWaiting = new Queue<(string, bool)>();
        private float _danmakuGap;
        private int _danmakuLane;
        private VisualElement? _danmakuSource; // 飘完一轮后从这里的列表再取

        /// <summary>新建飘屏画面（背景是主视觉），旧画面上的弹幕作废。</summary>
        private VisualElement NewDanmakuScreen()
        {
            _danmakuScreen = El("danmaku-screen");
            _danmakuFlying.Clear();
            _danmakuWaiting.Clear();
            _danmakuGap = 0f;
            _danmakuLane = 0;
            _aiPulse = null;
            _danmakuSource = null;
            return _danmakuScreen;
        }

        private void ClearFlyingDanmaku()
        {
            foreach (var f in _danmakuFlying) f.Label.RemoveFromHierarchy();
            _danmakuFlying.Clear();
            _danmakuWaiting.Clear();
        }

        private void TickFlyingDanmaku(float dt)
        {
            if (_danmakuScreen == null || _danmakuScreen.panel == null)
            {
                return;
            }

            float width = _danmakuScreen.layout.width;
            if (float.IsNaN(width) || width < 10)
            {
                return; // 还没排版
            }

            PanShot(dt);
            bool highlight = _shotTime < 2.5f || _shotTime > 14f;
            if (_danmakuWaiting.Count == 0 && _danmakuSource != null &&
                (_danmakuFlying.Count == 0 || (highlight && _danmakuSource.childCount >= 5 && _danmakuFlying.Count < _danmakuSource.childCount)))
            {
                // 全部飘完：按列表再放一轮，画面一直有弹幕
                foreach (VisualElement e in _danmakuSource.Children())
                {
                    if (e is Label d && !_danmakuFlying.Any(active => active.Label.text == d.text))
                        _danmakuWaiting.Enqueue((d.text, d.ClassListContains("dim")));
                }
            }

            int lanes = Mathf.Clamp((int)(_danmakuScreen.layout.height - 60) / 33, 1, 12);
            bool firstFrame = _danmakuFlying.Count == 0 && _danmakuWaiting.Count >= 3;
            int burst = firstFrame ? Mathf.Min(lanes, highlight ? 5 : 3) : 1;
            _danmakuGap -= dt;
            for (int index = 0; index < burst && _danmakuWaiting.Count > 0 && _danmakuGap <= 0; index++)
            {
                _danmakuLane %= lanes;
                int top = 40 + _danmakuLane * 33;
                _danmakuLane = (_danmakuLane + 1) % lanes;
                bool busy = false;
                foreach (var previous in _danmakuFlying)
                {
                    if (previous.Label.style.top.value.value == top &&
                        (!(previous.Label.layout.width > 0) || previous.X + previous.Label.layout.width + 48 > width))
                    {
                        busy = true;
                        break;
                    }
                }
                if (busy) break;
                (string text, bool template) = _danmakuWaiting.Dequeue();
                Label l = Label(text, "danmaku-fly", template ? "danmaku-fly-template" : "danmaku-fly-ai");
                l.pickingMode = PickingMode.Ignore;
                l.style.top = top;
                if (!template && _danmakuLane % 5 == 2) l.AddToClassList("featured-line");
                float start = firstFrame ? width * (.05f + (index * 3 % 5) * .155f) : width;
                l.style.left = start;
                _danmakuScreen.Add(l);
                _danmakuFlying.Add((l, start));
                if (index == burst - 1 || _danmakuWaiting.Count == 0) _danmakuGap = highlight ? .16f : DanmakuSpawnGap;
            }

            for (int i = _danmakuFlying.Count - 1; i >= 0; i--)
            {
                (Label l, float x) = _danmakuFlying[i];
                x -= (DanmakuSpeed + 12f * ((l.style.top.value.value - 40) / 33 % 3)) * dt;
                float w = l.layout.width;
                if (!float.IsNaN(w) && x < -w - 4)
                {
                    l.RemoveFromHierarchy();
                    _danmakuFlying.RemoveAt(i);
                    continue;
                }

                l.style.left = x;
                _danmakuFlying[i] = (l, x);
            }
        }

        /// <summary>完成：写结果来源；失败时把模板评论填进空着的框。</summary>
        private void ShowAiResult(AiRun run)
        {
            AiFeedResult r = run.Result!;
            run.Status = r.UsedAi
                ? $"{r.Source}｜合格 {r.AiLines} 条，丢弃 {r.Dropped} 条（引用不到事实或格式不对），模板补 {r.TemplateFilled} 条弹幕｜{run.Elapsed:0.0} 秒"
                : $"AI 没能完成，已换成模板评论：{r.FallbackReason}";
            if (_aiStatusLabel != null)
            {
                _aiStatusLabel.text = run.Status;
                _aiStatusLabel.EnableInClassList("warn", !r.UsedAi);
            }

            if (_aiDanmakuBox == null || _aiDanmakuBox.childCount > run.Lines.Count(l => l.Channel == AiLine.Danmaku))
            {
                return; // 模板补的弹幕已经加过
            }

            IEnumerable<Comment> extra = r.UsedAi ? r.Feed.Danmaku.Where(c => c.TemplateId != "ai") : r.Feed.Danmaku;
            foreach (Comment c in extra)
            {
                Label l = Label(c.Text, "danmaku", "dim");
                l.tooltip = "模板弹幕";
                _aiDanmakuBox.Add(l);
                _danmakuWaiting.Enqueue((c.Text, true));
            }

            if (!r.UsedAi)
            {
                foreach (Comment c in r.Feed.Comments) _aiCommentBox?.Add(Label($"▲{c.Likes}  {c.Text}", "comment"));
                int rank = 1;
                foreach (Comment t in r.Feed.Trends) _aiTrendBox?.Add(Label($"{rank++}  {t.Text}", "trend", "wrap-text"));
            }
        }

        /// <summary>ref → 给玩家看的短名（"character:3" → 角色名）。</summary>
        private string RefLabel(string r)
        {
            GameState s = _session.State;
            int colon = r.IndexOf(':');
            string kind = colon > 0 ? r.Substring(0, colon) : r;
            string key = colon > 0 ? r.Substring(colon + 1) : string.Empty;
            int.TryParse(key, out int id);
            switch (kind)
            {
                case "character": return s.GetCharacter(id)?.Name ?? r;
                case "voice": return "声优 " + (s.GetVoiceActor(key)?.Name ?? key);
                case "element": return "题材 " + s.Data.Text.Name("element", key, s.Data.GetElement(key)?.Name ?? key);
                case "episode": return "本话";
                case "work": return "作品";
                default: return r;
            }
        }
    }
}
