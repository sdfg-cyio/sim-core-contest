using Newtonsoft.Json;
using UnityEngine;

namespace AnimeStudio.Unity
{
    /// <summary>
    /// 表现层常量（Resources/UI/presentation.json）。只影响画面节奏，不进 Core、不进存档（架构铁律 7 的表现层版本）。
    /// 文件缺失或字段缺失时用这里的默认值。
    /// </summary>
    public sealed class PresentationConfig
    {
        /// <summary>1x 下一周的真实秒数（2x / 4x 按倍速除）。</summary>
        public float WeekSeconds = 10f;

        /// <summary>每人最多隔这么久冒一次字（真实时间，不随倍速变）。</summary>
        public float PopIntervalSeconds = 1.2f;

        public float PopRiseSeconds = 0.9f;

        /// <summary>同房间同时浮着的字超过这个数 → 改在门牌上冒房间合计。</summary>
        public int MaxPopsPerRoom = 6;

        /// <summary>疲劳 / 士气显示值的指数平滑时间常数（秒，真实时间）。</summary>
        public float SmoothTau = 2f;

        /// <summary>「困」概率 = clamp((疲劳 − tiredFrom) / tiredSpan)，疲劳按 0～1000 计（15.3）。</summary>
        public int TiredFrom = 600;

        public int TiredSpan = 400;

        public int MoraleLow = 30;

        public int MoraleHigh = 75;

        /// <summary>播出发生在一周演出的哪个进度（0～1）。</summary>
        public float AirAtProgress = 0.6f;

        public float TvSeconds = 1.5f;

        /// <summary>高倍速下电视只闪这么久。</summary>
        public float TvFlashSeconds = 0.3f;

        /// <summary>达到这个倍速算「高倍速」（电视只闪、不演长动作）。</summary>
        public int FastSpeed = 4;

        public int SeatWidth = 64;

        public int StageHeight = 380;

        public static PresentationConfig Load()
        {
            TextAsset? asset = Resources.Load<TextAsset>("UI/presentation");
            if (asset == null)
            {
                return new PresentationConfig();
            }

            return JsonConvert.DeserializeObject<PresentationConfig>(asset.text) ?? new PresentationConfig();
        }
    }
}
