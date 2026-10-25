using System;
using System.Collections.Generic;
using AnimeStudio.Core.Data;
using AnimeStudio.Core.Model;

namespace AnimeStudio.Core.Sim;

/// <summary>
/// 事件系统（v0.7）：每周在流水线与档期之后运行。
///   1 员工计数：HighFatigueWeeks（疲劳 ≥ maxFatigue×90% 连续周数）、LeaveWeeks 递减；清理到期冷却。
///   2 按 incidents.json 文件顺序检查触发条件，候选对象按确定顺序（员工 Id、作品 Id、话列表顺序）；
///     对象不在冷却中则抽 EventRng.ChancePermille(chance)，命中进入 PendingIncidents 并写冷却。
///   3 每个实例带 Cause（追溯码）+ Reason（可读原因），追溯到玩家的某个决定（加班、定档、人员配置、之前的事件选择）。
/// 事件不阻塞推进：Simulation.AdvanceWeek 在 WeekIndex++ 之前调用 ResolvePendingWithDefaults 按 default 结算。
/// 只消耗 EventRng，不碰 PipelineRng。
/// v0.8：fanDemand（粉丝呼声，播出期）+ episode.swap / character.* 效果，换卡走 CardSystem。
/// v0.28 重写格式：
///   节奏：每周最多 balance.incidents.perWeek 个，风味事件（oncePerGame，一局一次）最多 flavorPerWeek 个；
///     名额满了直接跳过（在抽随机数之前判定，不排队）。perWork 限制同一部作品最多几次。
///   命中后再抽一次 EventRng 定时间刻（IncidentTime），套占位生成标题 / 正文（Body 按第几次发生轮换）。
///   选项 requires 不成立时玩家不能选（Unavailable 给原因）；默认项校验保证没有条件。
/// </summary>
public sealed class IncidentSystem
{
    private const int HighFatiguePermille = 900;

    private readonly GameState _state;
    private readonly ScheduleSystem _schedule;

    public IncidentSystem(GameState state)
    {
        _state = state ?? throw new ArgumentNullException(nameof(state));
        _schedule = new ScheduleSystem(state);
    }

    public void RunWeek()
    {
        UpdateEmployees();
        _state.IncidentCooldowns.RemoveAll(c => c.ReadyWeek <= _state.WeekIndex);

        IncidentBalanceDef pace = _state.Data.Balance.Incidents;
        int fired = 0, flavor = 0;
        foreach (IncidentDef def in _state.Data.Incidents)
        {
            if (fired >= pace.PerWeek)
            {
                break;
            }

            if (def.OncePerGame && (flavor >= pace.FlavorPerWeek || Occurrences(_state, def.Id) > 0))
            {
                continue;
            }

            foreach (PendingIncident candidate in Candidates(def))
            {
                if (!TryTrigger(def, candidate))
                {
                    continue;
                }

                fired++;
                if (def.OncePerGame)
                {
                    flavor++;
                    break; // 一局一次：同一周也只出一个对象
                }

                if (fired >= pace.PerWeek)
                {
                    break;
                }
            }
        }
    }

    /// <summary>这个事件一共发生过几次（已处理 + 待处理）。</summary>
    public static int Occurrences(GameState state, string incidentId)
    {
        int n = 0;
        foreach (PendingIncident p in state.IncidentLog)
        {
            n += p.IncidentId == incidentId ? 1 : 0;
        }

        foreach (PendingIncident p in state.PendingIncidents)
        {
            n += p.IncidentId == incidentId ? 1 : 0;
        }

        return n;
    }

    /// <summary>选项不能选的原因（null = 能选）。条件按触发对象的上下文判定（团队、作品、话、工序、员工）。</summary>
    public static string? Unavailable(GameState state, PendingIncident incident, IncidentChoiceDef choice)
    {
        if (choice.Requires.Count == 0 || Rules.RuleEngine.Evaluate(ContextFor(state, incident), choice.Requires))
        {
            return null;
        }

        return choice.RequiresText.Length > 0 ? choice.RequiresText : "条件不满足";
    }

    /// <summary>推进前把未处理事件全部按 default 结算（按实例 Id 顺序）。</summary>
    public void ResolvePendingWithDefaults()
    {
        var pending = new List<PendingIncident>(_state.PendingIncidents);
        foreach (PendingIncident incident in pending)
        {
            IncidentDef? def = _state.Data.GetIncident(incident.IncidentId);
            Resolve(_state, incident, def?.Default ?? string.Empty, autoResolved: true);
        }
    }

    /// <summary>
    /// 处理一个事件实例：执行选项效果，移入 IncidentLog，发 IncidentResolvedEvent。
    /// 配置里已删除的事件（读旧档）无效果直接归档。
    /// </summary>
    public static void Resolve(GameState state, PendingIncident incident, string choiceId, bool autoResolved)
    {
        if (!state.PendingIncidents.Contains(incident))
        {
            throw new ArgumentException($"事件实例 {incident.Id} 不在待处理列表中。");
        }

        IncidentDef? def = state.Data.GetIncident(incident.IncidentId);
        IncidentChoiceDef? choice = null;
        if (def is not null)
        {
            foreach (IncidentChoiceDef c in def.Choices)
            {
                if (c.Id == choiceId)
                {
                    choice = c;
                    break;
                }
            }

            if (choice is null)
            {
                throw new ArgumentException($"事件 {def.Id} 没有选项 {choiceId}。");
            }

            // v0.28：选项条件（默认项没有条件，自动结算总能走）。
            if (!autoResolved && Unavailable(state, incident, choice) is string why)
            {
                throw new ArgumentException($"现在不能选「{choice.Text}」：{why}");
            }
        }

        var affected = new SortedSet<int>();
        if (choice is not null)
        {
            foreach (string text in choice.Effects)
            {
                if (IncidentEffects.TryParse(text, out IncidentEffects.Parsed effect, out _))
                {
                    ApplyEffect(state, incident, effect, affected);
                }
            }
        }

        incident.ChoiceId = choice?.Id ?? string.Empty;
        incident.ResolvedWeek = state.WeekIndex;
        incident.AutoResolved = autoResolved;
        incident.AffectedEmployeeIds.Clear();
        incident.AffectedEmployeeIds.AddRange(affected);
        state.PendingIncidents.Remove(incident);
        state.IncidentLog.Add(incident);
        state.PendingEvents.Add(new IncidentResolvedEvent(
            state.WeekIndex, incident.Id, incident.IncidentId, incident.ChoiceId, choice?.Text ?? string.Empty, autoResolved));
    }

    private void UpdateEmployees()
    {
        int high = _state.Data.Balance.MaxFatigue * HighFatiguePermille / 1000;
        foreach (Employee employee in _state.Employees)
        {
            employee.HighFatigueWeeks = employee.Fatigue >= high ? employee.HighFatigueWeeks + 1 : 0;
            if (employee.LeaveWeeks > 0)
            {
                employee.LeaveWeeks--;
            }
        }
    }

    private bool TryTrigger(IncidentDef def, PendingIncident candidate)
    {
        foreach (IncidentCooldown cooldown in _state.IncidentCooldowns)
        {
            if (cooldown.IncidentId == def.Id && cooldown.TargetKey == candidate.TargetKey)
            {
                return false;
            }
        }

        // v0.28：同一部作品最多 perWork 次（返修这类机制事件不会一季全是它）。
        if (def.PerWork > 0 && candidate.WorkId > 0)
        {
            int count = 0;
            foreach (PendingIncident p in _state.IncidentLog)
            {
                count += p.IncidentId == def.Id && p.WorkId == candidate.WorkId ? 1 : 0;
            }

            foreach (PendingIncident p in _state.PendingIncidents)
            {
                count += p.IncidentId == def.Id && p.WorkId == candidate.WorkId ? 1 : 0;
            }

            if (count >= def.PerWork)
            {
                return false;
            }
        }

        // v0.11 规则引擎：附加条件在抽随机数之前判定，不成立时不消耗 EventRng。
        if (def.Conditions.Count > 0 && !Rules.RuleEngine.Evaluate(ContextFor(_state, candidate), def.Conditions))
        {
            return false;
        }

        if (!_state.EventRng.ChancePermille(def.Chance))
        {
            return false;
        }

        int occurrence = Occurrences(_state, def.Id);
        candidate.Id = NextId();
        candidate.WeekIndex = _state.WeekIndex;
        candidate.IncidentId = def.Id;
        candidate.Tick = RollTick(def, candidate);
        candidate.Title = Render(def.Title, candidate);
        candidate.Body = def.Body.Count == 0 ? string.Empty : Render(def.Body[Math.Min(occurrence, def.Body.Count - 1)], candidate);
        _state.PendingIncidents.Add(candidate);
        _state.IncidentCooldowns.Add(new IncidentCooldown
        {
            IncidentId = def.Id,
            TargetKey = candidate.TargetKey,
            ReadyWeek = _state.WeekIndex + Math.Max(1, def.CooldownWeeks),
        });
        _state.PendingEvents.Add(new IncidentTriggeredEvent(_state.WeekIndex, candidate.Id, def.Id, candidate.Title, candidate.Reason));
        return true;
    }

    /// <summary>候选对象 → 规则上下文（作品、话、员工、角色、团队、工序）。</summary>
    private static Rules.RuleContext ContextFor(GameState state, PendingIncident candidate)
    {
        AnimeWork? work = state.Works.Find(w => w.Id == candidate.WorkId);
        Episode? episode = null;
        if (candidate.EpisodeId > 0 && CardSystem.TryFind(state, candidate.EpisodeId, out AnimeWork owner, out Episode found))
        {
            episode = found;
            work ??= owner;
        }

        return new Rules.RuleContext(state)
        {
            Work = work,
            Episode = episode,
            Employee = FindEmployee(state, candidate.EmployeeId),
            Character = state.GetCharacter(candidate.CharacterId),
            TeamId = candidate.TeamId != Team.NoTeam ? candidate.TeamId : work?.TeamId ?? Team.NoTeam,
            ProcessId = candidate.ProcessId,
        };
    }

    /// <summary>
    /// 时间刻（v0.28）：在 time 窗口允许的刻里用 EventRng 抽一个。anchor = air 时以作品播出日为准（AirDay）。
    /// 窗口为空（数据校验挡住了，这里兜底）→ 周五晚上。
    /// </summary>
    private int RollTick(IncidentDef def, PendingIncident candidate)
    {
        IncidentTimeDef time = def.Time;
        var periods = new List<int>();
        foreach (string p in time.Periods)
        {
            int index = IncidentTime.PeriodIndex(p);
            if (index >= 0 && !periods.Contains(index))
            {
                periods.Add(index);
            }
        }

        if (periods.Count == 0)
        {
            for (int i = 0; i < IncidentTime.PeriodsPerDay; i++)
            {
                periods.Add(i);
            }
        }

        var days = new List<int>();
        AnimeWork? work = _state.Works.Find(w => w.Id == candidate.WorkId);
        if (time.Anchor == IncidentTime.Air && work is not null)
        {
            days.Add((AirDay(_state, work) - 1 + time.DayOffset) % 7 + 1);
        }
        else
        {
            foreach (int d in time.Days)
            {
                if (d is >= 1 and <= 7 && !days.Contains(d))
                {
                    days.Add(d);
                }
            }

            if (days.Count == 0)
            {
                for (int d = 1; d <= 7; d++)
                {
                    days.Add(d);
                }
            }
        }

        days.Sort();
        periods.Sort();
        // 时间刻只决定这周哪一刻弹出（表现），不该改变模拟结果：用稳定哈希（周 × 实例 × 事件 id × 种子）代替 EventRng，
        // 加不加时间刻、窗口怎么改，后面的随机数都不受影响。
        uint h = 2166136261u;
        foreach (char ch in def.Id + "|" + candidate.TargetKey)
        {
            h = (h ^ ch) * 16777619u;
        }

        h = (h ^ (uint)_state.WeekIndex) * 16777619u;
        h = (h ^ (uint)candidate.Id) * 16777619u;
        h = (h ^ (uint)_state.WorldSeed) * 16777619u;
        int pick = (int)(h % (uint)(days.Count * periods.Count));
        return (days[pick / periods.Count] - 1) * IncidentTime.PeriodsPerDay + periods[pick % periods.Count];
    }

    /// <summary>
    /// 作品的播出日（1 = 周一…7 = 周日，v0.28 只用于事件时间刻）：按时段 + 作品 Id 定下，不进存档、不抽随机数。
    /// 深夜档周四～周日、全日档周六日、网络配信周一～周五。
    /// </summary>
    public static int AirDay(GameState state, AnimeWork work)
    {
        string slot = DemographicSystem.SlotOf(state, work)?.Id ?? string.Empty;
        return slot switch
        {
            "daytime" => 6 + work.Id % 2,
            "web" => 1 + work.Id % 5,
            _ => 4 + work.Id % 4,
        };
    }

    /// <summary>
    /// 套占位：{employee} {other} {president} {work} {episode}（话号）{process} {character} {voice}（主角声优）
    /// {value} {pct}（value 当千分比）{weeksLeft} {year}。找不到对象的占位留空。
    /// </summary>
    private string Render(string template, PendingIncident c)
    {
        if (template.IndexOf('{') < 0)
        {
            return template;
        }

        AnimeWork? work = _state.Works.Find(w => w.Id == c.WorkId);
        Episode? episode = null;
        if (c.EpisodeId > 0 && TryFindEpisode(c.EpisodeId, out AnimeWork owner, out Episode found))
        {
            episode = found;
            work ??= owner;
        }

        CastMember? lead = work?.Cast.Find(m => m.Role == CastRole.Lead);
        string voice = lead?.VoiceActorId is null ? string.Empty : _state.Data.GetVoiceActor(lead.VoiceActorId)?.Name ?? string.Empty;
        int? weeksLeft = episode is null || episode.BroadcastWeekIndex <= 0
            ? null
            : episode.BroadcastWeekIndex - _state.Data.Balance.DeliveryLeadWeeks - _state.WeekIndex;
        return template
            .Replace("{employee}", FindEmployee(_state, c.EmployeeId)?.Name ?? string.Empty)
            .Replace("{other}", FindEmployee(_state, c.OtherEmployeeId)?.Name ?? string.Empty)
            .Replace("{president}", _state.Employees.Find(e => e.JobId == "president")?.Name ?? "社长")
            .Replace("{work}", work?.Title ?? string.Empty)
            .Replace("{episode}", episode is null ? string.Empty : episode.EpisodeNo.ToString(System.Globalization.CultureInfo.InvariantCulture))
            .Replace("{process}", c.ProcessId.Length == 0 ? string.Empty : ProcessName(c.ProcessId))
            .Replace("{character}", _state.GetCharacter(c.CharacterId)?.Name ?? string.Empty)
            .Replace("{voice}", voice)
            .Replace("{value}", c.Value.ToString(System.Globalization.CultureInfo.InvariantCulture))
            .Replace("{pct}", (c.Value / 10).ToString(System.Globalization.CultureInfo.InvariantCulture) + "%")
            .Replace("{weeksLeft}", weeksLeft?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty)
            .Replace("{year}", EraSystem.Year(_state).ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    private int NextId()
    {
        int next = 1;
        foreach (PendingIncident p in _state.PendingIncidents)
        {
            next = Math.Max(next, p.Id + 1);
        }

        foreach (PendingIncident p in _state.IncidentLog)
        {
            next = Math.Max(next, p.Id + 1);
        }

        return next;
    }

    private List<PendingIncident> Candidates(IncidentDef def)
    {
        IncidentTriggerDef t = def.Trigger;
        return t.Type switch
        {
            IncidentTriggers.FatigueStreak => FatigueStreakCandidates(t),
            IncidentTriggers.DeadlineRisk => DeadlineRiskCandidates(t),
            IncidentTriggers.SoloProcess => CompletedProcessCandidates(t, solo: true),
            IncidentTriggers.LowProcessQuality => CompletedProcessCandidates(t, solo: false),
            IncidentTriggers.LowLoyalty => LowLoyaltyCandidates(t),
            IncidentTriggers.LowMoralePair => LowMoralePairCandidates(t),
            IncidentTriggers.FanDemand => FanDemandCandidates(t),
            IncidentTriggers.WorkAcclaim => WorkAcclaimCandidates(t),
            IncidentTriggers.AiredBreakdown => AiredCandidates(t, streak: false),
            IncidentTriggers.AiredStreak => AiredCandidates(t, streak: true),
            IncidentTriggers.SkillGrowth => SkillGrowthCandidates(),
            IncidentTriggers.ProcessActive => ProcessActiveCandidates(t),
            IncidentTriggers.ProcessCompleted => ProcessCompletedCandidates(t),
            IncidentTriggers.EpisodeAired => EpisodeAiredCandidates(),
            IncidentTriggers.Employee => EmployeeCandidates(),
            IncidentTriggers.Calendar => CalendarCandidates(),
            _ => new List<PendingIncident>(),
        };
    }

    /// <summary>
    /// processActive（v0.28）：processId 已开工、未完工、未交片的正片（作品指派了团队），按作品 → 话列表顺序。
    /// 对象员工 = 目前贡献最多的本社员工（没有 = 0）。冷却键 ep:&lt;话&gt;:&lt;工序&gt;。追溯码 staffing。
    /// </summary>
    private List<PendingIncident> ProcessActiveCandidates(IncidentTriggerDef t)
    {
        var result = new List<PendingIncident>();
        foreach (AnimeWork work in _state.Works)
        {
            if (_state.GetTeam(work.TeamId) is null)
            {
                continue;
            }

            foreach (Episode episode in work.Episodes)
            {
                ProcessState? process = episode.EpisodeNo > 0 && episode.DeliveryStatus == DeliveryStatus.InProduction
                    ? FindProcess(episode, t.ProcessId)
                    : null;
                if (process is null || process.IsCompleted || process.WorkloadDone <= 0)
                {
                    continue;
                }

                result.Add(ProcessCandidate(work, episode, process, $"《{work.Title}》第 {episode.EpisodeNo} 话 {ProcessName(process.ProcessId)} 进行中（{process.Completion / 10}%）"));
            }
        }

        return result;
    }

    /// <summary>processCompleted（v0.28）：本周刚完工的 processId（本周 ProcessCompletedEvent，按事件顺序）。</summary>
    private List<PendingIncident> ProcessCompletedCandidates(IncidentTriggerDef t)
    {
        var result = new List<PendingIncident>();
        foreach (Common.GameEvent gameEvent in _state.PendingEvents)
        {
            if (gameEvent is not ProcessCompletedEvent completed
                || completed.WeekIndex != _state.WeekIndex
                || completed.ProcessId != t.ProcessId
                || !TryFindEpisode(completed.EpisodeId, out AnimeWork work, out Episode episode)
                || episode.EpisodeNo <= 0)
            {
                continue;
            }

            ProcessState? process = FindProcess(episode, t.ProcessId);
            if (process is not null && process.IsCompleted)
            {
                result.Add(ProcessCandidate(work, episode, process, $"《{work.Title}》第 {episode.EpisodeNo} 话 {ProcessName(process.ProcessId)} 完工，质量 {process.Quality}"));
            }
        }

        return result;
    }

    private PendingIncident ProcessCandidate(AnimeWork work, Episode episode, ProcessState process, string reason)
    {
        Contribution? top = null;
        foreach (Contribution c in process.Contributions)
        {
            if (!c.IsOutsourced && (top is null || c.Points > top.Points))
            {
                top = c;
            }
        }

        Employee? employee = top is null ? null : FindEmployee(_state, top.EmployeeId);
        return new PendingIncident
        {
            EmployeeId = employee?.Id ?? 0,
            TeamId = work.TeamId,
            WorkId = work.Id,
            EpisodeId = episode.EpisodeId,
            ProcessId = process.ProcessId,
            TargetKey = $"ep:{episode.EpisodeId}:{process.ProcessId}",
            Value = process.Completion,
            Cause = "staffing",
            Reason = reason + $"（团队 {_state.GetTeam(work.TeamId)?.Name ?? work.TeamId.ToString(System.Globalization.CultureInfo.InvariantCulture)} 人员配置）",
        };
    }

    /// <summary>episodeAired（v0.28）：本周播出的正片（本周 EpisodeAiredEvent，按事件顺序）。冷却键 ep:&lt;话&gt;。值 = 本话观众（万人）。</summary>
    private List<PendingIncident> EpisodeAiredCandidates()
    {
        var result = new List<PendingIncident>();
        foreach (Common.GameEvent gameEvent in _state.PendingEvents)
        {
            if (gameEvent is not EpisodeAiredEvent aired
                || aired.WeekIndex != _state.WeekIndex
                || !TryFindEpisode(aired.EpisodeId, out AnimeWork work, out Episode episode)
                || episode.EpisodeNo <= 0)
            {
                continue;
            }

            result.Add(new PendingIncident
            {
                TeamId = work.TeamId,
                WorkId = work.Id,
                EpisodeId = episode.EpisodeId,
                TargetKey = $"ep:{episode.EpisodeId}",
                Value = (int)Math.Min(int.MaxValue, episode.Viewers / 10000),
                Cause = work.Promotion is null ? "staffing" : "promotion",
                Reason = $"《{work.Title}》第 {episode.EpisodeNo} 话播出：{episode.Viewers / 10000} 万人看，质量 {episode.OverallQuality}" +
                    (episode.ViewerChange != 0 ? $"，口碑 {episode.ViewerChange / 10:+0;-0}%" : string.Empty),
            });
        }

        return result;
    }

    /// <summary>employee（v0.28）：在队、未休假的员工（社长除外），Id 升序；带上 Ta 团队正在做的第一部作品（情境条件用）。追溯码 staffing。</summary>
    private List<PendingIncident> EmployeeCandidates()
    {
        var result = new List<PendingIncident>();
        foreach (Employee e in ActiveEmployees())
        {
            if (e.JobId == "president")
            {
                continue;
            }

            AnimeWork? work = _state.Works.Find(w => w.TeamId == e.TeamId && !w.Evaluated);
            result.Add(new PendingIncident
            {
                EmployeeId = e.Id,
                TeamId = e.TeamId,
                WorkId = work?.Id ?? 0,
                TargetKey = $"e:{e.Id}",
                Value = TopSkillOf(e),
                Cause = "staffing",
                Reason = $"{e.Name}（{_state.Data.GetJob(e.JobId)?.Name ?? e.JobId}，技能 {TopSkillOf(e)}）" +
                    (work is null ? string.Empty : $"在做《{work.Title}》"),
            });
        }

        return result;
    }

    /// <summary>calendar（v0.28）：工作室本身，每周一个候选（冷却键 studio）。追溯码 calendar。</summary>
    private List<PendingIncident> CalendarCandidates()
    {
        GameDate date = GameClock.GetDate(Math.Max(0, _state.WeekIndex), _state.StartYear);
        return new List<PendingIncident>
        {
            new()
            {
                TargetKey = "studio",
                Value = date.Month,
                Cause = "calendar",
                Reason = $"{date.Year} 年 {date.Month} 月",
            },
        };
    }

    private static int TopSkillOf(Employee e)
    {
        int top = 0;
        foreach (string dim in Dimensions.All)
        {
            top = Math.Max(top, e.Skills.Get(dim));
        }

        return top;
    }

    /// <summary>skillGrowth（v0.24.1）：主技能比上次定薪时高 raiseGap 以上的在队员工（不在培养室），Id 升序。</summary>
    private List<PendingIncident> SkillGrowthCandidates()
    {
        var result = new List<PendingIncident>();
        int gap = _state.Data.Balance.Talent.RaiseGap;
        if (!GrowthSystem.Enabled(_state) || gap <= 0)
        {
            return result;
        }

        foreach (Employee e in ActiveEmployees())
        {
            int skill = e.Skills.Get(TalentSystem.MainDimension(_state, e.JobId));
            if (e.SalarySkill <= 0 || skill - e.SalarySkill < gap || GrowthSystem.InTraining(_state, e))
            {
                continue;
            }

            result.Add(new PendingIncident
            {
                EmployeeId = e.Id,
                TeamId = e.TeamId,
                TargetKey = $"e:{e.Id}",
                Value = skill,
                Cause = "staffing",
                Reason = $"{e.Name} 技能从 {e.SalarySkill} 涨到 {skill}，觉得该涨工资了",
            });
        }

        return result;
    }

    /// <summary>
    /// fanDemand（v0.8）：播出中的作品，人气第一的演员在未播出的正片里没有戏份，
    /// 且有未锁卡、不带 protectTags 的正片可换（按播出槽位取第一个）。追溯码 composition：人气来自玩家排的话型卡。
    /// </summary>
    private List<PendingIncident> FanDemandCandidates(IncidentTriggerDef t)
    {
        var result = new List<PendingIncident>();
        foreach (AnimeWork work in _state.Works)
        {
            if (work.Cast.Count == 0 || _state.GetTeam(work.TeamId) is null || !CardSystem.HasAired(work) || work.Evaluated)
            {
                continue;
            }

            List<Character> ranked = PopularitySystem.RankCast(_state, work);
            if (ranked.Count == 0 || ranked[0].Popularity < t.Threshold)
            {
                continue;
            }

            Character top = ranked[0];
            var upcoming = new List<Episode>();
            bool featuredLater = false;
            foreach (Episode episode in work.Episodes)
            {
                if (episode.EpisodeNo <= 0 || episode.DeliveryStatus == DeliveryStatus.Aired)
                {
                    continue;
                }

                upcoming.Add(episode);
                if (episode.CharacterIds.Contains(top.Id))
                {
                    featuredLater = true;
                }
            }

            if (featuredLater)
            {
                continue;
            }

            upcoming.Sort((a, b) => a.AirSlot != b.AirSlot ? a.AirSlot.CompareTo(b.AirSlot) : a.EpisodeId.CompareTo(b.EpisodeId));
            Episode? pick = null;
            foreach (Episode episode in upcoming)
            {
                if (!CardSystem.IsLocked(_state, episode) && !IsProtected(episode, t.ProtectTags))
                {
                    pick = episode;
                    break;
                }
            }

            if (pick is null)
            {
                continue;
            }

            EpisodeTypeDef? pickType = _state.Data.GetEpisodeType(pick.EpisodeTypeId);
            result.Add(new PendingIncident
            {
                CharacterId = top.Id,
                TeamId = work.TeamId,
                WorkId = work.Id,
                EpisodeId = pick.EpisodeId,
                TargetKey = $"fan:{work.Id}:{top.Id}",
                Value = top.Popularity,
                Cause = "composition",
                Reason = $"{top.Name} 人气 {top.Popularity}，《{work.Title}》演员第 1，但之后的话没有 {top.Name} 的戏份；" +
                    $"第 {pick.EpisodeNo} 话（{pickType?.Name ?? pick.EpisodeTypeId}）分镜未开工，还可以换卡（系列构成）",
            });
        }

        return result;
    }

    /// <summary>
    /// workAcclaim（v0.9）：本周刚完结（本周 WorkEvaluatedEvent）且评价 ≥ threshold 的作品，
    /// 对象 = 本作所有工序贡献点数合计最多的在队员工（社长除外，同分取 Id 小）。追溯码 staffing。
    /// </summary>
    private List<PendingIncident> WorkAcclaimCandidates(IncidentTriggerDef t)
    {
        var result = new List<PendingIncident>();
        foreach (Common.GameEvent gameEvent in _state.PendingEvents)
        {
            if (gameEvent is not WorkEvaluatedEvent evaluated
                || evaluated.WeekIndex != _state.WeekIndex
                || evaluated.Evaluation < t.Threshold)
            {
                continue;
            }

            AnimeWork? work = _state.Works.Find(w => w.Id == evaluated.WorkId);
            if (work is null)
            {
                continue;
            }

            // 贡献合计：按员工 Id 升序累加，取最大（同分 Id 小者优先）。
            Employee? top = null;
            long topPoints = 0;
            foreach (Employee e in ActiveEmployees())
            {
                if (e.JobId == "president")
                {
                    continue;
                }

                long points = 0;
                foreach (Episode episode in work.Episodes)
                {
                    foreach (ProcessState process in episode.Processes)
                    {
                        foreach (Contribution c in process.Contributions)
                        {
                            if (!c.IsOutsourced && c.EmployeeId == e.Id)
                            {
                                points += c.Points;
                            }
                        }
                    }
                }

                if (points > topPoints)
                {
                    top = e;
                    topPoints = points;
                }
            }

            if (top is null)
            {
                continue;
            }

            result.Add(new PendingIncident
            {
                EmployeeId = top.Id,
                TeamId = top.TeamId,
                WorkId = work.Id,
                TargetKey = $"acclaim:{work.Id}",
                Value = work.Evaluation,
                Cause = "staffing",
                Reason = $"《{work.Title}》评价 {work.Evaluation}，{top.Name} 是本作贡献最多的人（{topPoints} 点），要求把周薪从 {top.WeeklySalary} 万日元往上调",
            });
        }

        return result;
    }

    /// <summary>
    /// 播出类（v0.10）：只看本周 EpisodeAiredEvent 的正片（按事件顺序）。
    ///   airedBreakdown：该话作画崩坏。对象 = 该话，冷却键 ep:&lt;id&gt;。
    ///   airedStreak：本作最近 weeks 话已播出正片（按 AirSlot）总质量都 ≥ threshold。对象 = 作品，冷却键 streak:&lt;作品&gt;。
    /// </summary>
    private List<PendingIncident> AiredCandidates(IncidentTriggerDef t, bool streak)
    {
        var result = new List<PendingIncident>();
        var seenWorks = new List<int>();
        foreach (Common.GameEvent gameEvent in _state.PendingEvents)
        {
            if (gameEvent is not EpisodeAiredEvent aired
                || aired.WeekIndex != _state.WeekIndex
                || !TryFindEpisode(aired.EpisodeId, out AnimeWork work, out Episode episode)
                || episode.EpisodeNo <= 0)
            {
                continue;
            }

            if (!streak)
            {
                if (!episode.Breakdown)
                {
                    continue;
                }

                bool rushed = episode.ForcedDelivery || episode.Unfinished;
                result.Add(new PendingIncident
                {
                    TeamId = work.TeamId,
                    WorkId = work.Id,
                    EpisodeId = episode.EpisodeId,
                    TargetKey = $"ep:{episode.EpisodeId}",
                    Value = episode.OverallQuality,
                    Cause = rushed ? "schedule" : "staffing",
                    Reason = $"《{work.Title}》第 {episode.EpisodeNo} 话播出后作画崩坏上了热搜（总质量 {episode.OverallQuality}，" +
                        (rushed ? "赶工交片：定档太紧" : "团队人员配置") + "）",
                });
                continue;
            }

            if (seenWorks.Contains(work.Id))
            {
                continue;
            }

            seenWorks.Add(work.Id);
            var airedRegular = new List<Episode>();
            foreach (Episode ep in work.Episodes)
            {
                if (ep.EpisodeNo > 0 && ep.DeliveryStatus == DeliveryStatus.Aired && ep.Quality.Count > 0)
                {
                    airedRegular.Add(ep);
                }
            }

            int need = Math.Max(1, t.Weeks);
            if (airedRegular.Count < need)
            {
                continue;
            }

            airedRegular.Sort((a, b) => a.AirSlot.CompareTo(b.AirSlot));
            bool allHigh = true;
            int lowest = 100;
            for (int i = airedRegular.Count - need; i < airedRegular.Count; i++)
            {
                lowest = Math.Min(lowest, airedRegular[i].OverallQuality);
                allHigh &= airedRegular[i].OverallQuality >= t.Threshold;
            }

            if (!allHigh)
            {
                continue;
            }

            result.Add(new PendingIncident
            {
                TeamId = work.TeamId,
                WorkId = work.Id,
                EpisodeId = episode.EpisodeId,
                TargetKey = $"streak:{work.Id}",
                Value = lowest,
                Cause = "staffing",
                Reason = $"《{work.Title}》连续 {need} 话质量都在 {t.Threshold} 以上（最低 {lowest}），平台想加推广，也想要特典",
            });
        }

        return result;
    }

    private bool IsProtected(Episode episode, List<string> protectTags)
    {
        EpisodeTypeDef? type = _state.Data.GetEpisodeType(episode.EpisodeTypeId);
        if (type is null)
        {
            return true;
        }

        foreach (string tag in type.Tags)
        {
            if (protectTags.Contains(tag))
            {
                return true;
            }
        }

        return false;
    }

    private List<PendingIncident> FatigueStreakCandidates(IncidentTriggerDef t)
    {
        var result = new List<PendingIncident>();
        foreach (Employee e in ActiveEmployees())
        {
            if (e.HighFatigueWeeks < Math.Max(1, t.Weeks))
            {
                continue;
            }

            (string cause, string causeText) = FatigueCause(e);
            result.Add(new PendingIncident
            {
                EmployeeId = e.Id,
                TeamId = e.TeamId,
                TargetKey = $"e:{e.Id}",
                Value = e.Fatigue,
                Cause = cause,
                Reason = $"{e.Name} 疲劳 {e.Fatigue}/{_state.Data.Balance.MaxFatigue} 已连续 {e.HighFatigueWeeks} 周（{causeText}）",
            });
        }

        return result;
    }

    private List<PendingIncident> DeadlineRiskCandidates(IncidentTriggerDef t)
    {
        var result = new List<PendingIncident>();
        int lead = _state.Data.Balance.DeliveryLeadWeeks;
        foreach (AnimeWork work in _state.Works)
        {
            if (_state.GetTeam(work.TeamId) is null)
            {
                continue;
            }

            foreach (Episode episode in work.Episodes)
            {
                if (episode.DeliveryStatus != DeliveryStatus.InProduction || episode.BroadcastWeekIndex <= 0 || episode.Processes.Count == 0)
                {
                    continue;
                }

                int weeksLeft = episode.BroadcastWeekIndex - lead - _state.WeekIndex;
                if (weeksLeft < 1 || weeksLeft > t.Weeks)
                {
                    continue;
                }

                int completion = _schedule.WeightedCompletion(episode);
                if (completion >= t.Threshold)
                {
                    continue;
                }

                // v0.28：对象工序 = 最上游没完工的那道（卡住整话的就是它；process.assist / hold 作用在它上面）。
                ProcessState? stuck = episode.Processes.Find(p => !p.IsCompleted);
                result.Add(new PendingIncident
                {
                    TeamId = work.TeamId,
                    WorkId = work.Id,
                    EpisodeId = episode.EpisodeId,
                    ProcessId = stuck?.ProcessId ?? string.Empty,
                    TargetKey = $"ep:{episode.EpisodeId}",
                    Value = completion,
                    Cause = "schedule",
                    Reason = $"《{work.Title}》第 {episode.EpisodeNo} 话距交片 {weeksLeft} 周，完成度 {completion / 10}%（定档：第 {episode.BroadcastWeekIndex} 周播出）",
                });
            }
        }

        return result;
    }

    /// <summary>soloProcess / lowProcessQuality：只看本周刚完工（本周 ProcessCompletedEvent）的工序，按事件顺序。</summary>
    private List<PendingIncident> CompletedProcessCandidates(IncidentTriggerDef t, bool solo)
    {
        var result = new List<PendingIncident>();
        int lead = _state.Data.Balance.DeliveryLeadWeeks;
        foreach (Common.GameEvent gameEvent in _state.PendingEvents)
        {
            if (gameEvent is not ProcessCompletedEvent completed
                || completed.WeekIndex != _state.WeekIndex
                || completed.ProcessId != t.ProcessId
                || !TryFindEpisode(completed.EpisodeId, out AnimeWork work, out Episode episode))
            {
                continue;
            }

            ProcessState? process = FindProcess(episode, t.ProcessId);
            if (process is null || !process.IsCompleted)
            {
                continue;
            }

            if (solo)
            {
                PendingIncident? candidate = SoloCandidate(t, work, episode, process);
                if (candidate is not null)
                {
                    result.Add(candidate);
                }

                continue;
            }

            int weeksLeft = episode.BroadcastWeekIndex > 0 ? episode.BroadcastWeekIndex - lead - _state.WeekIndex : int.MaxValue;
            if (episode.DeliveryStatus != DeliveryStatus.InProduction || process.Quality >= t.Threshold || weeksLeft < t.Weeks)
            {
                continue;
            }

            result.Add(new PendingIncident
            {
                TeamId = work.TeamId,
                WorkId = work.Id,
                EpisodeId = episode.EpisodeId,
                ProcessId = process.ProcessId,
                TargetKey = $"ep:{episode.EpisodeId}:{process.ProcessId}",
                Value = process.Quality,
                Cause = "staffing",
                Reason = $"《{work.Title}》第 {episode.EpisodeNo} 话 {ProcessName(process.ProcessId)} 质量 {process.Quality}（团队 {work.TeamId} 人员配置）",
            });
        }

        return result;
    }

    private PendingIncident? SoloCandidate(IncidentTriggerDef t, AnimeWork work, Episode episode, ProcessState process)
    {
        // 占比按全部点数算（含外包），「独自完成」的只能是本社员工。
        long total = 0;
        Contribution? top = null;
        foreach (Contribution c in process.Contributions)
        {
            total += c.Points;
            if (!c.IsOutsourced && (top is null || c.Points > top.Points))
            {
                top = c;
            }
        }

        if (top is null || total <= 0)
        {
            return null;
        }

        int share = (int)(top.Points * 1000L / total);
        Employee? employee = FindEmployee(_state, top.EmployeeId);
        if (share < t.Threshold || employee is null)
        {
            return null;
        }

        return new PendingIncident
        {
            EmployeeId = employee.Id,
            TeamId = employee.TeamId,
            WorkId = work.Id,
            EpisodeId = episode.EpisodeId,
            ProcessId = process.ProcessId,
            TargetKey = $"ep:{episode.EpisodeId}:{process.ProcessId}",
            Value = share,
            Cause = "staffing",
            Reason = $"{employee.Name} 独自完成《{work.Title}》第 {episode.EpisodeNo} 话 {ProcessName(process.ProcessId)} 的 {share / 10}%（团队 {work.TeamId} 人员配置）",
        };
    }

    private List<PendingIncident> LowLoyaltyCandidates(IncidentTriggerDef t)
    {
        var result = new List<PendingIncident>();
        foreach (Employee e in ActiveEmployees())
        {
            if (e.JobId == "president" || e.Loyalty >= t.Threshold)
            {
                continue;
            }

            (string cause, string causeText) = StatCause(e, "loyalty");
            result.Add(new PendingIncident
            {
                EmployeeId = e.Id,
                TeamId = e.TeamId,
                TargetKey = $"e:{e.Id}",
                Value = e.Loyalty,
                Cause = cause,
                Reason = $"{e.Name} 忠诚 {e.Loyalty}（{causeText}）",
            });
        }

        return result;
    }

    private List<PendingIncident> LowMoralePairCandidates(IncidentTriggerDef t)
    {
        var result = new List<PendingIncident>();
        foreach (Team team in _state.Teams)
        {
            var low = new List<Employee>();
            foreach (Employee e in ActiveEmployees())
            {
                if (e.TeamId == team.Id && e.Morale < t.Threshold)
                {
                    low.Add(e);
                }
            }

            if (low.Count < 2)
            {
                continue;
            }

            Employee a = low[0];
            Employee b = low[1];
            (string cause, string causeText) = StatCause(a, "morale");
            if (cause == "initial")
            {
                (cause, causeText) = StatCause(b, "morale");
            }

            result.Add(new PendingIncident
            {
                EmployeeId = a.Id,
                OtherEmployeeId = b.Id,
                TeamId = team.Id,
                TargetKey = $"pair:{a.Id}:{b.Id}",
                Value = Math.Min(a.Morale, b.Morale),
                Cause = cause,
                Reason = $"{a.Name}（士气 {a.Morale}）与 {b.Name}（士气 {b.Morale}）同在团队 {team.Name}（{causeText}）",
            });
        }

        return result;
    }

    /// <summary>在队、未休假员工，按 Id 升序。</summary>
    private List<Employee> ActiveEmployees()
    {
        var result = new List<Employee>();
        foreach (Employee e in _state.Employees)
        {
            if (e.TeamId != Team.NoTeam && e.LeaveWeeks == 0)
            {
                result.Add(e);
            }
        }

        result.Sort((x, y) => x.Id.CompareTo(y.Id));
        return result;
    }

    /// <summary>疲劳追溯：员工级加班（或来自某次事件的加班选择）→ 工序级加班 → 已关闭的加班残留。</summary>
    private (string Cause, string Text) FatigueCause(Employee e)
    {
        if (e.IsOvertime)
        {
            PendingIncident? source = LastIncidentWith(e.Id, ".overtime:on");
            return source is not null
                ? ($"incident:{source.Id}", $"第 {source.ResolvedWeek} 周事件「{IncidentName(source)}」选择了加班")
                : ("overtime:employee", "玩家开启了员工加班");
        }

        JobDef? job = _state.Data.GetJob(e.JobId);
        foreach (string processId in _state.OvertimeProcessIds)
        {
            if (job is not null && job.Processes.Contains(processId))
            {
                return ($"overtime:process:{processId}", $"玩家开启了 {ProcessName(processId)} 工序加班");
            }
        }

        return ("overtime:history", "此前的加班尚未恢复");
    }

    /// <summary>士气 / 忠诚追溯：最近一次作用到该员工且带该属性效果的事件选择；没有则为开局状态。</summary>
    private (string Cause, string Text) StatCause(Employee e, string verb)
    {
        PendingIncident? source = LastIncidentWith(e.Id, "." + verb + ":");
        return source is not null
            ? ($"incident:{source.Id}", $"第 {source.ResolvedWeek} 周事件「{IncidentName(source)}」选择了「{ChoiceName(source)}」")
            : ("initial", "开局状态");
    }

    private PendingIncident? LastIncidentWith(int employeeId, string effectFragment)
    {
        for (int i = _state.IncidentLog.Count - 1; i >= 0; i--)
        {
            PendingIncident entry = _state.IncidentLog[i];
            if (!entry.AffectedEmployeeIds.Contains(employeeId))
            {
                continue;
            }

            IncidentChoiceDef? choice = FindChoice(entry);
            if (choice is null)
            {
                continue;
            }

            foreach (string effect in choice.Effects)
            {
                if (effect.Contains(effectFragment))
                {
                    return entry;
                }
            }
        }

        return null;
    }

    private IncidentChoiceDef? FindChoice(PendingIncident entry)
    {
        IncidentDef? def = _state.Data.GetIncident(entry.IncidentId);
        if (def is null)
        {
            return null;
        }

        foreach (IncidentChoiceDef c in def.Choices)
        {
            if (c.Id == entry.ChoiceId)
            {
                return c;
            }
        }

        return null;
    }

    private string IncidentName(PendingIncident entry) =>
        entry.Title.Length > 0 ? entry.Title : _state.Data.GetIncident(entry.IncidentId)?.Title ?? entry.IncidentId;

    private string ChoiceName(PendingIncident entry) => FindChoice(entry)?.Text ?? entry.ChoiceId;

    private string ProcessName(string processId) => _state.Data.GetProcess(processId)?.Name ?? processId;

    private bool TryFindEpisode(int episodeId, out AnimeWork work, out Episode episode)
    {
        foreach (AnimeWork w in _state.Works)
        {
            foreach (Episode ep in w.Episodes)
            {
                if (ep.EpisodeId == episodeId)
                {
                    work = w;
                    episode = ep;
                    return true;
                }
            }
        }

        work = null!;
        episode = null!;
        return false;
    }

    private static ProcessState? FindProcess(Episode episode, string processId)
    {
        foreach (ProcessState process in episode.Processes)
        {
            if (process.ProcessId == processId)
            {
                return process;
            }
        }

        return null;
    }

    private static Employee? FindEmployee(GameState state, int id)
    {
        foreach (Employee e in state.Employees)
        {
            if (e.Id == id)
            {
                return e;
            }
        }

        return null;
    }

    private static void ApplyEffect(GameState state, PendingIncident incident, IncidentEffects.Parsed effect, SortedSet<int> affected)
    {
        if (effect.Target == "process")
        {
            ApplyProcessEffect(state, incident, effect);
            return;
        }

        if (effect.Target == "episode")
        {
            // episode.swap：换成指定卡，主角色 = 事件角色。处理那一刻已开工 / 已换过则不生效。
            if (CardSystem.TryFind(state, incident.EpisodeId, out AnimeWork work, out Episode episode))
            {
                CardSystem.TrySwap(state, work, episode, effect.Text, new[] { incident.CharacterId });
            }

            return;
        }

        if (effect.Target == "studio")
        {
            ApplyStudioEffect(state, incident, effect);
            return;
        }

        if (effect.Target == "work")
        {
            AnimeWork? target = state.Works.Find(w => w.Id == incident.WorkId);
            if (target is null)
            {
                return;
            }

            if (effect.Verb == "hype")
            {
                // 开播前：进期待因子「制作期间的事」；开播后：直接改当前观众（下一话从这里起算）。
                if (target.Hype <= 0)
                {
                    target.IncidentHype += effect.Value;
                }
                else
                {
                    target.Viewers = Math.Max(1, target.Viewers + target.Viewers * effect.Value / 1000);
                }
            }
            else if (effect.Verb == "delay")
            {
                // 未播出的话整体后延（体育转播挤掉、特番……），不是跳票，不扣宣传。
                foreach (Episode ep in target.Episodes)
                {
                    if (ep.DeliveryStatus != DeliveryStatus.Aired && ep.BroadcastWeekIndex > 0)
                    {
                        ep.BroadcastWeekIndex += effect.Value;
                    }
                }
            }
            else if (effect.Verb == "funds")
            {
                // 收入记入作品收入，支出记入作品成本（每部作品的账都能看到事件的代价）。
                state.Funds += effect.Value;
                if (effect.Value >= 0)
                {
                    target.Revenue += effect.Value;
                }
                else
                {
                    target.Cost -= effect.Value;
                }
            }
            else if (effect.Verb == "castAttention")
            {
                foreach (CastMember member in target.Cast)
                {
                    Character? c = state.GetCharacter(member.CharacterId);
                    if (c is not null)
                    {
                        c.Attention = Math.Max(0, c.Attention + (int)((long)c.Attention * effect.Value / 1000));
                    }
                }
            }

            return;
        }

        if (effect.Target == "character")
        {
            Character? character = state.GetCharacter(incident.CharacterId);
            if (character is not null)
            {
                if (effect.Verb == "attention")
                {
                    character.Attention = Math.Max(0, character.Attention + effect.Value);
                }
                else if (effect.Verb == "affection")
                {
                    character.Affection = Math.Max(0, character.Affection + effect.Value);
                }
            }

            return;
        }

        var targets = new List<Employee>();
        switch (effect.Target)
        {
            case "employee":
                AddIfFound(state, incident.EmployeeId, targets);
                break;
            case "president":
                foreach (Employee e in state.Employees)
                {
                    if (e.JobId == "president")
                    {
                        targets.Add(e);
                    }
                }

                break;
            case "all":
                targets.AddRange(state.Employees);
                targets.Sort((x, y) => x.Id.CompareTo(y.Id));
                break;
            case "other":
                AddIfFound(state, incident.OtherEmployeeId, targets);
                break;
            case "pair":
                AddIfFound(state, incident.EmployeeId, targets);
                AddIfFound(state, incident.OtherEmployeeId, targets);
                break;
            case "team":
                if (incident.TeamId != Team.NoTeam)
                {
                    foreach (Employee e in state.Employees)
                    {
                        if (e.TeamId == incident.TeamId)
                        {
                            targets.Add(e);
                        }
                    }

                    targets.Sort((x, y) => x.Id.CompareTo(y.Id));
                }

                break;
        }

        int maxFatigue = state.Data.Balance.MaxFatigue;
        foreach (Employee e in targets)
        {
            affected.Add(e.Id);
            switch (effect.Verb)
            {
                case "leave":
                    e.LeaveWeeks = Math.Max(e.LeaveWeeks, effect.Value);
                    break;
                case "overtime":
                    e.IsOvertime = effect.Value == 1;
                    break;
                case "morale":
                    e.Morale = MoraleSystem.Clamp(state, e.Morale + effect.Value);
                    break;
                case "loyalty":
                    e.Loyalty = Clamp(e.Loyalty + effect.Value, 0, 1000);
                    break;
                case "fatigue":
                    e.Fatigue = Clamp(e.Fatigue + effect.Value, 0, maxFatigue);
                    break;
                case "salary":
                    if (e.WeeklySalary <= 0)
                    {
                        e.WeeklySalary = EconomySystem.MarketSalary(state, e);
                    }

                    int delta = (int)((long)e.WeeklySalary * effect.Value / 1000);
                    if (delta == 0 && effect.Value != 0)
                    {
                        delta = effect.Value > 0 ? 1 : -1;
                    }

                    e.WeeklySalary = Math.Max(1, e.WeeklySalary + delta);
                    e.SalarySkill = e.Skills.Get(TalentSystem.MainDimension(state, e.JobId)); // v0.24.1：这次谈过了
                    break;
                case "pay":
                    // v0.28：一次性奖金 / 红包 = N 周周薪（不改周薪），从资金里扣。
                    state.Funds -= (long)Math.Max(1, e.WeeklySalary) * effect.Value;
                    break;
            }
        }
    }

    /// <summary>
    /// retake：已完成量回退 N‰ 并清空质量，重做完工时重新结算（消耗 PipelineRng）；下游未完工的工序会回到等待。
    /// bonus：已完工且未返修则直接 +N（上限 100）；返修中暂存到 PendingQualityBonus，完工时叠加。已交片的话不受影响。
    /// </summary>
    private static void ApplyProcessEffect(GameState state, PendingIncident incident, IncidentEffects.Parsed effect)
    {
        AnimeWork? work = null;
        Episode? episode = null;
        foreach (AnimeWork w in state.Works)
        {
            foreach (Episode ep in w.Episodes)
            {
                if (ep.EpisodeId == incident.EpisodeId)
                {
                    work = w;
                    episode = ep;
                }
            }
        }

        if (work is null || episode is null || episode.DeliveryStatus != DeliveryStatus.InProduction)
        {
            return;
        }

        ProcessState? process = FindProcess(episode, incident.ProcessId);
        if (process is null)
        {
            return;
        }

        if (effect.Verb == "retake")
        {
            int back = (int)((long)process.WorkloadTotal * effect.Value / 1000);
            process.WorkloadDone = Math.Max(0, process.WorkloadDone - back);
            if (!process.IsCompleted)
            {
                QualitySystem.ResetProcess(process);
                process.Phase = ProcessPhase.InProgress;
                episode.CompletedNotified = false;
            }
        }
        else if (effect.Verb == "bonus")
        {
            if (process.IsCompleted)
            {
                QualitySystem.AddBonus(state, work, process, effect.Value);
            }
            else
            {
                process.PendingQualityBonus += effect.Value;
            }
        }
        else if (effect.Verb == "hold")
        {
            // v0.28：暂停 N 周（外包没回来、声优档期……），流水线跳过，每周减 1。已完工的不受影响。
            if (!process.IsCompleted)
            {
                process.HoldWeeks += effect.Value;
            }
        }
        else if (effect.Verb == "assist")
        {
            // v0.28：外包公司接手剩余量的 N‰（马上算进完成量，按它的单价收费）。至少留 1 点给流水线收尾，
            // 让完工 / 质量结算照常在流水线里发生（质量按点数加权，外包那部分按外包公司的质量算）。
            OutsourcerDef? outsourcer = state.Data.GetOutsourcer(state.Data.Balance.Incidents.AssistOutsourcer);
            int remaining = process.WorkloadTotal - process.WorkloadDone;
            int points = (int)Math.Min(remaining - 1L, (long)remaining * effect.Value / 1000);
            if (outsourcer is null || process.IsCompleted || points <= 0)
            {
                return;
            }

            process.WorkloadDone += points;
            PipelineSystem.AddOutsourcedContribution(process, outsourcer.Id, points);
            if (process.Phase == ProcessPhase.NotStarted)
            {
                process.Phase = ProcessPhase.InProgress;
            }

            EconomySystem.ChargeOutsourcing(state, work, EraSystem.Cost(state, (long)points * outsourcer.PricePer100Points / 100));
        }
    }

    /// <summary>工作室目标（v0.28）：资金、星级进度、外单信誉、按人头花钱（忘年会、红包）。</summary>
    private static void ApplyStudioEffect(GameState state, PendingIncident incident, IncidentEffects.Parsed effect)
    {
        switch (effect.Verb)
        {
            case "funds":
                state.Funds += effect.Value;
                break;
            case "star":
                StudioRatingSystem.Gain(state, effect.Value, $"事件「{(incident.Title.Length > 0 ? incident.Title : incident.IncidentId)}」");
                break;
            case "standing":
                state.ContractStanding = Math.Max(0, state.ContractStanding + effect.Value);
                break;
            case "payAll":
                state.Funds -= (long)effect.Value * state.Employees.Count;
                break;
        }
    }

    private static void AddIfFound(GameState state, int id, List<Employee> targets)
    {
        Employee? e = id == 0 ? null : FindEmployee(state, id);
        if (e is not null)
        {
            targets.Add(e);
        }
    }

    private static int Clamp(int value, int min, int max) => value < min ? min : value > max ? max : value;
}
