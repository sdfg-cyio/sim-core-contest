using System;
using System.Collections.Generic;
using System.IO;
using AnimeStudio.Core.Data;
using AnimeStudio.Core.Model;
using AnimeStudio.Core.Rules;
using AnimeStudio.Core.Sim;
using Newtonsoft.Json;

namespace AnimeStudio.Tools;

internal static partial class Program
{
    /// <summary>
    /// conditions &lt;条件.json&gt; [--seed N] [--data 目录]（v0.43）：委托需求卡的自检。
    /// 文件是一个条件数组（和 balance 委托条款模板的 conditions 同格式，内容 id 可以不带命名空间）。
    /// 先校验；再用标准团队把默认企划（纪子 × 学姐，JK × 恐龙，12 话）做到完结，逐条列出成立与否（含 where 里每个角色 / 每话）。
    /// </summary>
    private static int RunConditions(string[] args)
    {
        if (args.Length < 2 || !File.Exists(args[1]))
        {
            Console.WriteLine("用法：conditions <条件.json> [--seed N] [--data 目录]");
            return 1;
        }

        Dictionary<string, string> options = ParseArgs(args);
        ulong seed = options.TryGetValue("seed", out string? s) && ulong.TryParse(s, out ulong sv) ? sv : 20260926UL;
        DataLoadResult load = DataLoader.Load(options.TryGetValue("data", out string? dataPath) ? dataPath : "data");
        if (!load.Ok)
        {
            Console.WriteLine($"数据加载失败：{string.Join("\n", load.Errors)}");
            return 1;
        }

        List<ConditionDef>? conditions;
        try
        {
            conditions = JsonConvert.DeserializeObject<List<ConditionDef>>(File.ReadAllText(args[1]));
        }
        catch (JsonException ex)
        {
            Console.WriteLine($"条件文件解析失败：{ex.Message}");
            return 1;
        }

        conditions ??= new List<ConditionDef>();
        Qualify(conditions);
        var errors = new List<string>();
        RuleEngine.Validate(conditions, load.Data!, "[条件]", errors);
        if (errors.Count > 0)
        {
            errors.ForEach(Console.WriteLine);
            return 1;
        }

        var state = new GameState(2003, seed, load.Data!);
        ScenarioSetup.AddStandardTeam(state);
        AnimeWork work = ScenarioSetup.CreateSeason(state, "条件自检", 12);
        var sim = new Simulation(state);
        for (int i = 0; i < 200 && !work.Evaluated; i++)
        {
            try
            {
                sim.AdvanceWeek();
            }
            catch (InvalidOperationException) when (state.PendingDecisions.Count > 0)
            {
                sim.ApplyCommand(new ResolveDeadlineCommand { DecisionId = state.PendingDecisions[0].Id, Option = DropOption.Delay });
            }

            state.PendingEvents.Clear();
        }

        var ctx = new RuleContext(state) { Work = work };
        Console.WriteLine($"《{work.Title}》完结评价 {work.Evaluation}，条件{(RuleEngine.Evaluate(ctx, conditions) ? "全部成立" : "不成立")}：");
        RuleEngine.Explain(ctx, conditions).ForEach(Console.WriteLine);
        return 0;
    }

    /// <summary>内容 id 补 core 命名空间（和数据加载器同规则，递归 all / any / not / where）。</summary>
    private static void Qualify(List<ConditionDef>? conditions)
    {
        foreach (ConditionDef c in conditions ?? new List<ConditionDef>())
        {
            Qualify(c.All);
            Qualify(c.Any);
            Qualify(c.Not is null ? null : new List<ConditionDef> { c.Not });
            Qualify(c.Where);
            if (c.Id.Length > 0 && BuiltInAtoms.QualifiesId(c.Type))
            {
                c.Id = ContentIds.Qualify(c.Id);
            }
        }
    }
}
