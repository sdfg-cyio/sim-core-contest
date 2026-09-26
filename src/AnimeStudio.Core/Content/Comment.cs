using System.Collections.Generic;

namespace AnimeStudio.Core.Content;

/// <summary>
/// 一条生成的评论（v0.10，内容层）。不进快照：由状态 + ContentRng 派生，同样的输入永远得到同样的评论。
/// Facts 是这条评论依据的模拟事实（"episode:12"、"character:3"、"element:core:dinosaur"、"incident:5"、"note:core:god_animation"……），
/// 满足「每一条评论都必须能追溯到模拟里的某个事实」。
/// </summary>
public sealed class Comment
{
    public string TemplateId { get; set; } = string.Empty;

    /// <summary>danmaku / comment / trend。</summary>
    public string Channel { get; set; } = string.Empty;

    public string Text { get; set; } = string.Empty;

    /// <summary>点赞 / 热度（热搜为热度值，弹幕为 0）。</summary>
    public int Likes { get; set; }

    public List<string> Facts { get; } = new();
}

/// <summary>一话播出后的评论区（或完结后的总评），按频道分组、各自按热度降序。</summary>
public sealed class CommentFeed
{
    /// <summary>本话名场面（题材场景 × 角色原型动作）；没有素材时为空。</summary>
    public string Scene { get; set; } = string.Empty;

    public List<Comment> Danmaku { get; } = new();

    public List<Comment> Comments { get; } = new();

    public List<Comment> Trends { get; } = new();

    public IEnumerable<Comment> All()
    {
        foreach (Comment c in Danmaku)
        {
            yield return c;
        }

        foreach (Comment c in Comments)
        {
            yield return c;
        }

        foreach (Comment c in Trends)
        {
            yield return c;
        }
    }
}
