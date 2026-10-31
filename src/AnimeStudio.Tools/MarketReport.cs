using System;
using System.Collections.Generic;
using System.Linq;
using AnimeStudio.Core.Content;
using AnimeStudio.Core.Data;
using AnimeStudio.Core.Model;
using AnimeStudio.Core.Sim;

namespace AnimeStudio.Tools;

/// <summary>
/// market（v0.27）：对手工作室模拟的验证工具。玩家不做任何事（空工作室），只看业界自己跑 N 年。
///   market [--years 30] [--start 2003] [--seed N]   一个种子：每年一行（在营业数、新番数、前 5 市值与分档、题材份额）+ 业界动态
///   market --seeds 20 [--years 30]                  多个种子：汇总验收指标
/// </summary>
internal static partial class Program
{
    private static int RunMarket(string[] args)
    {
        Dictionary<string, string> options = ParseArgs(args);
        int years = options.TryGetValue("years", out string? y) && int.TryParse(y, out int yv) ? yv : 30;
        int start = options.TryGetValue("start", out string? st) && int.TryParse(st, out int sv) ? sv : 2003;
        DataLoadResult load = DataLoader.Load(options.TryGetValue("data", out string? dataPath) ? dataPath : "data");
        if (!load.Ok)
        {
            Console.WriteLine($"数据加载失败：{string.Join("\n", load.Errors)}");
            return 1;
        }

        // --set a=1,b=2：临时改 rivals.balance 的整数参数（调参用，不写回文件）。
        if (options.TryGetValue("set", out string? sets))
        {
            foreach (string pair in sets.Split(','))
            {
                string[] kv = pair.Split('=');
                System.Reflection.PropertyInfo? prop = typeof(RivalBalanceDef).GetProperties()
                    .FirstOrDefault(p => string.Equals(p.Name, kv[0], StringComparison.OrdinalIgnoreCase));
                if (prop is null || kv.Length != 2 || !int.TryParse(kv[1], out int value))
                {
                    Console.WriteLine($"--set 无法识别：{pair}");
                    return 1;
                }

                prop.SetValue(load.Data!.Rivals.Balance, prop.PropertyType == typeof(long) ? (object)(long)value : value);
            }
        }

        if (options.ContainsKey("swing"))
        {
            // 同季竞品强度的分布：10 个种子 × 20 年 × 每季 20 组随机题材（主 + 1 副），看均值、分布、和原来种子抖动比。
            var samples = new List<int>();
            var old = new List<int>();
            for (ulong swingSeed = 1; swingSeed <= 10; swingSeed++)
            {
                var state = new GameState(start, swingSeed, load.Data!);
                var sim = new Simulation(state);
                RivalSystem.EnsureInitialized(state);
                var pick = new AnimeStudio.Core.Common.Rng(swingSeed, 77);
                for (int week = 1; week <= 20 * GameClock.WeeksPerYear; week++)
                {
                    sim.AdvanceWeek();
                    state.PendingEvents.Clear();
                    if (week % RivalSystem.WeeksPerSeason != 1)
                    {
                        continue;
                    }

                    for (int i = 0; i < 20; i++)
                    {
                        var w = new AnimeWork { AirStartWeekIndex = week + RivalSystem.WeeksPerSeason };
                        w.ElementIds.Add(load.Data!.Elements[pick.Next(0, load.Data.Elements.Count)].Id);
                        w.ElementIds.Add(load.Data.Elements[pick.Next(0, load.Data.Elements.Count)].Id);
                        samples.Add(CompetitionSystem.Swing(state, w));
                        old.Add(QualitySystem.RivalSwing(state, w.AirStartWeekIndex));
                    }
                }
            }

            string Dist(List<int> v) => $"均 {v.Average():F1}  P10 {v.OrderBy(x => x).ElementAt(v.Count / 10)}  P50 {v.OrderBy(x => x).ElementAt(v.Count / 2)}  P90 {v.OrderBy(x => x).ElementAt(v.Count * 9 / 10)}  标准差 {Math.Sqrt(v.Average(x => (x - v.Average()) * (x - v.Average()))):F0}";
            Console.WriteLine($"同季竞品强度‰（{samples.Count} 个样本）：现在 {Dist(samples)}");
            Console.WriteLine($"                                原来种子抖动 {Dist(old)}");
            return 0;
        }

        if (options.ContainsKey("pools"))
        {
            // 单题材 × 时段的人群盘子（万人），看题材 / 时段之间差多少。
            foreach (int year in new[] { 2003, 2015, 2030 })
            {
                Console.WriteLine($"{year}：" + string.Join("  ", load.Data!.Elements.Select(e => $"{e.Name} " + string.Join("/",
                    load.Data.Balance.Audience.Slots.Select(sl => DemographicSystem.EstimatePool(load.Data, new[] { e.Id }, sl.Id, year) / 10000)))));
            }

            return 0;
        }

        if (options.TryGetValue("seeds", out string? n) && int.TryParse(n, out int seeds))
        {
            return MarketSummary(load.Data!, seeds, years, start);
        }

        ulong seed = options.TryGetValue("seed", out string? s) && ulong.TryParse(s, out ulong sd) ? sd : 1UL;
        MarketDetail(load.Data!, seed, years, start, options.TryGetValue("trace", out string? tr) ? tr : null);
        return 0;
    }

    /// <summary>一局的统计（每年一条 + 全程）。</summary>
    private sealed class MarketRun
    {
        public List<string> YearLines { get; } = new();

        public List<RivalNews> News { get; } = new();

        public Dictionary<int, int> NewWorksBySeason { get; } = new();

        public Dictionary<string, int> GenreCount { get; } = new();

        public List<int> Evaluations { get; } = new();

        public int Openings { get; set; }

        public int Closures { get; set; }

        public int Acquisitions { get; set; }

        public int SpinOffs { get; set; }

        public int Booms { get; set; }

        /// <summary>v0.27.12：当过显性潮流的题材（潮流开着时代替「题材爆火」统计）。</summary>
        public HashSet<string> FashionGenres { get; } = new();

        // v0.27.2 潮流 / 霸权 / 饱和。
        public int Hegemons { get; set; }

        public int Reshapes { get; set; }

        /// <summary>v0.27.10 季度榜：各结果几季、高手如云几季、每年霸权数。</summary>
        public Dictionary<string, int> Verdicts { get; } = new();

        public int Crowded { get; set; }

        public int[] HegemonsByYear { get; set; } = Array.Empty<int>();

        public int LastChart { get; set; } = -1;

        /// <summary>v0.27.11 时段份额：「5 年段号:时段」→ 部数（看对手会不会随配信盘子涨往配信档挪）。</summary>
        public Dictionary<string, int> SlotCount { get; } = new();

        /// <summary>开播时主题材正是显性潮流的作品数 / 正是隐性潮流的作品数。</summary>
        public int OnExplicit { get; set; }

        public int OnHidden { get; set; }

        /// <summary>每部作品开播时（主题材的饱和放大‰，评价）。</summary>
        public List<(int Spread, int Evaluation)> Spreads { get; } = new();

        /// <summary>每季每个题材的饱和度‰（季号 → 题材 → 值）。</summary>
        public List<Dictionary<string, int>> SaturationBySeason { get; } = new();

        public List<int> ActiveByYear { get; } = new();

        public List<int> IdleByYear { get; } = new();

        public List<int> BrokeByYear { get; } = new();

        public List<int> CapacityByYear { get; } = new();

        public List<int> Top3ShareByYear { get; } = new();

        /// <summary>每年市值第一的工作室 ID。</summary>
        public List<int> LeaderByYear { get; } = new();

        /// <summary>每年的大手名单（市值前 majorCount）。</summary>
        public List<HashSet<int>> MajorsByYear { get; } = new();

        public List<int> MaxSkillByYear { get; } = new();

        public List<int> MinSkillByYear { get; } = new();

        public RivalMarket Final { get; set; } = new();
    }

    private static MarketRun RunMarketSim(GameData data, ulong seed, int years, int start, string? trace = null)
    {
        var state = new GameState(start, seed, data);
        var sim = new Simulation(state);
        RivalSystem.EnsureInitialized(state);
        var run = new MarketRun();
        var seenWorks = new HashSet<int>();
        for (int week = 1; week <= years * GameClock.WeeksPerYear; week++)
        {
            sim.AdvanceWeek();
            state.PendingEvents.Clear();
            RivalMarket m = state.Market!;
            if (m.SeasonCharts is { Count: > 0 } charts && charts[charts.Count - 1] is { } chart && chart.Season > run.LastChart)
            {
                run.LastChart = chart.Season;
                run.Verdicts[chart.Verdict] = run.Verdicts.TryGetValue(chart.Verdict, out int vc) ? vc + 1 : 1;
                run.Crowded += chart.Contenders >= 2 ? 1 : 0;
                if (run.HegemonsByYear.Length == 0)
                {
                    run.HegemonsByYear = new int[years + 1];
                }

                run.HegemonsByYear[Math.Min(years, chart.Season / 4)] += chart.Verdict == "hegemon" ? 1 : 0;
            }
            foreach (RivalWork w in m.Works)
            {
                if (w.Aired && seenWorks.Add(w.Id))
                {
                    int season = RivalSystem.Season(w.AirStartWeek);
                    run.NewWorksBySeason[season] = (run.NewWorksBySeason.TryGetValue(season, out int c) ? c : 0) + 1;
                    run.Evaluations.Add(w.Evaluation);
                    string main = w.ElementIds.Count > 0 ? w.ElementIds[0] : "?";
                    run.GenreCount[main] = (run.GenreCount.TryGetValue(main, out int g) ? g : 0) + 1;
                    int band = (week - 1) / GameClock.WeeksPerYear / 5; // 每 5 年一段
                    string slotKey = $"{band}:{w.SlotId}";
                    run.SlotCount[slotKey] = (run.SlotCount.TryGetValue(slotKey, out int sc) ? sc : 0) + 1;
                    run.OnExplicit += m.Fashion?.Explicit == main ? 1 : 0;
                    run.OnHidden += m.Fashion?.Hidden == main ? 1 : 0;
                    run.Spreads.Add((FashionSystem.Spread(state, w.ElementIds), w.Evaluation));
                }
            }

            if (week % RivalSystem.WeeksPerSeason == 0)
            {
                var sat = new Dictionary<string, int>();
                foreach (ElementDef e in data.Elements)
                {
                    sat[e.Id] = FashionSystem.Saturation(state, e.Id);
                }

                run.SaturationBySeason.Add(sat);
            }

            // 新动态（News 只留最近 newsKeep 条，按周号取本周新增的）。
            foreach (RivalNews item in m.News.Where(x => x.WeekIndex == state.WeekIndex))
            {
                run.News.Add(item);
                run.Openings += item.Text.Contains("成立") ? 1 : 0;
                run.Closures += item.Text.Contains("解散") ? 1 : 0;
                run.Acquisitions += item.Text.Contains("收购") ? 1 : 0;
                run.SpinOffs += item.Text.Contains("出走") ? 1 : 0;
                run.Booms += item.Text.Contains("流行起来") ? 1 : 0;
                run.Hegemons += item.Text.Contains("季霸权") ? 1 : 0;
                run.Reshapes += item.Text.Contains("成为新的潮流") ? 1 : 0;
            }

            if (m.Fashion is { Explicit.Length: > 0 } fashion)
            {
                run.FashionGenres.Add(fashion.Explicit);
            }

            if (week % GameClock.WeeksPerYear == 0)
            {
                RecordYear(state, run);
                RivalStudio? traced = trace is null ? null : m.Studios.Find(s => s.Name == trace);
                if (traced is not null)
                {
                    List<RivalWork> mine = m.Works.Where(w => w.StudioId == traced.Id && w.Aired && w.AirStartWeek > state.WeekIndex - GameClock.WeeksPerYear).ToList();
                    run.YearLines.Add($"    [{traced.Name}] {(traced.Closed ? "已倒闭 " : "")}资金 {traced.Funds} 人 {traced.Staff} 名 {traced.Reputation} 均能 {RivalSystem.AverageSkill(traced)} 近4季 {string.Join("/", traced.SeasonProfits)} " +
                        $"今年开播 {mine.Count} 部：{string.Join(" ", mine.Select(w => $"{w.Evaluation}分{w.Viewers / 10000}万→{w.Revenue}"))}");
                }
            }
        }

        run.Final = state.Market!;
        return run;
    }

    private static void RecordYear(GameState state, MarketRun run)
    {
        RivalMarket m = state.Market!;
        List<RivalStudio> active = m.Studios.Where(s => !s.Closed).OrderByDescending(s => s.MarketValue).ThenBy(s => s.Id).ToList();
        long total = Math.Max(1, active.Sum(s => s.MarketValue));
        long top3 = active.Take(3).Sum(s => s.MarketValue);
        run.ActiveByYear.Add(active.Count);
        // v0.27.14 诊断：有空产能位的工作室里，多少家是因为钱不够立不了项。
        List<RivalStudio> idle = active.Where(s => RivalSystem.InProduction(state, s) < RivalSystem.WorkCapacity(state, s)).ToList();
        run.IdleByYear.Add(idle.Count);
        run.BrokeByYear.Add(idle.Count(s => !RivalSystem.CanAfford(state, s)));
        run.CapacityByYear.Add(active.Sum(s => RivalSystem.WorkCapacity(state, s)));
        run.Top3ShareByYear.Add((int)(top3 * 1000 / total));
        run.LeaderByYear.Add(active.Count > 0 ? active[0].Id : 0);
        run.MajorsByYear.Add(new HashSet<int>(active.Take(state.Data.Rivals.Balance.MajorCount).Select(s => s.Id)));
        run.MaxSkillByYear.Add(active.Count > 0 ? active.Max(RivalSystem.AverageSkill) : 0);
        run.MinSkillByYear.Add(active.Count > 0 ? active.Min(RivalSystem.AverageSkill) : 0);
        int season = RivalSystem.Season(state.WeekIndex);
        int newWorks = 0;
        for (int i = season - 4; i < season; i++)
        {
            newWorks += run.NewWorksBySeason.TryGetValue(i, out int c) ? c : 0;
        }

        string top = string.Join("  ", active.Take(5).Select(s =>
            $"{s.Name}{s.MarketValue / 10000}亿/{s.Staff}人/名{s.Reputation}/{RivalSystem.AverageSkill(s)}"));
        string trends = string.Join(" ", state.Data.Elements.Select(e => $"{e.Name}{(m.Trends.TryGetValue(e.Id, out int t) ? t : 0)}"));
        run.YearLines.Add($"{EraSystem.Year(state) - 1}  营业 {active.Count,2}  新番 {newWorks,3}/年  前3占 {top3 * 100 / total,2}%  {top}  | 热度 {trends}");
    }

    private static void MarketDetail(GameData data, ulong seed, int years, int start, string? trace)
    {
        MarketRun run = RunMarketSim(data, seed, years, start, trace);
        Console.WriteLine($"=== 业界模拟：{start} 起 {years} 年，种子 {seed}（玩家不做事；格式：名字 市值/人数/名气/平均能力）===");
        foreach (string line in run.YearLines)
        {
            Console.WriteLine(line);
        }

        Console.WriteLine();
        string boom = data.Rivals.Fashion.Enabled
            ? $"年度潮流轮到过 {run.FashionGenres.Count} 种题材"
            : $"题材爆火 {run.Booms}";
        Console.WriteLine($"新开 {run.Openings}、解散 {run.Closures}、被收购 {run.Acquisitions}、出走 {run.SpinOffs}、{boom}；作品 {run.Evaluations.Count} 部，评价均 {Avg(run.Evaluations)}（{Pct(run.Evaluations, e => e >= 60)} B 以上，{Pct(run.Evaluations, e => e < 30)} D 以下）");
        List<RivalWork> done = run.Final.Works.Where(w => w.Finished).ToList();
        if (done.Count > 0)
        {
            Console.WriteLine($"最近完结 {done.Count} 部（每部均）：观众 {ScoreText.Viewers((long)done.Average(w => w.Viewers))}、收入 {(long)done.Average(w => w.Revenue)}万、预算 {(long)done.Average(w => w.Cost)}万、" +
                $"人工（占用人数 {data.Rivals.Balance.StaffPerWork} × 年薪 × 30 周 ÷ 48）约 {(long)data.Rivals.Balance.StaffPerWork * data.Rivals.Balance.YearlySalaryPerStaff * 30 / 48}万");
        }

        Console.WriteLine("题材份额：" + string.Join("  ", run.GenreCount.OrderByDescending(kv => kv.Value)
            .Select(kv => $"{data.GetElement(kv.Key)?.Name ?? kv.Key} {kv.Value * 100 / Math.Max(1, run.Evaluations.Count)}%")));
        Console.WriteLine();
        Console.WriteLine("最终排名（市值 / 人数 / 名气 / 五维 / 完结 / 爆款 / 性格）：");
        foreach (RivalStudio s in run.Final.Studios.Where(s => !s.Closed).OrderByDescending(s => s.MarketValue).ThenBy(s => s.Id))
        {
            string skills = string.Join("/", new[] { Dimensions.Script, Dimensions.Direction, Dimensions.Animation, Dimensions.Visual, Dimensions.Sound }
                .Select(d => s.Skills.TryGetValue(d, out int v) ? v : 0));
            Console.WriteLine($"  {s.Name,-8} {s.MarketValue,8}万 {s.Staff,4}人 名{s.Reputation,3} {skills} 完结{s.WorksDone,3} 爆{s.Hits,2} {data.Rivals.Personalities[s.Personality].Name} 资金{s.Funds}");
        }

        Console.WriteLine();
        Console.WriteLine("业界动态（最后 25 条）：");
        foreach (RivalNews item in run.News.Skip(Math.Max(0, run.News.Count - 25)))
        {
            Console.WriteLine($"  {GameClock.GetDate(item.WeekIndex, start)}  {item.Text}");
        }
    }

    private static int MarketSummary(GameData data, int seeds, int years, int start)
    {
        var runs = new List<MarketRun>();
        for (ulong seed = 1; seed <= (ulong)seeds; seed++)
        {
            runs.Add(RunMarketSim(data, seed, years, start));
        }

        Console.WriteLine($"=== 业界模拟汇总：{seeds} 个种子 × {years} 年（{start} 起）===");
        int[] marks = { 1, 5, 10, 20, 30 };
        foreach (int mark in marks.Where(x => x <= years))
        {
            int i = mark - 1;
            int perSeason = (int)runs.Average(r => r.NewWorksBySeason.Where(kv => kv.Key >= i * 4 && kv.Key < (i + 1) * 4).Sum(kv => kv.Value) / 4.0);
            Console.WriteLine($"第 {mark,2} 年：营业 {runs.Average(r => r.ActiveByYear[i]):F1}（{runs.Min(r => r.ActiveByYear[i])}～{runs.Max(r => r.ActiveByYear[i])}）" +
                $"  每季新番 {perSeason}  前3市值占 {runs.Average(r => r.Top3ShareByYear[i]) / 10:F0}%（最高 {runs.Max(r => r.Top3ShareByYear[i]) / 10}%）" +
                $"  平均能力 {runs.Average(r => r.MinSkillByYear[i]):F0}～{runs.Average(r => r.MaxSkillByYear[i]):F0}" +
                $"  产能位 {runs.Average(r => r.CapacityByYear[i]):F0}  有空位 {runs.Average(r => r.IdleByYear[i]):F1} 家（其中缺钱 {runs.Average(r => r.BrokeByYear[i]):F1}）");
        }

        Console.WriteLine();
        // 谁死的：编好的 / 新开的，活了几年。
        var dead = runs.SelectMany(r => r.Final.Studios.Where(s => s.Closed)).ToList();
        if (dead.Count > 0)
        {
            int Age(RivalStudio s) => start + s.ClosedWeek / GameClock.WeeksPerYear - s.FoundedYear;
            Console.WriteLine($"关门的工作室（{dead.Count}）：编好的 {dead.Count(s => s.DefId.Length > 0)}、新开的 {dead.Count(s => s.DefId.Length == 0)}；" +
                $"活了 ≤3 年 {dead.Count(s => Age(s) <= 3)}、4～10 年 {dead.Count(s => Age(s) is > 3 and <= 10)}、> 10 年 {dead.Count(s => Age(s) > 10)}；" +
                $"关门时人数均 {dead.Average(s => s.Staff):F0}");
        }

        // v0.27.12：潮流开着时不再随机「题材爆火」（v0.27.2 起由年度潮流接替），改数潮流轮到过几种题材。
        string boom = data.Rivals.Fashion.Enabled
            ? $"年度潮流轮到过 {runs.Average(r => r.FashionGenres.Count):F1} 种题材"
            : $"题材爆火 {runs.Average(r => r.Booms):F1}";
        Console.WriteLine($"全程（每局均）：新开 {runs.Average(r => r.Openings):F1}、解散 {runs.Average(r => r.Closures):F1}、被收购 {runs.Average(r => r.Acquisitions):F1}、出走 {runs.Average(r => r.SpinOffs):F1}、{boom}");
        Console.WriteLine($"  解散 0 的局 {runs.Count(r => r.Closures == 0)}/{seeds}；新开 0 的局 {runs.Count(r => r.Openings == 0)}/{seeds}");
        var evals = runs.SelectMany(r => r.Evaluations).ToList();
        Console.WriteLine($"  作品评价均 {Avg(evals)}：B 以上 {Pct(evals, e => e >= 60)}、C 段 {Pct(evals, e => e is >= 40 and < 60)}、D 以下 {Pct(evals, e => e < 30)}");
        Console.WriteLine($"  市值第一换过人的局 {runs.Count(r => r.LeaderByYear.Distinct().Count() > 1)}/{seeds}，平均换 {runs.Average(r => r.LeaderByYear.Zip(r.LeaderByYear.Skip(1)).Count(p => p.First != p.Second)):F1} 次");
        Console.WriteLine($"  开局大手到最后还是大手：平均 {runs.Average(r => r.MajorsByYear[0].Intersect(r.MajorsByYear[^1]).Count()):F1} / {data.Rivals.Balance.MajorCount}");
        var share = new Dictionary<string, List<int>>();
        foreach (MarketRun r in runs)
        {
            int total = Math.Max(1, r.Evaluations.Count);
            foreach (ElementDef e in data.Elements)
            {
                if (!share.ContainsKey(e.Id)) share[e.Id] = new List<int>();
                share[e.Id].Add((r.GenreCount.TryGetValue(e.Id, out int c) ? c : 0) * 1000 / total);
            }
        }

        // v0.35：83 个题材平均每个才 1.2%，改用 ‰ 才看得出差别；另列从没出现过的题材。
        Console.WriteLine("  题材份额‰（均 / 最低～最高）：" + string.Join("  ", data.Elements.Select(e =>
            $"{e.Name} {share[e.Id].Average():F0}（{share[e.Id].Min()}～{share[e.Id].Max()}）")));
        var never = data.Elements.Where(e => share[e.Id].Max() == 0).Select(e => e.Name).ToList();
        Console.WriteLine($"  从没出现的题材：{(never.Count == 0 ? "无" : string.Join("、", never))}；"
            + $"份额最高：{data.Elements.OrderByDescending(e => share[e.Id].Average()).First().Name} {data.Elements.Max(e => share[e.Id].Average()):F0}‰");
        var slotIds = data.Balance.Audience.Slots.Select(s => s.Id).ToList();
        var bands = new List<string>();
        for (int band = 0; band * 5 < years; band++)
        {
            int Count(string slot) => runs.Sum(r => r.SlotCount.TryGetValue($"{band}:{slot}", out int c) ? c : 0);
            int all = Math.Max(1, slotIds.Sum(Count));
            bands.Add($"{start + band * 5}～ " + string.Join("/", slotIds.Select(s => $"{Count(s) * 100 / all}")));
        }

        Console.WriteLine($"  时段份额 %（{string.Join("/", data.Balance.Audience.Slots.Select(s => s.Name))}）：{string.Join("  ", bands)}");
        FashionSummary(data, runs, years);
        return 0;
    }

    /// <summary>v0.27.2 验收：霸权 / 重塑频率、显性潮流扎堆、饱和持续几季、饱和放大对强弱作品的影响。</summary>
    private static void FashionSummary(GameData data, List<MarketRun> runs, int years)
    {
        if (!data.Rivals.Fashion.Enabled)
        {
            return;
        }

        Console.WriteLine();
        Console.WriteLine($"潮流 / 霸权（每局均）：霸权 {runs.Average(r => r.Hegemons) / years:F2}/年、重塑潮流 {runs.Average(r => r.Reshapes) / years:F2}/年");
        int seasons = runs.Sum(r => r.Verdicts.Values.Sum());
        if (seasons > 0)
        {
            int V(string k) => runs.Sum(r => r.Verdicts.TryGetValue(k, out int n) ? n : 0);
            // 第 1 年只有 3 季（第 0 季没人播完）、最后一年不满，去掉头尾。
            List<int> perYear = runs.SelectMany(r => r.HegemonsByYear.Skip(1).Take(Math.Max(0, years - 1))).ToList();
            string dist = string.Join(" ", Enumerable.Range(0, 5).Select(k => $"{k}部{perYear.Count(y => y == k) * 100 / Math.Max(1, perYear.Count)}%"));
            Console.WriteLine($"  季度榜 {seasons} 季：有霸权 {V("hegemon") * 100 / seasons}%、第一没过门槛（互啄）{V("weak") * 100 / seasons}%、" +
                $"被隔季挡住 {V("gap") * 100 / seasons}%、高手如云（过门槛 ≥ 2 部）{runs.Sum(r => r.Crowded) * 100 / seasons}%；每年霸权 {dist}");
        }

        double fair = 1000.0 / Math.Max(1, data.Elements.Count);
        Console.WriteLine($"  开播时主题材 = 显性潮流 {runs.Average(r => r.OnExplicit * 1000.0 / Math.Max(1, r.Evaluations.Count)) / 10:F1}%、" +
            $"= 隐性潮流 {runs.Average(r => r.OnHidden * 1000.0 / Math.Max(1, r.Evaluations.Count)) / 10:F1}%（平均一个题材 {fair / 10:F1}%）");

        // 饱和：每个题材「连续饱和（≥ 中点）」的段落持续几季。
        FashionDef def = data.Rivals.Fashion;
        int high = (def.SpreadRatioStart + def.SpreadRatioFull) / 2;
        var spells = new List<int>();
        var peaks = new List<int>();
        foreach (MarketRun r in runs)
        {
            foreach (ElementDef e in data.Elements)
            {
                int length = 0;
                foreach (Dictionary<string, int> season in r.SaturationBySeason)
                {
                    int v = season[e.Id];
                    peaks.Add(v);
                    if (v >= high)
                    {
                        length++;
                    }
                    else if (length > 0)
                    {
                        spells.Add(length);
                        length = 0;
                    }
                }
            }
        }

        peaks.Sort();
        Console.WriteLine($"  饱和度‰分布（题材 × 季）：P50 {peaks[peaks.Count / 2]}  P90 {peaks[peaks.Count * 9 / 10]}  P99 {peaks[peaks.Count * 99 / 100]}；" +
            $"「饱和」（≥ {high}）段落 {spells.Count} 个，持续均 {(spells.Count == 0 ? 0 : spells.Average()):F1} 季、P90 {(spells.Count == 0 ? 0 : spells.OrderBy(x => x).ElementAt(spells.Count * 9 / 10))} 季");

        // 放大：评价 = 基准 + 偏离 × (1 + 放大)；放大带来的变化 = 偏离' × 放大 ÷ (1000 + 放大)。
        int b = data.Rivals.Balance.EvaluationBase;
        var all = runs.SelectMany(r => r.Spreads).ToList();
        var full = all.Where(x => x.Spread >= def.SpreadMax * 3 / 4).ToList();
        double Gain(IEnumerable<(int Spread, int Evaluation)> xs) => xs.Any() ? xs.Average(x => (x.Evaluation - b) * (double)x.Spread / (1000 + x.Spread)) : 0;
        Console.WriteLine($"  饱和放大 > 0 的作品 {all.Count(x => x.Spread > 0) * 100 / Math.Max(1, all.Count)}%、接近满（≥ 3/4）{full.Count * 100 / Math.Max(1, all.Count)}%；" +
            $"接近满时 强作（≥ 65）{Gain(full.Where(x => x.Evaluation >= 65)):+0.0;-0.0} 分、弱作（< 35）{Gain(full.Where(x => x.Evaluation < 35)):+0.0;-0.0} 分");
    }

    private static int Avg(List<int> list) => list.Count == 0 ? 0 : (int)list.Average();

    private static string Pct(List<int> list, Func<int, bool> pred) => list.Count == 0 ? "0%" : $"{list.Count(pred) * 100 / list.Count}%";
}
