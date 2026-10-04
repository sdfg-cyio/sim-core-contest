using System;
using System.Collections;
using System.IO;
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
            _ui = new GameUI(ui, _session);
            _ui.Refresh();

            string? uitest = Arg("-uitest");
            if (uitest != null)
            {
                Application.Quit(_ui.RunClickTest(uitest) == 0 ? 0 : 1);
                return;
            }

            string? shots = Arg("-autoshot");
            if (shots != null)
            {
                StartCoroutine(AutoShot(shots));
            }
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
            ui.Go(Page.Department);
            yield return Shot("department");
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
                if (string.IsNullOrEmpty(t.text) || t.resolvedStyle.display == DisplayStyle.None)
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
