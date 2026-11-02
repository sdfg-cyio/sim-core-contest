using System;
using System.Collections.Generic;
using AnimeStudio.Core.Data;
using AnimeStudio.Core.Model;

namespace AnimeStudio.Core.Sim;

/// <summary>
/// 本周报告的生成（v0.27，见 WeekReport）。Simulation.AdvanceWeek 在流水线之前 Begin（记下周初的贡献、完成度、角色名次、资金），
/// 在末尾 Finish（和周末状态做差）。只读状态、不抽随机数、不改任何东西——模拟结果与没有报告时逐字节相同。
/// </summary>
internal sealed class WeekReportBuilder
{
    private readonly GameState _state;
    private readonly ScheduleSystem _schedule;
    private readonly long _fundsBefore;
    private readonly int _eventsBefore;

    /// <summary>周初各（话, 工序, 员工）的累计点数。</summary>
    private readonly Dictionary<(int Episode, string Process, int Employee), int> _pointsBefore = new();

    /// <summary>v0.31：周初各人的累计贡献分（周末对差 = 本周冒的分）。</summary>
    private readonly Dictionary<(int Episode, string Process, int Employee), int> _scoreBefore = new();

    /// <summary>周初在制作中的话的加权完成度‰。</summary>
    private readonly Dictionary<int, int> _completionBefore = new();

    /// <summary>本周有话要播的作品：周初的角色名次（角色 Id → 名次，1 起）。</summary>
    private readonly Dictionary<int, Dictionary<int, int>> _ranksBefore = new();

    /// <summary>周初（流水线之前）每个员工的产能因子。</summary>
    private readonly Dictionary<int, (int Fatigue, int Morale, bool Overtime, bool OnLeave)> _staffBefore = new();

    private WeekReportBuilder(GameState state, ScheduleSystem schedule)
    {
        _state = state;
        _schedule = schedule;
        _fundsBefore = state.Funds;
        _eventsBefore = state.PendingEvents.Count;
    }

    /// <summary>周序号 +1 之后、任何系统运行之前调用：记下资金、事件位置、贡献、完成度、角色名次。</summary>
    public static WeekReportBuilder Begin(GameState state, ScheduleSystem schedule)
    {
        var b = new WeekReportBuilder(state, schedule);
        foreach (AnimeWork work in state.Works)
        {
            bool airsThisWeek = false;
            foreach (Episode episode in work.Episodes)
            {
                airsThisWeek |= episode.BroadcastWeekIndex == state.WeekIndex && episode.DeliveryStatus != DeliveryStatus.Aired;
                if (episode.DeliveryStatus != DeliveryStatus.InProduction)
                {
                    continue;
                }

                b._completionBefore[episode.EpisodeId] = schedule.WeightedCompletion(episode);
                foreach (ProcessState process in episode.Processes)
                {
                    foreach (Contribution c in process.Contributions)
                    {
                        if (!c.IsOutsourced)
                        {
                            b._pointsBefore[(episode.EpisodeId, process.ProcessId, c.EmployeeId)] = c.Points;
                            b._scoreBefore[(episode.EpisodeId, process.ProcessId, c.EmployeeId)] = c.Score;
                        }
                    }
                }
            }

            if (airsThisWeek)
            {
                b._ranksBefore[work.Id] = Ranks(state, work);
            }
        }

        return b;
    }

    /// <summary>流水线之前调用（士气回归、内耗已结算）：记下产能因子，与流水线看到的一致。</summary>
    public void CaptureStaff()
    {
        BalanceDef balance = _state.Data.Balance;
        foreach (Employee e in _state.Employees)
        {
            _staffBefore[e.Id] = (Factor(balance.FatigueCurve, e.Fatigue), Factor(balance.MoraleCurve, e.Morale), false, e.LeaveWeeks > 0);
        }
    }

    public WeekReport Finish()
    {
        var report = new WeekReport { WeekIndex = _state.WeekIndex };
        BuildStaff(report);
        BuildRooms(report);
        BuildAirings(report);
        BuildFinance(report);
        return report;
    }

    // ---- 员工 ----

    private void BuildStaff(WeekReport report)
    {
        BalanceDef balance = _state.Data.Balance;
        HashSet<int> onContract = TalentSystem.ContractStaff(_state);
        var packageStaff = new HashSet<int>();
        foreach (DepartmentJob job in _state.DepartmentJobs)
        {
            if (!job.Completed)
            {
                packageStaff.UnionWith(job.StaffIds);
            }
        }

        var byEmployee = new Dictionary<int, List<ProcessPoints>>();
        foreach (AnimeWork work in _state.Works)
        {
            foreach (Episode episode in work.Episodes)
            {
                if (!_completionBefore.ContainsKey(episode.EpisodeId))
                {
                    continue; // 周初不在制作中的话这周没人做
                }

                foreach (ProcessState process in episode.Processes)
                {
                    foreach (Contribution c in process.Contributions)
                    {
                        if (c.IsOutsourced)
                        {
                            continue;
                        }

                        _pointsBefore.TryGetValue((episode.EpisodeId, process.ProcessId, c.EmployeeId), out int before);
                        int gained = c.Points - before;
                        if (gained <= 0)
                        {
                            continue;
                        }

                        _scoreBefore.TryGetValue((episode.EpisodeId, process.ProcessId, c.EmployeeId), out int scoreBefore);
                        if (!byEmployee.TryGetValue(c.EmployeeId, out List<ProcessPoints>? list))
                        {
                            byEmployee[c.EmployeeId] = list = new List<ProcessPoints>();
                        }

                        list.Add(new ProcessPoints
                        {
                            ProcessId = process.ProcessId, WorkId = work.Id, EpisodeId = episode.EpisodeId, Points = gained,
                            Score = Math.Max(0, c.Score - scoreBefore),
                        });
                    }
                }
            }
        }

        // v0.31 自动精修：没有点数、只有分（冒「修」字）。
        var polishByEmployee = new Dictionary<int, List<PolishPoints>>();
        foreach ((int employeeId, int workId, int episodeId, string processId, int repaired, int score) in _state.WeekPolish)
        {
            if (!polishByEmployee.TryGetValue(employeeId, out List<PolishPoints>? list))
            {
                polishByEmployee[employeeId] = list = new List<PolishPoints>();
            }

            list.Add(new PolishPoints { ProcessId = processId, WorkId = workId, EpisodeId = episodeId, Repaired = repaired, Score = score });
        }

        var employees = new List<Employee>(_state.Employees);
        employees.Sort((a, b) => a.Id.CompareTo(b.Id));
        foreach (Employee e in employees)
        {
            (int fatigue, int morale, _, bool onLeave) = _staffBefore.TryGetValue(e.Id, out var s)
                ? s
                : (Factor(balance.FatigueCurve, e.Fatigue), Factor(balance.MoraleCurve, e.Morale), false, e.LeaveWeeks > 0);
            byEmployee.TryGetValue(e.Id, out List<ProcessPoints>? points);
            points ??= new List<ProcessPoints>();

            bool anyOvertime = e.IsOvertime;
            foreach (ProcessPoints p in points)
            {
                bool overtime = e.IsOvertime || _state.OvertimeProcessIds.Contains(p.ProcessId);
                anyOvertime |= overtime;
                if (overtime && balance.OvertimeMultiplier > 1000)
                {
                    // 产能 = 不加班的产能 × 加班倍率：加班多出来的部分占 (倍率 − 1000) / 倍率。
                    p.OvertimePoints = (int)((long)p.Points * (balance.OvertimeMultiplier - 1000) / balance.OvertimeMultiplier);
                }
            }

            int capacity = (int)((long)fatigue * morale / 1000);
            if (anyOvertime && points.Count > 0)
            {
                capacity = capacity * Math.Max(1000, balance.OvertimeMultiplier) / 1000;
            }

            CapacityCause causes = CapacityCause.None;
            causes |= fatigue < 1000 ? CapacityCause.Fatigue : CapacityCause.None;
            causes |= morale < 1000 ? CapacityCause.Morale : CapacityCause.None;
            causes |= anyOvertime ? CapacityCause.Overtime : CapacityCause.None;

            Presence presence = onLeave ? Presence.Leave
                : onContract.Contains(e.Id) ? Presence.External
                : GrowthSystem.IsTrainee(_state, e) ? Presence.Training
                : points.Count > 0 || packageStaff.Contains(e.Id) ? Presence.Working
                : polishByEmployee.ContainsKey(e.Id) ? Presence.Polishing
                : Presence.Idle;

            polishByEmployee.TryGetValue(e.Id, out List<PolishPoints>? polish);
            report.Staff.Add(new StaffWeek
            {
                EmployeeId = e.Id, Presence = presence, Points = points, Polish = polish ?? new List<PolishPoints>(), CapacityPermille = capacity,
                FatiguePermille = fatigue, MoralePermille = morale, Causes = causes, Overtime = anyOvertime,
            });
        }
    }

    private static int Factor(List<CurvePoint> curve, int x) => curve.Count >= 2 ? Capacity.Interpolate(curve, x) : 1000;

    // ---- 团队 / 部门 ----

    private void BuildRooms(WeekReport report)
    {
        BalanceDef balance = _state.Data.Balance;
        var teams = new List<Team>(_state.Teams);
        teams.Sort((a, b) => a.Id.CompareTo(b.Id));
        foreach (Team team in teams)
        {
            var room = new RoomWeek { TeamId = team.Id, IsDepartment = team.IsDepartment };
            int? nearest = null;
            Episode? nearestEpisode = null;
            foreach (AnimeWork work in _state.Works)
            {
                if (work.TeamId != team.Id || !work.Episodes.Exists(e => e.DeliveryStatus != DeliveryStatus.Aired))
                {
                    continue;
                }

                room.WorkIds.Add(work.Id);
                foreach (Episode episode in work.Episodes)
                {
                    if (episode.DeliveryStatus != DeliveryStatus.InProduction || episode.BroadcastWeekIndex <= 0)
                    {
                        continue;
                    }

                    int weeks = Math.Max(0, episode.BroadcastWeekIndex - balance.DeliveryLeadWeeks - _state.WeekIndex);
                    if (nearest is null || weeks < nearest)
                    {
                        nearest = weeks;
                        nearestEpisode = episode;
                    }
                }
            }

            room.NextDeliveryWeeks = nearest;
            if (nearestEpisode is not null)
            {
                // 按本周涨的完成度线性外推到交片周，达不到强行交片线 = 有风险。
                int now = _schedule.WeightedCompletion(nearestEpisode);
                int gain = _completionBefore.TryGetValue(nearestEpisode.EpisodeId, out int before) ? Math.Max(0, now - before) : 0;
                room.AtRisk = now + gain * nearest!.Value < balance.ForcedDeliveryThreshold;
            }

            DepartmentJob? job = _state.DepartmentJobs.Find(j => j.TeamId == team.Id && !j.Completed);
            ContractJob? contract = _state.Contracts.Find(c => c.TeamId == team.Id);
            room.Activity = job is not null ? (job.IsExternal ? $"external:{job.PackageId}" : $"package:{job.WorkId}")
                : contract is not null ? $"contract:{contract.Id}"
                : null;
            report.Rooms.Add(room);
        }
    }

    // ---- 播出 ----

    private void BuildAirings(WeekReport report)
    {
        AiringDef airing = _state.Data.Balance.Airing;
        for (int i = _eventsBefore; i < _state.PendingEvents.Count; i++)
        {
            if (_state.PendingEvents[i] is not EpisodeAiredEvent aired
                || !CardSystem.TryFind(_state, aired.EpisodeId, out AnimeWork work, out Episode episode))
            {
                continue;
            }

            var r = new AiringReport
            {
                EpisodeId = episode.EpisodeId, WorkId = work.Id, EpisodeNo = episode.EpisodeNo, EpisodeTypeId = episode.EpisodeTypeId,
                Evaluation = episode.OverallQuality, Viewers = episode.Viewers,
            };

            Episode? previous = null;
            int lastRegularSlot = 0;
            foreach (Episode e in work.Episodes)
            {
                if (e.EpisodeNo > 0)
                {
                    lastRegularSlot = Math.Max(lastRegularSlot, e.AirSlot);
                }

                if (e != episode && e.DeliveryStatus == DeliveryStatus.Aired && e.AirSlot < episode.AirSlot
                    && (previous is null || e.AirSlot > previous.AirSlot))
                {
                    previous = e;
                }
            }

            r.ViewersDelta = episode.Viewers - (previous?.Viewers ?? 0);
            AiringFlags flags = AiringFlags.None;
            flags |= episode.EpisodeNo == 1 ? AiringFlags.First : AiringFlags.None;
            flags |= episode.EpisodeNo > 0 && episode.AirSlot == lastRegularSlot ? AiringFlags.Final : AiringFlags.None;
            flags |= episode.GodAnimation ? AiringFlags.GodAnimation : AiringFlags.None;
            flags |= episode.GodSong ? AiringFlags.GodSong : AiringFlags.None;
            flags |= episode.Breakdown ? AiringFlags.Breakdown : AiringFlags.None;
            flags |= airing.ViralPermille > 0 && episode.ViewerChange >= airing.ViralPermille ? AiringFlags.Viral : AiringFlags.None;
            flags |= airing.FlamePermille > 0 && episode.ViewerChange <= -airing.FlamePermille ? AiringFlags.Flame : AiringFlags.None;
            r.Flags = flags;

            Dictionary<int, int> after = Ranks(_state, work);
            _ranksBefore.TryGetValue(work.Id, out Dictionary<int, int>? before);
            int bestGain = int.MinValue;
            foreach (KeyValuePair<int, int> kv in after)
            {
                int from = before is not null && before.TryGetValue(kv.Key, out int f) ? f : kv.Value;
                int gain = from - kv.Value;
                if (gain > bestGain || (gain == bestGain && kv.Value < r.TopCharacterRankTo))
                {
                    bestGain = gain;
                    r.TopCharacterId = kv.Key;
                    r.TopCharacterRankFrom = from;
                    r.TopCharacterRankTo = kv.Value;
                }
            }

            report.Airings.Add(r);
        }
    }

    private static Dictionary<int, int> Ranks(GameState state, AnimeWork work)
    {
        var ranks = new Dictionary<int, int>();
        List<Character> ranked = PopularitySystem.RankCast(state, work);
        for (int i = 0; i < ranked.Count; i++)
        {
            ranks[ranked[i].Id] = i + 1;
        }

        return ranks;
    }

    // ---- 资金 ----

    private void BuildFinance(WeekReport report)
    {
        long known = 0;
        void Add(string kind, long amount, int? workId = null)
        {
            if (amount != 0)
            {
                report.Finance.Add(new FinanceLine { Kind = kind, Amount = amount, WorkId = workId });
                known += amount;
            }
        }

        for (int i = _eventsBefore; i < _state.PendingEvents.Count; i++)
        {
            switch (_state.PendingEvents[i])
            {
                case WeeklyFinanceEvent f:
                    Add(FinanceKinds.Salary, -f.Salaries);
                    Add(FinanceKinds.Rent, -f.Rent);
                    Add(FinanceKinds.Completion, f.CompletionRevenue);
                    Add(FinanceKinds.Outsource, -f.Outsourcing);
                    break;
                case EpisodeIncomeEvent income:
                    int? workId = CardSystem.TryFind(_state, income.EpisodeId, out AnimeWork w, out _) ? w.Id : null;
                    Add(FinanceKinds.License, income.LicenseFee, workId);
                    Add(FinanceKinds.Streaming, income.Streaming, workId);
                    Add(FinanceKinds.Commission, income.CommissionFee, workId);
                    Add(FinanceKinds.Outsource, -income.OutsourceCost, workId);
                    break;
                case ContractCompletedEvent contract:
                    Add(FinanceKinds.Contract, contract.Pay);
                    break;
                case ExternalContractCompletedEvent external:
                    Add(FinanceKinds.Package, external.Paid);
                    break;
                case MerchSalesEvent merch:
                    Add(FinanceKinds.Merch, merch.Revenue);
                    break;
                case CollabSignedEvent signed:
                    Add(FinanceKinds.Collab, signed.Fee);
                    break;
                case CollabShareEvent share:
                    Add(FinanceKinds.Collab, share.Revenue);
                    break;
            }
        }

        // 其余（条款奖惩、工程包费用、事件的资金效果……）合成一条，保证各条之和 = 本周资金变化。
        long other = _state.Funds - _fundsBefore - known;
        if (other != 0)
        {
            report.Finance.Add(new FinanceLine { Kind = FinanceKinds.Other, Amount = other });
        }
    }
}
