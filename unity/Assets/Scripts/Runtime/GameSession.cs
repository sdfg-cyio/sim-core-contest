using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AnimeStudio.Core.Common;
using AnimeStudio.Core.Content;
using AnimeStudio.Core.Data;
using AnimeStudio.Core.Model;
using AnimeStudio.Core.Sim;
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

        public bool Started => State != null;

        public GameSession(GameData data)
        {
            Data = data;
        }

        public static string DataPath => Path.Combine(Application.streamingAssetsPath, "data");

        /// <summary>存档路径；点击测试会改到临时文件，避免覆盖玩家存档。</summary>
        public static string SavePath = Path.Combine(Application.persistentDataPath, "save1.json");

        public static DataLoadResult LoadData() => DataLoader.Load(DataPath);

        public void NewGame(string studioName, StartType type, ulong seed, int startYear)
        {
            StudioName = string.IsNullOrWhiteSpace(studioName) ? "白垩纪动画" : studioName.Trim();
            StartType = type;
            Attach(AnimeStudio.Core.Sim.NewGame.Create(Data, seed, startYear, type));
            Add(MessageLevel.Info, $"{StudioName} 成立了。先去「企划」立项吧。");
        }

        private void Attach(GameState state)
        {
            State = state;
            Sim = new Simulation(state);
            Log.Clear();
            AiredQueue.Clear();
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
            int weeks = 0;
            while (weeks < maxWeeks && AdvanceWeek())
            {
                weeks++;
                if (NeedsAttention)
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

        public PendingIncident? NextIncident()
        {
            foreach (PendingIncident incident in State.PendingIncidents)
            {
                if (!DeferredIncidents.Contains(incident.Id))
                {
                    return incident;
                }
            }

            return null;
        }

        /// <summary>应用命令；被拒绝时把原因写进消息栏并返回它（null = 成功）。</summary>
        public string? Apply(Command command)
        {
            string? error = Sim.TryApplyCommand(command);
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
                    AiredQueue.Add(aired.EpisodeId);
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
                Add(MessageLevel.Info, $"已存档（第 {State.WeekIndex} 周）。");
                return null;
            }
            catch (Exception e)
            {
                return e.Message;
            }
        }

        public static bool HasSave => File.Exists(SavePath);

        public string? Load()
        {
            try
            {
                SaveFile? file = JsonConvert.DeserializeObject<SaveFile>(File.ReadAllText(SavePath));
                if (file?.Snapshot == null)
                {
                    return "存档损坏。";
                }

                SnapshotMigrations.Migrate(file.Snapshot);
                StudioName = file.StudioName;
                StartType = file.StartType;
                Attach(GameState.Restore(file.Snapshot, Data));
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
