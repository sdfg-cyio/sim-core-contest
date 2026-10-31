using System;
using System.Collections.Generic;
using System.Text;
using AnimeStudio.Core.Common;
using AnimeStudio.Core.Data;
using AnimeStudio.Core.Model;
using AnimeStudio.Core.Rules;

namespace AnimeStudio.Core.Sim;

/// <summary>
/// 出资方式与委托公告板（v0.26，全程整数）。参数见 CommissionBalanceDef。
///
/// 两种出资方式：
///   自主出资（AnimeWork.Commission = null，现状）：成本自己扛，授权 / 配信 / BD 周边 / IP 全归自己。
///   承包（接下公告板上的一张委托书）：委员会付制作费——签约预付 advancePermille‰，其余按正片话数平均、每播一话付一笔
///     （落下的话只付 unfinishedPayPermille‰）；授权、配信、完结收入都归委员会；IP 归委托方（不能自己立续作）。
///     加班、外包、声优片酬照旧自己付——制作费按市场价定，不看你团队实际花多少，所以赚的是效率。
///
/// 公告板：每季（世界种子 × 季序号派生的本地 Rng，<b>不消耗三路随机流</b>）挂 offersPerSeason 张委托书，挂 offerWeeks 周。
///   档次按名气解锁（只抽 minReputation ≤ 当前名气 + 1 的档；高一档的看得到、接不了）。
///   委托书 = 硬性要求（原作 / 主题材、时段、话数、最晚开播、预算档下限、名气门槛）+ 制作费 + 条款。
/// 条款（数据驱动，判定统一走规则引擎）：
///   bonus：做到就多拿钱（完结时判）——指定主角声优、再加一个题材、作画稳定……
///   kpi：对赌——首话观众（开播时判）/ 完结评价（完结时判）；达成拿奖金，没达成扣钱。
///   floor（v0.27）：每张委托书隐含的交付底线（完结评价 ≥ floorEvaluation），没达到扣钱。
///   完结时对赌、底线全部达成、没有落下 → 外单信誉 +repGain + 每条达成的对赌 repPerKpi；否则 −repLoss（名气来源之一）。
/// 制作费（v0.27）按实绩报价：最近几部完结作品的平均评价决定一个‰（见 TrackPermille）。
/// 大制作只算自主出资的作品（承包作品是委员会的大作，不是你的）。
/// </summary>
public static class CommissionSystem
{
    public static bool Enabled(GameState state) => state.Data.Balance.Commission.Enabled;

    public static bool IsCommissioned(AnimeWork work) => work.Commission is not null;

    // ---- 公告板 ----

    /// <summary>AdvanceWeek 开头（IpSystem 之后）：撤掉过期的，换季了补新的。</summary>
    public static void RunWeek(GameState state)
    {
        if (!Enabled(state))
        {
            return;
        }

        state.Commissions.RemoveAll(c => c.ExpiresWeek <= state.WeekIndex);
        Refresh(state);
    }

    public static void Refresh(GameState state)
    {
        int season = VoiceSystem.Season(Math.Max(1, state.WeekIndex));
        if (season <= state.CommissionSeason)
        {
            return;
        }

        state.CommissionSeason = season;
        var rng = new Rng(state.WorldSeed ^ ((ulong)(uint)season * 0xD1B54A32D192ED03UL), 9203);
        CommissionBalanceDef def = state.Data.Balance.Commission;
        for (int i = 0; i < def.OffersPerSeason; i++)
        {
            Commission? c = Generate(state, rng);
            if (c is not null)
            {
                state.Commissions.Add(c);
            }
        }
    }

    private static T? Pick<T>(Rng rng, List<T> items, Func<T, int> weight) where T : class
    {
        int total = 0;
        foreach (T item in items)
        {
            total += Math.Max(0, weight(item));
        }

        if (total <= 0)
        {
            return null;
        }

        int roll = rng.Next(total);
        foreach (T item in items)
        {
            int w = Math.Max(0, weight(item));
            if (roll < w)
            {
                return item;
            }

            roll -= w;
        }

        return null;
    }

    private static Commission? Generate(GameState state, Rng rng)
    {
        CommissionBalanceDef def = state.Data.Balance.Commission;
        int year = EraSystem.Year(state);
        int reputation = TalentSystem.Reputation(state);
        CommissionClientDef? client = Pick(rng, def.Clients, c => c.MinYear <= year ? c.Weight : 0);
        var grades = new List<CommissionGradeDef>();
        foreach (CommissionGradeDef g in def.Grades)
        {
            if (g.MinReputation <= reputation + 1)
            {
                grades.Add(g);
            }
        }

        CommissionGradeDef? grade = Pick(rng, grades, g => g.Weight);
        if (client is null || grade is null || state.Data.Elements.Count == 0)
        {
            return null;
        }

        var c = new Commission
        {
            Id = state.NextCommissionId++,
            ClientId = client.Id,
            ClientName = client.Names.Count == 0 ? client.Kind : client.Names[rng.Next(client.Names.Count)],
            Grade = def.Grades.IndexOf(grade),
            MinReputation = grade.MinReputation,
            SharePermille = grade.SharePermille,
            Episodes = rng.Next(1000) < Math.Max(client.LongChance, grade.MinLongChance) ? 24 : 12,
            SlotId = client.Slot,
            ExpiresWeek = state.WeekIndex + Math.Max(1, def.OfferWeeks),
        };
        c.AirByWeek = state.WeekIndex + def.AirByWeeksMin + rng.Next(Math.Max(1, def.AirByWeeksMax - def.AirByWeeksMin + 1));
        if (c.Episodes > 12)
        {
            c.AirByWeek += 12; // 24 话要两季档期，给的时间也多一些
        }

        if (client.Source.Length > 0)
        {
            RightsOffer? source = IpSystem.Generate(state, rng, pooled: false);
            if (source is null)
            {
                return null;
            }

            source.Source = client.Source switch { "lightNovel" => IpSource.LightNovel, "game" => IpSource.Game, _ => IpSource.Manga };
            source.Price = 0; // 授权委托方已经办好
            source.ExpiresWeek = c.ExpiresWeek;
            c.Source = source;
            c.Title = source.Name;
        }
        else
        {
            // v0.35：委托方只拿现实里已经出现的题材来下单
            List<ElementDef> existing = state.Data.Elements.FindAll(e => ResearchSystem.RealWorldAvailable(state, e.Id));
            ElementDef element = existing[rng.Next(existing.Count)];
            c.ElementId = element.Id;
            c.Title = $"{element.Name}企划（暂定）";
        }

        bool premium = rng.Next(1000) < Math.Max(client.PremiumChance, grade.MinPremiumChance);
        c.MinTierRank = premium ? state.Data.Balance.Budget.PremiumRank : PlainMinTierRank; // v0.31：泡面 0、节约 1、标准 2、精良 3
        // v0.27 第 6 批：按这家工作室的成本报价（制作费 = 每话成本 × 话数 × 精良倍率 × (1 + 档次利润率) × 实绩）。
        // 原来按固定「每话 feePerEpisode」报价，人工便宜的工作室差价全是利润（毛利 22～76%），后期接单比自制赚得多。
        // 现实：委员会给承包方的是「成本 + 薄利」，大头收益归委员会；档次高 = 单子大、给信誉，利润率只高一点。
        long perEpisode = CostPerEpisode(state) * def.OverheadPermille / 1000;
        long fee = (long)c.Episodes * perEpisode * grade.FeePermille / 1000;
        if (premium)
        {
            // v0.31：精良单按精良档的基本收入倍率加价（和自制同一套价位）。
            BudgetTierDef? tierDef = state.Data.Balance.Budget.Tiers.Find(t => t.Rank == c.MinTierRank);
            fee = fee * (tierDef?.RevenuePermille ?? def.PremiumFeePermille) / 1000;
        }

        int jitter = def.FeeJitter <= 0 ? 0 : rng.Next(def.FeeJitter * 2 + 1) - def.FeeJitter;
        fee = fee * (1000 + jitter) / 1000;
        if (def.TrackRecord.Count > 0)
        {
            c.TrackPermille = TrackPermille(state); // v0.27：按实绩报价（不抽随机数）
            fee = fee * c.TrackPermille / 1000;
        }

        c.Fee = Math.Max(1, fee / 10 * 10); // 取整到 10 万（成本已含年代，不再乘）

        AddClauses(state, rng, c, CommissionKinds.Bonus, rng.Next(def.MaxBonusClauses + 1));
        AddClauses(state, rng, c, CommissionKinds.Kpi, rng.Next(def.MaxKpiClauses + 1));
        AddFloor(state, c);
        return c;
    }

    /// <summary>
    /// 报价用的每话成本（年代成本已含）：最近 trackWorks 部完结作品的「成本 ÷ 话数」平均（委托方看你的预算表开价）；
    /// 没有完结作品 = feePerEpisode × 年代成本 × costDefaultPermille‰（新工作室按行价报）。
    /// </summary>
    public static long CostPerEpisode(GameState state)
    {
        CommissionBalanceDef def = state.Data.Balance.Commission;
        long sum = 0;
        int count = 0;
        for (int i = state.Works.Count - 1; i >= 0 && count < Math.Max(1, def.TrackWorks); i--)
        {
            AnimeWork w = state.Works[i];
            int episodes = w.Episodes.Count;
            if (w.Evaluated && episodes > 0 && w.Cost > 0)
            {
                sum += w.Cost / episodes;
                count++;
            }
        }

        return count > 0 ? sum / count : EraSystem.Cost(state, (long)def.FeePerEpisode * def.CostDefaultPermille / 1000);
    }

    /// <summary>
    /// v0.27 按实绩报价：最近 trackWorks 部完结作品（按立项顺序，自制、承包都算）的平均评价 → trackRecord 里的那一档‰。
    /// 现实：委员会看你上一部、上上部做得怎么样再开价；没有作品的新工作室按 trackDefaultPermille。
    /// </summary>
    public static int TrackPermille(GameState state)
    {
        CommissionBalanceDef def = state.Data.Balance.Commission;
        if (def.TrackRecord.Count == 0)
        {
            return 1000;
        }

        int sum = 0;
        int count = 0;
        for (int i = state.Works.Count - 1; i >= 0 && count < Math.Max(1, def.TrackWorks); i--)
        {
            if (state.Works[i].Evaluated)
            {
                sum += state.Works[i].Evaluation;
                count++;
            }
        }

        if (count == 0)
        {
            return def.TrackDefaultPermille;
        }

        int average = sum / count;
        int permille = def.TrackRecord[0].FeePermille;
        foreach (CommissionTrackDef t in def.TrackRecord)
        {
            permille = average >= t.MinEvaluation ? t.FeePermille : permille;
        }

        return permille;
    }

    /// <summary>v0.27 交付底线：每张委托书隐含「完结评价 ≥ floorEvaluation」，没达到扣钱、算没守约。</summary>
    private static void AddFloor(GameState state, Commission c)
    {
        CommissionBalanceDef def = state.Data.Balance.Commission;
        if (def.FloorEvaluation <= 0)
        {
            return;
        }

        var clause = new CommissionClause
        {
            TemplateId = "floor", Kind = CommissionKinds.Floor, Timing = CommissionKinds.Evaluation,
            Text = $"完结评价至少 {def.FloorEvaluation}（交付底线）",
            Penalty = c.Fee * def.FloorPenaltyPermille / 1000 / 10 * 10,
        };
        clause.Conditions.Add(new ConditionDef { Type = "compare", Field = "work.evaluation", Op = ">=", Value = def.FloorEvaluation });
        c.Clauses.Add(clause);
    }

    private static void AddClauses(GameState state, Rng rng, Commission c, string kind, int count)
    {
        var pool = state.Data.Balance.Commission.Clauses.FindAll(t => t.Kind == kind && (!t.OriginalOnly || c.Source is null));
        for (int i = 0; i < count && pool.Count > 0; i++)
        {
            CommissionClauseDef? t = Pick(rng, pool, x => x.Weight);
            if (t is null)
            {
                return;
            }

            pool.Remove(t);
            CommissionClause? clause = Instantiate(state, rng, c, t);
            if (clause is not null)
            {
                c.Clauses.Add(clause);
            }
        }
    }

    private static int ByGrade(List<int> values, int grade) => values.Count == 0 ? 0 : values[Math.Min(grade, values.Count - 1)];

    /// <summary>把模板定死成一条条款：阈值按档次取，声优 / 题材当场抽。</summary>
    private static CommissionClause? Instantiate(GameState state, Rng rng, Commission c, CommissionClauseDef t)
    {
        var clause = new CommissionClause { TemplateId = t.Id, Kind = t.Kind, Timing = t.Timing };
        string text = t.Text;
        int value = ByGrade(t.Thresholds, c.Grade);
        switch (t.Param)
        {
            case "voice":
            {
                int fame = ByGrade(t.VoiceFame, c.Grade);
                var voices = VoicePoolSystem.Active(state).FindAll(v => VoiceSystem.Fame(state, v) >= fame); // v0.29：只挑还在接戏的
                if (voices.Count == 0)
                {
                    return null;
                }

                VoiceActorDef voice = voices[rng.Next(voices.Count)];
                clause.Conditions.Add(new ConditionDef { Type = BuiltInAtoms.CastVoice, Id = voice.Id, Role = "lead" });
                text = text.Replace("{voice}", voice.Name);
                break;
            }

            case "element":
            {
                var elements = state.Data.Elements.FindAll(e => e.Id != c.ElementId);
                if (elements.Count == 0)
                {
                    return null;
                }

                ElementDef element = elements[rng.Next(elements.Count)];
                clause.Conditions.Add(new ConditionDef { Type = BuiltInAtoms.Element, Id = element.Id });
                text = text.Replace("{element}", element.Name);
                break;
            }

            default:
                clause.Conditions.Add(new ConditionDef { Type = "compare", Field = t.Field, Op = t.Op, Value = value });
                break;
        }

        clause.Text = text.Replace("{value}", value.ToString());
        clause.Reward = c.Fee * t.RewardPermille / 1000 / 10 * 10;
        clause.Penalty = t.Kind == CommissionKinds.Kpi ? c.Fee * t.PenaltyPermille / 1000 / 10 * 10 : 0;
        return clause;
    }

    // ---- 接单（CreateWorkCommand 调用） ----

    /// <summary>按委托书的硬性要求检查立项计划。通过返回 null。elements = 解析后的题材（改编 = 原作题材）。</summary>
    public static string? CheckPlan(GameState state, Commission c, IReadOnlyList<string> elements, IReadOnlyList<string> episodeTypeIds,
        string? slotId, int airStartWeek, string? budgetTier)
    {
        if (c.ExpiresWeek <= state.WeekIndex)
        {
            return $"{c.ClientName}的委托已经撤了（找了别家）。";
        }

        if (TalentSystem.Enabled(state) && TalentSystem.Reputation(state) < c.MinReputation)
        {
            return $"{c.ClientName}只找名气「{ReputationName(state, c.MinReputation)}」以上的工作室。";
        }

        int regular = 0;
        foreach (string id in episodeTypeIds)
        {
            regular += id == EpisodeTypeIds.Recap ? 0 : 1;
        }

        if (regular != c.Episodes)
        {
            return $"委托要求 {c.Episodes} 话（现在 {regular} 话）。";
        }

        if (c.SlotId.Length > 0 && (slotId ?? string.Empty) != c.SlotId)
        {
            return $"委托指定在{DemographicSystem.GetSlot(state.Data, c.SlotId)?.Name ?? c.SlotId}播出。";
        }

        if (c.ElementId.Length > 0 && (elements.Count == 0 || elements[0] != c.ElementId))
        {
            return $"委托指定主题材是「{state.Data.GetElement(c.ElementId)?.Name ?? c.ElementId}」。";
        }

        if (airStartWeek > c.AirByWeek)
        {
            return $"委托要求最晚 {GameClock.GetDate(c.AirByWeek, state.StartYear)}（W{c.AirByWeek}）开播。";
        }

        // v0.31：整部一档。普通委托至少节约档（TV 委托不能做成泡面番），精良委托至少精良档。
        BudgetTierDef? tier = BudgetSystem.TierDef(state.Data.Balance, budgetTier);
        if (tier is not null && tier.Rank < c.MinTierRank)
        {
            return $"委托要求预算档至少「{TierName(state, c.MinTierRank)}」。";
        }

        return null;
    }

    /// <summary>签约：委托书从公告板挂到作品上，付预付款。</summary>
    public static void Sign(GameState state, AnimeWork work, Commission c)
    {
        state.Commissions.Remove(c);
        work.Commission = c;
        long advance = c.Fee * state.Data.Balance.Commission.AdvancePermille / 1000;
        long before = state.Funds;
        c.Paid += advance;
        Pay(state, work, advance);
        EconomySystem.CheckNegative(state, before);
        state.PendingEvents.Add(new CommissionEvent(state.WeekIndex, work.Title, c.ClientName, "signed", advance, string.Empty, true));
    }

    // ---- 播出 / 完结 ----

    /// <summary>
    /// 一话正片播出（EconomySystem 调用）：返回这一话的制作费（调用方记账）。
    /// 最后一笔补齐取整的零头；落下的话只付 unfinishedPayPermille‰。
    /// </summary>
    public static long Installment(GameState state, AnimeWork work, Episode episode)
    {
        Commission? c = work.Commission;
        if (c is null || c.Episodes <= 0)
        {
            return 0;
        }

        CommissionBalanceDef def = state.Data.Balance.Commission;
        long advance = c.Fee * def.AdvancePermille / 1000;
        long each = (c.Fee - advance) / c.Episodes;
        c.PaidEpisodes++;
        if (c.PaidEpisodes == c.Episodes)
        {
            each = c.Fee - advance - each * (c.Episodes - 1); // 最后一话补齐零头
        }

        if (episode.Unfinished)
        {
            each = each * def.UnfinishedPayPermille / 1000;
        }
        else if (episode.ForcedDelivery)
        {
            each = each * def.ForcedPayPermille / 1000; // 没做完硬交：委员会扣钱（BD 版还得另修）
        }

        c.Paid += each;
        return each;
    }

    /// <summary>首话播出后（EconomySystem 记完账之后）：判开播时的条款。</summary>
    public static void AfterEpisodeAired(GameState state, AnimeWork work)
    {
        if (work.Commission is not null && work.Commission.PaidEpisodes == 1)
        {
            SettleClauses(state, work, CommissionKinds.Premiere);
        }
    }

    /// <summary>完结（EconomySystem.OnWorkEvaluated 之后）：判剩下的条款，按对赌结果改外单信誉。</summary>
    public static void OnWorkEvaluated(GameState state, AnimeWork work)
    {
        Commission? c = work.Commission;
        if (c is null || c.Settled)
        {
            return;
        }

        SettleClauses(state, work, null);
        c.Settled = true;
        bool kept = !work.Episodes.Exists(e => e.EpisodeNo > 0 && e.Unfinished);
        int kpiMet = 0;
        foreach (CommissionClause clause in c.Clauses)
        {
            bool binding = clause.Kind == CommissionKinds.Kpi || clause.Kind == CommissionKinds.Floor;
            kept &= !binding || clause.Result > 0;
            kpiMet += clause.Kind == CommissionKinds.Kpi && clause.Result > 0 ? 1 : 0;
        }

        // v0.27：守约 = repGain + 每条达成的对赌 repPerKpi（冒的风险越大、信誉涨得越多）；没守约 −repLoss。
        CommissionBalanceDef def = state.Data.Balance.Commission;
        state.ContractStanding = kept ? state.ContractStanding + def.RepGain + kpiMet * def.RepPerKpi : Math.Max(0, state.ContractStanding - def.RepLoss);
        if (kept)
        {
            StudioRatingSystem.OnCommissionKept(state, work, kpiMet); // v0.27：评级进度（违约不扣，只扣外单信誉）
        }
        state.PendingEvents.Add(new CommissionEvent(state.WeekIndex, work.Title, c.ClientName, "settled", c.Paid + c.ClauseNet, string.Empty, kept));
    }

    /// <summary>判还没判过的条款（timing = null：全部）。</summary>
    private static void SettleClauses(GameState state, AnimeWork work, string? timing)
    {
        Commission c = work.Commission!;
        var ctx = new RuleContext(state) { Work = work };
        long before = state.Funds;
        foreach (CommissionClause clause in c.Clauses)
        {
            if (clause.Result != 0 || (timing is not null && clause.Timing != timing))
            {
                continue;
            }

            bool met = RuleEngine.Evaluate(ctx, clause.Conditions);
            clause.Result = met ? 1 : -1;
            long amount = met ? clause.Reward : -clause.Penalty;
            if (amount != 0)
            {
                Pay(state, work, amount);
                c.ClauseNet += amount;
            }

            state.PendingEvents.Add(new CommissionEvent(state.WeekIndex, work.Title, c.ClientName, "clause", amount, clause.Text, met));
        }

        EconomySystem.CheckNegative(state, before);
    }

    private static void Pay(GameState state, AnimeWork work, long amount)
    {
        state.Funds += amount;
        work.Revenue += amount;
        work.CommissionRevenue += amount;
    }

    // ---- 显示 ----

    public static string ReputationName(GameState state, int reputation)
    {
        if (StudioRatingSystem.Enabled(state))
        {
            return $"{reputation + 1}★{StudioRatingSystem.Name(state, reputation + 1)}"; // v0.27：名气 n = (n+1)★
        }

        List<string> names = state.Data.Balance.Talent.ReputationNames;
        return reputation >= 0 && reputation < names.Count ? names[reputation] : reputation.ToString();
    }

    /// <summary>v0.31：普通委托的最低预算档 rank（节约）——TV 委托不能做成泡面番。</summary>
    public const int PlainMinTierRank = 1;

    public static string TierName(GameState state, int rank) =>
        state.Data.Balance.Budget.Tiers.Find(t => t.Rank == rank)?.Name ?? rank.ToString();

    public static CommissionClientDef? ClientOf(GameState state, Commission c) =>
        state.Data.Balance.Commission.Clients.Find(x => x.Id == c.ClientId);

    /// <summary>
    /// 委托书全文（公告板用）：开头、要求、钱、条款、出资说明。只读状态，不改任何东西。
    /// </summary>
    public static List<string> Letter(GameState state, Commission c)
    {
        var lines = new List<string>();
        CommissionClientDef? client = ClientOf(state, c);
        CommissionBalanceDef def = state.Data.Balance.Commission;
        string opening = client?.Opening ?? "{client}委托贵社制作一部 TV 动画。";
        string gradeName = c.Grade >= 0 && c.Grade < def.Grades.Count ? def.Grades[c.Grade].Name : string.Empty;
        lines.Add((gradeName.Length > 0 ? $"【{gradeName}】" : string.Empty) + opening.Replace("{client}", c.ClientName));
        if (c.Source is not null)
        {
            string kind = c.Source.Source switch { IpSource.LightNovel => "轻小说", IpSource.Game => "游戏", _ => "漫画" };
            var names = new List<string>();
            foreach (string id in c.Source.ElementIds)
            {
                names.Add(state.Data.GetElement(id)?.Name ?? id);
            }

            lines.Add($"原作：{kind}《{c.Source.Name}》（{string.Join(" × ", names)}，读者约 {Content.ScoreText.Viewers(c.Source.Readers)}），动画化授权已办好，不收版权费；原作角色照原作。");
        }
        else
        {
            lines.Add($"原创企划，主题材指定「{state.Data.GetElement(c.ElementId)?.Name ?? c.ElementId}」，其余由贵社定。");
        }

        string slot = c.SlotId.Length > 0 ? DemographicSystem.GetSlot(state.Data, c.SlotId)?.Name ?? c.SlotId : "时段不限";
        lines.Add($"{slot} · {c.Episodes} 话 · 最晚 {GameClock.GetDate(c.AirByWeek, state.StartYear)} 开播" +
            (c.MinTierRank > PlainMinTierRank ? $" · 至少「{TierName(state, c.MinTierRank)}」档" : string.Empty) +
            (c.MinReputation > 0 ? $" · 只找名气「{ReputationName(state, c.MinReputation)}」以上的工作室" : string.Empty));
        int prep = c.AirByWeek - state.WeekIndex - 1;
        if (def.TightPreweeks > 0 && c.Paid == 0 && prep < def.TightPreweeks)
        {
            lines.Add($"档期紧：现在立项最多只有 {Math.Max(0, prep)} 周前置。");
        }

        long advance = c.Fee * def.AdvancePermille / 1000;
        string track = c.TrackPermille > 0 && c.TrackPermille != 1000 ? $"（按贵社实绩报价 {c.TrackPermille / 10}%）" : string.Empty;
        lines.Add($"制作费 {c.Fee} 万{track}：签约付 {advance} 万，其余每播一话付一笔（约 {(c.Fee - advance) / Math.Max(1, c.Episodes)} 万）；" +
            $"赶工硬交的话只付 {def.ForcedPayPermille / 10}%，{(def.UnfinishedPayPermille == 0 ? "落下的话不付" : $"落下的话只付 {def.UnfinishedPayPermille / 10}%")}。");
        foreach (CommissionClause clause in c.Clauses)
        {
            lines.Add(clause.Kind switch
            {
                CommissionKinds.Kpi => $"对赌：{clause.Text} → 达成 +{clause.Reward} 万，没达成 −{clause.Penalty} 万",
                CommissionKinds.Floor => $"底线：{clause.Text} → 没达到扣 {clause.Penalty} 万，以后的委托方也会知道",
                _ => $"加分：{clause.Text} → +{clause.Reward} 万",
            });
        }

        lines.Add(c.SharePermille > 0
            ? $"贵社参股 {c.SharePermille / 10}%：授权费、配信、BD 周边按这个比例分给贵社，其余归制作委员会；版权归委托方（续作要等对方再来找）；加班、外包、声优片酬由贵社负担。"
            : "授权费、配信、BD 周边归制作委员会，版权归委托方（续作要等对方再来找）；加班、外包、声优片酬由贵社负担。");
        return lines;
    }

    /// <summary>条款状态（看板用）：「✓ 达成 +60万」/「✗ 没达成 −120万」/「待判」。</summary>
    public static string ClauseStatus(CommissionClause clause) => clause.Result switch
    {
        > 0 => clause.Reward > 0 ? $"✓ 达成 +{clause.Reward}万" : "✓ 达成",
        < 0 => clause.Penalty > 0 ? $"✗ 没达成 −{clause.Penalty}万" : "✗ 没达成",
        _ => clause.Timing == CommissionKinds.Premiere ? "首话播出时判" : "完结时判",
    };

    /// <summary>批量 / 测试用：按公式（不抖动）造一张委托并直接签给这部作品。</summary>
    public static Commission AttachSynthetic(GameState state, AnimeWork work, int grade, params CommissionClause[] clauses)
    {
        CommissionBalanceDef def = state.Data.Balance.Commission;
        int regular = work.Episodes.FindAll(e => e.EpisodeNo > 0).Count;
        CommissionGradeDef? gradeDef = def.Grades.Count == 0 ? null : def.Grades[Math.Min(grade, def.Grades.Count - 1)];
        int permille = gradeDef?.FeePermille ?? 1000;
        var c = new Commission
        {
            SharePermille = gradeDef?.SharePermille ?? 0,
            Id = state.NextCommissionId++,
            ClientId = def.Clients.Count > 0 ? def.Clients[0].Id : string.Empty,
            ClientName = "批量委员会",
            Grade = grade,
            Title = work.Title,
            Episodes = regular,
            AirByWeek = work.AirStartWeekIndex,
            ExpiresWeek = state.WeekIndex + 1,
            // v0.27 第 6 批：和公告板一样按成本报价——这部作品立项时的预测成本（委托方看预算表开价）× 档次利润率。
            Fee = ForecastSystem.Run(state, work.Id).Cost * def.OverheadPermille / 1000 * permille / 1000,
        };
        if (def.TrackRecord.Count > 0)
        {
            c.TrackPermille = TrackPermille(state); // v0.27：和公告板一样按实绩报价
            c.Fee = c.Fee * c.TrackPermille / 1000;
        }
        foreach (CommissionClause clause in clauses)
        {
            clause.Reward = c.Fee * clause.Reward / 1000;
            clause.Penalty = c.Fee * clause.Penalty / 1000;
            c.Clauses.Add(clause);
        }

        IpSystem.EnsureIps(state); // CreateSeason 建的作品要到下周才补 IP；先补上，才能标成委托方持有
        IpRecord? ip = state.GetIp(work.IpId);
        if (ip is not null)
        {
            ip.ClientOwned = true;
        }

        state.Commissions.Add(c);
        Sign(state, work, c);
        return c;
    }

    /// <summary>批量 / 测试用：一条对赌（Reward / Penalty 先填 ‰，AttachSynthetic 换算成万）。</summary>
    public static CommissionClause Kpi(string field, int value, int rewardPermille, int penaltyPermille, string timing = CommissionKinds.Evaluation)
    {
        var clause = new CommissionClause
        {
            TemplateId = "synthetic", Kind = CommissionKinds.Kpi, Timing = timing,
            Text = $"{field} ≥ {value}", Reward = rewardPermille, Penalty = penaltyPermille,
        };
        clause.Conditions.Add(new ConditionDef { Type = "compare", Field = field, Op = ">=", Value = value });
        return clause;
    }

    /// <summary>委托书文字合成一段（日志 / 调试）。</summary>
    public static string LetterText(GameState state, Commission c)
    {
        var sb = new StringBuilder();
        foreach (string line in Letter(state, c))
        {
            sb.AppendLine(line);
        }

        return sb.ToString();
    }
}
