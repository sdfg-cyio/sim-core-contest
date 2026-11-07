using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace AnimeStudio.Unity
{
    /// <summary>
    /// 代码搭界面的小工具（W9 原型）：所有界面都用这几个积木拼，样式集中在 Resources/UI/Game.uss。
    /// 以后换美术只改 USS，不改这里的结构。
    /// </summary>
    public static class UiKit
    {
        public static VisualElement Row(params string[] classes) => El("row", classes);

        public static VisualElement Col(params string[] classes) => El("col", classes);

        public static VisualElement Panel(string? title = null)
        {
            VisualElement panel = El("panel");
            if (title != null)
            {
                panel.Add(Label(title, "panel-title"));
            }

            return panel;
        }

        public static VisualElement El(string cls, params string[] extra)
        {
            var e = new VisualElement();
            e.AddToClassList(cls);
            foreach (string c in extra)
            {
                e.AddToClassList(c);
            }

            return e;
        }

        public static Label Label(string text, params string[] classes)
        {
            var label = new Label(text) { enableRichText = false };
            foreach (string c in classes)
            {
                label.AddToClassList(c);
            }

            return label;
        }

        public static Button Button(string text, Action onClick, params string[] classes)
        {
            // userData 存回调：点击测试（UiSmoke）按文字找到按钮后直接调用，等同于玩家点击。
            var button = new Button(onClick) { text = text, userData = onClick };
            foreach (string c in classes)
            {
                button.AddToClassList(c);
            }

            return button;
        }

        public static Toggle Toggle(string text, bool value, Action<bool> onChange)
        {
            // 文字放在勾选框右边（Toggle.text），不用左侧 label：
            // 否则一排勾选框里文字会贴着上一个框，看起来像错位。
            var toggle = new Toggle { text = text, value = value };
            toggle.AddToClassList("check");
            toggle.RegisterValueChangedCallback(e => onChange(e.newValue));
            return toggle;
        }

        /// <summary>下拉框：显示 names，回调给出选中的下标。</summary>
        public static DropdownField Dropdown(string label, List<string> names, int index, Action<int> onChange)
        {
            var field = new DropdownField(label, names, Mathf.Clamp(index, 0, Math.Max(0, names.Count - 1)));
            field.RegisterValueChangedCallback(_ => onChange(field.index));
            if (string.IsNullOrEmpty(label))
            {
                field.AddToClassList("no-label");
            }

            return field;
        }

        public static SliderInt Slider(string label, int min, int max, int value, Action<int> onChange)
        {
            var slider = new SliderInt(label, min, max) { value = value, showInputField = true };
            slider.RegisterValueChangedCallback(e => onChange(e.newValue));
            return slider;
        }

        public static TextField Text(string label, string value, Action<string> onChange)
        {
            var field = new TextField(label) { value = value };
            field.RegisterValueChangedCallback(e => onChange(e.newValue));
            if (string.IsNullOrEmpty(label))
            {
                field.AddToClassList("no-label");
            }

            return field;
        }

        /// <summary>表格单元：固定宽度的一格文字。</summary>
        public static Label Cell(string text, int width, params string[] classes)
        {
            Label label = Label(text, classes);
            label.AddToClassList("cell");
            label.style.width = width;
            label.style.minWidth = width;
            return label;
        }

        public static VisualElement Spacer()
        {
            var e = new VisualElement();
            e.style.flexGrow = 1;
            return e;
        }

        /// <summary>千分比进度条（0～1000）。</summary>
        public static VisualElement Bar(int permille, int width, string cls)
        {
            VisualElement track = El("bar");
            track.style.width = width;
            VisualElement fill = El("bar-fill", cls);
            fill.style.width = Length.Percent(Mathf.Clamp(permille, 0, 1000) / 10f);
            track.Add(fill);
            return track;
        }

        /// <summary>演示美术（Resources/Art/）：有图就设成背景，没有图返回 false，界面照常是纯色。</summary>
        public static bool Art(VisualElement e, string name)
        {
            Texture2D? tex = Resources.Load<Texture2D>("Art/" + name);
            if (tex == null)
            {
                return false;
            }

            e.style.backgroundImage = new StyleBackground(tex);
            return true;
        }

        public static string Stars(int stars) => stars <= 0 ? "－" : new string('★', stars) + new string('☆', Math.Max(0, 5 - stars));
    }
}
