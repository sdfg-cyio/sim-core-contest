using System.Linq;
using AnimeStudio.Core.Content;
using AnimeStudio.Core.Data;
using AnimeStudio.Core.Model;
using AnimeStudio.Core.Sim;
using UnityEngine.UIElements;
using static AnimeStudio.Unity.UiKit;

namespace AnimeStudio.Unity
{
    /// <summary>弹窗：落下三选一 → 事件 → 完结结算 → 播出卡（按这个优先级一次只弹一个）。</summary>
    public sealed partial class GameUI
    {
        private string _sequelTitle = string.Empty;

        private VisualElement? BuildOverlay()
        {
            GameState s = _session.State;
            VisualElement? modal = null;
            if (s.PendingDecisions.Count > 0)
            {
                modal = BuildDecision(s, s.PendingDecisions[0]);
            }
            else if (_session.NextIncident() is PendingIncident incident)
            {
                modal = BuildIncident(s, incident);
            }
            else if (_session.EvaluatedQueue.Count > 0)
            {
                modal = BuildEvaluation(s, _session.EvaluatedQueue[0]);
            }
            else if (_session.ShowAiringCards && _session.AiredQueue.Count > 0)
            {
                modal = BuildAired(s, _session.AiredQueue[0]);
            }

            if (modal == null)
            {
                return null;
            }

            // 内容比窗口高时（完结结算行多）在弹窗内滚动，不再压扁重叠。
            VisualElement frame = El("modal-frame");
            ScrollView scroll = new ScrollView(ScrollViewMode.Vertical);
            scroll.AddToClassList("modal-scroll");
            scroll.Add(modal);
            frame.Add(scroll);
            VisualElement overlay = El("overlay");
            overlay.Add(frame);
            return overlay;
        }

        private VisualElement BuildDecision(GameState s, PendingDecision d)
        {
            VisualElement m = El("modal");
            CardSystem.TryFind(s, d.EpisodeId, out AnimeWork work, out Episode ep);
            m.Add(Label($"▲ 《{work?.Title}》第 {ep?.EpisodeNo} 话来不及了", "modal-title"));
            m.Add(Label($"交片这周只完成了 {EventText.Pct(d.Completion)}（要 70% 才能交）。怎么办？", "wrap-text"));
            void Choose(DropOption option)
            {
                _session.Apply(new ResolveDeadlineCommand { DecisionId = d.Id, Option = option });
                Refresh();
            }

            m.Add(Button("延期一周：这周播特番，本话和之后各话都往后推一周", () => Choose(DropOption.Delay), "choice"));
            m.Add(Button("插总集篇：总集篇顶上这个档，本话继续做", () => Choose(DropOption.Recap), "choice"));
            m.Add(Button("硬播未完成版：按时播，但质量和口碑会很难看", () => Choose(DropOption.Unfinished), "choice"));
            return m;
        }

        /// <summary>
        /// v0.28 事件弹窗：标题 + 「X月第Y周 · 下周起生效」→ 插图（Resources/IncidentArt/&lt;scene&gt;，没出图时占位框写画面描述）→ 正文 → 起因 →
        /// 选项（代价写在按钮上；条件不满足的灰掉并写原因）→ 稍后处理。
        /// </summary>
        private VisualElement BuildIncident(GameState s, PendingIncident p)
        {
            VisualElement m = El("modal");
            IncidentDef? def = s.Data.GetIncident(p.IncidentId);
            string title = p.Title.Length > 0 ? p.Title : def?.Title ?? p.IncidentId;
            VisualElement head = Row();
            head.Add(Label(title, "modal-title", "grow"));
            // 游戏按周计时：只写发生在哪一周，不写周几 / 钟点（时间刻只决定本周画面里的弹出先后）
            GameDate date = GameClock.GetDate(p.WeekIndex, s.StartYear);
            head.Add(Label($"{date.Month}月第{date.WeekOfMonth}周 · 下周起生效", "dim", "incident-tick"));
            m.Add(head);
            if (def != null)
            {
                m.Add(IncidentArt(def.Art));
            }

            if (p.Body.Length > 0)
            {
                m.Add(Label(p.Body, "wrap-text"));
            }

            if (p.Reason.Length > 0)
            {
                m.Add(Label($"起因：{p.Reason}", "dim", "small", "wrap-text"));
            }

            foreach (IncidentChoiceDef choice in def?.Choices ?? new System.Collections.Generic.List<IncidentChoiceDef>())
            {
                string cid = choice.Id;
                string tag = cid == def!.Default ? "（默认）" : "";
                // v0.29：事件的钱按年代成本结算，文案里的「N 万」也换成当年的数。
                string cost = EffectText.ScaleMoney(choice.Cost.Length > 0 ? choice.Cost : EffectText.DescribeAll(choice.Effects), EraSystem.CostFactor(s));
                string? blocked = IncidentSystem.Unavailable(s, p, choice);
                Button button = Button($"{choice.Text}{tag}：{cost}", () =>
                {
                    _session.Apply(new ResolveIncidentCommand { IncidentId = p.Id, ChoiceId = cid });
                    Refresh();
                }, "choice");
                if (blocked != null)
                {
                    button.SetEnabled(false);
                    button.text = $"{choice.Text}（{blocked}）";
                }

                m.Add(button);
            }

            m.Add(Button("稍后处理（下周自动按默认选项）", () => { _session.DeferredIncidents.Add(p.Id); Refresh(); }));
            return m;
        }

        /// <summary>事件插图：有 Resources/IncidentArt/&lt;scene&gt; 就显示图，没有就是占位框（画面描述），人物位以后叠捏人立绘。</summary>
        private static VisualElement IncidentArt(IncidentArtDef art)
        {
            VisualElement box = El("incident-art");
            UnityEngine.Texture2D? image = UnityEngine.Resources.Load<UnityEngine.Texture2D>("IncidentArt/" + art.Scene);
            if (image != null)
            {
                box.style.backgroundImage = new StyleBackground(image);
                box.AddToClassList("has-image");
            }
            else
            {
                box.Add(Label("［插图待绘］" + art.Prompt, "dim", "small", "wrap-text"));
            }

            return box;
        }

        private VisualElement BuildEvaluation(GameState s, int workId)
        {
            VisualElement m = El("modal");
            AnimeWork? work = _session.GetWork(workId);
            if (work == null)
            {
                _session.EvaluatedQueue.RemoveAt(0);
                return m;
            }

            m.Add(Label($"【完结】《{work.Title}》完结", "modal-title"));
            VisualElement top = Row();
            top.Add(Label(EventText.Grade(work.Evaluation), "grade"));
            VisualElement info = Col();
            // v0.31：作品分 / 各话汇总都是「和本季基准的比值」（‰），这里按百分比显示。
            info.Add(Label($"综合评价 {work.Evaluation} · 作品分 = 本季基准的 {(work.Benchmark > 0 ? work.Score * 100 / work.Benchmark : 0)}%"));
            info.Add(Label($"各话汇总 {work.AggregateScore / 10}%" +(work.ScoreFactors.Count == 0 ? "" : " · " + string.Join(" · ", ScoreText.Top(work.ScoreFactors, 5))), "dim", "wrap-text"));
            info.Add(Label($"作画稳定度 {work.AnimationStability}", "dim"));
            if (work.Hype > 0)
            {
                // v0.20：热度与三个收入渠道。
                info.Add(HeatBlock(s, work));
                info.Add(Label($"核心粉丝 {ScoreText.Viewers(work.CoreFans)}（最终观众里会掏钱、会等续作的人，评价越高越多）", "dim", "wrap-text"));
                info.Add(Label(ScoreText.Channels(work), "dim"));
                string audience = ScoreText.Audience(s, work); // v0.22：完结揭晓观众眼中的类型
                if (audience.Length > 0) info.Add(Label(audience, "wrap-text"));
            }

            // v0.27 试玩反馈 F1：到账和待回款分开写，玩家不会把「还没回完款」看成「亏了」。
            long pending = work.CompletionRevenueTotal - work.CompletionRevenuePaid;
            info.Add(Label($"成本 {work.Cost}万 · 已到账 {work.Revenue}万（账面 {work.Profit:+#;-#;0}万）"));
            if (pending > 0) info.Add(Label($"待回款 {pending}万：完结收益 {work.CompletionRevenueTotal}万，之后几周分期到账", "dim"));
            info.Add(Label($"预计利润 {EconomySystem.ProjectedProfit(work)}万（含待回款）", EconomySystem.ProjectedProfit(work) >= 0 ? "good" : "bad"));
            top.Add(info);
            m.Add(top);

            m.Add(Label("观众印象", "panel-title"));
            foreach (AudienceNote n in work.Impressions) m.Add(Label("★ " + AudienceSystem.Render(s, n), "wrap-text"));
            m.Add(Label("期待清单", "panel-title"));
            foreach (AudienceNote n in work.Expectations) m.Add(Label("◆ " + AudienceSystem.Render(s, n), "wrap-text"));
            m.Add(Label("角色人气", "panel-title"));
            foreach (Character c in PopularitySystem.RankCast(s, work).Take(4))
            {
                m.Add(Label($"{c.Name} {Stars(StarRatings.Character(s.Data.Balance, c))} 人气 {c.Popularity}"));
            }

            // v0.18：结算以「回到工作室」为主；续作只是可选项之一（企划箱 / IP 见 v0.20）。
            VisualElement main = Row();
            main.style.marginTop = 10;
            main.Add(Button("回到工作室", () => { _session.EvaluatedQueue.RemoveAt(0); _sequelTitle = string.Empty; Go(Page.Dashboard); }, "primary"));
            main.Add(Button("立项新企划", () => { _session.EvaluatedQueue.RemoveAt(0); _sequelTitle = string.Empty; _plan = null; Go(Page.Plan); }));
            m.Add(main);

            // v0.21：续作走企划页（来源预选为这个 IP），可以改话型卡、角色戏份；作品库里也能随时做续作。
            IpRecord? ip = s.GetIp(work.IpId);
            if (work.Commission != null)
            {
                // v0.26 承包：收入只有制作费和条款；版权在委托方。
                Commission c = work.Commission;
                m.Add(Label($"承包结项（{c.ClientName}）：制作费 {c.Paid} 万" + (c.ClauseNet != 0 ? $"，条款 {(c.ClauseNet > 0 ? "+" : "")}{c.ClauseNet} 万" : "") +
                    "。作品卖得好不好是委员会的事；版权在委托方，续作要等对方再来找。", "dim", "small", "wrap-text"));
            }

            if (ip != null && !ip.ClientOwned)
            {
                m.Add(Label($"IP《{ip.Name}》现在 {IpSystem.RatingName(s.Data.Balance, ip.TotalFans)} 级 · 粉丝 {ScoreText.Viewers(ip.TotalFans)}。做续作：沿用角色和题材，前作粉丝回流，声优要重新谈（换人粉丝会不满）。" +
                    "老观众拿上一季比：不比这部差就平稳落地（核心粉丝更多），做差了第一话就有人弃、整季评价也会被骂。",
                    "dim", "small", "wrap-text"));
                m.Add(Button("做第二季", () =>
                {
                    _session.EvaluatedQueue.RemoveAt(0);
                    _plan = PlanDraft.Sequel(s, ip);
                    _plan.Preweeks = NewGame.SuggestedPreweeks(_session.StartType);
                    Go(Page.Plan);
                }));
            }

            return m;
        }

        private VisualElement BuildAired(GameState s, int episodeId)
        {
            VisualElement m = El("modal");
            if (!CardSystem.TryFind(s, episodeId, out AnimeWork work, out Episode ep))
            {
                _session.AiredQueue.RemoveAt(0);
                return m;
            }

            string name = ep.EpisodeNo == 0 ? "总集篇" : $"第 {ep.EpisodeNo} 话「{EventText.TypeName(s, ep.EpisodeTypeId)}」";
            m.AddToClassList("modal-aired");
            if (_lastBroadcast != episodeId)
            {
                _lastBroadcast = episodeId;
                m.schedule.Execute(() => Cue(_root, "ON AIR    /    " + name, work.Title, 1f));
            }
            m.Add(Label($"【播出】《{work.Title}》{name} 播出了", "modal-title"));
            // 演示美术：左边主视觉，右边质量与因子；没有图时直接排在弹窗里
            VisualElement info = m;
            VisualElement keyArt = El("aired-art");
            if (Art(keyArt, "aired-key"))
            {
                VisualElement head = Row("aired-head");
                head.Add(keyArt);
                info = Col("grow");
                head.Add(info);
                m.Add(head);
            }

            if (ep.QualitySettled && ep.Quality.Count == 5)
            {
                // v0.27 试玩反馈 F3：声音 = 音响（声音维度）+ 声优（表演层），两者并排显示。
                int voice = ep.ScoreFactors.Where(f => f.Id == ScoreFactorIds.Voice).Sum(f => f.Value);
                info.Add(Label($"质量 {ep.OverallQuality} · 剧 {ep.Quality[0]} 演 {ep.Quality[1]} 画 {ep.Quality[2]} 景 {ep.Quality[3]} 音 {ep.Quality[4]}（声优表演 {ScoreText.Pct(voice)}）" +
                    (ep.GodAnimation ? " ★神作画" : ep.Breakdown ? " ×作画崩坏" : ""), "aired-quality", "wrap-text", ep.Breakdown ? "bad" : ep.GodAnimation ? "good" : ""));
                if (ep.ScoreFactors.Count > 0)
                {
                    // v0.27 试玩反馈 F2：先说本话偏重哪几维，再列影响最大的因子（位置、表演、崩坏……）。
                    string focus = ScoreText.Focus(s.Data.GetEpisodeType(ep.EpisodeTypeId));
                    info.Add(Label($"单话 {ep.Score / 10}% 基准（制作 {ep.CraftScore / 10}%）· " + string.Join(" · ",
                        (focus.Length > 0 ? new[] { focus } : new string[0]).Concat(ScoreText.Top(ep.ScoreFactors, 5))), "dim", "wrap-text"));
                }
            }

            if (ep.Viewers > 0)
            {
                // v0.20：这一话的观众，与口碑带来的下一话变化。
                info.Add(Label($"观众 {ScoreText.Viewers(ep.Viewers)} · 口碑 → 下一话 {ScoreText.Pct(ep.ViewerChange)}",
                    ep.ViewerChange > 0 ? "good" : ep.ViewerChange < -50 ? "bad" : ""));
                string reasons = ScoreText.WomReasons(ep); // v0.23.2：口碑为什么涨跌
                if (reasons.Length > 0) m.Add(Label(reasons, "dim", "small", "wrap-text"));
            }

            // v0.37：专属卡的判定（成 / 没太成 / 砸了 + 原因）。
            string judged = MechanismText.EpisodeLine(ep);
            if (judged.Length > 0)
            {
                m.Add(Label(judged, ep.MechanismResult == MechanismResults.Success ? "good" : MechanismSystem.IsFail(ep.MechanismResult) ? "bad" : "dim", "wrap-text"));
            }

            string ranking = string.Join("  ", PopularitySystem.RankCast(s, work).Take(3).Select((c, i) => $"{i + 1}.{c.Name} {c.Popularity}"));
            m.Add(Label("人气：" + ranking, "dim"));
            CommentFeed feed = CommentGenerator.ForEpisode(s, work, ep);
            foreach (Comment c in feed.Danmaku.Take(2)) m.Add(Label("弹幕：" + c.Text, "danmaku"));
            foreach (Comment c in feed.Comments.Take(2)) m.Add(Label($"▲{c.Likes} {c.Text}", "comment"));

            VisualElement act = Row();
            act.style.marginTop = 10;
            act.Add(Button("去 cilicili 看看", () => { _session.AiredQueue.RemoveAt(0); _ciliWorkId = work.Id; _ciliEpisodeId = ep.EpisodeId; Go(Page.Cilicili); }));
            act.Add(Button("关闭", () => { _session.AiredQueue.RemoveAt(0); Refresh(); }, "primary"));
            if (_session.AiredQueue.Count > 1)
            {
                act.Add(Button($"全部关闭（{_session.AiredQueue.Count}）", () => { _session.AiredQueue.Clear(); Refresh(); }));
            }

            m.Add(act);
            return m;
        }
    }
}
