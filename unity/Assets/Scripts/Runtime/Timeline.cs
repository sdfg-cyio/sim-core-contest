using System;
using System.Collections.Generic;
using AnimeStudio.Core.Model;
using UnityEngine;

namespace AnimeStudio.Unity
{
    /// <summary>一次冒字：某人这次冒出的普通分与加班分（v0.31 起冒的是贡献分，不是点数）；Polish = 自动精修的「修」字。</summary>
    public readonly struct PopEvent
    {
        public readonly int EmployeeId;
        public readonly int Normal;
        public readonly int Overtime;
        public readonly bool Polish;
        public readonly int Repaired;

        public PopEvent(int employeeId, int normal, int overtime, bool polish = false, int repaired = 0)
        {
            EmployeeId = employeeId;
            Normal = normal;
            Overtime = overtime;
            Polish = polish;
            Repaired = repaired;
        }

        /// <summary>冒字数字：≥10000 写成「1.2万」。</summary>
        public static string Format(int value) => value >= 10000 ? $"{value / 10000.0:0.#}万" : value.ToString();
    }

    /// <summary>
    /// 时间线（F1.5 占位演出原型，开发.txt §15.3、前端设计方案 §2）：可暂停实时推进 + 一周的演出进度 + 冒字账本 + 显示值平滑。
    /// 纯模型，不碰 UI 元素；只读 Session.State / LastWeekReport，推进只调 Session.AdvanceWeek()，所以画面怎么演都不影响 Core。
    /// </summary>
    public sealed class Timeline
    {
        private sealed class Ledger
        {
            public int Normal, Overtime, EmittedNormal, EmittedOvertime;
            public int PolishScore, PolishRepaired; // v0.31 自动精修：本周过半时冒一次「修」字，不计入守恒
            public bool PolishEmitted;
            public float NextEmitClock;
        }

        private readonly GameSession _s;
        private readonly Dictionary<int, Ledger> _ledgers = new Dictionary<int, Ledger>();
        private readonly Dictionary<int, Vector2> _shown = new Dictionary<int, Vector2>(); // 员工 → (显示疲劳, 显示士气)
        private readonly System.Random _visual = new System.Random(1); // 表现层随机：只决定冒字错开时刻，不碰 Core
        private int _serial = -1;
        private int _resumeSpeed = 1;
        private bool _aired;
        private float _clock;

        public Timeline(GameSession session, PresentationConfig config)
        {
            _s = session;
            Config = config;
        }

        public PresentationConfig Config { get; }

        /// <summary>0 = 暂停；1 / 2 / 4。</summary>
        public int Speed { get; private set; }

        /// <summary>本周演出进度 0～1。</summary>
        public float Progress { get; private set; } = 1f;

        /// <summary>本周冒出来的字（视图层取走）。</summary>
        public readonly List<PopEvent> Pops = new List<PopEvent>();

        /// <summary>需要整页重建（换周、大卡放出来）。视图层处理后置回 false。</summary>
        public bool NeedRefresh;

        /// <summary>电视还要亮多久（真实秒）与本次播出的作品。</summary>
        public float TvRemaining { get; private set; }

        public readonly HashSet<int> TvWorkIds = new HashSet<int>();

        /// <summary>自检：周末冒字总和 ≠ 本周贡献的次数（守恒测试，应恒为 0）。</summary>
        public int ConservationErrors { get; private set; }

        public long CheckedPoints { get; private set; }

        public int WeeksPlayed { get; private set; }

        /// <summary>因为待决事项自动停下的次数（试玩看「暂停频不频繁」）。</summary>
        public int AutoPauses { get; private set; }

        private bool _wasBlocked;

        public bool Blocked => !_s.Started || _s.NeedsAttention || !_s.Sim.CanAdvance;

        public WeekReport? Report => _s.Started ? _s.State.LastWeekReport : null;

        public void SetSpeed(int speed)
        {
            if (speed > 0) _resumeSpeed = speed;
            if (speed != Speed && _s.Started) _s.Note(speed == 0 ? "pause" : "speed", new { speed, from = Speed });
            Speed = speed;
        }

        public void TogglePause() => SetSpeed(Speed == 0 ? _resumeSpeed : 0);

        public void Tick(float dt)
        {
            if (!_s.Started)
            {
                return;
            }

            SyncWeek();
            _clock += dt;
            if (TvRemaining > 0) TvRemaining = Math.Max(0, TvRemaining - dt);
            UpdateIncidentGate();

            bool blocked = Blocked;
            if (blocked && !_wasBlocked && Speed > 0)
            {
                AutoPauses++;
                _s.Note("auto-pause"); // 试玩看「被弹窗打断得频不频繁」
            }
            _wasBlocked = blocked;
            if (Speed > 0 && !blocked)
            {
                Progress += dt * Speed / Config.WeekSeconds;
                UpdateIncidentGate();
                if (_s.NeedsAttention)
                {
                    NeedRefresh = true; // v0.28：走到某个事件的时间刻 → 弹窗，下一帧 Blocked 自动暂停
                }
            }

            if (!_aired && Progress >= Config.AirAtProgress)
            {
                _aired = true;
                StartTv();
                if (_s.HeldAired.Count > 0)
                {
                    _s.ReleaseHeldAired(); // 大卡在电视亮起时弹，NeedsAttention 随之为真 → 自动暂停
                    NeedRefresh = true;
                }
            }

            EmitPops(false);
            Smooth(dt);

            if (Progress >= 1f)
            {
                if (Speed > 0 && !Blocked)
                {
                    EmitPops(true);
                    float carry = Progress - 1f; // 进度溢出带到下一周，帧长不累积误差
                    if (_s.AdvanceWeek())
                    {
                        SyncWeek();
                        Progress = Math.Min(carry, 0.99f);
                        NeedRefresh = true;
                    }
                }
                else
                {
                    Progress = 1f;
                }
            }
        }

        /// <summary>换周（自动推进、手动「下一周」、读档、新开局）：装入本周账本。</summary>
        private void SyncWeek()
        {
            if (_s.AdvanceSerial == _serial)
            {
                return;
            }

            // 上一周还没冒完的（演出中途手动「下一周」）一次冒完，不丢字
            foreach (KeyValuePair<int, Ledger> kv in _ledgers)
            {
                int normal = kv.Value.Normal - kv.Value.EmittedNormal, overtime = kv.Value.Overtime - kv.Value.EmittedOvertime;
                if (normal + overtime > 0) Pops.Add(new PopEvent(kv.Key, normal, overtime));
                if (!kv.Value.PolishEmitted && kv.Value.PolishScore + kv.Value.PolishRepaired > 0)
                {
                    Pops.Add(new PopEvent(kv.Key, kv.Value.PolishScore, 0, polish: true, repaired: kv.Value.PolishRepaired));
                }
            }

            _serial = _s.AdvanceSerial;
            _ledgers.Clear();
            _aired = false;
            TvWorkIds.Clear();
            WeekReport? report = Report;
            if (report != null)
            {
                foreach (StaffWeek staff in report.Staff)
                {
                    var ledger = new Ledger { NextEmitClock = _clock + (float)_visual.NextDouble() * Config.PopIntervalSeconds };
                    foreach (ProcessPoints p in staff.Points)
                    {
                        // v0.31：冒贡献分；加班那部分按点数比例从分里拆出来（向下取整，合计仍等于 Score）。
                        int overtime = p.Points <= 0 ? 0 : (int)((long)p.Score * p.OvertimePoints / p.Points);
                        ledger.Overtime += overtime;
                        ledger.Normal += p.Score - overtime;
                    }

                    foreach (PolishPoints pp in staff.Polish)
                    {
                        ledger.PolishScore += pp.Score;
                        ledger.PolishRepaired += pp.Repaired;
                    }

                    if (ledger.Normal + ledger.Overtime > 0 || ledger.PolishScore + ledger.PolishRepaired > 0)
                    {
                        _ledgers[staff.EmployeeId] = ledger;
                    }
                }
            }

            // 暂停时（手动下一周、读档）直接演完：冒一次合计、电视亮一下
            Progress = Speed == 0 ? 1f : 0f;
        }

        /// <summary>v0.28：播放中按本周进度放行事件（到了自己的时间刻才弹）；暂停时全部放行（暂停下来看，什么都该看得到）。</summary>
        private void UpdateIncidentGate() => _s.IncidentGate = Speed > 0 ? Mathf.Clamp01(Progress) : 1f;

        private void StartTv()
        {
            TvWorkIds.Clear();
            WeekReport? report = Report;
            if (report == null || report.Airings.Count == 0)
            {
                return;
            }

            foreach (AiringReport a in report.Airings) TvWorkIds.Add(a.WorkId);
            TvRemaining = Speed >= Config.FastSpeed ? Config.TvFlashSeconds : Config.TvSeconds;
        }

        /// <summary>冒字：每人最多每 popInterval 秒冒一次，数 = 按进度应冒 − 已冒；final = 周末清余量（守恒）。</summary>
        private void EmitPops(bool final)
        {
            float p = final ? 1f : Mathf.Clamp01(Progress);
            foreach (KeyValuePair<int, Ledger> kv in _ledgers)
            {
                Ledger l = kv.Value;
                if (!l.PolishEmitted && (p >= 0.5f || final) && l.PolishScore + l.PolishRepaired > 0)
                {
                    l.PolishEmitted = true;
                    Pops.Add(new PopEvent(kv.Key, l.PolishScore, 0, polish: true, repaired: l.PolishRepaired));
                }

                if (!final && p < 1f && _clock < l.NextEmitClock)
                {
                    continue;
                }

                int normal = (int)Math.Floor(l.Normal * (double)p) - l.EmittedNormal;
                int overtime = (int)Math.Floor(l.Overtime * (double)p) - l.EmittedOvertime;
                if (normal + overtime <= 0)
                {
                    continue;
                }

                l.EmittedNormal += normal;
                l.EmittedOvertime += overtime;
                l.NextEmitClock = _clock + Config.PopIntervalSeconds;
                Pops.Add(new PopEvent(kv.Key, normal, overtime));
            }

            if (p >= 1f)
            {
                CheckConservation();
            }
        }

        private void CheckConservation()
        {
            WeekReport? report = Report;
            if (report == null || _checkedSerial == _serial)
            {
                return;
            }

            _checkedSerial = _serial;
            WeeksPlayed++;
            foreach (StaffWeek staff in report.Staff)
            {
                int want = 0;
                foreach (ProcessPoints pp in staff.Points) want += pp.Score;
                int got = _ledgers.TryGetValue(staff.EmployeeId, out Ledger l) ? l.EmittedNormal + l.EmittedOvertime : 0;
                if (want != got) ConservationErrors++;
                CheckedPoints += got;
            }
        }

        private int _checkedSerial = -1;

        /// <summary>疲劳 / 士气显示值：向 Core 当前值指数逼近（换周只换目标值，画面几秒内过渡）。</summary>
        private void Smooth(float dt)
        {
            float k = 1f - Mathf.Exp(-dt / Math.Max(0.01f, Config.SmoothTau));
            foreach (Employee e in _s.State.Employees)
            {
                var target = new Vector2(e.Fatigue * 1000f / Math.Max(1, _s.State.Data.Balance.MaxFatigue), e.Morale);
                _shown[e.Id] = _shown.TryGetValue(e.Id, out Vector2 v) ? Vector2.Lerp(v, target, k) : target;
            }
        }

        /// <summary>显示疲劳（0～1000）与士气（0～100）。</summary>
        public Vector2 Shown(int employeeId) => _shown.TryGetValue(employeeId, out Vector2 v) ? v : Vector2.zero;

        /// <summary>
        /// 顶栏资金显示值：从上周值按资金明细分段过渡到本周值（周初扣工资房租、播出收入在电视亮起时进、其余随进度）；
        /// 进度 = 1 时恰好等于 Core 的值（WeekReport.Finance 之和 = 本周资金变化）。
        /// </summary>
        public long DisplayFunds()
        {
            long now = _s.State.Funds;
            WeekReport? report = Report;
            if (report == null || Progress >= 1f)
            {
                return now;
            }

            double p = Mathf.Clamp01(Progress), shown = _s.PrevFunds;
            foreach (FinanceLine line in report.Finance)
            {
                double w = line.Kind switch
                {
                    FinanceKinds.Salary or FinanceKinds.Rent => Math.Min(1, p / 0.15),
                    FinanceKinds.Streaming or FinanceKinds.Commission or FinanceKinds.Completion => p >= Config.AirAtProgress ? 1 : 0,
                    _ => p,
                };
                shown += line.Amount * w;
            }

            return (long)Math.Round(shown);
        }
    }
}
