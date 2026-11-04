using System;
using System.Collections.Generic;
using AnimeStudio.Core.Data;
using AnimeStudio.Core.Model;

namespace AnimeStudio.Core.Sim;

/// <summary>
/// v0.44 大事记（docs/versions/v0.44-大事记.md）：各系统在发生的那一刻调这里记一条，炎上、动态搜索、成就按类型和周数去数。
/// 只追加记录，不抽随机数、不改其他状态。条目按写入顺序（= 周升序）。
/// 对手作品的条目跟着对手旧作品一起清（Prune），其余永久保留。
/// </summary>
public static class ChronicleSystem
{
    // ---- 写入 ----

    /// <summary>自家作品的一条。</summary>
    public static void Record(GameState state, string type, AnimeWork work, int value = 0, string arg = "", int employeeId = 0) =>
        Add(state, new ChronicleEntry { Type = type, WorkId = work.Id, Title = work.Title, Value = value, Arg = arg, EmployeeId = employeeId });

    /// <summary>本社、不挂作品的一条（升星）。</summary>
    public static void RecordStudio(GameState state, string type, int value = 0, string arg = "") =>
        Add(state, new ChronicleEntry { Type = type, Value = value, Arg = arg });

    /// <summary>对手作品的一条。</summary>
    public static void RecordRival(GameState state, string type, RivalStudio studio, RivalWork work, int value = 0) =>
        Add(state, new ChronicleEntry
        {
            Type = type, RivalWorkId = work.Id, StudioId = studio.Id, Title = work.Title, StudioName = studio.Name, Value = value,
        });

    /// <summary>对手工作室本身的一条（开张、出走、解散、收购）。</summary>
    public static void RecordRivalStudio(GameState state, string type, RivalStudio studio, int value = 0, string arg = "") =>
        Add(state, new ChronicleEntry { Type = type, StudioId = studio.Id, StudioName = studio.Name, Value = value, Arg = arg });

    /// <summary>题材的一条（潮流起落）。</summary>
    public static void RecordMarket(GameState state, string type, string elementId, int value) =>
        Add(state, new ChronicleEntry { Type = type, Value = value, Arg = elementId });

    private static void Add(GameState state, ChronicleEntry entry)
    {
        entry.Week = state.WeekIndex;
        state.Chronicle.Add(entry);
    }

    // ---- 钩子 ----

    /// <summary>
    /// 每话播出后（ScheduleSystem，在热度 / 经济之后）：开播、单话标记、崩坏（带当事员工）、
    /// 续作首话落差、续作删角色 / 换主角、宣传定位骗错、大制作缩水。
    /// </summary>
    public static void OnEpisodeAired(GameState state, AnimeWork work, Episode episode)
    {
        if (episode.EpisodeNo <= 0)
        {
            return; // 总集篇不记
        }

        int no = episode.EpisodeNo;
        if (no == 1)
        {
            Record(state, ChronicleTypes.Premiere, work);
            OnSequelPremiere(state, work);
            int letdown = WomOf(episode, ScoreFactorIds.WomSequelLetdown);
            if (letdown < 0)
            {
                Record(state, ChronicleTypes.PremiereLetdown, work, letdown);
            }
        }

        if (episode.GodAnimation)
        {
            Record(state, ChronicleTypes.GodAnimation, work, no);
        }

        if (episode.GodSong)
        {
            Record(state, ChronicleTypes.GodSong, work, no);
        }

        if (episode.Censored)
        {
            Record(state, ChronicleTypes.Censored, work, no);
        }

        int flame = state.Data.Balance.Airing.FlamePermille;
        if (flame > 0 && episode.ViewerChange <= -flame)
        {
            Record(state, ChronicleTypes.ViewerDrop, work, no); // 周报 AiringFlags.Flame 同一条线
        }

        if (episode.BreakdownCount > 0)
        {
            Record(state, episode.MajorBreakdown ? ChronicleTypes.MajorBreakdown : ChronicleTypes.Breakdown, work,
                (int)QualitySystem.EpisodeTier(state.Data.Balance, episode), no.ToString(System.Globalization.CultureInfo.InvariantCulture),
                TopEmployee(episode, MostBrokenProcess(episode)));
        }

        // 宣传定位、大制作缩水在播出这一话里判定（PromotionSystem / BudgetSystem），各记一次。
        if (work.Promotion?.Judgement == PromoJudgements.DeceivedBad && !Has(state, ChronicleTypes.Deceived, work))
        {
            Record(state, ChronicleTypes.Deceived, work, no);
        }

        if (work.Shrunk && !Has(state, ChronicleTypes.Shrunk, work))
        {
            Record(state, ChronicleTypes.Shrunk, work, no);
        }
    }

    /// <summary>完结评价后（WorkEvaluationSystem）：完结、期待落差、续作落差（都为负才记）。</summary>
    public static void OnWorkEvaluated(GameState state, AnimeWork work)
    {
        Record(state, ChronicleTypes.Finale, work, work.Evaluation);
        int gap = FactorOf(work.ScoreFactors, ScoreFactorIds.ExpectationGap);
        if (gap < 0)
        {
            Record(state, ChronicleTypes.ExpectationGap, work, gap);
        }

        int letdown = FactorOf(work.ScoreFactors, ScoreFactorIds.SequelLetdown);
        if (letdown < 0)
        {
            Record(state, ChronicleTypes.SequelLetdown, work, letdown);
        }
    }

    /// <summary>续作第 1 话：前作演员表里有、续作没有的角色（每人一条，Value = 当前人气）；主角换了人。</summary>
    private static void OnSequelPremiere(GameState state, AnimeWork work)
    {
        AnimeWork? prequel = HeatSystem.Prequel(state, work, out _);
        if (prequel is null)
        {
            return;
        }

        foreach (CastMember m in prequel.Cast)
        {
            if (!work.Cast.Exists(x => x.CharacterId == m.CharacterId) && state.GetCharacter(m.CharacterId) is Character c)
            {
                Record(state, ChronicleTypes.SequelCastDrop, work, c.Popularity, c.Id.ToString(System.Globalization.CultureInfo.InvariantCulture));
            }
        }

        CastMember? oldLead = prequel.Cast.Find(m => m.Role == CastRole.Lead);
        CastMember? newLead = work.Cast.Find(m => m.Role == CastRole.Lead);
        if (oldLead is not null && newLead?.CharacterId != oldLead.CharacterId)
        {
            Record(state, ChronicleTypes.SequelLeadSwap, work, oldLead.CharacterId);
        }
    }

    // ---- 当事员工 ----

    /// <summary>崩坏处数最多的工序（同数取先出现的）；这一话没有崩坏 = null。</summary>
    public static string? MostBrokenProcess(Episode episode)
    {
        ProcessState? worst = null;
        foreach (ProcessState p in episode.Processes)
        {
            if (p.Breakdowns > 0 && (worst is null || p.Breakdowns > worst.Breakdowns))
            {
                worst = p;
            }
        }

        return worst?.ProcessId;
    }

    /// <summary>
    /// 这道工序出力（点数）最多的贡献者是员工就返回 Ta 的 Id；是外包、或没人做过 = 0。同点数取 Id 小的员工。
    /// 炎上「员工目标」和大事记 EmployeeId 用：网友扒出来的是画这段的人。
    /// </summary>
    public static int TopEmployee(Episode episode, string? processId)
    {
        ProcessState? process = processId is null ? null : episode.Processes.Find(p => p.ProcessId == processId);
        if (process is null)
        {
            return 0;
        }

        Contribution? top = null;
        foreach (Contribution c in process.Contributions)
        {
            if (top is null || c.Points > top.Points || (c.Points == top.Points && !c.IsOutsourced && (top.IsOutsourced || c.EmployeeId < top.EmployeeId)))
            {
                top = c;
            }
        }

        return top is null || top.IsOutsourced ? 0 : top.EmployeeId;
    }

    // ---- 读取 ----

    /// <summary>
    /// 条数（chronicleCount 原子）：workId &gt; 0 只数这部自家作品的；studioOnly 只数本社的（对手、题材的不算）；
    /// weeks &gt; 0 只数最近 weeks 周（含本周）。
    /// </summary>
    public static int Count(GameState state, string type, int workId, bool studioOnly, int weeks)
    {
        int from = weeks > 0 ? state.WeekIndex - weeks + 1 : int.MinValue;
        int n = 0;
        for (int i = state.Chronicle.Count - 1; i >= 0; i--)
        {
            ChronicleEntry e = state.Chronicle[i];
            if (e.Week < from)
            {
                break; // 按周升序写入
            }

            if (e.Type == type && (workId <= 0 || e.WorkId == workId) && (!studioOnly || IsStudio(e)))
            {
                n++;
            }
        }

        return n;
    }

    /// <summary>本社的条目：没有对手工作室，也不是题材条目。</summary>
    private static bool IsStudio(ChronicleEntry e) => e.StudioId == 0 && !e.Type.StartsWith("market.", StringComparison.Ordinal);

    private static bool Has(GameState state, string type, AnimeWork work) => Count(state, type, work.Id, studioOnly: true, weeks: 0) > 0;

    /// <summary>本作用了几项白名单里的省工技法（compare work.saveTechniques）。</summary>
    public static int SaveTechniques(GameState state, AnimeWork work)
    {
        int n = 0;
        foreach (string id in state.Data.Balance.Chronicle.SaveTechniques)
        {
            n += work.TechniqueIds.Contains(ContentIds.Qualify(id)) ? 1 : 0;
        }

        return n;
    }

    // ---- 截断 ----

    /// <summary>对手作品已经从业界清掉的条目一起删（RivalSystem 季末清旧作品之后调）。霸权条目留着（名字有快照）。</summary>
    public static void PruneRivalWorks(GameState state)
    {
        RivalMarket? market = state.Market;
        if (market is null)
        {
            return;
        }

        var alive = new HashSet<int>();
        foreach (RivalWork w in market.Works)
        {
            alive.Add(w.Id);
        }

        state.Chronicle.RemoveAll(e => e.RivalWorkId > 0 && e.Type != ChronicleTypes.Hegemon && !alive.Contains(e.RivalWorkId));
    }

    private static int WomOf(Episode episode, string id) => FactorOf(episode.WomFactors, id);

    private static int FactorOf(List<ScoreFactor> factors, string id)
    {
        int sum = 0;
        foreach (ScoreFactor f in factors)
        {
            sum += f.Id == id ? f.Value : 0;
        }

        return sum;
    }
}
