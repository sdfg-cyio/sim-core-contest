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

        foreach (IncidentDef def in _state.Data.Incidents)
        {
            foreach (PendingIncident candidate in Candidates(def))
            {
                TryTrigger(def, candidate);
            }
        }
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
            state.WeekIndex, incident.Id, incident.IncidentId, incident.ChoiceId, choice?.Name ?? string.Empty, autoResolved));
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

    private void TryTrigger(IncidentDef def, PendingIncident candidate)
    {
        foreach (IncidentCooldown cooldown in _state.IncidentCooldowns)
        {
            if (cooldown.IncidentId == def.Id && cooldown.TargetKey == candidate.TargetKey)
            {
                return;
            }
        }

        // v0.11 规则引擎：附加条件在抽随机数之前判定，不成立时不消耗 EventRng。
        if (def.Conditions.Count > 0 && !Rules.RuleEngine.Evaluate(ContextFor(candidate), def.Conditions))
        {
            return;
        }

        if (!_state.EventRng.ChancePermille(def.Chance))
        {
            return;
        }

        candidate.Id = NextId();
        candidate.WeekIndex = _state.WeekIndex;
        candidate.IncidentId = def.Id;
        _state.PendingIncidents.Add(candidate);
        _state.IncidentCooldowns.Add(new IncidentCooldown
        {
            IncidentId = def.Id,
            TargetKey = candidate.TargetKey,
            ReadyWeek = _state.WeekIndex + Math.Max(1, def.CooldownWeeks),
        });
        _state.PendingEvents.Add(new IncidentTriggeredEvent(_state.WeekIndex, candidate.Id, def.Id, def.Name, candidate.Reason));
    }

    /// <summary>候选对象 → 规则上下文（作品、话、员工、角色）。</summary>
    private Rules.RuleContext ContextFor(PendingIncident candidate)
    {
        AnimeWork? work = _state.Works.Find(w => w.Id == candidate.WorkId);
        Episode? episode = null;
        if (candidate.EpisodeId > 0 && TryFindEpisode(candidate.EpisodeId, out AnimeWork owner, out Episode found))
        {
            episode = found;
            work ??= owner;
        }

        return new Rules.RuleContext(_state)
        {
            Work = work,
            Episode = episode,
            Employee = FindEmployee(_state, candidate.EmployeeId),
            Character = _state.GetCharacter(candidate.CharacterId),
        };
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
            _ => new List<PendingIncident>(),
        };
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

                result.Add(new PendingIncident
                {
                    TeamId = work.TeamId,
                    WorkId = work.Id,
                    EpisodeId = episode.EpisodeId,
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

    private string IncidentName(PendingIncident entry) => _state.Data.GetIncident(entry.IncidentId)?.Name ?? entry.IncidentId;

    private string ChoiceName(PendingIncident entry) => FindChoice(entry)?.Name ?? entry.ChoiceId;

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

        if (effect.Target == "work")
        {
            AnimeWork? target = state.Works.Find(w => w.Id == incident.WorkId);
            if (target is null)
            {
                return;
            }

            if (effect.Verb == "funds")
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
