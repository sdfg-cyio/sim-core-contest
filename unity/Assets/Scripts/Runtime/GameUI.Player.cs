using UnityEngine;
using UnityEngine.UIElements;
using static AnimeStudio.Unity.UiKit;

namespace AnimeStudio.Unity
{
    public sealed partial class GameUI
    {
        private bool _hideComments;
        private VisualElement? _frame;
        private VisualElement? _train;
        private VisualElement? _progress;
        private float _shotTime;

        private VisualElement Player(VisualElement screen)
        {
            VisualElement slot = Col("screen-slot");
            VisualElement player = Col("broadcast");
            slot.Add(player);
            _shotTime = 0;
            _frame = El("shot-frame");
            _train = Coast(_frame, _ciliEpisodeId);
            screen.Add(_frame);
            screen.Add(Label("ON AIR", "air-light"));
            screen.RegisterCallback<GeometryChangedEvent>(evt =>
            {
                if (evt.newRect.width != evt.oldRect.width && evt.newRect.width > 0)
                    screen.style.height = evt.newRect.width * 9 / 16;
            });
            player.Add(screen);
            VisualElement track = El("shot-track");
            _progress = El("shot-fill");
            track.Add(_progress);
            player.Add(track);
            VisualElement tools = Row("screen-tools");
            tools.Add(Label("番剧预览   /   循环演出", "small", "dim"));
            tools.Add(Spacer());
            string State() => _hideComments ? "弹幕：关" : "弹幕：开";
            var toggle = new Button { text = State() };
            toggle.clicked += () =>
            {
                _hideComments = !_hideComments;
                toggle.text = State();
                screen.EnableInClassList("no-flying", _hideComments);
            };
            screen.EnableInClassList("no-flying", _hideComments);
            tools.Add(toggle);
            VisualElement cinema = Col("cinema");
            cinema.RegisterCallback<GeometryChangedEvent>(evt =>
            {
                if (evt.newRect.size != evt.oldRect.size)
                    player.style.width = Mathf.Min(evt.newRect.width - 48, (evt.newRect.height - 96) * 16 / 9);
            });
            var expand = new Button { text = "沉浸观看" };
            expand.clicked += () =>
            {
                if (cinema.parent == null)
                {
                    _root.Add(cinema);
                    cinema.Add(player);
                    player.style.width = Mathf.Min(_root.layout.width - 48, (_root.layout.height - 96) * 16 / 9);
                    expand.text = "退出沉浸";
                }
                else
                {
                    slot.Add(player);
                    player.style.width = StyleKeyword.Null;
                    cinema.RemoveFromHierarchy();
                    expand.text = "沉浸观看";
                }
            };
            tools.Add(expand);
            player.Add(tools);
            return slot;
        }

        private void PanShot(float dt)
        {
            if (_frame == null || _progress == null) return;
            _shotTime = (_shotTime + dt) % 16;
            float phase = _shotTime * Mathf.PI / 8;
            if (_train != null) MoveTrain(_train, _shotTime / 16);
            float zoom = 1.12f - .07f * Mathf.Cos(phase);
            _frame.style.scale = new Scale(new Vector3(zoom, zoom, 1));
            _frame.style.translate = new Translate(Length.Percent(2 * Mathf.Sin(phase)), 0);
            _progress.style.width = Length.Percent(100 * _shotTime / 16);
        }
    }
}
