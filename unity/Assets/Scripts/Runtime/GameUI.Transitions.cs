using UnityEngine;
using UnityEngine.UIElements;
using static AnimeStudio.Unity.UiKit;

namespace AnimeStudio.Unity
{
    public sealed partial class GameUI
    {
        private bool _opened;
        private int? _lastBroadcast;

        private static VisualElement BuildCover()
        {
            VisualElement cover = Col("night-cover");
            cover.generateVisualContent += DrawCity;
            cover.Add(Label("STUDIO SIM    /    ANIMATION PRODUCTION", "station-id"));
            cover.Add(Label("深夜放送室", "game-title"));
            cover.Add(Label("动画工作室经营模拟", "cover-caption"));
            VisualElement crew = Row("cover-crew");
            foreach (int person in new[] { 0, 7, 4, 6 })
            {
                var artist = new DeskArtist(person, Color.Lerp(new Color32(109,229,218,255), new Color32(255,161,100,255), person / 7f));
                artist.AddToClassList("cover-artist");
                artist.schedule.Execute(() => artist.Pose(Time.unscaledTime, true, false)).Every(100);
                crew.Add(artist);
            }
            cover.Add(crew);
            cover.Add(El("cover-desk"));
            return cover;
        }

        private static void DrawCity(MeshGenerationContext context)
        {
            float width = context.visualElement.layout.width;
            float height = context.visualElement.layout.height;
            Painter2D pen = context.painter2D;
            var random = new System.Random(703);
            void Block(float left, float top, float span, float depth, Color color)
            {
                pen.fillColor = color;
                pen.BeginPath();
                pen.MoveTo(new Vector2(left, top));
                pen.LineTo(new Vector2(left + span, top));
                pen.LineTo(new Vector2(left + span, top + depth));
                pen.LineTo(new Vector2(left, top + depth));
                pen.ClosePath();
                pen.Fill();
            }
            for (int band = 0; band < 64; band++)
                Block(0, height * band / 64, width, height / 64 + 1,
                    Color.Lerp(new Color32(12, 21, 49, 255), new Color32(92, 121, 171, 255), band / 63f));
            for (int star = 0; star < 90; star++)
                Block((float)random.NextDouble() * width, (float)random.NextDouble() * height * .6f, 2, 2, new Color(1, 1, 1, .38f));
            for (int ring = 5; ring >= 0; ring--)
            {
                pen.fillColor = ring == 0 ? new Color32(255, 232, 186, 255) : new Color(1, .78f, .53f, .05f);
                pen.BeginPath();
                pen.Arc(new Vector2(width * .81f, height * .24f), width * (.058f + ring * .015f), 0, 360);
                pen.Fill();
            }
            for (int layer = 0; layer < 2; layer++)
            {
                for (float left = -12; left < width;)
                {
                    int span = random.Next(42, 110);
                    float roof = height * (random.Next(42, 62) + layer * 13) / 100;
                    Color ink = layer == 0 ? new Color32(41, 61, 98, 255) : new Color32(21, 34, 62, 255);
                    Block(left, roof, span, height - roof, ink);
                    Block(left + 12, roof - 13, span / 3, 14, ink);
                    Block(left + 16, roof - 38, 2, 30, ink);
                    Block(left + 15, roof - 39, 4, 3, new Color32(255, 104, 108, 255));
                    for (float row = roof + 12; row < height * .86f; row += 17)
                        for (float col = left + 7; col < left + span - 10; col += 14)
                            if (random.Next(4) == 0) Block(col, row, 8, 5, random.Next(3) == 0
                                ? new Color32(255, 205, 135, 255) : new Color32(94, 156, 186, 255));
                    left += span + 3;
                }
            }
        }

        private void Premiere(int episode, string name, string title)
        {
            VisualElement curtain = Col("cue");
            VisualElement vista = El("shot-frame");
            VisualElement train = Coast(vista, episode);
            curtain.Add(vista);
            VisualElement band = Col("premiere-band");
            band.Add(Label("ON AIR    /    " + name, "cue-signal", "wrap-text"));
            Label caption = Label(title, "cue-caption", "wrap-text");
            band.Add(caption);
            curtain.Add(band);
            curtain.RegisterCallback<PointerDownEvent>(evt => { evt.StopPropagation(); curtain.RemoveFromHierarchy(); });
            _root.Add(curtain);
            float start = Time.unscaledTime;
            curtain.schedule.Execute(() =>
            {
                float progress = (Time.unscaledTime - start) / 1.15f;
                if (progress >= 1) { curtain.RemoveFromHierarchy(); return; }
                float enter = Mathf.SmoothStep(0, 1, progress * 4);
                band.style.translate = new Translate(Length.Percent(100 * (enter - 1)), 0);
                caption.style.translate = new Translate(160 * Mathf.Pow(1 - progress, 6), 0);
                MoveTrain(train, .13f * progress);
                curtain.style.opacity = Mathf.Clamp01(5 * (1 - progress));
            }).Every(16);
        }

        private void Cue(VisualElement host, string signal, string title, float duration)
        {
            if (_timeline == null) return;
            VisualElement curtain = Col("cue");
            VisualElement blade = El("cue-blade");
            curtain.Add(blade);
            curtain.Add(Label(signal, "cue-signal"));
            Label caption = Label(title, "cue-caption", "wrap-text");
            curtain.Add(caption);
            curtain.RegisterCallback<PointerDownEvent>(evt => { evt.StopPropagation(); curtain.RemoveFromHierarchy(); });
            host.Add(curtain);
            float start = Time.unscaledTime;
            curtain.schedule.Execute(() =>
            {
                float progress = (Time.unscaledTime - start) / duration;
                if (progress >= 1) { curtain.RemoveFromHierarchy(); return; }
                blade.style.translate = new Translate(Length.Percent(-110 + 220 * progress), 0);
                caption.style.translate = new Translate(80 * Mathf.Pow(1 - progress, 5), 0);
                curtain.style.opacity = Mathf.Clamp01((1 - progress) * 4);
            }).Every(16);
        }
    }
}
