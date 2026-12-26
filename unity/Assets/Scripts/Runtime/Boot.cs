using System;
using System.Collections;
using System.IO;
using System.Linq;
using AnimeStudio.Core.Data;
using AnimeStudio.Core.Sim;
using Newtonsoft.Json;
using UnityEngine;
using UnityEngine.UIElements;

namespace AnimeStudio.Unity
{
    /// <summary>
    /// 场景入口：加载数据 → 建 GameSession → 把 GameUI 挂到 UIDocument。
    /// 命令行（打包后的 exe）：
    ///   -smoke 文件     跑黄金场景，把三层指纹写进文件后退出（Unity 冒烟：与控制台对照）
    ///   -autoshot 目录  自动玩一段并逐页截图 + 排版审计（layout.txt）后退出
    ///   -uitest 文件    点击测试：按文字点真实按钮走完主流程，结果写进文件
    ///   -demo 文件      录屏演示：读演示存档，按视频脚本自动操作，每一步的时间点写进文件后退出
    /// </summary>
    [RequireComponent(typeof(UIDocument))]
    public sealed class Boot : MonoBehaviour
    {
        private GameSession? _session;
        private GameUI? _ui;

        private void Start()
        {
            string? smoke = Arg("-smoke");
            if (smoke != null)
            {
                RunSmoke(smoke);
                return;
            }

            DataLoadResult load = GameSession.LoadData();
            VisualElement root = GetComponent<UIDocument>().rootVisualElement;
            ApplyFont(root);
            if (!load.Ok)
            {
                root.Add(new Label("数据加载失败：\n" + string.Join("\n", load.Errors)) { style = { color = Color.red, whiteSpace = WhiteSpace.Normal } });
                return;
            }

            _session = new GameSession(load.Data!);
            var ui = new VisualElement();
            ui.style.flexGrow = 1;
            root.Add(ui);
            string? uitest = Arg("-uitest");
            string? shots = Arg("-autoshot");
            string? timetest = Arg("-timetest");
            string? demo = Arg("-demo");

            // 试玩日志（v0.27）：正常游玩写到 persistentDataPath/playlogs；-playlog 目录 可以改位置（测试用）；
            // 点击测试、截图、时间线测试、录屏演示默认不写，免得把测试局混进玩家的日志
            GameSession.PlayLogDir = Arg("-playlog")
                ?? (uitest == null && shots == null && timetest == null && demo == null ? Path.Combine(Application.persistentDataPath, "playlogs") : null);

            // F1.5：正常游玩走时间线；点击测试、自动截图沿用 W9 的按钮推进（它们按固定步骤走，不能有时间自己流）
            if (uitest == null && shots == null)
            {
                PresentationConfig config = PresentationConfig.Load();
                if (timetest != null) config.WeekSeconds = TimeTestWeekSeconds;
                _timeline = new Timeline(_session, config);
                _session.TimelineMode = true;
            }

            _ui = new GameUI(ui, _session, _timeline);
            _ui.Refresh();

            if (timetest != null)
            {
                StartCoroutine(TimeTest(timetest, load.Data!));
                return;
            }

            if (uitest != null)
            {
                Application.Quit(_ui.RunClickTest(uitest) == 0 ? 0 : 1);
                return;
            }

            if (shots != null)
            {
                StartCoroutine(AutoShot(shots));
                return;
            }

            if (demo != null)
            {
                StartCoroutine(_ui.RunDemo(demo));
            }
        }

        private Timeline? _timeline;

        private void Update()
        {
            _ui?.Tick(Time.unscaledDeltaTime);
        }

        /// <summary>中文字体：用系统自带的雅黑 / 黑体生成动态字体（不随工程分发字体文件）。</summary>
        private static void ApplyFont(VisualElement root)
        {
            Font? font = Font.CreateDynamicFontFromOSFont(new[] { "Microsoft YaHei UI", "Microsoft YaHei", "SimHei", "PingFang SC", "Noto Sans CJK SC" }, 16);
            if (font != null)
            {
                root.style.unityFontDefinition = FontDefinition.FromFont(font);
            }
        }

        private static string? Arg(string name)
        {
            string[] args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length - 1; i++)
            {
                if (args[i] == name)
                {
                    return args[i + 1];
                }
            }

            return null;
        }

        public static void RunSmoke(string outFile)
        {
            int code = 0;
            try
            {
                DataLoadResult load = GameSession.LoadData();
                if (!load.Ok)
                {
                    File.WriteAllText(outFile, "数据加载失败：" + string.Join("；", load.Errors));
                    code = 2;
                }
                else
                {
                    Fingerprints fp = GoldenScenario.Compute(GoldenScenario.Run(load.Data!));
                    File.WriteAllText(outFile, JsonConvert.SerializeObject(fp, Formatting.Indented));
                }
            }
            catch (Exception e)
            {
                File.WriteAllText(outFile, "异常：" + e);
                code = 3;
            }

            Application.Quit(code);
        }

        /// <summary>自动截图：开局 → 各页 → 立项 → 推进到播出 → 播完结算。每张图后等两帧让布局完成。</summary>
        private IEnumerator AutoShot(string dir)
        {
            Directory.CreateDirectory(dir);
            GameUI ui = _ui!;
            GameSession s = _session!;
            int n = 0;
            var audit = new System.Text.StringBuilder();
            IEnumerator Shot(string name)
            {
                ui.Refresh();
                yield return null;
                yield return null;
                yield return new WaitForEndOfFrame();
                ScreenCapture.CaptureScreenshot(Path.Combine(dir, $"{++n:00}-{name}.png"));
                Audit(name, GetComponent<UIDocument>().rootVisualElement, audit);
                yield return null;
            }

            yield return Shot("title");
            s.NewGame("白垩纪动画", StartType.Standard, 20260926UL, 2003);
            yield return Shot("dashboard");
            ui.Go(Page.Plan);
            yield return Shot("plan");
            s.Apply(new PlanDraft().ToCommand(s.State.WeekIndex));
            ui.Go(Page.Voice);
            yield return Shot("voice");
            for (int i = 0; i < 6; i++) s.AdvanceWeek();
            s.State.PendingIncidents.ForEach(p => s.DeferredIncidents.Add(p.Id));
            ui.Go(Page.Board);
            yield return Shot("board");
            ui.Go(Page.Team);
            yield return Shot("team");
            ui.Go(Page.Talent); // v0.24
            yield return Shot("talent");
            ui.Go(Page.Industry); // v0.27：对手工作室
            yield return Shot("industry");
            ui.Go(Page.Department);
            yield return Shot("department");
            ui.Go(Page.Research); // v0.34
            yield return Shot("research");
            ui.Go(Page.Promotion); // v0.23
            yield return Shot("promotion");
            s.AiredQueue.Clear();
            while (s.State.WeekIndex < s.State.Works[0].AirStartWeekIndex && s.AdvanceWeek()) { }
            ui.Go(Page.Dashboard);
            yield return Shot("aired-popup");
            for (int i = 0; i < 80 && s.EvaluatedQueue.Count == 0; i++)
            {
                while (s.State.PendingDecisions.Count > 0)
                {
                    s.Apply(new ResolveDeadlineCommand { DecisionId = s.State.PendingDecisions[0].Id, Option = AnimeStudio.Core.Model.DropOption.Delay });
                }

                s.AdvanceWeek();
            }

            s.AiredQueue.Clear();
            s.State.PendingIncidents.ForEach(p => s.DeferredIncidents.Add(p.Id));

            // v0.28 事件弹窗（插图占位、时间刻、灰掉的选项）：截图用的事件实例，拍完就移除，不进模拟。
            var shown = new AnimeStudio.Core.Model.PendingIncident
            {
                Id = 99999, WeekIndex = s.State.WeekIndex, IncidentId = "core:night_before_deadline", Tick = 19,
                WorkId = s.State.Works[0].Id, Title = "交片前夜",
                Body = $"《{s.State.Works[0].Title}》第 7 话离交片只剩 2 周，加权完成度才 41%。办公室的灯到深夜都没关。",
                Reason = $"《{s.State.Works[0].Title}》第 7 话距交片 2 周，完成度 41%（定档）",
            };
            var evaluated = new System.Collections.Generic.List<int>(s.EvaluatedQueue);
            s.EvaluatedQueue.Clear();
            s.State.PendingIncidents.Add(shown);
            s.IncidentGate = 1f;
            ui.Go(Page.Dashboard);
            yield return Shot("incident");
            s.State.PendingIncidents.Remove(shown);
            s.EvaluatedQueue.AddRange(evaluated);
            ui.Go(Page.Dashboard);
            yield return Shot("evaluation");
            s.EvaluatedQueue.Clear();
            ui.Go(Page.Cilicili);
            yield return Shot("cilicili");
            ui.Go(Page.Report);
            yield return Shot("report");
            ui.Go(Page.Library); // v0.21
            yield return Shot("library");
            if (s.State.RightsOffers.Count > 0)
            {
                ui.StartAdaptation(s.State.RightsOffers[0]);
                yield return Shot("plan-adapt");
            }
            yield return new WaitForSeconds(1);
            File.WriteAllText(Path.Combine(dir, "layout.txt"), audit.ToString());
            Application.Quit(0);
        }

        /// <summary>时间线测试里一周的秒数（1x），4x 下约 0.1 秒一周，跑 60 周只要十来秒。</summary>
        private const float TimeTestWeekSeconds = 0.4f;

        private const int TimeTestWeeks = 60;

        /// <summary>
        /// 时间线测试（-timetest 报告文件，F1.5）：真实帧循环里用 4x 自动推进 60 周，弹窗按固定选择处理，检查
        /// ① 冒字守恒（每周每人冒字之和 = WeekReport 贡献）② 周时长 ≈ weekSeconds / 倍速
        /// ③ 同一操作序列下，时间线推进与直接 AdvanceWeek 的 Core 状态逐字节相同（画面不影响结果）
        /// ④ 主界面舞台截图 + 排版审计。
        /// </summary>
        private IEnumerator TimeTest(string reportFile, GameData data)
        {
            var lines = new System.Collections.Generic.List<string>();
            int fail = 0;
            void Check(bool ok, string what) { lines.Add((ok ? "通过  " : "失败  ") + what); if (!ok) fail++; }

            GameSession s = _session!;
            Timeline t = _timeline!;
            var shadow = new GameSession(data);
            const ulong seed = 20260926UL;
            s.NewGame("白垩纪动画", StartType.Standard, seed, 2003);
            string? logDir = GameSession.PlayLogDir;
            GameSession.PlayLogDir = null; // 影子局不写日志：对照「写日志的局」和「不写的局」结果一致
            shadow.NewGame("白垩纪动画", StartType.Standard, seed, 2003);
            GameSession.PlayLogDir = logDir;
            void Both(Command c) { s.Apply(c); shadow.Apply(c); }
            Both(new PlanDraft().ToCommand(s.State.WeekIndex));
            _ui!.Go(Page.Dashboard);
            t.SetSpeed(4);

            float running = 0f, started = Time.realtimeSinceStartup;
            int runningWeeks = 0, lastSerial = s.AdvanceSerial, bigCards = 0, works = 1;
            bool shot = false;
            while (s.State.WeekIndex < TimeTestWeeks && Time.realtimeSinceStartup - started < 120f)
            {
                // 像玩家一样连续经营：一号班手上的作品都交完片（只剩播出）就立下一部，不让 19 个人干领工资。
                // 两边在同一周下同一条命令（影子局每帧先追平周数），快照对照照样成立。
                if (shadow.State.WeekIndex == s.State.WeekIndex && !s.State.Works.Exists(w => w.TeamId == AnimeStudio.Core.Model.Team.StartingTeamId
                        && w.Episodes.Exists(e => e.DeliveryStatus == AnimeStudio.Core.Model.DeliveryStatus.InProduction)))
                {
                    works++;
                    Both(new PlanDraft { Title = $"连续经营第 {works} 部" }.ToCommand(s.State.WeekIndex));
                }

                // 弹窗：两边做同样的选择（事件只「稍后处理」，下周 Core 按默认结算，两边一样）
                while (s.State.PendingDecisions.Count > 0)
                {
                    Both(new ResolveDeadlineCommand { DecisionId = s.State.PendingDecisions[0].Id, Option = AnimeStudio.Core.Model.DropOption.Delay });
                }

                s.State.PendingIncidents.ForEach(p => s.DeferredIncidents.Add(p.Id));
                bigCards += s.AiredQueue.Count;
                s.AiredQueue.Clear();
                s.EvaluatedQueue.Clear();

                if (!shot && s.State.WeekIndex >= 20 && Path.GetDirectoryName(reportFile) is string dir)
                {
                    shot = true;
                    yield return new WaitForEndOfFrame();
                    Directory.CreateDirectory(Path.Combine(dir, "shots"));
                    ScreenCapture.CaptureScreenshot(Path.Combine(dir, "shots", "90-stage.png"));
                    var audit = new System.Text.StringBuilder();
                    Audit("stage", GetComponent<UIDocument>().rootVisualElement, audit);
                    foreach (string l in audit.ToString().Split('\n')) if (l.Trim().Length > 0) lines.Add("排版  " + l.TrimEnd());
                    Check(!audit.ToString().Contains("  ["), "舞台：排版审计无截断 / 超出屏幕");
                }

                bool active = !t.Blocked && t.Speed > 0;
                yield return null;
                if (active) running += Time.unscaledDeltaTime;
                if (s.AdvanceSerial != lastSerial)
                {
                    if (active) runningWeeks += s.AdvanceSerial - lastSerial;
                    lastSerial = s.AdvanceSerial;
                    while (shadow.State.WeekIndex < s.State.WeekIndex && shadow.AdvanceWeek()) { }
                }
            }

            while (shadow.State.WeekIndex < s.State.WeekIndex && shadow.AdvanceWeek()) { }
            float perWeek = runningWeeks == 0 ? 0 : running / runningWeeks, want = TimeTestWeekSeconds / 4f;
            Check(s.State.WeekIndex >= TimeTestWeeks, $"时间线：120 秒内自动推进到第 {s.State.WeekIndex} 周（目标 {TimeTestWeeks}）");
            Check(Math.Abs(perWeek - want) <= want * 0.15f, $"时间线：4x 下每周 {perWeek:F3} 秒（应为 {want:F3}，允许 ±15%，帧长取整）");
            Check(t.WeeksPlayed > 0 && t.ConservationErrors == 0, $"冒字守恒：{t.WeeksPlayed} 周、{t.CheckedPoints} 分，对不上 {t.ConservationErrors} 人次");
            string a = JsonConvert.SerializeObject(s.State.Capture()), b = JsonConvert.SerializeObject(shadow.State.Capture());
            Check(a == b, $"画面不影响结果：时间线推进与直接推进的 Core 快照{(a == b ? "相同" : "不同")}（第 {s.State.WeekIndex} / {shadow.State.WeekIndex} 周）");
            lines.Add($"信息  大卡 {bigCards} 张，自动暂停 {t.AutoPauses} 次");
            lines.Add($"信息  连续经营：立项 {works} 部，完结 {s.State.Works.Count(w => w.Evaluated)} 部，第 {s.State.WeekIndex} 周资金 {s.State.Funds} 万日元（开局 3000 万）");
            lines.Add($"== 合计：{lines.Count(l => !l.StartsWith("排版") && !l.StartsWith("信息"))} 项，失败 {fail} 项");
            File.WriteAllLines(reportFile, lines);
            Application.Quit(fail == 0 ? 0 : 1);
        }

        private static Font? _auditFont;

        /// <summary>
        /// 排版审计：字体里没有的字（会显示成方块）、被格子截断的文字、跑出屏幕的元素。
        /// 截图之外的第二道检查——不用人眼也能发现排版问题。
        /// </summary>
        private static void Audit(string page, VisualElement root, System.Text.StringBuilder report)
        {
            _auditFont ??= Font.CreateDynamicFontFromOSFont(new[] { "Microsoft YaHei UI", "Microsoft YaHei", "SimHei" }, 16);
            var missing = new System.Collections.Generic.SortedSet<char>();
            int labels = 0, clipped = 0;
            float screenW = root.layout.width;
            root.Query<TextElement>().ForEach(t =>
            {
                if (string.IsNullOrEmpty(t.text) || t.resolvedStyle.display == DisplayStyle.None || t.ClassListContains("danmaku-fly"))
                {
                    return;
                }

                labels++;
                foreach (char ch in t.text)
                {
                    if (!char.IsWhiteSpace(ch) && !char.IsSurrogate(ch) && _auditFont != null && !_auditFont.HasCharacter(ch))
                    {
                        missing.Add(ch);
                    }
                }

                foreach (char ch in t.text)
                {
                    if (char.IsHighSurrogate(ch))
                    {
                        missing.Add('☺'); // emoji（代理对）：雅黑没有，记一笔
                        break;
                    }
                }

                bool wraps = t.resolvedStyle.whiteSpace == WhiteSpace.Normal;
                Vector2 need = t.MeasureTextSize(t.text, 0, VisualElement.MeasureMode.Undefined, 0, VisualElement.MeasureMode.Undefined);
                float have = t.contentRect.width;
                if (!wraps && have > 1 && need.x > have + 2)
                {
                    clipped++;
                    if (clipped <= 15)
                    {
                        report.AppendLine($"  [{page}] 截断：「{t.text}」需要 {need.x:F0}px，只有 {have:F0}px");
                    }
                }

                if (t.worldBound.xMax > screenW + 4 && t.worldBound.width > 0)
                {
                    report.AppendLine($"  [{page}] 超出屏幕右边：「{t.text}」 x={t.worldBound.xMax:F0}");
                }
            });
            report.AppendLine($"[{page}] 文字 {labels} 处，截断 {clipped} 处，缺字：{(missing.Count == 0 ? "无" : string.Join("", missing))}");
        }
    }
}
