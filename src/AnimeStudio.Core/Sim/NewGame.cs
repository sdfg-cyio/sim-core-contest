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
}

public static class NewGame
{
    /// <summary>建一局新游戏：空的一号团队 + 按开局类型放入员工。尚未立项。</summary>
    public static GameState Create(GameData data, ulong seed, int startYear, StartType type)
    {
        var state = new GameState(startYear, seed, data);
        switch (type)
        {
            case StartType.Tiny:
                ScenarioSetup.AddTinyStudio(state);
                break;
            case StartType.Minimum:
                ScenarioSetup.AddMinimumTeam(state);
                break;
            default:
                ScenarioSetup.AddStandardTeam(state);
                break;
        }

        // v0.23：标准工作室和小作坊开局都带一个 2 人宣传部（最小团队是黄金场景用的，不带）。
        if (type != StartType.Minimum)
        {
            ScenarioSetup.AddPromotionDepartment(state);
        }

        return state;
    }

    /// <summary>开局类型的推荐开播前置周数（企划界面的默认值）。</summary>
    public static int SuggestedPreweeks(StartType type) => type switch
    {
        StartType.Tiny => ScenarioSetup.TinyPreweeks,
        StartType.Minimum => 12,
        _ => ScenarioSetup.StandardPreweeks,
    };
}
