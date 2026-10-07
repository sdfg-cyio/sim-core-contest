using AnimeStudio.Core.Common;

namespace AnimeStudio.Core.Model;

/// <summary>一笔评级进度（v0.27，看板「最近的评级进度」）。</summary>
public sealed class StarGain
{
    public int Week { get; set; }

    /// <summary>来源说明（「《某某》完结 评价 55」「外单做得好」）。</summary>
    public string Source { get; set; } = string.Empty;

    public int Points { get; set; }
}

/// <summary>工作室升星（v0.27）。</summary>
public sealed class StudioStarEvent : GameEvent
{
    public int Stars { get; }

    public string Name { get; }

    public StudioStarEvent(int weekIndex, int stars, string name)
        : base(weekIndex)
    {
        Stars = stars;
        Name = name;
    }

    public override string ToString() => $"工作室升到 {Stars}★「{Name}」";
}
