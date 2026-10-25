using AnimeStudio.Core.Model;

namespace AnimeStudio.Core.Rules;

/// <summary>
/// 条件求值的对象（「这部作品」「这一话」「这个人」「这个角色」）。由使用方填：
///   评论：作品 + 话 + 员工（{staff}）+ 角色（{character}）；
///   事件：触发对象对应的作品 / 话 / 员工 / 角色；
///   观众印象：作品（+ 规则找到的话 / 角色）。
/// 缺少的对象为 null：依赖它的原子条件一律不成立（not 包住时成立）。
/// </summary>
public sealed class RuleContext
{
    public RuleContext(GameState state)
    {
        State = state;
    }

    public GameState State { get; }

    public AnimeWork? Work { get; set; }

    public Episode? Episode { get; set; }

    public Employee? Employee { get; set; }

    public Character? Character { get; set; }

    /// <summary>v0.28 事件：对象所在团队（team.* 字段用；没有 = 0）。</summary>
    public int TeamId { get; set; }

    /// <summary>v0.28 事件：对象工序（process.* 字段用，配合 Episode）。</summary>
    public string ProcessId { get; set; } = string.Empty;
}
