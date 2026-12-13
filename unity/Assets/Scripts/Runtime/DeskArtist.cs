using UnityEngine;
using UnityEngine.UIElements;

namespace AnimeStudio.Unity
{
    internal sealed class DeskArtist : VisualElement
    {
        private static readonly string[] Crew = { "crew-pink", "crew-monitor", "crew-story", "crew-silver" };
        private readonly int identity;
        private readonly StyleBackground open, closed;
        private bool blinking;
        private int pose = -1;

        public static string PortraitName(int id) => Crew[id & 3];

        public DeskArtist(int id)
        {
            identity = id;
            pickingMode = PickingMode.Ignore;
            string path = "Art/" + PortraitName(id);
            open = new StyleBackground(Resources.Load<Texture2D>(path));
            closed = new StyleBackground(Resources.Load<Texture2D>(path + "-blink"));
            style.backgroundImage = open;
            style.transformOrigin = new TransformOrigin(Length.Percent(50), Length.Percent(100));
        }

        public void Pose(float clock, bool busy, bool overtime)
        {
            float time = clock + identity * .731f;
            bool blink = Mathf.Repeat(time, 3.4f + identity % 4 * .41f) < .14f;
            if (blinking != blink)
            {
                blinking = blink;
                style.backgroundImage = blink ? closed : open;
            }

            int step = busy ? (int)(time * 8) % 32 : 32;
            if (pose == step) return;
            pose = step;
            float tilt = busy ? Mathf.Sin(step * Mathf.PI / 16) * (overtime ? 1.9f : 1.1f) : 0;
            style.rotate = new Rotate(Angle.Degrees(tilt));
        }
    }
}
