using AnimeStudio.Core.Data;
using AnimeStudio.Core.Model;

namespace AnimeStudio.Core.Sim;

/// <summary>开局类型（v0.17，W9 开局界面）。人员配置沿用 ScenarioSetup，之后由人才市场（W10）取代。</summary>
public enum StartType
{
    /// <summary>标准工作室 19 人：不靠外包也能做完一季。</summary>
    Standard,

    /// <summary>小作坊 6 人：要靠外包才做得完。</summary>
    Tiny,

    /// <summary>最小团队 8 人：黄金场景用的配置，做一季会落下。</summary>
    Minimum,

    /// <summary>中等工作室（v0.24 新默认）：每个职位 1～2 人、中坚为主，自己做不完一季，要外包 / 接外单 / 慢慢招人。</summary>
    Mid,

    /// <summary>资金开局（v0.24）：1 亿、空办公室、名气 0，从人才市场招兵买马。</summary>
    Rich,
}

public static class NewGame
{
    /// <summary>建一局新游戏：空的一号团队 + 按开局类型放入员工。尚未立项。</summary>
    /// <param name="research">开研究（v0.34）。生涯模拟 bot 还不会研究，传 false（题材全部可用、工艺不起作用）。</param>
    public static GameState Create(GameData data, ulong seed, int startYear, StartType type, string? specialtyGenre = null, bool research = true)
    {
        var state = new GameState(startYear, seed, data) { BankEnabled = true }; // v0.29：新开局开银行（普通模式会破产）
        if (!string.IsNullOrEmpty(specialtyGenre) && GenreMasterySystem.Enabled(state))
        {
            GenreMasterySystem.SetSpecialty(state, specialtyGenre!); // v0.27.2：开局擅长题材 1 档
        }

        if (research)
        {
            ResearchSystem.StartNew(state); // v0.34：常识题材自带 + 随机送几个；擅长题材直接给
        }

        switch (type)
        {
            case StartType.Tiny:
                ScenarioSetup.AddTinyStudio(state);
                break;
            case StartType.Minimum:
                ScenarioSetup.AddMinimumTeam(state);
                break;
            case StartType.Mid:
                ScenarioSetup.AddMidStudio(state);
                break;
            case StartType.Rich:
                ScenarioSetup.SetupRichStart(state);
                break;
            default:
                ScenarioSetup.AddStandardTeam(state);
                state.ReputationBonus = ScenarioSetup.VeteranReputation; // v0.24：老牌工作室自带名气
                break;
        }

        // v0.27.8：开局资金按年代成本折算（工资、外包价涨了，同样的钱能撑的周数不变）。基准年不变。
        state.Funds = EraSystem.Cost(state, state.Funds);

        // v0.29：开局不再送宣传部（v0.23～v0.28 送 2 人）——宣传部是专业部门，要做宣传自己建、自己招宣传。

        // v0.27：开局星数（老牌工作室 3★；按开局类型，见 balance.studioRating.startStars）。要在人才市场、公告板刷新之前。
        StudioRatingSystem.SetStart(state, type.ToString().ToLowerInvariant());
        TalentSystem.Refresh(state); // v0.24：第 0 周人才市场就开放
        CommissionSystem.Refresh(state); // v0.27：第 0 周委托公告板也挂出第一季的单子
        RivalSystem.EnsureInitialized(state); // v0.27：第 0 周业界就有对手工作室和在播作品
        VoicePoolSystem.EnsureInitialized(state); // v0.29：声优池演变到开局年（第 0 周名册就是那一年的样子）
        return state;
    }

    /// <summary>开局类型的推荐开播前置周数（企划界面的默认值）。</summary>
    public static int SuggestedPreweeks(StartType type) => type switch
    {
        StartType.Tiny => ScenarioSetup.TinyPreweeks,
        StartType.Mid => ScenarioSetup.MidPreweeks,
        StartType.Rich => ScenarioSetup.StandardPreweeks,
        StartType.Minimum => 12,
        _ => ScenarioSetup.StandardPreweeks,
    };

    /// <summary>开局显示名（界面用）。</summary>
    public static string DisplayName(StartType type) => type switch
    {
        StartType.Mid => "中等工作室",
        StartType.Rich => "资金开局",
        StartType.Standard => "老牌工作室",
        StartType.Tiny => "小作坊",
        _ => "最小团队",
    };
}
