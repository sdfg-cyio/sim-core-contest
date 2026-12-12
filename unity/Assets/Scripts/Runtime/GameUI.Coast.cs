using UnityEngine;
using UnityEngine.UIElements;
using static AnimeStudio.Unity.UiKit;

namespace AnimeStudio.Unity
{
    public sealed partial class GameUI
    {
        private static VisualElement Coast(VisualElement frame, int episode)
        {
            frame.style.overflow = Overflow.Hidden;
            frame.generateVisualContent += context => DrawShore(context, episode);
            VisualElement train = El("shot-frame");
            train.generateVisualContent += DrawTrain;
            frame.Add(train);
            MoveTrain(train, 0);
            VisualElement bridge = El("shot-frame");
            bridge.generateVisualContent += DrawBridge;
            frame.Add(bridge);
            return train;
        }

        private static void MoveTrain(VisualElement train, float progress)
        {
            train.style.translate = new Translate(Length.Percent(17 - 168 * Mathf.Repeat(progress + .5f, 1) + 84), 0);
        }

        private readonly struct Cel
        {
            private readonly Painter2D _pen;
            private readonly float _horizontal, _vertical;

            public Cel(MeshGenerationContext context)
            {
                _pen = context.painter2D;
                _horizontal = context.visualElement.layout.width / 960;
                _vertical = context.visualElement.layout.height / 540;
            }

            private Vector2 Point(float left, float top) => new Vector2(left * _horizontal, top * _vertical);

            public void Bar(float left, float top, float width, float height, Color ink)
            {
                _pen.fillColor = ink;
                _pen.BeginPath();
                _pen.MoveTo(Point(left, top));
                _pen.LineTo(Point(left + width, top));
                _pen.LineTo(Point(left + width, top + height));
                _pen.LineTo(Point(left, top + height));
                _pen.ClosePath();
                _pen.Fill();
            }

            public void Disc(float left, float top, float radius, Color ink)
            {
                _pen.fillColor = ink;
                _pen.BeginPath();
                _pen.Arc(Point(left, top), radius * _vertical, 0, 360);
                _pen.Fill();
            }

            public void Wire(float left, float top, float right, float bottom, float thickness, Color ink)
            {
                _pen.strokeColor = ink;
                _pen.lineWidth = Mathf.Max(.55f, thickness * _vertical);
                _pen.BeginPath();
                _pen.MoveTo(Point(left, top));
                _pen.LineTo(Point(right, bottom));
                _pen.Stroke();
            }
        }

        private static readonly Color BridgeInk = new Color32(23, 28, 56, 255);

        private static void DrawShore(MeshGenerationContext context, int episode)
        {
            var cel = new Cel(context);
            var random = new System.Random(episode);
            bool blue = (episode & 1) != 0;
            Color sky = blue ? new Color32(20, 31, 82, 255) : new Color32(61, 64, 138, 255);
            Color haze = blue ? new Color32(90, 159, 203, 255) : new Color32(230, 118, 143, 255);
            Color horizon = blue ? new Color32(255, 185, 155, 255) : new Color32(255, 207, 129, 255);
            for (int row = 0; row < 540; row += 3)
            {
                Color tint = row < 180 ? Color.Lerp(sky, haze, row / 180f) : row < 300
                    ? Color.Lerp(haze, horizon, (row - 180) / 120f)
                    : Color.Lerp(haze, BridgeInk, (row - 300) / 240f);
                cel.Bar(0, row, 960, 4, tint);
            }
            int sun = random.Next(540, 784);
            for (int ring = 8; ring >= 0; ring--)
                cel.Disc(sun, 204, 46 + ring * 11, ring == 0 ? new Color32(255, 248, 196, 255) : new Color(1, .8f, .52f, .055f));
            for (int cloud = 0; cloud < 18; cloud++)
            {
                int left = random.Next(-100, 910), top = random.Next(46, 254);
                int length = random.Next(52, 225);
                cel.Bar(left, top, length, 3, new Color(1, .82f, .68f, .42f));
                cel.Bar(left + 25, top - 4, length * .6f, 4, new Color(1, .76f, .65f, .22f));
            }
            for (int layer = 0; layer < 2; layer++)
            {
                Color ridge = Color.Lerp(haze, BridgeInk, .38f + layer * .26f);
                for (int left = 0; left < 960; left += 3)
                {
                    float depth = Mathf.Max(0, 48 - layer * 18 + 26 * Mathf.Sin(left * .008f + layer)
                        + 9 * Mathf.Sin(left * .04f) - 54 * Mathf.Exp(-Mathf.Pow((left - sun) / 175f, 2)));
                    cel.Bar(left, 300 - depth, 4, depth + 1, ridge);
                }
            }
            for (int glint = 0; glint < 245; glint++)
            {
                int top = random.Next(301, 536), spread = (top - 260) / 2;
                bool warm = glint % 3 == 0;
                cel.Bar(warm ? sun + random.Next(-spread, spread) : random.Next(960), top, random.Next(4, 38), 2,
                    warm ? new Color(1, .84f, .55f, .68f) : new Color(.76f, .9f, 1, .29f));
            }
            for (int bird = 0; bird < 5; bird++)
            {
                int left = random.Next(200, 465), top = random.Next(120, 200);
                cel.Wire(left - 8, top - 4, left, top, 2, BridgeInk);
                cel.Wire(left, top, left + 7, top - 6, 2, BridgeInk);
            }
        }

        private static void DrawTrain(MeshGenerationContext context)
        {
            var cel = new Cel(context);
            Color cream = new Color32(235, 203, 166, 255);
            for (int car = 0; car < 3; car++)
            {
                int left = car * 209;
                cel.Bar(left + 24, 338, 126, 7, BridgeInk);
                cel.Bar(left, 344, 205, 63, BridgeInk);
                cel.Bar(left + 2, 347, 201, 51, cream);
                cel.Bar(left + 2, 382, 201, 9, new Color32(185, 51, 64, 255));
                for (int pane = 0; pane < 9; pane++)
                {
                    int window = left + 6 + pane * 22;
                    cel.Bar(window, 353, 17, 24, BridgeInk);
                    cel.Bar(window + 2, 355, 13, 19, new Color32(255, 187, 97, 255));
                    if ((car + pane) % 3 != 0) cel.Disc(window + 8, 372, 4, BridgeInk);
                }
                cel.Bar(left + 12, 405, 38, 6, BridgeInk);
                cel.Bar(left + 150, 405, 38, 6, BridgeInk);
            }
            cel.Disc(4, 389, 5, Color.white);
        }

        private static void DrawBridge(MeshGenerationContext context)
        {
            var cel = new Cel(context);
            cel.Bar(0, 410, 960, 16, BridgeInk);
            cel.Bar(0, 430, 960, 5, BridgeInk);
            for (int left = 64; left < 960; left += 242)
            {
                cel.Bar(left, 426, 22, 114, BridgeInk);
                cel.Wire(left + 10, 475, left - 44, 424, 10, BridgeInk);
                cel.Wire(left + 10, 475, left + 64, 424, 10, BridgeInk);
                cel.Bar(left + 8, 290, 5, 122, BridgeInk);
                cel.Bar(left - 9, 301, 40, 4, BridgeInk);
            }
            cel.Bar(0, 306, 960, 2, BridgeInk);
            cel.Bar(0, 325, 960, 2, BridgeInk);
            for (int left = 0; left < 960; left += 7)
                cel.Wire(left, 545, left + 13, 518 + 16 * Mathf.Sin(left * .15f) - 38 * Mathf.Cos(left * .007f), 8, BridgeInk);
        }
    }
}
