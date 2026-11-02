using System;
using System.Collections.Generic;
using System.Linq;
using AnimeStudio.Core.Common;
using AnimeStudio.Core.Data;
using AnimeStudio.Core.Model;
using AnimeStudio.Core.Sim;

namespace AnimeStudio.Tools;

/// <summary>
/// v0.28.1 收支测试（只读统计）：用 CareerSimulation.WeekObserver 每周看一眼事件和状态，按季（12 周 = 一季新番）分项记账。
/// 各项之和与资金变化的差额记成「其他」（主要是招聘中介费），所以每季 收入 − 支出 = 资金变化，一分不差。
/// </summary>
internal static class FinanceReport
{
    public const int QuarterWeeks = 12;

    public static readonly string[] IncomeKeys = { "授权费", "配信", "承包制作费", "承包预付", "条款奖惩", "完结收益", "外单", "周边", "事件收入" };

    public static readonly string[] ExpenseKeys =
    {
        "工资·制作班", "工资·部门", "工资·宣传部", "工资·培养室", "工资·待命", "房租", "房间维护",
        "外包·流水线", "外包·固定（录音等）", "声优片酬", "签约金", "宣传费", "工程包费", "周边开线", "版权费",
        "建房间", "建部门 / 培养室", "扩建", "遣散费", "事件支出", "其他（招聘费等）",
    };

    public sealed class Quarter
    {
        public Dictionary<string, long> Income { get; } = new();

        public Dictionary<string, long> Expense { get; } = new();

        public long EndFunds;

        public long MinFunds = long.MaxValue;

        public int Producing;

        public int Airing;

        public int Employees;

        public int Stars;

        public int Seats;

        public int Hires;

        /// <summary>季末中坚档（名气 200～599）声优人数；bot 只请这一档。</summary>
        public int MidVoices;

        /// <summary>v0.29：这一季（或之前）破产了。</summary>
        public bool Bankrupt;

        /// <summary>季末在做作品里签了声优的演员 / 全部演员。</summary>
        public int CastSigned;

        public int CastTotal;

        public long TotalIncome => Income.Values.Sum();

        public long TotalExpense => Expense.Values.Sum();

        public long Net => TotalIncome - TotalExpense;
    }

    public sealed class Result
    {
        public string StrategyId = string.Empty;

        public ulong Seed;

        public List<Quarter> Quarters = new();

        public int Works;

        public int Commissioned;

        public List<CareerWork> WorkRecords = new();
    }

    /// <summary>跑一局：推进到 years 年（48 周 / 年）就停；作品数给足，不会提前做完。</summary>
    public static Result Run(GameData data, CareerStrategy strategy, ulong seed, int years)
    {
        var tracker = new Tracker();
        CareerSimulation.WeekObserver = tracker.Observe;
        CareerSimulation.StopWeek = years * GameClock.WeeksPerYear;
        try
        {
            CareerRun run = CareerSimulation.Run(data, strategy, seed, 400);
            return new Result
            {
                StrategyId = strategy.Id, Seed = seed, Quarters = tracker.Quarters,
                Works = run.Works.Count, Commissioned = run.Works.Count(w => w.Commissioned), WorkRecords = run.Works,
            };
        }
        finally
        {
            CareerSimulation.WeekObserver = null;
            CareerSimulation.StopWeek = 0;
        }
    }

    /// <summary>升序取分位（‰）。</summary>
    public static long Pct(IEnumerable<long> values, int permille)
    {
        List<long> v = values.OrderBy(x => x).ToList();
        return v.Count == 0 ? 0 : v[Math.Min(v.Count - 1, (int)Math.Round((v.Count - 1) * permille / 1000.0))];
    }

    public static long Med(IEnumerable<long> values) => Pct(values, 500);

    /// <summary>把季合成年（第 y 年 = 第 4y～4y+3 季）。资金 / 人数 / 星级取年末，最低资金取全年最低。</summary>
    public static Quarter Year(List<Quarter> qs, int y)
    {
        var year = new Quarter();
        foreach (Quarter q in qs.Skip(y * 4).Take(4))
        {
            foreach ((string k, long v) in q.Income)
            {
                year.Income[k] = year.Income.GetValueOrDefault(k) + v;
            }

            foreach ((string k, long v) in q.Expense)
            {
                year.Expense[k] = year.Expense.GetValueOrDefault(k) + v;
            }

            year.EndFunds = q.EndFunds;
            year.MinFunds = Math.Min(year.MinFunds, q.MinFunds);
            year.Employees = q.Employees;
            year.Stars = q.Stars;
            year.Seats = q.Seats;
            year.Producing = q.Producing;
            year.Airing = q.Airing;
            year.Hires += q.Hires;
            year.MidVoices = q.MidVoices;
            year.CastSigned = q.CastSigned;
            year.CastTotal = q.CastTotal;
        }

        return year;
    }

    /// <summary>从第几年（1 起）开始，此后每年年末资金都比上一年高；没有 = 0。</summary>
    public static int RisingFrom(List<Quarter> qs, int years)
    {
        int from = 0;
        for (int y = years - 1; y >= 1; y--)
        {
            if (Year(qs, y).EndFunds > Year(qs, y - 1).EndFunds)
            {
                from = y + 1;
            }
            else
            {
                break;
            }
        }

        return from;
    }

    /// <summary>一局的记账员。第一次调用 = 开局基线（只记状态不记账）。</summary>
    public sealed class Tracker
    {
        public List<Quarter> Quarters { get; } = new();

        private bool _started;
        private long _funds;
        private readonly HashSet<GameEvent> _seen = new();
        private long _upgrades;
        private readonly Dictionary<int, int> _capacity = new();
        private int _works;

        public void Observe(GameState state)
        {
            if (!_started)
            {
                _started = true;
                _funds = state.Funds;
                Snapshot(state);
                foreach (GameEvent e in state.PendingEvents)
                {
                    _seen.Add(e);
                }

                return;
            }

            int qi = Math.Max(0, state.WeekIndex - 1) / QuarterWeeks;
            while (Quarters.Count <= qi)
            {
                Quarters.Add(new Quarter());
            }

            Quarter q = Quarters[qi];
            long known = 0;
            void In(string k, long v)
            {
                q.Income[k] = q.Income.GetValueOrDefault(k) + v;
                known += v;
            }

            void Out(string k, long v)
            {
                q.Expense[k] = q.Expense.GetValueOrDefault(k) + v;
                known -= v;
            }

            foreach (GameEvent e in state.PendingEvents)
            {
                if (!_seen.Add(e))
                {
                    continue;
                }

                switch (e)
                {
                    case WeeklyFinanceEvent f:
                        SplitSalaries(state, f.Salaries, Out);
                        long upkeep = DepartmentSystem.UpgradeUpkeep(state);
                        Out("房租", f.Rent - upkeep);
                        Out("升级维护", upkeep);
                        In("完结收益", f.CompletionRevenue);
                        Out("外包·流水线", f.Outsourcing); // 流水线结算时已扣资金，周报只汇总
                        break;
                    case EpisodeIncomeEvent ep:
                        In("授权费", ep.LicenseFee);
                        In("配信", ep.Streaming);
                        In("承包制作费", ep.CommissionFee);
                        AnimeWork? w = state.Works.Find(x => x.Title == ep.WorkTitle);
                        long voice = w is null ? 0 : Math.Min(ep.OutsourceCost, VoiceSystem.EpisodeFees(w));
                        Out("声优片酬", voice);
                        Out("外包·固定（录音等）", ep.OutsourceCost - voice);
                        break;
                    case SigningFeeEvent s:
                        Out("签约金", s.Fee);
                        break;
                    case CommissionEvent c when c.Stage == "signed":
                        In("承包预付", c.Amount);
                        break;
                    case CommissionEvent c when c.Stage == "clause":
                        In("条款奖惩", c.Amount);
                        break;
                    case ExternalContractCompletedEvent x:
                        In("外单", x.Paid);
                        break;
                    case ContractCompletedEvent x:
                        In("外单", x.Pay);
                        break;
                    case MerchSalesEvent m: // v0.41
                        In("周边", m.Revenue);
                        break;
                    case MerchLineOpenedEvent m:
                        Out("周边开线", m.Cost);
                        break;
                    case CollabSignedEvent c: // v0.42
                        In("版权合作", c.Fee);
                        break;
                    case CollabShareEvent c:
                        In("版权合作", c.Revenue);
                        break;
                    case PackageStartedEvent p when p.Cost > 0:
                        bool promo = !string.IsNullOrEmpty(state.Data.GetPackage(p.PackageId)?.Promo);
                        Out(promo ? "宣传费" : "工程包费", p.Cost);
                        break;
                    case EmployeeFiredEvent fired:
                        Out("遣散费", fired.Severance);
                        break;
                    case EmployeeHiredEvent:
                        q.Hires++;
                        break;
                    case IncidentResolvedEvent r:
                        IncidentFunds(state, r, In, Out);
                        break;
                    case BankInterestEvent bi: // v0.29
                        Out("银行利息", bi.Interest);
                        break;
                }
            }

            StateDiffs(state, Out);
            long delta = state.Funds - _funds;
            if (delta - known != 0)
            {
                Out("其他（招聘费等）", known - delta); // 实测：招聘中介费 + 事件里给个人的奖金（employee.pay）
            }

            _funds = state.Funds;
            q.EndFunds = state.Funds;
            q.MinFunds = Math.Min(q.MinFunds, state.Funds);
            q.Employees = state.Employees.Count;
            q.Stars = StudioRatingSystem.Stars(state);
            q.Seats = state.GetTeam(Team.StartingTeamId)?.RoomCapacity ?? 0;
            q.MidVoices = VoicePoolSystem.Active(state).Count(v => VoiceSystem.Fame(state, v) is >= 200 and < 600); // v0.29：只数还在接戏的
            q.Bankrupt |= state.Bankrupt;
            q.CastSigned = state.Works.Where(x => !x.Evaluated).Sum(x => x.Cast.Count(m => m.VoiceActorId is not null));
            q.CastTotal = state.Works.Where(x => !x.Evaluated).Sum(x => x.Cast.Count);
            q.Producing = state.Works.Count(x => !x.Evaluated && x.Episodes.Exists(ep => ep.EpisodeNo > 0 && ep.DeliveryStatus == DeliveryStatus.InProduction));
            q.Airing = state.Works.Count(x => !x.Evaluated && x.Episodes.Exists(ep => ep.DeliveryStatus == DeliveryStatus.Aired));
        }

        /// <summary>房间 / 团队座位 / 作品数的基线（资金另记，在算完差额后更新）。</summary>
        private void Snapshot(GameState state)
        {
            _upgrades = DepartmentSystem.UpgradeValue(state);
            _works = state.Works.Count;
            _capacity.Clear();
            foreach (Team t in state.Teams)
            {
                _capacity[t.Id] = t.RoomCapacity;
            }
        }

        /// <summary>周薪按现有员工的归属拆分，再按比例缩放到 WeeklyFinanceEvent 的工资总额（加班、学费都含在里面）。</summary>
        private static void SplitSalaries(GameState state, long total, Action<string, long> output)
        {
            var parts = new Dictionary<string, long>();
            long sum = 0;
            foreach (Employee e in state.Employees)
            {
                Team? team = state.GetTeam(e.TeamId);
                string key;
                if (GrowthSystem.IsTrainee(state, e))
                {
                    key = "工资·培养室";
                }
                else if (team is null || e.TeamId == Team.NoTeam)
                {
                    key = "工资·待命";
                }
                else if (team.IsDepartment)
                {
                    DepartmentDef? def = state.Data.GetDepartment(team.DepartmentTypeId!);
                    key = def?.Training == true ? "工资·培养室" : def?.Id.EndsWith("promo-dept") == true ? "工资·宣传部" : "工资·部门";
                }
                else
                {
                    key = "工资·制作班";
                }

                long pay = Math.Max(1, e.WeeklySalary);
                parts[key] = parts.GetValueOrDefault(key) + pay;
                sum += pay;
            }

            if (sum == 0)
            {
                output("工资·制作班", total);
                return;
            }

            long assigned = 0;
            List<string> keys = parts.Keys.OrderBy(k => k, StringComparer.Ordinal).ToList();
            for (int i = 0; i < keys.Count; i++)
            {
                long v = i == keys.Count - 1 ? total - assigned : total * parts[keys[i]] / sum;
                assigned += v;
                output(keys[i], v);
            }
        }

        /// <summary>事件选项里的资金效果（studio/work.funds、studio.payAll）。employee.pay 少见，落进「其他」。</summary>
        private static void IncidentFunds(GameState state, IncidentResolvedEvent r, Action<string, long> input, Action<string, long> output)
        {
            IncidentChoiceDef? choice = state.Data.GetIncident(r.IncidentId)?.Choices.Find(c => c.Id == r.ChoiceId);
            if (choice is null)
            {
                return;
            }

            foreach (string effect in choice.Effects)
            {
                int colon = effect.LastIndexOf(':');
                if (colon <= 0 || !long.TryParse(effect.Substring(colon + 1), out long v))
                {
                    continue;
                }

                string head = effect.Substring(0, colon);
                v = EraSystem.Cost(state, v); // v0.29：事件的钱按年代成本结算
                if (head.EndsWith(".funds"))
                {
                    if (v >= 0)
                    {
                        input("事件收入", v);
                    }
                    else
                    {
                        output("事件支出", -v);
                    }
                }
                else if (head == "studio.payAll")
                {
                    output("事件支出", v * state.Employees.Count);
                }
            }
        }

        /// <summary>没有事件的花钱口子：建部门升级、建部门 / 培养室、扩建、改编版权费（看状态差）。</summary>
        private void StateDiffs(GameState state, Action<string, long> output)
        {
            long upgrades = DepartmentSystem.UpgradeValue(state);
            if (upgrades > _upgrades)
            {
                output("建部门升级", EraSystem.Cost(state, upgrades - _upgrades)); // v0.39：录音棚并入音响部
            }

            int seatsPer = Math.Max(1, state.Data.Balance.Talent.RoomExpandSeats);
            foreach (Team t in state.Teams)
            {
                if (!_capacity.TryGetValue(t.Id, out int before))
                {
                    DepartmentDef? def = t.DepartmentTypeId is null ? null : state.Data.GetDepartment(t.DepartmentTypeId);
                    if (def is not null && def.BuildCost > 0)
                    {
                        output("建部门 / 培养室", EraSystem.Cost(state, def.BuildCost));
                    }
                }
                else if (t.RoomCapacity > before && !t.IsDepartment)
                {
                    output("扩建", (long)TalentSystem.ExpandCost(state) * ((t.RoomCapacity - before) / seatsPer));
                }
            }

            for (int i = _works; i < state.Works.Count; i++)
            {
                output("版权费", state.Works[i].RightsFee);
            }

            Snapshot(state);
        }
    }
}
