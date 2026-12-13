using UnityEngine;
using UnityEngine.UIElements;

namespace AnimeStudio.Unity
{
    internal sealed class DeskArtist : VisualElement
    {
        private static readonly Color32[] Hair =
        {
            new(241,135,158,255), new(83,81,132,255), new(132,191,202,255), new(215,174,115,255),
            new(182,146,237,255), new(79,110,147,255), new(211,218,246,255), new(182,103,84,255)
        };
        private static readonly Color Ink = new Color32(28,30,60,255);
        private readonly int identity;
        private readonly Color jacket;
        private bool blink, working, late;
        private int stroke;

        public DeskArtist(int id, Color accent)
        {
            identity = id;
            jacket = accent;
            pickingMode = PickingMode.Ignore;
            generateVisualContent += Draw;
        }

        public void Pose(float clock, bool busy, bool overtime)
        {
            float time = clock + identity * .731f;
            bool closed = Mathf.Repeat(time, 3.4f + identity % 4 * .41f) < .14f;
            int step = busy ? (int)(time * 5) % 4 : 0;
            if (blink == closed && working == busy && late == overtime && stroke == step) return;
            blink = closed;
            working = busy;
            late = overtime;
            stroke = step;
            MarkDirtyRepaint();
        }

        private void Draw(MeshGenerationContext context)
        {
            var pen = context.painter2D;
            float scale = Mathf.Min(contentRect.width / 72, contentRect.height / 72);
            if (!(scale > 0)) return;
            Vector2 origin = new((contentRect.width - 72 * scale) / 2, contentRect.height - 72 * scale);
            Vector2 Point(float left, float top) => origin + new Vector2(left, top) * scale;
            void Dot(Color color, float left, float top, float radius)
            {
                pen.BeginPath();
                pen.fillColor = color;
                pen.Arc(Point(left,top), radius * scale, 0, 360);
                pen.Fill();
            }
            void Shape(Color color, params float[] points)
            {
                pen.BeginPath();
                pen.fillColor = color;
                pen.MoveTo(Point(points[0], points[1]));
                for (int index = 2; index < points.Length; index += 2)
                    pen.LineTo(Point(points[index], points[index + 1]));
                pen.ClosePath();
                pen.Fill();
            }

            Color hair = Hair[identity % Hair.Length];
            Color shadow = Color.Lerp(hair, Ink, .42f);
            Color skin = identity % 5 == 2 ? new Color32(214,148,108,255) : new Color32(255,223,193,255);
            Color light = late ? new Color32(255,191,96,255) : new Color32(106,244,236,255);
            int cut = identity % 5;
            Shape(Ink, 4,49, 18,47, 25,72, 9,72);
            Shape(new Color32(65,78,115,255), 6,51, 16,50, 21,69, 11,69);
            if (cut == 0 || cut == 3)
            {
                Dot(shadow, 12,17,10);
                if (cut == 0) Shape(hair, 4,16, 16,17, 12,43, 3,56, 5,38, 1,43);
                Dot(jacket, 16,14,4);
            }
            Dot(Ink,30,28,22);
            Dot(shadow,30,28,21);
            if (cut == 1) Shape(shadow,9,26, 8,56, 20,49, 18,56, 42,49, 46,33);
            Shape(Ink,14,72, 15,54, 24,44, 36,44, 43,55, 45,72);
            Shape(jacket,16,72, 17,54, 24,46, 35,46, 41,55, 43,72);
            Shape(Color.Lerp(jacket, Ink,.38f),16,72, 18,54, 26,60, 35,72);
            Shape(Color.white,24,46, 38,46, 34,57);
            Dot(skin,34,31,16);
            Dot(skin,18,34,4);
            Dot(new Color(1,.34f,.38f,.38f),29,38,2.6f);
            foreach (int eye in new[] {33,45})
            {
                Shape(Ink,eye-3,31, eye+2,30, eye+2,32, eye-2,33);
                if (blink) continue;
                Dot(Ink,eye,33,2.6f);
                Dot(Color.white,eye+.7f,32,1);
            }
            Shape(Ink,38,40, 42,39, 41,40.5f, 39,41);
            Shape(hair,9,28, 12,17, 20,10, 32,7, 45,13, 51,22, 52,29, 42,21, 43,28, 35,22, 26,31, 27,25, 21,39, 18,29, 14,35);
            if (cut == 2) Shape(hair,12,21, 6,12, 19,15, 17,4, 32,11, 40,3, 42,17);
            if (cut == 4) Shape(hair,11,22, 21,12, 23,33, 17,46, 18,35, 11,42);
            Shape(Color.Lerp(hair, Color.white,.54f),15,19, 20,14, 27,13, 23,16, 24,17);
            Shape(Color.white,28,13, 32,13, 30,15, 27,15);
            if (identity % 3 == 1)
            {
                Dot(Ink,16,31,7);
                Dot(jacket,16,31,5);
                Dot(light,16,31,2);
            }
            else Shape(jacket,12,23, 21,19, 22,21, 13,25);
            if (identity % 4 == 0)
            {
                pen.strokeColor = Ink;
                pen.lineWidth = 1.1f * scale;
                foreach (int eye in new[] {33,45})
                {
                    pen.BeginPath();
                    pen.Arc(Point(eye,33),5.6f*scale,0,360);
                    pen.Stroke();
                }
            }
            Shape(Ink,32,71, 49,62, 66,62, 61,71);
            Shape(working ? light : Color.gray,38,69, 50,64, 63,64, 58,69);
            float hand = working ? 42 + Mathf.Abs(2-stroke)*3 : 38;
            Shape(Ink,21,54, 25,51, hand,59, hand,66, 26,66);
            Shape(jacket,22,55, 26,53, hand-3,59, hand-5,65, 27,64);
            Dot(skin,hand,62,3.6f);
            if (working) Shape(Ink,hand-4,52, hand-2,51, hand+4,67);
            Shape(Ink,55,61, 60,36, 71,38, 66,62, 64,62, 65,72, 57,72, 61,61);
            Shape(working ? light : Color.gray,57,59, 61,38, 63,38, 59,59);
            Shape(new Color32(58,76,112,255),60,59, 64,39, 69,40, 65,60);
            if (working) Dot(light,64,56-stroke,1);
        }
    }
}
