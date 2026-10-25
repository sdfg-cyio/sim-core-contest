using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using AnimeStudio.Core.Common;
using AnimeStudio.Core.Model;
using AnimeStudio.Core.Sim;
using Newtonsoft.Json;
using Newtonsoft.Json.Converters;
using Newtonsoft.Json.Serialization;

namespace AnimeStudio.Core.Telemetry;

/// <summary>
/// 试玩日志（v0.27）：把一局里"玩家做了什么、游戏怎么算的"逐条写成 JSONL（一行一个 JSON 对象，字段 t = 记录类型）。
/// 只读：不抽随机数、不改状态、不进存档，所以指纹不变。写入失败只记一行 log-error，不影响游戏。
///
/// 记录类型：
///   start     开局 / 读档：版本、种子、开局年份、员工全表
///   cmd       玩家命令：命令类型 + 全部参数、被拒原因、命令前后资金
///   week      每周：资金、WeekReport（员工在岗与点数、房间进度、播出、资金明细）、本周全部 Core 事件
///   incident  事件出现（含全部选项）/ 处理完（选了哪个、作用到谁）
///   decision  交片日落下的待决事项出现
///   episode   一话播出：单话分、制作分、各维度分、评分因子、口碑因子、每道工序的贡献
///   work      完结结算：作品分、各层因子、期待因子、各渠道收入、成本、利润，以及当时的员工全表
///   note      界面层的动作（存档、变速、暂停等），由驱动层调用
/// </summary>
public sealed class PlayLog
{
    private readonly TextWriter _writer;
    private readonly JsonSerializer _json;
    private readonly HashSet<int> _seenIncidents = new();
    private readonly HashSet<int> _seenResolved = new();
    private readonly HashSet<int> _seenDecisions = new();

    /// <summary>
    /// 墙钟（v0.27 试玩反馈 R1）：驱动层注入「本局开始以来的真实秒数」，每行写成 "s"。Core 不读系统时间（保持确定性），
    /// 不注入就不写。用于算真实游玩时长和每周停留时间。
    /// </summary>
    public Func<long>? Clock { get; set; }

    public PlayLog(TextWriter writer)
    {
        _writer = writer;
        _json = JsonSerializer.Create(new JsonSerializerSettings
        {
            NullValueHandling = NullValueHandling.Ignore,
            ReferenceLoopHandling = ReferenceLoopHandling.Ignore,
            Formatting = Formatting.None,
            ContractResolver = new LogContractResolver(),
            Converters = { new StringEnumConverter() },
        });
    }

    /// <summary>开局或读档后调用一次。kind = new / load。build = 驱动层的版本信息（应用版本、commit 等）。</summary>
    public void Start(GameState state, string kind, IDictionary<string, object?>? build = null)
    {
        _seenIncidents.Clear();
        _seenResolved.Clear();
        _seenDecisions.Clear();
        foreach (PendingIncident i in state.PendingIncidents) _seenIncidents.Add(i.Id);
        foreach (PendingIncident i in state.IncidentLog) _seenResolved.Add(i.Id);
        foreach (PendingDecision d in state.PendingDecisions) _seenDecisions.Add(d.Id);

        var line = Line("start", state);
        line["kind"] = kind;
        line["schema"] = SnapshotMigrations.CurrentVersion;
        line["seed"] = state.WorldSeed;
        line["startYear"] = state.StartYear;
        line["funds"] = state.Funds;
        if (build != null)
        {
            foreach (KeyValuePair<string, object?> kv in build) line[kv.Key] = kv.Value;
        }

        line["employees"] = state.Employees;
        line["works"] = state.Works;
        Write(line);
    }

    /// <summary>命令应用之后调用（不管成功与否）。fundsBefore = 应用前的资金。</summary>
    public void Command(GameState state, Command command, string? error, long fundsBefore)
    {
        var line = Line("cmd", state);
        line["name"] = command.Name;
        line["type"] = command.GetType().Name;
        line["args"] = command;
        if (error != null) line["error"] = error;
        line["fundsBefore"] = fundsBefore;
        line["fundsAfter"] = state.Funds;
        Write(line);
        Changes(state);
    }

    /// <summary>
    /// 推进一周之后、驱动层清空 PendingEvents 之前调用。events = 本周 Core 事件（state.PendingEvents）。
    /// </summary>
    public void Week(GameState state, IReadOnlyList<GameEvent> events, long fundsBefore)
    {
        var line = Line("week", state);
        line["fundsBefore"] = fundsBefore;
        line["funds"] = state.Funds;
        line["report"] = state.LastWeekReport;
        var list = new List<object>();
        foreach (GameEvent e in events)
        {
            list.Add(new Dictionary<string, object?> { ["e"] = e.GetType().Name, ["d"] = e });
        }

        line["events"] = list;
        Write(line);

        foreach (GameEvent e in events)
        {
            if (e is EpisodeAiredEvent aired)
            {
                Episode(state, aired.EpisodeId);
            }
            else if (e is WorkEvaluatedEvent evaluated)
            {
                Work(state, evaluated.WorkId);
            }
        }

        Changes(state);
    }

    /// <summary>界面层动作（存档、读档失败、变速、暂停、页面切换等）。</summary>
    public void Note(GameState? state, string what, object? detail = null)
    {
        var line = Line("note", state);
        line["what"] = what;
        if (detail != null) line["detail"] = detail;
        Write(line);
    }

    private void Episode(GameState state, int episodeId)
    {
        foreach (AnimeWork work in state.Works)
        {
            Episode? ep = work.Episodes.Find(e => e.EpisodeId == episodeId);
            if (ep is null) continue;
            var line = Line("episode", state);
            line["workId"] = work.Id;
            line["title"] = work.Title;
            line["episode"] = ep;
            Write(line);
            return;
        }
    }

    private void Work(GameState state, int workId)
    {
        AnimeWork? work = state.Works.Find(w => w.Id == workId);
        if (work is null) return;
        var line = Line("work", state);
        line["work"] = work;
        line["profit"] = work.Profit;
        line["projectedProfit"] = EconomySystem.ProjectedProfit(work); // 含完结收益待回款，与界面「预计利润」同口径（v0.27 F1）
        line["employees"] = state.Employees;
        Write(line);
    }

    /// <summary>对比上次看到的待决事件 / 落下事项，写出现与处理。</summary>
    private void Changes(GameState state)
    {
        foreach (PendingIncident i in state.PendingIncidents)
        {
            if (_seenIncidents.Add(i.Id))
            {
                var line = Line("incident", state);
                line["phase"] = "open";
                line["incident"] = i;
                Data.IncidentDef? def = state.Data.GetIncident(i.IncidentId);
                if (def != null)
                {
                    line["name"] = i.Title.Length > 0 ? i.Title : def.Title;
                    line["flavor"] = def.OncePerGame;
                    line["choices"] = def.Choices;
                    line["default"] = def.Default;
                }

                Write(line);
            }
        }

        foreach (PendingIncident i in state.IncidentLog)
        {
            if (_seenResolved.Add(i.Id))
            {
                var line = Line("incident", state);
                line["phase"] = "resolved";
                line["incident"] = i;
                Write(line);
            }
        }

        foreach (PendingDecision d in state.PendingDecisions)
        {
            if (_seenDecisions.Add(d.Id))
            {
                var line = Line("decision", state);
                line["decision"] = d;
                Write(line);
            }
        }
    }

    private static Dictionary<string, object?> Line(string type, GameState? state)
    {
        var line = new Dictionary<string, object?> { ["t"] = type };
        if (state != null)
        {
            line["w"] = state.WeekIndex;
        }

        return line;
    }

    private void Write(Dictionary<string, object?> line)
    {
        if (Clock != null)
        {
            line["s"] = Clock();
        }

        try
        {
            _json.Serialize(_writer, line);
            _writer.Write('\n');
            _writer.Flush();
        }
        catch (Exception e)
        {
            try
            {
                _writer.Write("{\"t\":\"log-error\",\"of\":" + JsonConvert.ToString(line.TryGetValue("t", out object? t) ? t as string : null)
                    + ",\"error\":" + JsonConvert.ToString(e.GetType().Name + ": " + e.Message) + "}\n");
                _writer.Flush();
            }
            catch (Exception)
            {
                // 日志连错误都写不进去（磁盘满、文件被删）：放弃，游戏照常
            }
        }
    }

    /// <summary>
    /// 日志专用的序列化规则：跳过 GameData（静态数据很大，日志里只写 Id）和 GameState 引用（防止整局被写进一行）。
    /// </summary>
    private sealed class LogContractResolver : DefaultContractResolver
    {
        protected override JsonProperty CreateProperty(MemberInfo member, MemberSerialization memberSerialization)
        {
            JsonProperty property = base.CreateProperty(member, memberSerialization);
            Type? type = property.PropertyType;
            if (type != null && (type == typeof(Data.GameData) || type == typeof(GameState)))
            {
                property.ShouldSerialize = _ => false;
            }

            return property;
        }
    }
}
