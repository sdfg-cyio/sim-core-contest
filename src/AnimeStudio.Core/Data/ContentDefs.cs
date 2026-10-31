using System.Collections.Generic;

namespace AnimeStudio.Core.Data;

/// <summary>题材大类（v0.35，12 类）：id → 中文名。顺序 = 企划页分组顺序。</summary>
public static class ElementCategories
{
    public static readonly IReadOnlyList<(string Id, string Name)> All = new[]
    {
        ("life", "生活"), ("sports", "运动"), ("scifi", "科幻"), ("fantasy", "奇幻"), ("horror", "恐怖"), ("history", "历史"),
        ("military", "军事"), ("adventure", "冒险"), ("suspense", "悬疑"), ("profession", "职业"), ("music", "音乐"), ("hobby", "兴趣"),
    };

    public static string NameOf(string id)
    {
        foreach ((string i, string n) in All)
        {
            if (i == id)
            {
                return n;
            }
        }

        return id;
    }

    public static bool IsValid(string id)
    {
        foreach ((string i, _) in All)
        {
            if (i == id)
            {
                return true;
            }
        }

        return false;
    }
}

/// <summary>
/// 题材元素（elements.json，v0.10）。只存机制属性；可表现的素材（名词、场景、冷知识、粉丝群）在语言文件里，
/// 键为 element.&lt;id&gt;.noun / scene / trivia / fans。
/// </summary>
public sealed class ElementDef
{
    public string Id { get; set; } = string.Empty;

    /// <summary>默认显示名（语言文件 element.&lt;id&gt;.name 优先）。</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>题材大类（v0.35，终版/题材.csv 大类栏；取值见 ElementCategories）。规则原子 elementCategory 读它。</summary>
    public string Category { get; set; } = string.Empty;

    /// <summary>受众 / 调性标签（W11 市场系统用）。稀有 rare / 饱和 saturated 进企划的新鲜度因子（v0.19）。</summary>
    public List<string> Tags { get; set; } = new();

    /// <summary>这个题材擅长的话型（v0.19 企划因子：主题材的这些话型 +，副题材减半）。不带冒号视为 core。</summary>
    public List<string> FavoredEpisodeTypes { get; set; } = new();

    /// <summary>调性（v0.19）：主副题材调性冲突（见 balance.score.toneClashes）会扣作品企划分。</summary>
    public List<string> Tones { get; set; } = new();

    /// <summary>对各受众人群的吸引度‰（v0.22，键 = balance.audience.groups 的 id，缺省 0）。</summary>
    public Dictionary<string, int> Audience { get; set; } = new();

    /// <summary>调性底色（v0.22，键 = 治愈 / 搞笑 / 热血 / 沉重，建议和为 1000）。</summary>
    public Dictionary<string, int> Mood { get; set; } = new();
}

/// <summary>
/// 评论模板（comment_templates.json，v0.10）。模板只描述「什么时候用、发到哪、多热」；
/// 文字变体在语言文件 template.&lt;id&gt;（字符串数组），占位符见 CommentPlaceholders。
/// 铁律：每个模板都由一个模拟事实触发（trigger），生成的评论带事实引用，能追溯。
/// </summary>
public sealed class CommentTemplateDef
{
    public string Id { get; set; } = string.Empty;

    /// <summary>danmaku（弹幕）/ comment（评论区）/ trend（热搜）。</summary>
    public string Channel { get; set; } = string.Empty;

    /// <summary>episode（每话播出）/ work（完结）。</summary>
    public string Scope { get; set; } = "episode";

    public CommentTriggerDef Trigger { get; set; } = new();

    /// <summary>被选中的相对权重（≥ 1）。</summary>
    public int Weight { get; set; } = 10;

    /// <summary>基础热度：点赞数的量级。</summary>
    public int Heat { get; set; } = 1000;

    /// <summary>
    /// 附加条件（v0.11 规则引擎，全部成立才可用）。上下文：作品、本话、{staff} 员工、{character} 角色。
    /// 越具体越优先：实际权重 = weight × (1 + 原子条件个数)。
    /// </summary>
    public List<Rules.ConditionDef> Conditions { get; set; } = new();

    /// <summary>
    /// v0.24.2：可用年份 [起, 止]（含两端，按作品播出年）。空 = 不分年代。
    /// 年代只是过滤：带梗的句子标上年份，不会让每层内容乘上年代数。不计入具体度。
    /// </summary>
    public List<int> Years { get; set; } = new();

    public bool InYear(int year) => Years.Count < 2 || (year >= Years[0] && year <= Years[1]);
}

public sealed class CommentTriggerDef
{
    public string Type { get; set; } = string.Empty;

    /// <summary>quality / evaluation 的阈值（0～100）。episodeTag 下 &gt; 0 时同时要求本话质量达标（below 时低于）。</summary>
    public int Threshold { get; set; }

    public bool Below { get; set; }

    /// <summary>episodeTag / incidentTag 用。</summary>
    public string Tag { get; set; } = string.Empty;

    /// <summary>audienceNote 用：观众印象规则 ID。</summary>
    public string NoteId { get; set; } = string.Empty;
}

public static class CommentChannels
{
    public const string Danmaku = "danmaku";
    public const string Comment = "comment";
    public const string Trend = "trend";

    public static readonly IReadOnlyList<string> All = new[] { Danmaku, Comment, Trend };
}

/// <summary>评论触发类型。episode 作用域看本话，work 作用域看整部作品（完结后）。</summary>
public static class CommentTriggers
{
    /// <summary>任何一话（兜底，靠题材素材出彩）。</summary>
    public const string Always = "always";

    /// <summary>本话有 1 名以上主角色 → {character}。</summary>
    public const string Featured = "featured";

    /// <summary>本话有 2 名主角色（关系回）→ {character} {other}。</summary>
    public const string Pair = "pair";

    /// <summary>本话总质量 ≥ threshold（below 时 &lt;）。</summary>
    public const string Quality = "quality";

    /// <summary>本话神作画 → {staff} = 作画贡献最多的人。</summary>
    public const string GodAnimation = "godAnimation";

    /// <summary>本话作画崩坏。</summary>
    public const string Breakdown = "breakdown";

    /// <summary>本话强行交片或未完成版。</summary>
    public const string Forced = "forced";

    /// <summary>本话是总集篇。</summary>
    public const string Recap = "recap";

    /// <summary>本话话型卡带 tag。</summary>
    public const string EpisodeTag = "episodeTag";

    /// <summary>本作人气第 1 的角色 → {character}。</summary>
    public const string TopCharacter = "topCharacter";

    /// <summary>上一话播出后到本话播出之间，本作 / 本队触发过 commentTags 含 tag 的事件 → {staff} = 事件员工。</summary>
    public const string IncidentTag = "incidentTag";

    /// <summary>名场面：{scene} = 本话名场面（题材场景 × 角色原型动作）。</summary>
    public const string Scene = "scene";

    /// <summary>work 作用域：作品评价 ≥ threshold（below 时 &lt;）。</summary>
    public const string Evaluation = "evaluation";

    /// <summary>work 作用域：作品有这条观众印象 / 期待 → {character} {other} 取自该条。</summary>
    public const string AudienceNote = "audienceNote";

    public static readonly IReadOnlyList<string> EpisodeScope = new[]
    {
        Always, Featured, Pair, Quality, GodAnimation, Breakdown, Forced, Recap, EpisodeTag, TopCharacter, IncidentTag, Scene,
    };

    public static readonly IReadOnlyList<string> WorkScope = new[] { Evaluation, AudienceNote, TopCharacter, Always };
}

/// <summary>模板文字可用的占位符。填不上（例如只有一个题材却用了 elemB）的模板本次跳过。</summary>
public static class CommentPlaceholders
{
    /// <summary>
    /// 固定占位符。另有两种带参数的（v0.11）：{lead}（主角名）、{elem:&lt;题材 ID&gt;.&lt;字段&gt;}（指定题材的素材，
    /// 如 {elem:dinosaur.noun}，配合 element 条件写专属评论；字段为 name / noun / scene / trivia / fans）。
    /// </summary>
    public static readonly IReadOnlyList<string> All = new[]
    {
        "title", "episode", "character", "other", "staff", "scene", "value", "lead", "va",
        "elemA.name", "elemA.noun", "elemA.scene", "elemA.trivia", "elemA.fans",
        "elemB.name", "elemB.noun", "elemB.scene", "elemB.trivia", "elemB.fans",
        "action",
    };
}
