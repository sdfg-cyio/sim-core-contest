using AnimeStudio.Core.Common;

namespace AnimeStudio.Core.Model;

/// <summary>机制组技法的消息（v0.37，MechanismSystem）。Kind 决定用哪些字段，文字在 EventText。</summary>
public sealed class MechanismEvent : GameEvent
{
    /// <summary>专属卡判定：EpisodeNo、Name = 卡名、Result、Note = 原因。</summary>
    public const string Judged = "judged";

    /// <summary>一人原画断层：Name = 指定者、Note = 原因（倒下休假 / 被调走 / 累垮了 / 不在了）。</summary>
    public const string StyleBreak = "style-break";

    /// <summary>一人原画扛完全片：Name = 指定者。</summary>
    public const string SoloStyle = "solo-style";

    /// <summary>抄袭被发现：EpisodeNo = 第几话播出后。</summary>
    public const string Exposed = "exposed";

    /// <summary>赞助商给钱：Amount（万日元）。</summary>
    public const string Sponsor = "sponsor";

    public string Kind { get; }

    public string WorkTitle { get; }

    public int EpisodeNo { get; set; }

    public string Name { get; set; } = string.Empty;

    public string Result { get; set; } = string.Empty;

    public string Note { get; set; } = string.Empty;

    public long Amount { get; set; }

    public MechanismEvent(int weekIndex, string kind, string workTitle) : base(weekIndex)
    {
        Kind = kind;
        WorkTitle = workTitle;
    }
}
