using System;
using System.Collections.Generic;
using AnimeStudio.Core.Data;
using AnimeStudio.Core.Model;

namespace AnimeStudio.Core.Sim;

/// <summary>
/// 最小经济系统（v0.9，金额单位万日元，全程整数，不抽随机数）。设计 §10.1：人越多开销越大。
///
/// 每周（AdvanceWeek，在流水线与档期之后）：
///   工资：在职员工每人每周 WeeklySalary；本周加班（员工级或所做工序开了加班、且在队未休假）× overtimePayMultiplier‰；
///         待命员工（不在团队）也照发。
///   房租：每个团队 RoomCapacity × rentPerSeat。
///   分摊：团队的工资和房租平均分给本队「进行中」（还有话未播出）的作品，余数给 Id 最小的作品；
///         团队没有进行中的作品、待命员工的工资计入工作室开销（不属于任何作品）。
///   完结收益：已评价作品按剩余周数分期到账（剩余 ÷ 剩余周数）。
/// 每话正片播出时（ScheduleSystem 调用 OnEpisodeAired）：授权费 = licenseFeeBase × licenseQualityCurve(总质量)；
///   外包工序费用（配音）在这时一起结算。总集篇没有授权费，也不付外包费。
/// 作品评价后（OnWorkEvaluated）：完结收益总额 = completionRevenueCurve(评价) + 人气第 1 角色人气 × completionRevenuePerPopularity ÷ 1000。
/// v0.20（heat 段启用）：三个渠道——授权（每话，× 期待曲线，不再加声优名气）、配信（每话按本话观众，完结后长尾）、
///   完结（BD、商品化 = 核心粉丝 × aftermarketPerFan，取代 completionRevenueCurve；人气加成、周边、工程包收益照旧）。
///   分渠道金额记在 AnimeWork.LicenseRevenue / StreamingRevenue / AftermarketRevenue。
/// 资金允许为负：从 ≥ 0 跌到 &lt; 0 时发 FundsNegativeEvent。
///
/// v0.31：授权费、BD 再乘预算档基本收入倍率（BudgetSystem.RevenuePermille）。余裕打磨已删除，改为自动精修（QualitySystem.AutoPolish）。
/// </summary>
public static class EconomySystem
{
    /// <summary>完结收益曲线按 12 话季番标定。</summary>
    public const int StandardSeasonEpisodes = 12;

    /// <summary>市价周薪 =职种基础周薪 × 技能溢价曲线(五维最高技能) ÷ 1000，至少 1（有基础周薪时）。</summary>
    public static int MarketSalary(BalanceDef balance, Employee employee) => MarketSalary(balance, employee, 1000);

    /// <summary>v0.24：按这一年的年代成本定薪（入职 / 涨薪时调用；之后工资不自动跟着年份涨）。</summary>
    public static int MarketSalary(GameState state, Employee employee) => MarketSalary(state.Data.Balance, employee, EraSystem.CostFactor(state));

    private static int MarketSalary(BalanceDef balance, Employee employee, int era)
    {
        if (!balance.BaseWeeklySalary.TryGetValue(employee.JobId, out int baseSalary) || baseSalary <= 0)
        {
            return 0;
        }

        int multiplier = balance.SalarySkillCurve.Count >= 2
            ? Capacity.Interpolate(balance.SalarySkillCurve, TopSkill(employee))
            : 1000;
        return Math.Max(1, (int)((long)baseSalary * multiplier / 1000 * era / 1000));
    }

    /// <summary>职种的基础周薪 × 年代成本（签约金按「高出基础的部分」算，v0.24 起基础也随年代涨）。</summary>
    public static int BaseSalary(GameState state, string jobId) =>
        state.Data.Balance.BaseWeeklySalary.TryGetValue(jobId, out int b) ? (int)Math.Max(1, EraSystem.Cost(state, b)) : 0;

    public static void RunWeek(GameState state)
    {
        BalanceDef balance = state.Data.Balance;
        long before = state.Funds;
        long salaries = 0;
        long rent = 0;
        long completion = 0;

        // 工资：按团队汇总（团队 0 = 待命）。
        var teamPayroll = new List<long>();
        foreach (Team team in state.Teams)
        {
            teamPayroll.Add(0);
        }

        long studioOverhead = 0;
        foreach (Employee employee in state.Employees)
        {
            if (employee.WeeklySalary <= 0)
            {
                employee.WeeklySalary = MarketSalary(state, employee);
            }

            long pay = employee.WeeklySalary;
            if (GrowthSystem.IsTrainee(state, employee))
            {
                pay = pay * balance.Talent.TrainingPay / 1000; // v0.24.1：培养室学员只发津贴
                pay += GrowthSystem.TrainingFee(state, employee); // v0.27.4：按档次交学费（记在工资一栏）
            }

            if (IsWorkingOvertime(state, employee))
            {
                pay = pay * balance.OvertimePayMultiplier / 1000;
            }

            salaries += pay;
            int teamIndex = state.Teams.FindIndex(t => t.Id == employee.TeamId);
            if (teamIndex >= 0)
            {
                teamPayroll[teamIndex] += pay;
            }
            else
            {
                studioOverhead += pay;
            }
        }

        for (int i = 0; i < state.Teams.Count; i++)
        {
            Team team = state.Teams[i];
            // v0.27 5.4：房租随年代成本涨（和工资同口径；整队一起乘，避免每座 1 万取整后永远不涨）。
            long teamRent = EraSystem.Cost(state, (long)team.RoomCapacity * balance.RentPerSeat);
            rent += teamRent;
            if (!Allocate(state, team.Id, teamPayroll[i] + teamRent))
            {
                studioOverhead += teamPayroll[i] + teamRent;
            }
        }

        // v0.39：部门升级（录音棚）维护费（计入房租一栏，工作室公摊）。
        long upkeep = DepartmentSystem.UpgradeUpkeep(state);
        rent += upkeep;
        studioOverhead += upkeep;

        // 完结收益分期到账。
        foreach (AnimeWork work in state.Works)
        {
            if (work.CompletionWeeksLeft <= 0)
            {
                continue;
            }

            long remaining = work.CompletionRevenueTotal - work.CompletionRevenuePaid;
            long payment = remaining / work.CompletionWeeksLeft;
            work.CompletionWeeksLeft--;
            if (work.CompletionWeeksLeft == 0)
            {
                payment = remaining;
            }

            work.CompletionRevenuePaid += payment;
            work.Revenue += payment;
            completion += payment;
        }

        state.Funds += completion - salaries - rent;
        state.PendingEvents.Add(new WeeklyFinanceEvent(
            state.WeekIndex, salaries, rent, completion, studioOverhead, state.Funds, state.WeekOutsourceSpend));
        state.WeekOutsourceSpend = 0;
        CheckNegative(state, before);
    }

    /// <summary>外包费（v0.13，流水线每周按外包点数调用）：计入本作成本，累加到本周外包支出。</summary>
    public static void ChargeOutsourcing(GameState state, AnimeWork work, long amount)
    {
        if (amount <= 0)
        {
            return;
        }

        long before = state.Funds;
        state.Funds -= amount;
        state.WeekOutsourceSpend += amount;
        work.Cost += amount;
        CheckNegative(state, before);
    }

    /// <summary>正片播出：授权费 + 外包费，一次（EconomySettled）。</summary>
    public static void OnEpisodeAired(GameState state, AnimeWork work, Episode episode)
    {
        if (episode.EconomySettled)
        {
            return;
        }

        episode.EconomySettled = true;
        if (episode.EpisodeNo <= 0)
        {
            return; // 总集篇：没有授权费，也没有外包费
        }

        BalanceDef balance = state.Data.Balance;
        long before = state.Funds;
        int multiplier = balance.LicenseQualityCurve.Count >= 2
            ? Capacity.Interpolate(balance.LicenseQualityCurve, episode.OverallQuality)
            : 1000;
        // v0.27.5：网络配信平台买断看开播期待、不太看单话质量（时段 licenseQualityWeight，1000 = 旧口径）。
        int weight = DemographicSystem.Enabled(state) ? DemographicSystem.SlotOf(state, work)?.LicenseQualityWeight ?? 1000 : 1000;
        multiplier = 1000 + (int)((long)(multiplier - 1000) * weight / 1000);
        // v0.27.8：授权费跟着行情涨（委员会按当年的制作费给）：× 年代成本 × 这部作品立项时的年代工作量。基准年不变。
        long license = EraSystem.Cost(state, (long)balance.LicenseFeeBase * multiplier / 1000 * work.EraWorkloadPermille / 1000);
        license = license * BudgetSystem.RevenuePermille(state, work) / 1000; // v0.31：预算档基本收入（大制作卖得贵，泡面番只有三成）
        long streaming = 0;
        HeatBalanceDef heat = balance.Heat;
        if (heat.Enabled)
        {
            // v0.20：授权费另按开播前期待（电视台 / 平台按预期付钱）；配信按本话观众。声优的作用改走期待。
            if (heat.LicenseExpectCurve.Count >= 2 && work.Hype > 0)
            {
                license = license * Capacity.Interpolate(heat.LicenseExpectCurve, work.Hype) / 1000;
            }

            streaming = episode.Viewers * heat.StreamingPerViewer / 10_000 / 1000;

            // v0.22：电视台 / 平台按时段付钱；配信按观众构成的付费意愿（未启用受众时都是 1000‰）。
            license = license * DemographicSystem.LicenseMultiplier(state, work) / 1000;
            streaming = streaming * DemographicSystem.SpendPermille(state, work) / 1000 * DemographicSystem.StreamingMultiplier(state, work) / 1000;
        }
        else
        {
            // v0.16 声优流量：签约声优的名气之和带来额外授权费（没签声优时为 0）。
            long voiceFame = 0;
            foreach (CastMember member in work.Cast)
            {
                VoiceActorDef? voice = member.VoiceActorId is null ? null : state.GetVoiceActor(member.VoiceActorId);
                voiceFame += voice is null ? 0 : VoiceSystem.Fame(state, voice);
            }

            license += voiceFame * balance.Voice.LicensePerFame / 1000;
        }

        // v0.26 承包：授权费、配信归委员会，我们拿这一话的制作费（观众照算，对赌和评论要用）。
        // v0.27：参股的单子按 sharePermille 分回一部分。
        long commission = 0;
        if (work.Commission is not null)
        {
            license = license * work.Commission.SharePermille / 1000;
            streaming = streaming * work.Commission.SharePermille / 1000;
            commission = CommissionSystem.Installment(state, work, episode);
            work.CommissionRevenue += commission;
        }

        work.LicenseRevenue += license;
        work.StreamingRevenue += streaming;

        long outsource = 0;
        foreach (ProcessDef def in state.Data.Processes)
        {
            if (def.AllowedJobs.Count == 0 && balance.OutsourceCostPerEpisode.TryGetValue(def.Id, out int cost))
            {
                // v0.24：随年代涨；v0.39：音响部的自建录音棚省掉棚租（DepartmentSystem.OutsourceCostPermille）；
                // v0.36：配音技法改工作量（即兴多录、外行少录）时外包费跟着变（预算档的配音‰ 不进这里，旧口径不变）。
                outsource += EraSystem.Cost(state, cost) * DepartmentSystem.OutsourceCostPermille(state, def.Id) / 1000
                    * SellingPointSystem.WorkloadPermille(state, work, def.Id) / 1000;
            }
        }

        // v0.16：声优片酬（签约价，每播一话付一次），计入外包费一栏。
        outsource += VoiceSystem.EpisodeFees(work);

        work.Revenue += license + streaming + commission;
        work.Cost += outsource;
        state.Funds += license + streaming + commission - outsource;
        state.PendingEvents.Add(new EpisodeIncomeEvent(state.WeekIndex, work.Title, episode.EpisodeId, episode.EpisodeNo, license, outsource, streaming, episode.Viewers)
        {
            CommissionFee = commission,
        });
        CheckNegative(state, before);
        CommissionSystem.AfterEpisodeAired(state, work); // 首话播出：判开播时的对赌
    }

    /// <summary>作品评价后确定完结收益总额，下周起分 completionRevenueWeeks 周到账。</summary>
    public static void OnWorkEvaluated(GameState state, AnimeWork work)
    {
        BalanceDef balance = state.Data.Balance;
        HeatBalanceDef heat = balance.Heat;
        long total;
        long tail = 0;
        if (heat.Enabled)
        {
            // v0.20：BD、商品化按核心粉丝（看到最后、觉得好的人）；配信长尾按最终观众（不按话数折算）。
            HeatSystem.SettleCoreFans(state, work);
            total = work.CoreFans * heat.AftermarketPerFan / 10_000 / 1000;
            tail = work.Viewers * heat.StreamingPerViewer / 10_000 / 1000 * heat.StreamingTailEpisodes;

            // v0.22：BD / 周边按付费意愿（宅群一个人顶几个大众），长尾另乘时段的配信倍率。
            int spend = DemographicSystem.SpendPermille(state, work);
            total = total * spend / 1000;
            total = total * BudgetSystem.RevenuePermille(state, work) / 1000; // v0.31：预算档基本收入（BD 每卷卖多贵）
            tail = tail * spend / 1000 * DemographicSystem.StreamingMultiplier(state, work) / 1000;
            tail = tail * PromotionSystem.TailMultiplier(state, work) / 1000; // v0.23：完结时宣传战役（原社交运营）还开着
        }
        else
        {
            total = balance.CompletionRevenueCurve.Count >= 2
                ? Capacity.Interpolate(balance.CompletionRevenueCurve, work.Evaluation)
                : 0;
        }

        // v0.27.5：character = 跟着角色走的那部分（人气第一角色 + 角色周边），单独记下来（拆账），并可 × 付费意愿。
        long character = 0;
        List<Character> ranked = PopularitySystem.RankCast(state, work);
        if (ranked.Count > 0)
        {
            character = (long)ranked[0].Popularity * balance.CompletionRevenuePerPopularity / 1000;
            total += character;
        }

        // v0.13：按正片话数折算（曲线按 12 话季番标定；3 话短片只有 3/12）。12 话时与 v0.12 完全相同。
        // v0.14：工程包的额外收益（原声带等）在折算之后并入，不折算。
        int regular = 0;
        foreach (Episode episode in work.Episodes)
        {
            regular += episode.EpisodeNo > 0 ? 1 : 0;
        }

        if (regular > 0 && regular < StandardSeasonEpisodes)
        {
            total = total * regular / StandardSeasonEpisodes;
            character = character * regular / StandardSeasonEpisodes;
        }
        else if (regular > StandardSeasonEpisodes)
        {
            // v0.25：2 季度番 BD 拆成更多卷，单卷销量下降——超过 12 话的部分按 longSeriesRevenuePermille 折算（0 = 不加，旧口径）。
            long extra = balance.Budget.LongSeriesRevenuePermille;
            total += total * (regular - StandardSeasonEpisodes) * extra / StandardSeasonEpisodes / 1000;
            character += character * (regular - StandardSeasonEpisodes) * extra / StandardSeasonEpisodes / 1000;
        }

        // v0.16 周边：每名演员角色每比 1 星多一星，+merchPerStar 万（角色要红到一定程度才出得了周边）。
        foreach (CastMember member in work.Cast)
        {
            Character? c = state.GetCharacter(member.CharacterId);
            if (c is not null)
            {
                long merch = (long)(StarRatings.Character(balance, c) - 1) * balance.MerchPerStar;
                character += merch;
                total += merch;
            }
        }

        // v0.27.5：角色部分（人气、周边）× 观众付费意愿（宅群买手办，大众不买）。characterSpend 关掉 = 旧口径。
        if (heat.Enabled && balance.Audience.CharacterSpend)
        {
            long scaled = character * DemographicSystem.SpendPermille(state, work, merch: true) / 1000;
            total += scaled - character;
            character = scaled;
        }

        // v0.27 原声碟：BD / 商品（含周边）× 原创配乐的比例，跟着核心粉丝走；承包时同样归委员会分成。
        // v0.39：每首神曲再 + godSongSoundtrack‰。
        int godSongs = work.Episodes.FindAll(e => e.EpisodeNo > 0 && e.GodSong).Count;
        total += total * (work.SoundtrackPermille + godSongs * balance.Department.GodSongSoundtrack) / 1000;

        // v0.36 看点：见效·长尾（单元剧暗藏主线……）、谜之光（无修 BD）：BD / 商品、配信长尾一起 +‰。
        int techniqueTail = SellingPointSystem.TailPermille(state, work);
        total += total * techniqueTail / 1000;
        tail += tail * techniqueTail / 1000;
        total += work.PackageRevenueBonus;
        work.PackageRevenueBonus = 0;
        if (work.Commission is not null)
        {
            // v0.26 承包：BD、周边、配信长尾都归委员会（核心粉丝照算，进 IP，委托方以后找你做续作时有用）。
            // v0.27：参股的单子按 sharePermille 分回一部分。
            total = total * work.Commission.SharePermille / 1000;
            tail = tail * work.Commission.SharePermille / 1000;
            character = character * work.Commission.SharePermille / 1000;
        }

        work.AftermarketRevenue = total;
        work.CharacterRevenue = character;
        work.StreamingRevenue += tail;
        total += tail;
        work.CompletionRevenueTotal = total;
        work.CompletionRevenuePaid = 0; // 评价只发生一次，之后的工程包收益走 DepartmentSystem.AddRevenue
        work.CompletionWeeksLeft = total > 0 ? Math.Max(1, balance.CompletionRevenueWeeks) : 0;
    }

    /// <summary>作品预计利润 = 已发生收入 − 成本 + 尚未到账的完结收益。</summary>
    public static long ProjectedProfit(AnimeWork work) =>
        work.Revenue - work.Cost + (work.CompletionRevenueTotal - work.CompletionRevenuePaid);

    /// <summary>
    /// 外包报价（v0.18，界面显示用，不改状态）：按工序外包时，各未交片正片里这道工序还没做的点数中，
    /// 外包份额（总量 × 比例 − 已外包）× 单价 ÷ 100 的合计。自家人做得快时实际会少于报价，所以是「最多约」。
    /// </summary>
    public static long QuoteProcessOutsourcing(GameState state, AnimeWork work, string processId, OutsourcerDef outsourcer, int sharePermille)
    {
        long points = 0;
        foreach (Episode episode in work.Episodes)
        {
            if (episode.EpisodeNo <= 0 || episode.DeliveryStatus != DeliveryStatus.InProduction || episode.GrossOutsourcerId is not null)
            {
                continue;
            }

            foreach (ProcessState process in episode.Processes)
            {
                if (process.ProcessId != processId || process.IsCompleted)
                {
                    continue;
                }

                int done = 0;
                foreach (Contribution c in process.Contributions)
                {
                    if (c.OutsourcerId == outsourcer.Id)
                    {
                        done += c.Points;
                    }
                }

                long quota = (long)process.WorkloadTotal * sharePermille / 1000 - done;
                points += Math.Max(0, Math.Min(quota, process.WorkloadTotal - process.WorkloadDone));
            }
        }

        return EraSystem.Cost(state, points * outsourcer.PricePer100Points / 100);
    }

    /// <summary>整话外包报价（v0.24：× 年代成本）。</summary>
    public static long QuoteGrossOutsourcing(GameState state, Episode episode, OutsourcerDef outsourcer) =>
        EraSystem.Cost(state, QuoteGrossOutsourcing(episode, outsourcer));

    /// <summary>整话外包报价（v0.18）：这一话外包公司能接的工序里剩下的点数 × 单价 ÷ 100（基准年价）。</summary>
    public static long QuoteGrossOutsourcing(Episode episode, OutsourcerDef outsourcer)
    {
        long points = 0;
        foreach (ProcessState process in episode.Processes)
        {
            if (outsourcer.Processes.Contains(process.ProcessId))
            {
                points += Math.Max(0, process.WorkloadTotal - process.WorkloadDone);
            }
        }

        return points * outsourcer.PricePer100Points / 100;
    }

    /// <summary>把一个团队本周的开销平均分给本队进行中的作品（余数给 Id 最小的）。没有进行中的作品返回 false。</summary>
    private static bool Allocate(GameState state, int teamId, long amount)
    {
        var active = new List<AnimeWork>();
        foreach (AnimeWork work in state.Works)
        {
            if (work.TeamId == teamId && IsActive(work))
            {
                active.Add(work);
            }
        }

        if (active.Count == 0)
        {
            return false;
        }

        active.Sort((a, b) => a.Id.CompareTo(b.Id));
        long share = amount / active.Count;
        long remainder = amount - share * active.Count;
        for (int i = 0; i < active.Count; i++)
        {
            active[i].Cost += share + (i == 0 ? remainder : 0);
        }

        return true;
    }

    private static bool IsActive(AnimeWork work)
    {
        foreach (Episode episode in work.Episodes)
        {
            if (episode.DeliveryStatus != DeliveryStatus.Aired)
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsWorkingOvertime(GameState state, Employee employee)
    {
        if (employee.TeamId == Team.NoTeam || employee.LeaveWeeks > 0)
        {
            return false;
        }

        if (employee.IsOvertime)
        {
            return true;
        }

        JobDef? job = state.Data.GetJob(employee.JobId);
        if (job is null)
        {
            return false;
        }

        foreach (string processId in state.OvertimeProcessIds)
        {
            if (job.Processes.Contains(processId))
            {
                return true;
            }
        }

        return false;
    }

    internal static void CheckNegative(GameState state, long before)
    {
        if (before >= 0 && state.Funds < 0)
        {
            state.PendingEvents.Add(new FundsNegativeEvent(state.WeekIndex, state.Funds));
        }
    }

    private static bool AllCompleted(Episode episode)
    {
        foreach (ProcessState process in episode.Processes)
        {
            if (!process.IsCompleted)
            {
                return false;
            }
        }

        return episode.Processes.Count > 0;
    }

    private static int TopSkill(Employee employee) => employee.Skills.Top(); // v0.33：八项属性最高（专业职种看主属性）
}
