using System.Collections.Generic;
using System.Linq;
using System.Text;
using AnimeStudio.Core.Data;
using AnimeStudio.Core.Model;
using AnimeStudio.Core.Sim;

namespace AnimeStudio.Core.Ai;

/// <summary>
/// 制片顾问能调用的工具。每个工具只读状态，返回一段给模型看的纯文本。
/// 全部在主线程一次算好（<see cref="Snapshot"/>），智能体在后台线程按需取用，不碰 GameState。
/// </summary>
public static class AdvisorTools
{
    public const string Studio = "studio";
    public const string Genres = "genres";
    public const string Rivals = "rivals";
    public const string History = "history";

    /// <summary>工具名 → 说明（写进系统提示）。</summary>
    public static readonly IReadOnlyList<(string Name, string Desc)> All = new[]
    {
        (Studio, "本社现状：资金、星级、员工人数与平均士气 / 疲劳、在做和在播的作品"),
        (Genres, "全部题材：当前风向（潮 / 热 / 平 / 冷 / 饱和）、市场热度、本社熟练度"),
        (Rivals, "对手：本季、下季已定档、以及打听到的企划，各自用什么题材"),
        (History, "本社做过的作品：题材、评价、最后一话观众"),
    };

    public static Dictionary<string, string> Snapshot(GameState state) => new()
    {
        [Studio] = StudioText(state),
        [Genres] = GenresText(state),
        [Rivals] = RivalsText(state),
        [History] = HistoryText(state),
    };

    private static string StudioText(GameState s)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"日期：{GameClock.GetDate(s.WeekIndex, s.StartYear)}");
        sb.AppendLine($"资金：{s.Funds} 万日元");
        sb.AppendLine($"工作室评级：{StudioRatingSystem.Stars(s)}★（{StudioRatingSystem.Name(s)}）");
        if (s.Employees.Count > 0)
        {
            sb.AppendLine($"员工 {s.Employees.Count} 人，平均士气 {s.Employees.Sum(e => e.Morale) / s.Employees.Count}/100，" +
                          $"平均疲劳 {s.Employees.Sum(e => e.Fatigue) / s.Employees.Count}/1000，周薪合计 {s.Employees.Sum(e => (long)e.WeeklySalary)} 万");
        }

        foreach (AnimeWork w in s.Works.Where(w => !w.Evaluated))
        {
            int aired = w.Episodes.Count(e => e.DeliveryStatus == DeliveryStatus.Aired);
            sb.AppendLine($"进行中：《{w.Title}》[work:{w.Id}] 已播 {aired}/{w.Episodes.Count} 话，题材 {Names(s, w.ElementIds)}");
        }

        return sb.ToString().TrimEnd();
    }

    private static string GenresText(GameState s)
    {
        var sb = new StringBuilder();
        sb.AppendLine("题材 [ref] | 风向 | 市场热度（500 为基线） | 本社熟练度");
        foreach (ElementDef e in s.Data.Elements)
        {
            string trend = s.Market is RivalMarket m && m.Trends.TryGetValue(e.Id, out int v) ? v.ToString() : "—";
            string stars = GenreMasterySystem.Stars(GenreMasterySystem.Tier(s, e.Id));
            sb.AppendLine($"{Name(s, e.Id)} [element:{e.Id}] | {CompetitionSystem.TrendMark(s, e.Id)} | {trend} | {(stars.Length > 0 ? stars : "无")}");
        }

        Fashion? f = s.Market?.Fashion;
        if (f is not null && FashionSystem.Enabled(s))
        {
            sb.AppendLine($"今年公开潮流：{(f.Explicit.Length > 0 ? Name(s, f.Explicit) : "无")}；冷淡题材：{(f.Cold.Length > 0 ? Name(s, f.Cold) : "无")}");
        }

        return sb.ToString().TrimEnd();
    }

    private static string RivalsText(GameState s)
    {
        var sb = new StringBuilder();
        int now = FashionSystem.BelongSeason(s.WeekIndex);
        for (int season = now; season <= now + 1; season++)
        {
            List<CompetitionSystem.ReleaseRow> rows = CompetitionSystem.ReleaseTable(s, season);
            sb.AppendLine($"{FashionSystem.SeasonName(s, season)}季：{rows.Count} 部");
            foreach (CompetitionSystem.ReleaseRow r in rows.Take(12))
            {
                sb.AppendLine($"  {(r.IsPlayer ? "本社" : r.StudioName)}《{r.Title}》 {Names(s, r.ElementIds)}");
            }
        }

        List<RivalWork> plans = MarketSystem.RivalPlans(s, now + 2);
        if (plans.Count > 0)
        {
            sb.AppendLine($"打听到的更远企划 {plans.Count} 部：" + string.Join("；", plans.Take(8).Select(w => $"《{w.Title}》{Names(s, w.ElementIds)}")));
        }

        return sb.ToString().TrimEnd();
    }

    private static string HistoryText(GameState s)
    {
        List<AnimeWork> done = s.Works.Where(w => w.Evaluated).ToList();
        if (done.Count == 0)
        {
            return "还没有完结的作品。";
        }

        var sb = new StringBuilder();
        foreach (AnimeWork w in done.OrderByDescending(w => w.Id).Take(10))
        {
            long last = w.Episodes.Where(e => e.Viewers > 0).OrderByDescending(e => e.AirSlot).Select(e => e.Viewers).FirstOrDefault();
            sb.AppendLine($"《{w.Title}》[work:{w.Id}] {Names(s, w.ElementIds)}，评价 {w.Evaluation}，最后一话 {last / 10000} 万人");
        }

        return sb.ToString().TrimEnd();
    }

    private static string Names(GameState s, IEnumerable<string> ids) => string.Join("×", ids.Select(id => Name(s, id)));

    private static string Name(GameState s, string id) => s.Data.Text.Name("element", id, s.Data.GetElement(id)?.Name ?? id);
}
