using System;
using System.Collections.Generic;
using AnimeStudio.Core.Content;
using AnimeStudio.Core.Sim;
using UnityEngine;
using UnityEngine.UIElements;
using static AnimeStudio.Unity.UiKit;

namespace AnimeStudio.Unity
{
    public enum Page { Dashboard, Plan, Board, Team, Voice, Department, Cilicili, Report, Library, Promotion, Talent, Industry, Research, Merch }

    /// <summary>
    /// W9 原型界面：每次状态变化整页重建（数据量小，够快）。只读 Session.State，改状态一律走 Session.Apply / AdvanceWeek。
    /// 各页面见 GameUI.*.cs。
    /// </summary>
    public sealed partial class GameUI
    {
        private readonly VisualElement _root;
        private readonly GameSession _session;
        private Page _page = Page.Dashboard;
        private ScrollView? _contentScroll;
        private Vector2 _scroll;
        private bool _showDetail;

        /// <summary>F1.5 时间线与占位舞台；null = W9 老界面（点击测试、自动截图）。</summary>
        private readonly Timeline? _timeline;
        private readonly StudioStage? _stage;
        private Label? _fundsLabel;
        private VisualElement? _weekFill;
        private readonly List<Button> _speedButtons = new List<Button>();

        public GameUI(VisualElement root, GameSession session, Timeline? timeline = null)
        {
            _root = root;
            _session = session;
            _timeline = timeline;
            if (timeline != null)
            {
                _stage = new StudioStage(session, timeline);
            }

            _root.AddToClassList("root");
            StyleSheet? sheet = Resources.Load<StyleSheet>("UI/Game");
            if (sheet != null)
            {
                _root.styleSheets.Add(sheet);
            }
        }

        public Page CurrentPage => _page;

        public void Go(Page page)
        {
            if (_page != page)
            {
                _scroll = Vector2.zero;
            }

            bool entering = _page != page;
            _page = page;
            Refresh();
            if (entering && _contentScroll != null && _timeline != null)
            {
                ScrollView content = _contentScroll;
                content.AddToClassList("page-enter");
                content.schedule.Execute(() => content.RemoveFromClassList("page-enter")).StartingIn(16);
            }
        }

        public void Refresh()
        {
            if (_contentScroll != null)
            {
                _scroll = _contentScroll.scrollOffset;
            }

            _root.Clear();
            _contentScroll = null;
            if (!_session.Started)
            {
                _root.Add(BuildTitle());
                return;
            }

            _root.Add(BuildTopBar());
            VisualElement body = Row("grow");
            body.style.alignItems = Align.Stretch;
            body.Add(BuildNav());

            _contentScroll = new ScrollView(ScrollViewMode.Vertical);
            _contentScroll.AddToClassList("content");
            _contentScroll.Add(BuildPage());
            body.Add(_contentScroll);
            body.Add(BuildLog());
            _root.Add(body);

            Vector2 restore = _scroll;
            _contentScroll.schedule.Execute(() => { if (_contentScroll != null) _contentScroll.scrollOffset = restore; });

            VisualElement? overlay = BuildOverlay();
            if (overlay != null)
            {
                _root.Add(overlay);
            }
        }

        private VisualElement BuildPage() => _page switch
        {
            Page.Plan => BuildPlan(),
            Page.Board => BuildBoard(),
            Page.Team => BuildTeam(),
            Page.Voice => BuildVoice(),
            Page.Department => BuildDepartment(),
            Page.Cilicili => BuildCilicili(),
            Page.Report => BuildReport(),
            Page.Library => BuildLibrary(),
            Page.Promotion => BuildPromotion(),
            Page.Talent => BuildTalent(),
            Page.Industry => BuildIndustry(),
            Page.Research => BuildResearch(),
            Page.Merch => BuildMerch(),
            _ => BuildDashboard(),
        };

        private VisualElement BuildTopBar()
        {
            var s = _session.State;
            VisualElement bar = Row("topbar");
            bar.Add(Label(_session.StudioName, "studio"));
            bar.Add(Label($"{GameClock.GetDate(s.WeekIndex, s.StartYear)}（W{s.WeekIndex}）"));
            long funds = _timeline?.DisplayFunds() ?? s.Funds;
            _fundsLabel = Label($"资金 ¥{funds:N0}万", funds < 0 ? "funds-neg" : "good");
            bar.Add(_fundsLabel);
            if (BankSystem.Enabled(s))
            {
                // v0.29：银行额度一直看得到；超额时标红并写还剩几周破产。
                long limit = BankSystem.Limit(s);
                string credit = s.Bankrupt ? "已破产"
                    : BankSystem.OverLimit(s) ? $"超出额度 {limit:N0}万 · 再 {Math.Max(0, s.Data.Balance.Bank.BankruptWeeks - s.OverLimitWeeks)} 周破产"
                    : $"银行额度 {limit:N0}万";
                bar.Add(Label(credit, s.Bankrupt || BankSystem.OverLimit(s) ? "funds-neg" : "dim"));
            }
            if (_timeline != null)
            {
                // F1.5：周进度 + 暂停 / 三档倍速（倍速只改时间推进与冒字频率，小人动作不加快）
                VisualElement track = El("week-track");
                _weekFill = El("week-fill");
                track.Add(_weekFill);
                bar.Add(track);
                _speedButtons.Clear();
                foreach ((int speed, string text) in new[] { (0, "暂停"), (1, "1x"), (2, "2x"), (4, "4x") })
                {
                    int v = speed;
                    Button b = Button(text, () => { _timeline.SetSpeed(v); SyncTopBar(); }, "speed");
                    b.viewDataKey = speed.ToString();
                    _speedButtons.Add(b);
                    bar.Add(b);
                }

                SyncTopBar();
            }

            bar.Add(Spacer());

            Button next = Button("下一周 ▶", () => { _session.AdvanceWeek(); Refresh(); });
            Button run = Button("播到有事 ▶▶", () => { _session.PlayUntilEvent(); Refresh(); }, "primary");
            next.SetEnabled(_session.Sim.CanAdvance);
            run.SetEnabled(_session.Sim.CanAdvance);
            bar.Add(next);
            bar.Add(run);
            bar.Add(Toggle("播出卡", _session.ShowAiringCards, v => _session.ShowAiringCards = v));
            bar.Add(Button("存档", () => { _session.Save(); Refresh(); }));
            Button load = Button("读档", () => { _session.Load(); Refresh(); });
            load.SetEnabled(GameSession.HasSave);
            bar.Add(load);
            return bar;
        }

        /// <summary>每帧（Boot.Update）：推进时间线、更新顶栏数字和舞台；换周 / 弹窗时整页重建。</summary>
        public void Tick(float dt)
        {
            TickAi(dt);
            TickAdvisor(dt);
            if (_timeline == null || !_session.Started)
            {
                return;
            }

            bool hadModal = _session.NeedsAttention;
            _timeline.Tick(dt);
            if (_timeline.NeedRefresh || hadModal != _session.NeedsAttention)
            {
                _timeline.NeedRefresh = false;
                // 换周时企划 / 声优 / 宣传这类正在填表的页面不重建（会关掉下拉、丢掉输入焦点），只有弹窗才强制重建
                bool form = _page == Page.Plan || _page == Page.Voice || _page == Page.Promotion || _page == Page.Merch;
                if (!form || _session.NeedsAttention || hadModal) Refresh();
            }

            SyncTopBar();
            _stage?.Tick(dt);
        }

        private void SyncTopBar()
        {
            if (_timeline == null)
            {
                return;
            }

            long funds = _timeline.DisplayFunds();
            if (_fundsLabel != null)
            {
                _fundsLabel.text = $"资金 ¥{funds:N0}万";
                _fundsLabel.EnableInClassList("funds-neg", funds < 0);
                _fundsLabel.EnableInClassList("good", funds >= 0);
            }

            if (_weekFill != null) _weekFill.style.width = Length.Percent(Mathf.Clamp01(_timeline.Progress) * 100f);
            foreach (Button b in _speedButtons)
            {
                b.EnableInClassList("speed-on", b.viewDataKey == _timeline.Speed.ToString());
            }
        }

        private static readonly (Page Page, string Name)[] NavItems =
        {
            (Page.Dashboard, "工作室"), (Page.Library, "作品库"), (Page.Plan, "企划"), (Page.Board, "生产看板"), (Page.Team, "团队"), (Page.Talent, "人才市场"),
            (Page.Voice, "声优"), (Page.Promotion, "宣传"), (Page.Department, "专业部门"), (Page.Merch, "周边"), (Page.Research, "研究"), (Page.Industry, "业界"), (Page.Cilicili, "cilicili"), (Page.Report, "报表"),
        };

        private VisualElement BuildNav()
        {
            VisualElement nav = Col("nav");
            foreach ((Page page, string name) in NavItems)
            {
                Page target = page;
                Button b = Button(name, () => Go(target));
                if (page == _page)
                {
                    b.AddToClassList("nav-active");
                }

                nav.Add(b);
            }

            return nav;
        }

        private VisualElement BuildLog()
        {
            VisualElement log = Col("log");
            VisualElement head = Row();
            head.Add(Label("消息", "panel-title"));
            head.Add(Spacer());
            head.Add(Toggle("细节", _showDetail, v => { _showDetail = v; Refresh(); }));
            log.Add(head);

            var scroll = new ScrollView(ScrollViewMode.Vertical);
            scroll.style.flexGrow = 1;
            int shown = 0;
            for (int i = _session.Log.Count - 1; i >= 0 && shown < 120; i--)
            {
                LogEntry entry = _session.Log[i];
                if (entry.Level == MessageLevel.Detail && !_showDetail)
                {
                    continue;
                }

                scroll.Add(Label($"W{entry.Week} {entry.Text}", "lv-" + entry.Level));
                shown++;
            }

            log.Add(scroll);
            return log;
        }
    }
}
