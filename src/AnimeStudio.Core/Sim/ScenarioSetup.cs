using System;
using AnimeStudio.Core.Model;

namespace AnimeStudio.Core.Sim;

/// <summary>
/// W3 验收场景（Console / Tools / 测试共用，保证三处跑的是同一份数值）。
///   最小团队 8 人：1 编剧、1 演出、3 原画、2 动画、1 仕上摄影，配音外包 —— 必须做不完一季。
///   标准团队 12 人：原画 ×2、动画 ×2、仕上 ×2 —— 必须刚好做得完（0～1 话强行交片）。
/// </summary>
public static class ScenarioSetup
{
    /// <summary>12 话季构成（数值锚点用；混入日常回控制平均负担）。
    /// 负载档位于 v0.4.1 校准（转折/高潮 2、泳装/收尾 1）：std 团队 16 周前置下
    /// 存稿 6 且最多 1 话强行；原转折 3/高潮 4 使尾部话数学上必然 3+ 话强行。</summary>
    public static readonly string[] DefaultSeason =
    {
        "intro",      // 1  引入（load 2）
        "daily",      // 2  日常（load 1）
        "event",      // 3  事件（load 2）
        "character",  // 4  角色回（load 2）
        "daily",      // 5  日常（load 1）
        "relationship", // 6 关系回（load 2）
        "event",      // 7  事件（load 2）
        "turning",    // 8  转折（load 2）
        "swimsuit",   // 9  泳装回（load 1）
        "climax",     // 10 高潮（load 2）
        "character",  // 11 角色回（load 2）
        "finale",     // 12 收尾（load 1）
    };

    /// <summary>W2 数值锚点团队（最小团队 8 人），配音外包。</summary>
    public static void AddMinimumTeam(GameState state)
    {
        int id = 1;
        void Add(string name, string jobId) =>
            state.AddEmployee(new Employee { Id = id++, Name = name, JobId = jobId });

        Add("宫森", "screenwriter");
        Add("铃木", "director");
        Add("小林", "key-animator");
        Add("佐佐木", "key-animator");
        Add("田中", "key-animator");
        Add("山本", "inbetweener");
        Add("中村", "inbetweener");
        Add("井上", "finisher");
    }

    /// <summary>标准团队 12 人：原画扩大约 2 倍，仕上 ×2。</summary>
    public static void AddStandardTeam(GameState state)
    {
        int id = 1;
        void Add(string name, string jobId) =>
            state.AddEmployee(new Employee { Id = id++, Name = name, JobId = jobId });

        Add("宫森", "screenwriter");
        Add("铃木", "director");
        Add("小林", "key-animator");
        Add("佐佐木", "key-animator");
        Add("田中", "key-animator");
        Add("藤原", "key-animator");
        Add("渡边", "key-animator");
        Add("伊藤", "key-animator");
        Add("山本", "inbetweener");
        Add("中村", "inbetweener");
        Add("井上", "finisher");
        Add("阿部", "finisher");
    }

    /// <summary>按季构成创建 12 话作品；开播周 = preweeks + 1。</summary>
    public static AnimeWork CreateSeason(
        GameState state, string title, int preweeks, string[]? episodeTypeIds = null)
    {
        string[] season = episodeTypeIds ?? DefaultSeason;
        return ProductionSetup.CreateWork(state, title, preweeks + 1, season);
    }
}
