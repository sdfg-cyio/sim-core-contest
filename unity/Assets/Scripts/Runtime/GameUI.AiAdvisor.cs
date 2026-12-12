using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using AnimeStudio.Core.Ai;
using AnimeStudio.Core.Model;
using UnityEngine.UIElements;
using static AnimeStudio.Unity.UiKit;

namespace AnimeStudio.Unity
{
    /// <summary>
    /// 业界页顶部的 AI 制片顾问：输入问题 → 显示「思考 / 查数据 / 建议」每一步。
    /// 工具快照在主线程按下按钮那一刻算好；智能体在后台线程跑，步骤经队列回到主线程。
    /// </summary>
    public sealed partial class GameUI
    {
        private sealed class AdvisorRun
        {
            public readonly string Question;
            public readonly List<AdvisorStep> Steps = new List<AdvisorStep>();
            public readonly ConcurrentQueue<AdvisorStep> Incoming = new ConcurrentQueue<AdvisorStep>();
            public volatile bool Done;
            public AdvisorResult? Result;
            public float Elapsed;

            public AdvisorRun(string question) => Question = question;
        }

        private AiAdvisor? _advisor;
        private AdvisorRun? _advisorRun;
        private string _advisorQuestion = AiAdvisor.DefaultQuestion;
        private VisualElement? _advisorSteps;
        private Label? _advisorStatus;

        private VisualElement BuildAdvisorPanel()
        {
            InitAi();
            VisualElement panel = Panel("AI 制片顾问");
            panel.AddToClassList("advisor-panel"); // 纸色主题：推理步骤像草稿纸上一行行写出来
            if (_aiAudience == null)
            {
                panel.Add(Label($"未启用（{_aiProblem}）", "dim", "small"));
                return panel;
            }

            if (_advisor == null)
            {
                _advisor = new AiAdvisor(_aiClient!, _aiModel, AiAdvisor.LoadSystemPrompt(GameSession.DataPath));
            }

            VisualElement ask = Row();
            TextField field = Text("", _advisorQuestion, v => _advisorQuestion = v);
            field.style.flexGrow = 1;
            ask.Add(field);
            Button go = Button("问顾问", StartAdvisor, "primary");
            go.SetEnabled(_advisorRun == null || _advisorRun.Done);
            ask.Add(go);
            panel.Add(ask);
            panel.Add(Label("顾问会自己查本社现状、题材风向、对手档期和过往作品，推荐只能来自它查到的数据。", "dim", "small", "wrap-text"));

            _advisorStatus = Label(string.Empty, "dim", "small");
            panel.Add(_advisorStatus);
            _advisorSteps = Col("adv-steps");
            _advisorSteps.Add(Label("制片记录    /    数据与建议", "adv-heading"));
            panel.Add(_advisorSteps);
            if (_advisorRun != null)
            {
                foreach (AdvisorStep step in _advisorRun.Steps) AppendAdvisorStep(step);
                UpdateAdvisorStatus(_advisorRun);
            }

            return panel;
        }

        private void StartAdvisor()
        {
            if (_advisor == null || (_advisorRun != null && !_advisorRun.Done))
            {
                return;
            }

            var run = new AdvisorRun(_advisorQuestion);
            _advisorRun = run;
            Dictionary<string, string> snapshot = AdvisorTools.Snapshot(_session.State); // 主线程读状态
            AiAdvisor advisor = _advisor;
            System.Threading.Tasks.Task.Run(async () =>
            {
                try
                {
                    run.Result = await advisor.AskAsync(run.Question, snapshot, step => run.Incoming.Enqueue(step), CancellationToken.None);
                }
                catch (Exception e)
                {
                    run.Result = new AdvisorResult { Error = e.Message };
                }
                finally
                {
                    run.Done = true;
                }
            });
            Refresh();
        }

        private void TickAdvisor(float dt)
        {
            AdvisorRun? run = _advisorRun;
            if (run == null || _page != Page.Industry)
            {
                return;
            }

            while (run.Incoming.TryDequeue(out AdvisorStep? step))
            {
                run.Steps.Add(step);
                AppendAdvisorStep(step);
            }

            if (!run.Done) run.Elapsed += dt;
            UpdateAdvisorStatus(run);
        }

        private void UpdateAdvisorStatus(AdvisorRun run)
        {
            if (_advisorStatus == null) return;
            int calls = run.Steps.Count(s => s.Kind == AdvisorStep.Call);
            if (!run.Done || run.Result == null)
            {
                _advisorStatus.text = $"「{run.Question}」顾问正在查数据…（{run.Elapsed:0.0} 秒，已调用 {calls} 个工具）";
                return;
            }

            AdvisorResult r = run.Result;
            _advisorStatus.text = r.Ok
                ? $"「{run.Question}」完成：调用 {calls} 个工具，{r.RequestKeys.Count} 轮，{run.Elapsed:0.0} 秒｜推荐：{string.Join("、", r.Picks.Select(RefLabel))}"
                : $"顾问没能给出建议：{r.Error}";
            _advisorStatus.EnableInClassList("warn", !r.Ok);
        }

        private void AppendAdvisorStep(AdvisorStep step)
        {
            if (_advisorSteps == null) return;
            switch (step.Kind)
            {
                case AdvisorStep.Think:
                    _advisorSteps.Add(Label("思考：" + step.Text, "adv-think", "wrap-text"));
                    break;
                case AdvisorStep.Call:
                    string desc = AdvisorTools.All.FirstOrDefault(t => t.Name == step.Text).Desc ?? step.Text;
                    _advisorSteps.Add(Label($"→ 查数据：{step.Text}（{desc}）", "adv-call", "small"));
                    break;
                case AdvisorStep.Observe:
                    Label obs = Label($"   ← 拿到 {step.Text.Split('\n').Length} 行数据（悬停查看）", "adv-obs", "small");
                    obs.tooltip = step.Text;
                    _advisorSteps.Add(obs);
                    break;
                case AdvisorStep.Answer:
                    _advisorSteps.Add(Label(step.Text, "adv-answer", "wrap-text"));
                    break;
                default:
                    _advisorSteps.Add(Label("作废：" + step.Text, "adv-void", "small", "wrap-text"));
                    break;
            }
        }
    }
}
