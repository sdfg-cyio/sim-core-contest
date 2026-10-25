using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using AnimeStudio.Core.Data;
using AnimeStudio.Core.Sim;

namespace AnimeStudio.Tools;

internal static partial class Program
{
    /// <summary>
    /// finance --only a,b [--seeds 8] [--years 10] [--out 附录.md]（v0.28.1 收支测试）：
    /// 用生涯模拟跑 N 年，按季分项记收支（FinanceReport），打印每种策略的年度总表、年度分项中位数和几条结论用的指标；
    /// --out 另写每季明细（各种子中位数）。只读统计，不改结算。
    /// </summary>
    private static int RunFinance(string[] args)
    {
        Dictionary<string, string> options = ParseArgs(args);
        int seeds = options.TryGetValue("seeds", out string? s) && int.TryParse(s, out int sn) ? Math.Max(1, sn) : 8;
        int years = options.TryGetValue("years", out string? y) && int.TryParse(y, out int yn) ? Math.Max(1, yn) : 10;
        DataLoadResult load = DataLoader.Load(options.TryGetValue("data", out string? dataPath) ? dataPath : "data");
        if (!load.Ok)
        {
            Console.WriteLine($"数据加载失败：{string.Join("\n", load.Errors)}");
            return 1;
        }

        string[] only = options.TryGetValue("only", out string? o) && !string.IsNullOrWhiteSpace(o)
            ? o.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            : new[] { "new-mid-manager", "new-mid-self", "new-tiny-self", "new-mid-board" };
        var appendix = new StringBuilder();
        foreach (string id in only)
        {
            CareerStrategy? strategy = CareerSimulation.Strategies.FirstOrDefault(x => x.Id == id);
            if (strategy is null)
            {
                Console.WriteLine($"没有这个策略：{id}");
                return 1;
            }

            var results = new List<FinanceReport.Result>();
            for (ulong seed = 1; seed <= (ulong)seeds; seed++)
            {
                results.Add(FinanceReport.Run(load.Data!, strategy, seed, years));
            }

            PrintFinance(strategy, results, years);
            appendix.Append(QuarterTable(strategy, results, years));
        }

        if (options.TryGetValue("out", out string? path) && !string.IsNullOrWhiteSpace(path))
        {
            File.WriteAllText(path, appendix.ToString(), new UTF8Encoding(false));
            Console.WriteLine($"每季明细已写入 {path}");
        }

        return 0;
    }

    private static string W(long v) => v.ToString("N0");

    private static void PrintFinance(CareerStrategy strategy, List<FinanceReport.Result> results, int years)
    {
        Console.WriteLine();
        Console.WriteLine($"### {strategy.Id}（{strategy.Name}，{strategy.StartYear} 年开局，{results.Count} 个种子）");
        Console.WriteLine($"作品数 中位 {FinanceReport.Med(results.Select(r => (long)r.Works))}，其中承包 {FinanceReport.Med(results.Select(r => (long)r.Commissioned))}");
        Console.WriteLine();
        Console.WriteLine("| 年 | 收入 | 支出 | 净额 | 年末资金 P10 / 中位 / P90 | 全年最低资金（中位 / P10） | 员工 | 一号班座位 | 星级 | 年末在做 / 在播 | 招人 | 中坚声优数 / 年末签了声优的演员 |");
        Console.WriteLine("|---|---|---|---|---|---|---|---|---|---|---|---|");
        for (int yi = 0; yi < years; yi++)
        {
            List<FinanceReport.Quarter> ys = results.Select(r => FinanceReport.Year(r.Quarters, yi)).ToList();
            Console.WriteLine($"| {yi + 1} | {W(FinanceReport.Med(ys.Select(q => q.TotalIncome)))} | {W(FinanceReport.Med(ys.Select(q => q.TotalExpense)))} " +
                $"| {W(FinanceReport.Med(ys.Select(q => q.Net)))} " +
                $"| {W(FinanceReport.Pct(ys.Select(q => q.EndFunds), 100))} / {W(FinanceReport.Med(ys.Select(q => q.EndFunds)))} / {W(FinanceReport.Pct(ys.Select(q => q.EndFunds), 900))} " +
                $"| {W(FinanceReport.Med(ys.Select(q => q.MinFunds)))} / {W(FinanceReport.Pct(ys.Select(q => q.MinFunds), 100))} " +
                $"| {FinanceReport.Med(ys.Select(q => (long)q.Employees))} | {FinanceReport.Med(ys.Select(q => (long)q.Seats))} | {FinanceReport.Med(ys.Select(q => (long)q.Stars))} " +
                $"| {FinanceReport.Med(ys.Select(q => (long)q.Producing))} / {FinanceReport.Med(ys.Select(q => (long)q.Airing))} | {FinanceReport.Med(ys.Select(q => (long)q.Hires))} " +
                $"| {FinanceReport.Med(ys.Select(q => (long)q.MidVoices))} / {FinanceReport.Med(ys.Select(q => (long)q.CastSigned))}/{FinanceReport.Med(ys.Select(q => (long)q.CastTotal))} |");
        }

        Console.WriteLine();
        Console.WriteLine("分项（各种子中位数，万）：");
        Console.WriteLine();
        Console.WriteLine("| 项 | " + string.Join(" | ", Enumerable.Range(1, years).Select(i => $"第{i}年")) + " |");
        Console.WriteLine("|---|" + string.Concat(Enumerable.Repeat("---|", years)));
        void Row(string label, Func<FinanceReport.Quarter, long> pick)
        {
            List<long> cells = Enumerable.Range(0, years).Select(yi => FinanceReport.Med(results.Select(r => pick(FinanceReport.Year(r.Quarters, yi))))).ToList();
            if (cells.Any(c => c != 0))
            {
                Console.WriteLine($"| {label} | " + string.Join(" | ", cells.Select(W)) + " |");
            }
        }

        foreach (string k in FinanceReport.IncomeKeys)
        {
            Row("收·" + k, q => q.Income.GetValueOrDefault(k));
        }

        foreach (string k in FinanceReport.ExpenseKeys)
        {
            Row("支·" + k, q => q.Expense.GetValueOrDefault(k));
        }

        // 每部作品拆账（按立项年分组，全部种子平均）：看收入是从哪一块涨起来的。
        List<CareerWork> works = results.SelectMany(r => r.WorkRecords).ToList();
        if (works.Count > 0)
        {
            Console.WriteLine();
            Console.WriteLine("每部作品（按立项年，全部种子平均，万）：");
            Console.WriteLine();
            Console.WriteLine("| 立项年 | 部数 | 评价 | 首话观众（万） | 授权 | 配信（含长尾） | BD / 商品 | 角色 | 作品收入 | 作品成本 |");
            Console.WriteLine("|---|---|---|---|---|---|---|---|---|---|");
            foreach (var g in works.GroupBy(w => w.GreenlitWeek / GameClock.WeeksPerYear + 1).OrderBy(g => g.Key))
            {
                Console.WriteLine($"| {g.Key} | {g.Count()} | {g.Average(w => w.Evaluation):F0} | {g.Average(w => w.PremiereViewers) / 10000:F0} | {g.Average(w => w.LicenseRevenue):F0} " +
                    $"| {g.Average(w => w.StreamingRevenue):F0} | {g.Average(w => w.DiscRevenue):F0} | {g.Average(w => w.CharacterRevenue):F0} | {g.Average(w => w.WorkRevenue):F0} | {g.Average(w => w.WorkCost):F0} |");
            }
        }

        // 结论用的指标（每个种子各算一次再取中位）。
        Console.WriteLine();
        var rising = results.Select(r => (long)FinanceReport.RisingFrom(r.Quarters, years)).ToList();
        var last = results.Select(r => FinanceReport.Year(r.Quarters, years - 1)).ToList();
        var early = results.Select(r => r.Quarters.Take(8).Select(q => q.MinFunds).DefaultIfEmpty(0).Min()).ToList();
        var earlyWeekly = results.Select(r => r.Quarters.Take(8).Sum(q => q.TotalExpense) / Math.Max(1, Math.Min(8, r.Quarters.Count) * FinanceReport.QuarterWeeks)).ToList();
        var negative = results.Count(r => r.Quarters.Any(q => q.MinFunds < 0));
        Console.WriteLine($"- 年末资金从第几年起逐年上涨（各种子）：{string.Join(" ", rising.Select(x => x == 0 ? "—" : x.ToString()))}；中位 {FinanceReport.Med(rising)}");
        Console.WriteLine($"- 第 {years} 年：年末资金中位 {W(FinanceReport.Med(last.Select(q => q.EndFunds)))}，当年支出中位 {W(FinanceReport.Med(last.Select(q => q.TotalExpense)))}，" +
            $"资金 ÷ 当年支出（各种子中位）{FinanceReport.Med(last.Select(q => q.EndFunds * 100 / Math.Max(1, q.TotalExpense))) / 100.0:F1} 年");
        Console.WriteLine($"- 前 2 年最低资金（每周末）：中位 {W(FinanceReport.Med(early))}，P10 {W(FinanceReport.Pct(early, 100))}，最低 {W(early.Min())}；" +
            $"前 2 年平均每周支出 {W(FinanceReport.Med(earlyWeekly))}，最低点约够 {FinanceReport.Med(early.Zip(earlyWeekly, (a, b) => a / Math.Max(1, b)))} 周");
        Console.WriteLine($"- 资金跌破 0 的局：{negative}/{results.Count}");

        // v0.29 银行：透支多深、付了多少利息、有没有破产。
        var interest = results.Select(r => r.Quarters.Sum(q => q.Expense.GetValueOrDefault("银行利息"))).ToList();
        var bankrupt = results.Where(r => r.Quarters.Any(q => q.Bankrupt))
            .Select(r => r.Quarters.FindIndex(q => q.Bankrupt) / 4 + 1).ToList();
        var mid = results.Select(r => r.Quarters.Count == 0 ? 0 : r.Quarters[r.Quarters.Count - 1].MidVoices).ToList();
        Console.WriteLine($"- 银行：全程利息中位 {W(FinanceReport.Med(interest))}；破产 {bankrupt.Count}/{results.Count} 局" +
            (bankrupt.Count > 0 ? $"（第 {string.Join("、", bankrupt)} 年）" : string.Empty) +
            $"；最后一季中坚声优（名气 200～599）中位 {FinanceReport.Med(mid.Select(x => (long)x))} 人");
    }

    /// <summary>附录：每季明细（合并成 21 列，各种子中位数）。</summary>
    private static string QuarterTable(CareerStrategy strategy, List<FinanceReport.Result> results, int years)
    {
        (string Label, Func<FinanceReport.Quarter, long> Pick)[] cols =
        {
            ("授权", q => q.Income.GetValueOrDefault("授权费")),
            ("配信", q => q.Income.GetValueOrDefault("配信")),
            ("承包", q => q.Income.GetValueOrDefault("承包制作费") + q.Income.GetValueOrDefault("承包预付") + q.Income.GetValueOrDefault("条款奖惩")),
            ("完结", q => q.Income.GetValueOrDefault("完结收益")),
            ("外单", q => q.Income.GetValueOrDefault("外单")),
            ("事件+", q => q.Income.GetValueOrDefault("事件收入")),
            ("工资", q => q.Expense.Where(e => e.Key.StartsWith("工资")).Sum(e => e.Value)),
            ("房租", q => q.Expense.GetValueOrDefault("房租") + q.Expense.GetValueOrDefault("房间维护")),
            ("外包", q => q.Expense.GetValueOrDefault("外包·流水线") + q.Expense.GetValueOrDefault("外包·固定（录音等）")),
            ("声优", q => q.Expense.GetValueOrDefault("声优片酬")),
            ("签约", q => q.Expense.GetValueOrDefault("签约金")),
            ("宣传", q => q.Expense.GetValueOrDefault("宣传费")),
            ("建造", q => q.Expense.GetValueOrDefault("建房间") + q.Expense.GetValueOrDefault("建部门 / 培养室") + q.Expense.GetValueOrDefault("扩建")),
            ("事件−", q => q.Expense.GetValueOrDefault("事件支出")),
            ("其他−", q => q.Expense.GetValueOrDefault("其他（招聘费等）") + q.Expense.GetValueOrDefault("版权费") + q.Expense.GetValueOrDefault("遣散费") + q.Expense.GetValueOrDefault("工程包费")),
            ("净额", q => q.Net),
            ("季末资金", q => q.EndFunds),
            ("在做", q => q.Producing),
            ("在播", q => q.Airing),
            ("员工", q => q.Employees),
            ("星", q => q.Stars),
        };
        var sb = new StringBuilder();
        sb.AppendLine($"## {strategy.Id}（{strategy.StartYear} 年开局，{results.Count} 个种子，每格是各种子中位数，万）");
        sb.AppendLine();
        sb.AppendLine("| 季 | " + string.Join(" | ", cols.Select(c => c.Label)) + " |");
        sb.AppendLine("|---|" + string.Concat(Enumerable.Repeat("---|", cols.Length)));
        for (int qi = 0; qi < years * 4; qi++)
        {
            List<FinanceReport.Quarter> qs = results.Where(r => r.Quarters.Count > qi).Select(r => r.Quarters[qi]).ToList();
            if (qs.Count == 0)
            {
                break;
            }

            sb.AppendLine($"| {qi / 4 + 1}-{qi % 4 + 1} | " + string.Join(" | ", cols.Select(c => W(FinanceReport.Med(qs.Select(c.Pick))))) + " |");
        }

        sb.AppendLine();
        return sb.ToString();
    }
}
