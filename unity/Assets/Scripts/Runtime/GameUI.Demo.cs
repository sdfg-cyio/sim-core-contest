using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEngine.UIElements;

namespace AnimeStudio.Unity
{
    /// <summary>
    /// 录屏演示（exe 加 -demo 时间点文件）：读演示存档，按视频脚本的顺序自动点真实按钮、慢速滚动，
    /// 画面上有一个假光标指着要点的地方。时间线一直暂停，不推进周，AI 观众和顾问全走回放缓存。
    /// 每一步的开始时间写进时间点文件，方便后期对配音。
    /// </summary>
    public sealed partial class GameUI
    {
        private VisualElement? _demoLayer;
        private VisualElement? _demoCursor;
        private readonly List<string> _demoMarks = new List<string>();
        private float _demoStart;

        public IEnumerator RunDemo(string marksFile)
        {
            _demoStart = Time.realtimeSinceStartup;
            UnityEngine.Cursor.visible = false;
            AnimeStudio.Core.Ai.ReplayCache.ChunkDelayMs = 160; // 回放放慢到接近真实流速，录屏看得清一条条刷出来
            DemoOverlay();
            yield return Wait(0.5f);

            Mark("1 标题页");
            yield return Wait(6f); // 录像比游戏晚开 2 秒，标题页多停一会儿
            yield return DemoClick("读取演示存档");
            _timeline?.SetSpeed(0);
            yield return Wait(0.5f);

            Mark("1 工作室全景");
            yield return DemoClick("工作室");
            yield return Wait(4f);
            yield return DemoScroll(260f, 2.5f);
            yield return Wait(2f);
            yield return DemoScroll(0f, 1.5f);

            Mark("2 玩法速览：企划");
            yield return DemoClick("企划");
            yield return Wait(2.5f);
            yield return DemoScroll(420f, 3f);
            yield return Wait(1f);
            Mark("2 玩法速览：生产看板");
            yield return DemoClick("生产看板");
            yield return Wait(4f);
            Mark("2 玩法速览：团队");
            yield return DemoClick("团队");
            yield return Wait(3.5f);
            Mark("2 玩法速览：业界");
            yield return DemoClick("业界");
            yield return Wait(1.5f);
            yield return DemoScroll(520f, 3f);
            yield return Wait(2f);
            yield return DemoScroll(0f, 1f);

            Mark("3 AI 观众：cilicili 第 6 话");
            yield return DemoClick("cilicili");
            yield return Wait(1.5f);
            yield return DemoClick("第6话");
            yield return Wait(2.5f);
            Mark("3 AI 观众：点按钮，流式刷出");
            yield return DemoClick("让 AI 观众看这一话");
            for (float t = 0; t < 90f && !(_aiRuns.TryGetValue(_aiShownEpisode, out AiRun? run) && run.Done); t += Time.unscaledDeltaTime)
            {
                yield return null;
            }

            Mark("3 AI 观众：输出完毕，看依据");
            yield return Wait(3f);
            yield return DemoTip();
            yield return DemoScroll(380f, 3f);
            yield return Wait(5f);
            yield return DemoScroll(900f, 3f);
            yield return Wait(4f);
            yield return DemoScroll(0f, 1.5f);

            Mark("4 制片顾问：问问题");
            yield return DemoClick("业界");
            yield return Wait(2f);
            yield return DemoClick("问顾问");
            for (float t = 0; t < 90f && !(_advisorRun?.Done ?? true); t += Time.unscaledDeltaTime)
            {
                yield return null;
            }

            yield return Wait(1f);
            Mark("4 制片顾问：步骤与建议");
            yield return Wait(3f);
            yield return DemoScroll(300f, 3f);
            yield return Wait(4f);
            yield return DemoScroll(700f, 3f);
            yield return Wait(5f);

            Mark("7 收尾：弹幕");
            yield return DemoClick("cilicili");
            yield return Wait(10f);
            Mark("结束");
            File.WriteAllLines(marksFile, _demoMarks);
            Application.Quit(0);
        }

        private static IEnumerator Wait(float seconds)
        {
            yield return new WaitForSecondsRealtime(seconds);
        }

        private void Mark(string what)
        {
            float t = Time.realtimeSinceStartup - _demoStart;
            _demoMarks.Add($"{(int)t / 60}:{t % 60:00.0}  {what}");
        }

        /// <summary>光标层挂在界面根的上一层：Refresh 只清界面根，光标不会被重建冲掉。</summary>
        private void DemoOverlay()
        {
            VisualElement host = _root.parent ?? _root;
            _demoLayer = new VisualElement { pickingMode = PickingMode.Ignore };
            _demoLayer.style.position = Position.Absolute;
            _demoLayer.style.left = _demoLayer.style.top = _demoLayer.style.right = _demoLayer.style.bottom = 0;
            _demoCursor = new VisualElement { pickingMode = PickingMode.Ignore };
            _demoCursor.style.position = Position.Absolute;
            _demoCursor.style.width = _demoCursor.style.height = 26;
            SetRadius(_demoCursor, 13);
            SetBorder(_demoCursor, 3, new Color(1f, 0.85f, 0.3f));
            _demoCursor.style.backgroundColor = new Color(1f, 0.85f, 0.3f, 0.25f);
            _demoCursor.style.left = 800;
            _demoCursor.style.top = 450;
            _demoLayer.Add(_demoCursor);
            host.Add(_demoLayer);
        }

        private static void SetRadius(VisualElement e, float r) =>
            e.style.borderTopLeftRadius = e.style.borderTopRightRadius = e.style.borderBottomLeftRadius = e.style.borderBottomRightRadius = r;

        private static void SetBorder(VisualElement e, float w, Color c)
        {
            e.style.borderTopWidth = e.style.borderBottomWidth = e.style.borderLeftWidth = e.style.borderRightWidth = w;
            e.style.borderTopColor = e.style.borderBottomColor = e.style.borderLeftColor = e.style.borderRightColor = c;
        }

        /// <summary>光标平滑移到目标中心（缓入缓出）。</summary>
        private IEnumerator DemoMoveTo(VisualElement target, float seconds = 0.7f)
        {
            yield return null; // 等一帧布局，worldBound 才有值
            if (_demoCursor == null || _demoLayer == null) yield break;
            Vector2 to = _demoLayer.WorldToLocal(target.worldBound.center) - new Vector2(13, 13);
            Vector2 from = new Vector2(_demoCursor.resolvedStyle.left, _demoCursor.resolvedStyle.top);
            for (float t = 0; t < seconds; t += Time.unscaledDeltaTime)
            {
                float k = Mathf.SmoothStep(0, 1, t / seconds);
                Vector2 p = Vector2.Lerp(from, to, k);
                _demoCursor.style.left = p.x;
                _demoCursor.style.top = p.y;
                yield return null;
            }

            _demoCursor.style.left = to.x;
            _demoCursor.style.top = to.y;
        }

        /// <summary>按文字找真实按钮：光标移过去、按下闪一下、再调按钮自己的回调（和点击测试同一条路）。</summary>
        private IEnumerator DemoClick(string text)
        {
            yield return null;
            Button? b = _root.Query<Button>().ToList().FirstOrDefault(x => x.text == text && x.enabledInHierarchy);
            if (b == null)
            {
                Mark($"！找不到按钮「{text}」");
                yield break;
            }

            yield return DemoMoveTo(b);
            if (_demoCursor != null)
            {
                _demoCursor.style.scale = new Scale(new Vector3(0.7f, 0.7f, 1));
                _demoCursor.style.backgroundColor = new Color(1f, 0.85f, 0.3f, 0.7f);
            }

            yield return Wait(0.18f);
            if (b.userData is Action action) action();
            if (_demoCursor != null)
            {
                _demoCursor.style.scale = new Scale(Vector3.one);
                _demoCursor.style.backgroundColor = new Color(1f, 0.85f, 0.3f, 0.25f);
            }

            yield return Wait(0.3f);
        }

        /// <summary>内容区慢慢滚到 y（滚不到那么远就停在底）。</summary>
        private IEnumerator DemoScroll(float y, float seconds)
        {
            yield return null;
            ScrollView? view = _contentScroll;
            if (view == null) yield break;
            float from = view.scrollOffset.y;
            float to = Mathf.Min(y, Mathf.Max(0, view.verticalScroller.highValue));
            for (float t = 0; t < seconds && view == _contentScroll; t += Time.unscaledDeltaTime)
            {
                view.scrollOffset = new Vector2(0, Mathf.Lerp(from, to, Mathf.SmoothStep(0, 1, t / seconds)));
                yield return null;
            }

            if (view == _contentScroll) view.scrollOffset = new Vector2(0, to);
        }

        /// <summary>悬停提示的替身：光标移到一条弹幕上，旁边显示它的依据（录屏时真鼠标不动，原生 tooltip 出不来）。</summary>
        private IEnumerator DemoTip()
        {
            List<Label> chips = _root.Query<Label>(className: "danmaku").ToList();
            Label? chip = chips.FirstOrDefault(l => l.text.Contains("崩")) ?? chips.FirstOrDefault();
            if (chip == null || _demoLayer == null) yield break;
            yield return DemoMoveTo(chip, 0.9f);
            Label tip = new Label(chip.tooltip) { pickingMode = PickingMode.Ignore };
            tip.style.position = Position.Absolute;
            Vector2 at = _demoLayer.WorldToLocal(new Vector2(chip.worldBound.xMin, chip.worldBound.yMax + 6));
            tip.style.left = at.x;
            tip.style.top = at.y;
            tip.style.maxWidth = 520;
            tip.style.whiteSpace = WhiteSpace.Normal;
            tip.style.fontSize = 15;
            tip.style.color = new Color(0.07f, 0.08f, 0.1f);
            tip.style.backgroundColor = new Color(1f, 0.96f, 0.8f);
            SetBorder(tip, 1, new Color(0.5f, 0.45f, 0.3f));
            SetRadius(tip, 4);
            tip.style.paddingLeft = tip.style.paddingRight = 8;
            tip.style.paddingTop = tip.style.paddingBottom = 4;
            _demoLayer.Insert(0, tip);
            yield return Wait(5f);
            tip.RemoveFromHierarchy();
        }
    }
}
