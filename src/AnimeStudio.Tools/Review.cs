using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using AnimeStudio.Core.Content;
using AnimeStudio.Core.Data;
using AnimeStudio.Core.Model;
using AnimeStudio.Core.Sim;

namespace AnimeStudio.Tools;

/// <summary>
/// review：弹幕 / 评论审阅页。给用户把关内容用，输出一个可以直接用浏览器打开的 HTML：
///   1. 样片：用待审数据跑几部不同题材、不同团队的季番，按话列出实际生成的弹幕 / 评论 / 热搜；
///   2. 模板库：全部模板按渠道和触发器分组，列出条件和全部句子，相对 --base 新增的标「新」。
/// 只读数据、只跑模拟，不写存档；评论走 ContentRng 派生流，不影响模拟本身。
/// </summary>
internal static partial class Program
{
    private static readonly JsonSerializerOptions ReviewJson = new()
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingDefault,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private static int RunReview(string[] args)
    {
        Dictionary<string, string> options = ParseArgs(args);
        string dataDir = options.TryGetValue("data", out string? d) && d.Length > 0 ? d : "data";
        string source = Path.GetFullPath(dataDir);
        // --branch：审阅「合入后的样子」= 当前 data/ + 该分支自分叉以来改过的 data 文件（三点 diff），
        // 不会把分支上过时的其他文件（比如旧的 balance.json）带进来。
        if (options.TryGetValue("branch", out string? branch) && branch.Length > 0)
        {
            string? merged = OverlayBranch(dataDir, branch, out string changed);
            if (merged is null)
            {
                return 1;
            }

            source = $"main 的 data/ + 分支 {branch} 改动的 {changed}";
            dataDir = merged;
        }
        string outPath = options.TryGetValue("out", out string? o) && o.Length > 0 ? o : "弹幕审阅.html";
        int works = options.TryGetValue("works", out string? w) && int.TryParse(w, out int wv) ? Math.Clamp(wv, 1, 40) : 8;
        ulong seed = options.TryGetValue("seed", out string? s) && ulong.TryParse(s, out ulong sv) ? sv : 20260926UL;

        DataLoadResult load = DataLoader.Load(dataDir);
        if (!load.Ok)
        {
            Console.WriteLine($"数据加载失败：{string.Join("\n", load.Errors)}");
            return 1;
        }

        GameData data = load.Data!;

        // 对照数据（默认 main 的 data/）：用来标出哪些模板 / 句子是新增的
        var baseVariants = new HashSet<string>();
        var baseTemplates = new HashSet<string>();
        if (options.TryGetValue("base", out string? baseDir) && baseDir.Length > 0
            && Path.GetFullPath(baseDir) != Path.GetFullPath(dataDir))
        {
            DataLoadResult b = DataLoader.Load(baseDir);
            if (b.Ok)
            {
                foreach (CommentTemplateDef t in b.Data!.CommentTemplates)
                {
                    baseTemplates.Add(t.Id);
                    foreach (string v in b.Data.Text.GetList($"template.{t.Id}"))
                    {
                        baseVariants.Add(t.Id + "\u0001" + v);
                    }
                }
            }
        }

        var html = new StringBuilder();
        int variantTotal = data.CommentTemplates.Sum(t => data.Text.GetList($"template.{t.Id}").Count);
        int newTemplates = baseTemplates.Count == 0 ? 0 : data.CommentTemplates.Count(t => !baseTemplates.Contains(t.Id));
        html.Append(ReviewHead());
        html.Append($"<h1>弹幕 / 评论审阅</h1><p class=dim>数据：{E(source)}　生成于 {DateTime.Now:yyyy-MM-dd HH:mm}<br>");
        html.Append($"模板 {data.CommentTemplates.Count} 个（新增 {newTemplates}），句子 {variantTotal} 句；题材 {data.Elements.Count} 个。");
        html.Append("<br>页面上的弹幕是游戏用同一套生成器实际抽出来的；鼠标悬停可以看到它来自哪个模板。</p>");
        html.Append("<p><input id=q placeholder=\"搜索句子或模板 id…\" oninput=\"filter(this.value)\"></p>");

        // —— 1. 样片 ——
        html.Append("<h2>一、样片（按话的实际生成结果）</h2>");
        List<(string[] Elements, bool Min, string Label)> cases = ReviewCases(data, works);
        for (int i = 0; i < cases.Count; i++)
        {
            // 每部换一个种子，免得样片之间角色名、名场面都一样
            // 年代轮换 1996 / 2008 / 2019：带 years 的句子只在对应年代出现
            int year = ReviewYears[i % ReviewYears.Length];
            html.Append(ReviewWork(data, seed + (ulong)i, year, cases[i].Elements, cases[i].Min, cases[i].Label));
        }

        // —— 2. 模板库 ——
        html.Append("<h2>二、模板库（全部句子）</h2>");
        foreach (IGrouping<string, CommentTemplateDef> channel in data.CommentTemplates.GroupBy(t => t.Channel))
        {
            html.Append($"<h3>{E(ChannelName(channel.Key))}（{channel.Count()} 个模板）</h3>");
            foreach (IGrouping<string, CommentTemplateDef> trigger in channel.GroupBy(t => t.Trigger.Type).OrderBy(g => g.Key))
            {
                html.Append($"<details class=group><summary>触发：{E(trigger.Key)}（{trigger.Count()}）</summary>");
                foreach (CommentTemplateDef t in trigger)
                {
                    bool isNew = baseTemplates.Count > 0 && !baseTemplates.Contains(t.Id);
                    string cond = t.Conditions.Count > 0 ? JsonSerializer.Serialize(t.Conditions, ReviewJson) : string.Empty;
                    string trig = JsonSerializer.Serialize(t.Trigger, ReviewJson);
                    html.Append($"<div class=tpl><div class=tid>{(isNew ? "<span class=new>新</span>" : string.Empty)}<b>{E(t.Id)}</b>");
                    html.Append($" <span class=dim>{(t.Years.Count == 2 ? $"{t.Years[0]}～{t.Years[1]} 年　" : string.Empty)}权重 {t.Weight}　触发 {E(trig)}{(cond.Length > 0 ? "　条件 " + E(cond) : string.Empty)}</span></div><ul>");
                    foreach (string v in data.Text.GetList($"template.{t.Id}"))
                    {
                        bool vNew = baseVariants.Count > 0 && !baseVariants.Contains(t.Id + "\u0001" + v);
                        html.Append($"<li class=\"line{(vNew ? " nv" : string.Empty)}\">{E(v)}</li>");
                    }

                    html.Append("</ul></div>");
                }

                html.Append("</details>");
            }
        }

        html.Append("</body></html>");
        string? dir = Path.GetDirectoryName(Path.GetFullPath(outPath));
        if (dir is not null)
        {
            Directory.CreateDirectory(dir);
        }

        File.WriteAllText(outPath, html.ToString(), new UTF8Encoding(false));
        Console.WriteLine($"已生成审阅页：{Path.GetFullPath(outPath)}（样片 {cases.Count} 部，模板 {data.CommentTemplates.Count} 个，句子 {variantTotal} 句）");
        return 0;
    }

    /// <summary>把 baseDir 复制到 review/.data，再用 git show 覆盖分支改过的 data 文件。返回合成目录。</summary>
    private static string? OverlayBranch(string baseDir, string branch, out string changed)
    {
        changed = string.Empty;
        string target = Path.GetFullPath(Path.Combine("review", ".data"));
        if (Directory.Exists(target))
        {
            Directory.Delete(target, recursive: true);
        }

        string baseFull = Path.GetFullPath(baseDir);
        foreach (string file in Directory.GetFiles(baseFull, "*", SearchOption.AllDirectories))
        {
            string dest = Path.Combine(target, Path.GetRelativePath(baseFull, file));
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            File.Copy(file, dest);
        }

        (int code, string list) = Git($"diff --name-only main...{branch} -- data/");
        if (code != 0)
        {
            Console.WriteLine($"读不到分支 {branch}：{list}");
            return null;
        }

        var files = list.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
        foreach (string path in files)
        {
            (int showCode, string content) = Git($"show {branch}:{path}");
            string dest = Path.Combine(target, path.Substring("data/".Length));
            if (showCode != 0)
            {
                // 分支上删掉的文件
                File.Delete(dest);
                continue;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            File.WriteAllText(dest, content, new UTF8Encoding(false));
        }

        changed = files.Count == 0 ? "（无改动）" : string.Join("、", files);
        return target;
    }

    private static (int Code, string Output) Git(string arguments)
    {
        var info = new System.Diagnostics.ProcessStartInfo("git", "-c core.quotepath=off " + arguments)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            StandardOutputEncoding = Encoding.UTF8,
        };
        using System.Diagnostics.Process p = System.Diagnostics.Process.Start(info)!;
        string output = p.StandardOutput.ReadToEnd();
        string error = p.StandardError.ReadToEnd();
        p.WaitForExit();
        return (p.ExitCode, p.ExitCode == 0 ? output : error);
    }

    /// <summary>样片组合：每个题材至少当一次主题材，副题材轮换；一半最小团队（质量低，能看到「低能」弹幕）。</summary>
    private static List<(string[] Elements, bool Min, string Label)> ReviewCases(GameData data, int count)
    {
        var list = new List<(string[], bool, string)>();
        List<string> ids = data.Elements.Select(e => e.Id).ToList();
        for (int i = 0; i < count && ids.Count > 0; i++)
        {
            string main = ids[i % ids.Count];
            // 第一轮副题材是下一个，第二轮隔两个……题材数少于样片数时也不重复组合
            string sub = ids[(i + 1 + i / ids.Count) % ids.Count];
            string[] elements = sub == main ? new[] { main } : new[] { main, sub };
            bool min = i % 2 == 1;
            list.Add((elements, min, min ? "最小团队（质量偏低）" : "标准团队"));
        }

        return list;
    }

    private static readonly int[] ReviewYears = { 1996, 2008, 2019 };

    private static string ReviewWork(GameData data, ulong seed, int year, string[] elements, bool min, string label)
    {
        var state = new GameState(year, seed, data);
        label = $"{year} 年 · {label}";
        if (min)
        {
            ScenarioSetup.AddMinimumTeam(state);
        }
        else
        {
            ScenarioSetup.AddStandardTeam(state);
        }

        string names = string.Join(" × ", elements.Select(id => data.GetElement(id)?.Name ?? id));
        AnimeWork work = ScenarioSetup.CreateSeason(state, $"样片：{names}", min ? 12 : ScenarioSetup.StandardPreweeks);
        work.ElementIds.Clear();
        work.ElementIds.AddRange(elements);
        var sim = new Simulation(state);
        for (int i = 0; i < 120 && !work.Evaluated; i++)
        {
            sim.AdvanceWeek();
            state.PendingEvents.Clear();
            while (state.PendingDecisions.Count > 0)
            {
                sim.ApplyCommand(new ResolveDeadlineCommand { DecisionId = state.PendingDecisions[0].Id, Option = DropOption.Delay });
            }
        }

        var sb = new StringBuilder();
        var seen = new HashSet<string>();
        var counts = new Dictionary<string, int>();
        int danmakuTotal = 0;
        var body = new StringBuilder();
        foreach (Episode ep in work.Episodes.Where(e => e.EpisodeNo > 0).OrderBy(e => e.EpisodeNo))
        {
            CommentFeed feed = CommentGenerator.ForEpisode(state, work, ep);
            string type = data.GetEpisodeType(ep.EpisodeTypeId)?.Name ?? ep.EpisodeTypeId;
            string chars = ep.CharacterIds.Count > 0 ? "·" + string.Join("×", ep.CharacterIds.Select(id => state.GetCharacter(id)?.Name)) : string.Empty;
            string tags = (ep.GodAnimation ? " <span class=good>神作画</span>" : string.Empty)
                + (ep.Breakdown ? " <span class=bad>崩坏</span>" : string.Empty)
                + (ep.ForcedDelivery ? " <span class=bad>强行交片</span>" : string.Empty);
            body.Append($"<div class=ep><div class=eph>第 {ep.EpisodeNo} 话 {E(type)}{E(chars)}　质量 {ep.OverallQuality}{tags}</div>");
            if (feed.Scene.Length > 0)
            {
                body.Append($"<div class=dim>名场面：{E(feed.Scene)}</div>");
            }

            body.Append(FeedHtml(feed));
            body.Append("</div>");
            foreach (Comment c in feed.Danmaku)
            {
                danmakuTotal++;
                seen.Add(c.Text);
                counts[c.Text] = counts.TryGetValue(c.Text, out int n) ? n + 1 : 1;
            }
        }

        body.Append("<div class=ep><div class=eph>完结总评</div>").Append(FeedHtml(CommentGenerator.ForWork(state, work))).Append("</div>");
        // 「同一句一季最多出现几次」比重复率直观：追番的人在意的是某句是不是刷屏
        KeyValuePair<string, int> top = counts.OrderByDescending(kv => kv.Value).FirstOrDefault();
        sb.Append($"<details class=work><summary>《{E(work.Title)}》　{E(label)}　评价 {work.Evaluation}　");
        sb.Append($"<span class=dim>全季弹幕 {danmakuTotal} 条、{seen.Count} 种句子；出现最多的一句 {top.Value} 次「{E(top.Key)}」</span></summary>");
        sb.Append(body).Append("</details>");
        return sb.ToString();
    }

    private static string FeedHtml(CommentFeed feed)
    {
        var sb = new StringBuilder();
        if (feed.Trends.Count > 0)
        {
            sb.Append("<div class=trends>").Append(string.Join("　", feed.Trends.Select(c => $"<span class=line title=\"{E(c.TemplateId)}\">{E(c.Text)}</span>"))).Append("</div>");
        }

        if (feed.Danmaku.Count > 0)
        {
            sb.Append("<div class=dm>");
            foreach (Comment c in feed.Danmaku)
            {
                sb.Append($"<span class=\"chip line\" title=\"{E(c.TemplateId)}\">{E(c.Text)}</span>");
            }

            sb.Append("</div>");
        }

        foreach (Comment c in feed.Comments)
        {
            sb.Append($"<div class=\"cmt line\" title=\"{E(c.TemplateId)}\">▲{FormatLikes(c.Likes)}　{E(c.Text)}</div>");
        }

        return sb.ToString();
    }

    private static string ChannelName(string channel) => channel switch
    {
        CommentChannels.Danmaku => "弹幕",
        CommentChannels.Comment => "评论",
        CommentChannels.Trend => "热搜",
        _ => channel,
    };

    private static string E(string? text) => WebUtility.HtmlEncode(text ?? string.Empty);

    private static string ReviewHead() =>
        "<!doctype html><html lang=zh-CN><head><meta charset=utf-8><title>弹幕审阅</title><style>"
        + "body{font-family:'Microsoft YaHei',sans-serif;background:#16181d;color:#dde;max-width:1200px;margin:20px auto;padding:0 16px;line-height:1.6}"
        + "h2{border-bottom:1px solid #444;padding-bottom:4px;margin-top:32px}.dim{color:#889}"
        + "details{margin:6px 0;background:#1f2229;border-radius:4px;padding:4px 10px}summary{cursor:pointer;padding:4px 0}"
        + ".ep{margin:8px 0 12px;padding-left:8px;border-left:3px solid #335}.eph{font-weight:bold;color:#9bd}"
        + ".chip{display:inline-block;background:#2a2f3a;border-radius:10px;padding:1px 9px;margin:2px}"
        + ".trends{color:#e9a}.cmt{color:#ccd}.good{color:#7d7}.bad{color:#e77}"
        + ".tpl{margin:6px 0 10px}.tid{font-size:14px}ul{margin:2px 0 0;padding-left:22px}"
        + ".new{background:#c84;color:#000;border-radius:3px;padding:0 4px;margin-right:4px;font-size:12px}.nv{color:#fc8}"
        + "#q{width:360px;padding:5px;background:#222;color:#dde;border:1px solid #555}.hide{display:none}"
        + "</style><script>function filter(q){q=q.trim();document.querySelectorAll('.line').forEach(function(el){"
        + "var hit=!q||el.textContent.indexOf(q)>=0||(el.title||'').indexOf(q)>=0;el.classList.toggle('hide',!hit);"
        + "if(q&&hit){var p=el.closest('details');while(p){p.open=true;p=p.parentElement.closest('details');}}});}</script></head><body>";
}
