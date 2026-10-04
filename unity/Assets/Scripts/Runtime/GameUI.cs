using System;
using AnimeStudio.Core.Content;
using AnimeStudio.Core.Sim;
using UnityEngine;
using UnityEngine.UIElements;
using static AnimeStudio.Unity.UiKit;

namespace AnimeStudio.Unity
{
    public enum Page { Dashboard, Plan, Board, Team, Voice, Department, Cilicili, Report, Library, Promotion, Talent }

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

        public GameUI(VisualElement root, GameSession session)
        {
            _root = root;
            _session = session;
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

            _page = page;
            Refresh();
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
            _ => BuildDashboard(),
        };

        private VisualElement BuildTopBar()
        {
            var s = _session.State;
            VisualElement bar = Row("topbar");
            bar.Add(Label(_session.StudioName, "studio"));
            bar.Add(Label($"{GameClock.GetDate(s.WeekIndex, s.StartYear)}（W{s.WeekIndex}）"));
            bar.Add(Label($"资金 ¥{s.Funds:N0}万", s.Funds < 0 ? "funds-neg" : "good"));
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

        private static readonly (Page Page, string Name)[] NavItems =
        {
            (Page.Dashboard, "工作室"), (Page.Library, "作品库"), (Page.Plan, "企划"), (Page.Board, "生产看板"), (Page.Team, "团队"), (Page.Talent, "人才市场"),
            (Page.Voice, "声优"), (Page.Promotion, "宣传"), (Page.Department, "专业部门"), (Page.Cilicili, "cilicili"), (Page.Report, "报表"),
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
