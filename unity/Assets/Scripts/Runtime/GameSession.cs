using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AnimeStudio.Core.Common;
using AnimeStudio.Core.Content;
using AnimeStudio.Core.Data;
using AnimeStudio.Core.Model;
using AnimeStudio.Core.Sim;
using AnimeStudio.Core.Telemetry;
using Newtonsoft.Json;
using UnityEngine;

namespace AnimeStudio.Unity
{
    /// <summary>消息栏的一行（带周序号）。</summary>
    public sealed class LogEntry
    {
        public int Week;
        public MessageLevel Level;
        public string Text = string.Empty;
    }

    /// <summary>存档文件：工作室名 + 开局类型 + Core 快照。</summary>
    public sealed class SaveFile
    {
        public string StudioName = string.Empty;
        public StartType StartType;
        public GameSnapshot? Snapshot;
    }

    /// <summary>
    /// Adapter 层（W9）：持有一局 Core 状态，把 Core 事件翻译成消息与弹窗队列，把玩家操作转成 Command。
    /// UI 只读 State、只通过 Apply / AdvanceWeek 改状态（架构铁律 2、4）。
    /// </summary>
    public sealed class GameSession
    {
        public GameData Data { get; }

        public GameState State { get; private set; } = null!;

        public Simulation Sim { get; private set; } = null!;

        public string StudioName { get; private set; } = string.Empty;

        public StartType StartType { get; private set; }

        public readonly List<LogEntry> Log = new List<LogEntry>();

        /// <summary>本周新播出的话（播出卡弹窗队列）：EpisodeId。</summary>
        public readonly List<int> AiredQueue = new List<int>();

        /// <summary>刚完结评价的作品（结算弹窗队列）：WorkId。</summary>
        public readonly List<int> EvaluatedQueue = new List<int>();

        /// <summary>玩家点了「稍后处理」的事件（不再弹窗；下周推进时按默认结算）。</summary>
        public readonly HashSet<int> DeferredIncidents = new HashSet<int>();

        public bool ShowAiringCards = true;

        /// <summary>
        /// 时间线模式（F1.5，开发.txt §15.3）：播出卡只在 Core 标了大卡标志时弹，并且等到演出里电视亮起那一刻才弹（先进 HeldAired）。
        /// 关掉 = W9 的老行为（每一话都进 AiredQueue，立刻弹）；点击测试、自动截图用老行为。
        /// </summary>
        public bool TimelineMode;

        /// <summary>时间线模式下本周要弹的大卡（EpisodeId），等演出到播出时刻再挪进 AiredQueue。</summary>
        public readonly List<int> HeldAired = new List<int>();

        /// <summary>推进前的资金（顶栏在一周演出里从它过渡到当前值；Core 不另提供，见前端设计方案 §2「显示数字也要演」）。</summary>
        public long PrevFunds { get; private set; }

        /// <summary>每推进一周（含读档 / 新开局）加 1：时间线用它判断「换周了」。</summary>
        public int AdvanceSerial { get; private set; }

        /// <summary>把攒着的大卡放出来（电视亮起时，或下次推进前）。</summary>
        public void ReleaseHeldAired()
        {
            AiredQueue.AddRange(HeldAired);
            HeldAired.Clear();
        }

        private const AiringFlags BigCardFlags = AiringFlags.First | AiringFlags.Final | AiringFlags.GodAnimation
            | AiringFlags.Breakdown | AiringFlags.Viral | AiringFlags.Flame;

        public bool Started => State != null;

        public GameSession(GameData data)
        {
            Data = data;
        }

        public static string DataPath => Path.Combine(Application.streamingAssetsPath, "data");

        /// <summary>存档路径；点击测试会改到临时文件，避免覆盖玩家存档。</summary>
        public static string SavePath = Path.Combine(Application.persistentDataPath, "save1.json");

        public static DataLoadResult LoadData() => DataLoader.Load(DataPath);

        /// <summary>试玩日志目录（v0.27）：null = 不写（冒烟、截图、点击测试）。正常游玩由 Boot 设成 persistentDataPath/playlogs。</summary>
        public static string? PlayLogDir;

        private StreamWriter? _logFile;
        private PlayLog? _playLog;

        public void NewGame(string studioName, StartType type, ulong seed, int startYear, string? specialtyGenre = null)
        {
            StudioName = string.IsNullOrWhiteSpace(studioName) ? "白垩纪动画" : studioName.Trim();
            StartType = type;
            Attach(AnimeStudio.Core.Sim.NewGame.Create(Data, seed, startYear, type, specialtyGenre)); // v0.27.2：擅长题材 1 档
            OpenPlayLog("new");
            Add(MessageLevel.Info, $"{StudioName} 成立了。先去「企划」立项吧。");
        }

        /// <summary>界面层动作写进试玩日志（变速、暂停、存档等）。没开日志时什么也不做。</summary>
        public void Note(string what, object? detail = null) => _playLog?.Note(State, what, detail);

        /// <summary>每次开局 / 读档开一个新文件：年月日-时分秒-种子.jsonl。打不开就不写，游戏照常。</summary>
        private void OpenPlayLog(string kind)
        {
            _logFile?.Dispose();
            _logFile = null;
            _playLog = null;
            if (PlayLogDir == null)
            {
                return;
            }

            try
            {
                Directory.CreateDirectory(PlayLogDir);
                string name = $"{DateTime.Now:yyyyMMdd-HHmmss}-{kind}-{State.WorldSeed}.jsonl";
                _logFile = new StreamWriter(Path.Combine(PlayLogDir, name), false, new System.Text.UTF8Encoding(false));
                var clock = System.Diagnostics.Stopwatch.StartNew();
                _playLog = new PlayLog(_logFile) { Clock = () => (long)clock.Elapsed.TotalSeconds }; // 每行 "s" = 本局真实秒数（R1）
                string buildFile = Path.Combine(DataPath, "build.txt");
                _playLog.Start(State, kind, new Dictionary<string, object?>
                {
                    ["app"] = Application.version,
                    ["unity"] = Application.unityVersion,
                    ["build"] = File.Exists(buildFile) ? File.ReadAllText(buildFile).Trim() : null,
                    ["studio"] = StudioName,
                    ["startType"] = StartType.ToString(),
                    ["timeline"] = TimelineMode,
                });
            }
            catch (Exception e)
            {
                Debug.LogWarning("试玩日志打不开：" + e.Message);
                _logFile?.Dispose();
                _logFile = null;
                _playLog = null;
            }
        }

        private void Attach(GameState state)
        {
            State = state;
            Sim = new Simulation(state);
            PrevFunds = state.Funds;
            AdvanceSerial++;
            Log.Clear();
            AiredQueue.Clear();
            HeldAired.Clear();
            LastWeekGain.Clear();
            EvaluatedQueue.Clear();
            DeferredIncidents.Clear();
        }

        /// <summary>推进一周。被落下三选一挡住时返回 false。</summary>
        public bool AdvanceWeek()
        {
            if (!Sim.CanAdvance)
            {
                return false;
            }

            DeferredIncidents.Clear();
            ReleaseHeldAired();
            PrevFunds = State.Funds;
            var before = new Dictionary<(int, string), int>();
            foreach (AnimeWork w in State.Works)
            {
                foreach (Episode e in w.Episodes)
                {
                    foreach (ProcessState p in e.Processes)
                    {
                        before[(e.EpisodeId, p.ProcessId)] = p.WorkloadDone;
                    }
                }
            }

            Sim.AdvanceWeek();
            _playLog?.Week(State, State.PendingEvents, PrevFunds); // 要在 Drain 清空事件之前
            LastWeekGain.Clear();
            foreach (AnimeWork w in State.Works)
            {
                foreach (Episode e in w.Episodes)
                {
                    foreach (ProcessState p in e.Processes)
                    {
                        int gain = p.WorkloadDone - (before.TryGetValue((e.EpisodeId, p.ProcessId), out int b) ? b : 0);
                        if (gain > 0) LastWeekGain[(e.EpisodeId, p.ProcessId)] = gain;
                    }
                }
            }

            Drain();
            AdvanceSerial++;
            return true;
        }

        /// <summary>上一周每话每道工序新增的工作量（看板「+N」用；只在界面层，不进存档）。</summary>
        public readonly Dictionary<(int EpisodeId, string ProcessId), int> LastWeekGain = new Dictionary<(int, string), int>();

        /// <summary>上一周某作品某道工序新增的工作量合计。</summary>
        public int GainOf(AnimeWork work, string processId) =>
            work.Episodes.Sum(e => LastWeekGain.TryGetValue((e.EpisodeId, processId), out int g) ? g : 0);

        /// <summary>连续推进直到需要玩家注意（最多 maxWeeks 周）。返回推进的周数。</summary>
        public int PlayUntilEvent(int maxWeeks = 52)
        {
            IncidentGate = 1f; // 跳着推进时不演一周，事件一出来就停
            int weeks = 0;
            while (weeks < maxWeeks && AdvanceWeek())
            {
                weeks++;
                if (NeedsAttention || HeldAired.Count > 0)
                {
                    break;
                }
            }

            return weeks;
        }

        /// <summary>有弹窗要处理（落下、事件、播出卡、结算）。</summary>
        public bool NeedsAttention =>
            State.PendingDecisions.Count > 0 || NextIncident() != null ||
            (ShowAiringCards && AiredQueue.Count > 0) || EvaluatedQueue.Count > 0;

        /// <summary>
        /// v0.28：本周演出走到哪一刻了（0～1）。时间线播放时每帧更新，事件到了自己的时间刻才弹出；
        /// 没有时间线推进（手动「下一周」、读档、「推进到下个事件」）时为 1，全部立即可见。
        /// </summary>
        public float IncidentGate = 1f;

        /// <summary>事件的时间刻在一周演出里的位置（取该刻中点）。</summary>
        public static float TickProgress(int tick) => (tick + 0.5f) / IncidentTime.TicksPerWeek;

        public PendingIncident? NextIncident()
        {
            PendingIncident? next = null;
            foreach (PendingIncident incident in State.PendingIncidents)
            {
                // 同一周按时间刻先后弹（同刻按实例 Id）；上一周没处理的（周数更早）总是可见。
                bool reached = incident.WeekIndex < State.WeekIndex || TickProgress(incident.Tick) <= IncidentGate;
                if (DeferredIncidents.Contains(incident.Id) || !reached)
                {
                    continue;
                }

                if (next == null || incident.Tick < next.Tick || (incident.Tick == next.Tick && incident.Id < next.Id))
                {
                    next = incident;
                }
            }

            return next;
        }

        /// <summary>应用命令；被拒绝时把原因写进消息栏并返回它（null = 成功）。</summary>
        public string? Apply(Command command)
        {
            long fundsBefore = State.Funds;
            string? error = Sim.TryApplyCommand(command);
            _playLog?.Command(State, command, error, fundsBefore);
            Drain();
            if (error != null)
            {
                Add(MessageLevel.Warning, "操作被拒绝：" + error);
            }

            return error;
        }

        public void Add(MessageLevel level, string text)
        {
            Log.Add(new LogEntry { Week = State?.WeekIndex ?? 0, Level = level, Text = text });
            if (Log.Count > 400)
            {
                Log.RemoveRange(0, Log.Count - 400);
            }
        }

        /// <summary>取走 Core 事件队列：写消息、排弹窗。</summary>
        private void Drain()
        {
            foreach (GameEvent e in State.PendingEvents)
            {
                MessageLine? line = EventText.Describe(State, e);
                if (line != null)
                {
                    Add(line.Value.Level, line.Value.Text);
                }

                if (e is EpisodeAiredEvent aired)
                {
                    if (!TimelineMode)
                    {
                        AiredQueue.Add(aired.EpisodeId);
                    }
                    else if (State.LastWeekReport?.Airings.Find(a => a.EpisodeId == aired.EpisodeId) is AiringReport r && (r.Flags & BigCardFlags) != 0)
                    {
                        HeldAired.Add(aired.EpisodeId); // 普通一话不弹：场景里电视亮一下 + 消息一行
                    }
                }
                else if (e is WorkEvaluatedEvent evaluated)
                {
                    EvaluatedQueue.Add(evaluated.WorkId);
                }
            }

            State.PendingEvents.Clear();
        }

        public AnimeWork? GetWork(int workId) => State.Works.Find(w => w.Id == workId);

        public string? Save()
        {
            try
            {
                var file = new SaveFile { StudioName = StudioName, StartType = StartType, Snapshot = State.Capture() };
                File.WriteAllText(SavePath, JsonConvert.SerializeObject(file));
                Note("save");
                Add(MessageLevel.Info, $"已存档（第 {State.WeekIndex} 周）。");
                return null;
            }
            catch (Exception e)
            {
                return e.Message;
            }
        }

        public static bool HasSave => File.Exists(SavePath);

        /// <summary>演示存档（比赛版）：随数据分发，读它不需要网络，AI 观众 / 顾问的结果都在回放缓存里。</summary>
        public static string DemoSavePath => Path.Combine(DataPath, "demo", "demo-save.json");

        public static bool HasDemoSave => File.Exists(DemoSavePath);

        public string? Load() => LoadFrom(SavePath);

        public string? LoadFrom(string path)
        {
            try
            {
                SaveFile? file = JsonConvert.DeserializeObject<SaveFile>(File.ReadAllText(path));
                if (file?.Snapshot == null)
                {
                    return "存档损坏。";
                }

                SnapshotMigrations.Migrate(file.Snapshot);
                StudioName = file.StudioName;
                StartType = file.StartType;
                Note("load-away"); // 旧日志里标一下：之后的局面换成了存档
                Attach(GameState.Restore(file.Snapshot, Data));
                OpenPlayLog("load");
                Add(MessageLevel.Info, $"读档完成（第 {State.WeekIndex} 周）。");
                return null;
            }
            catch (Exception e)
            {
                return e.Message;
            }
        }
    }
}
