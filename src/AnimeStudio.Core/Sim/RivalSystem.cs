using System;
using System.Collections.Generic;
using AnimeStudio.Core.Common;
using AnimeStudio.Core.Content;
using AnimeStudio.Core.Data;
using AnimeStudio.Core.Model;

namespace AnimeStudio.Core.Sim;

/// <summary>
/// 对手工作室模拟（v0.27，全程整数）。只模拟业界自己：玩家的任何数值都不读它（同季竞争、题材热度接入玩家见 v0.27.1）。
/// 随机数：每周由世界种子 + 周号派生一个本地 Rng（同 CommissionSystem / TalentSystem），不消耗三路随机流，不存 Rng 状态。
///
/// 每周（Simulation 最后一步）：
///   1. 发工资：人数 × salaryPerStaff × 年代成本。
///   2. 开播：强度 = 按题材加权的五维能力 + 投入档 + 波动；评价 = 强度 − evaluationOffset；
///      观众 = 人群盘子（DemographicSystem.EstimatePool，和玩家同口径）× reachCurve(评价) × 同季同主题材饱和 × 续作加成。
///   3. 播出中每周一话收入 = 观众 × revenuePerTenThousandPerEpisode ÷ 10000；播完补 BD / 商品 = 播出收入 × aftermarketCurve(评价)。
///      完结：名气滑动、主维度按评价成长 / 退步、爆款进动态。
///   4. 立项：在制作品占用人数低于产能、资金高于周薪 × 性格储备周数时按概率立项；
///      题材按 偏好 × 热度^跟风 抽，时段按偏好抽，前置 leadMin～leadMax 周，开播周对齐到季初。预算立项时付清。
/// 每季（每 12 周）：记季利润；资金为负裁员掉能力、宽裕扩招；人员流动；连续负债倒闭；骨干出走另开新社；
///   按年份新开工作室；题材热度回归、饱和、爆火；算市值（含玩家，同一公式，只读）。
/// </summary>
public static class RivalSystem
{
    public const int WeeksPerSeason = 12;

    private static readonly string[] Dims =
        { Dimensions.Script, Dimensions.Direction, Dimensions.Animation, Dimensions.Visual, Dimensions.Sound };

    public static bool Enabled(GameState state) => state.Data.Rivals.Enabled;

    public static int Season(int weekIndex) => Math.Max(0, weekIndex) / WeeksPerSeason;

    /// <summary>没有业界状态时按当前年份开局（新游戏 / 旧存档第一次推进）。</summary>
    public static void EnsureInitialized(GameState state)
    {
        if (state.Market is not null || !Enabled(state))
        {
            return;
        }

        RivalsDef rivals = state.Data.Rivals;
        var market = new RivalMarket { LastSeason = Season(state.WeekIndex) };
        state.Market = market;
        foreach (ElementDef element in state.Data.Elements)
        {
            market.Trends[element.Id] = HomeTrend(rivals.Balance, element);
        }

        int year = EraSystem.Year(state);
        var rng = WeekRng(state, -1);
        foreach (RivalStudioDef def in rivals.Studios)
        {
            if (def.Founded <= year)
            {
                Open(state, def, rng);
            }
        }

        FashionSystem.EnsureRolled(state, rng); // v0.27.2：开局这一年的潮流（立项选题会看它）

        // 开局不是空的业界：每家按产能先排好接下来几季的作品（有的马上开播）。
        foreach (RivalStudio studio in market.Studios)
        {
            int slots = Math.Max(1, WorkCapacity(state, studio) / 2); // 一半已经在做，其余按平常的立项节奏补上
            for (int i = 0; i < slots; i++)
            {
                int airSeason = Season(state.WeekIndex) + rng.Next(0, 4);
                Greenlight(state, studio, rng, airSeason * WeeksPerSeason, paid: false);
            }
        }

        SettleValues(state);
    }

    public static void RunWeek(GameState state)
    {
        EnsureInitialized(state);
        RivalMarket? market = state.Market;
        if (market is null)
        {
            return;
        }

        RivalBalanceDef b = state.Data.Rivals.Balance;
        Rng rng = WeekRng(state, state.WeekIndex);
        BackfillStudios(state, rng); // v0.27.2：旧存档的对手补熟练度、关系偏好（一次）
        FashionSystem.EnsureRolled(state, rng); // v0.27.2：每年第 1 周抽潮流
        EraNews(state);
        foreach (RivalStudio studio in market.Studios)
        {
            if (!studio.Closed)
            {
                AccrueMastery(state, studio);
                long salary = WeeklySalary(state, studio);
                Spend(studio, salary);

                // 接外包：没在做自家作品的产能位，人去给别家画原画 / 中割，收入 ≈ 工资 × subcontractPermille‰。
                // 薄利、不涨名气不涨能力，但能活——现实里小工作室大多靠这个。
                int capacity = WorkCapacity(state, studio);
                int idle = Math.Max(0, capacity - InProduction(state, studio));
                if (idle > 0)
                {
                    long income = salary * idle / capacity * b.SubcontractPermille / 1000;
                    studio.Funds += income;
                    studio.SeasonIncome += income;
                }
            }
        }

        foreach (RivalWork work in market.Works)
        {
            RivalStudio? studio = Find(market, work.StudioId);
            if (studio is null || work.Finished)
            {
                continue;
            }

            if (!work.Aired && state.WeekIndex >= work.AirStartWeek)
            {
                Premiere(state, studio, work, rng);
            }

            if (work.Aired && state.WeekIndex < work.AirEndWeek)
            {
                // 收入也随年代成本放大（否则 30 年后工资涨、收入不涨，全行业慢慢饿死；玩家那边的同一问题见 v0.27.1）。
                long paying = work.RevenueViewers > 0 ? work.RevenueViewers : work.Viewers;
                Earn(studio, work, EraSystem.Cost(state, paying * b.RevenuePerTenThousandPerEpisode / 10_000));
            }
            else if (work.Aired && state.WeekIndex >= work.AirEndWeek)
            {
                Finish(state, studio, work, rng);
            }
        }

        foreach (RivalStudio studio in market.Studios.ToArray())
        {
            if (!studio.Closed && rng.ChancePermille(b.GreenlightPermille) && CanGreenlight(state, studio))
            {
                int lead = rng.Next(Personality(state, studio).LeadMin, Personality(state, studio).LeadMax + 1);
                int airSeason = Season(state.WeekIndex + lead) + 1;
                Greenlight(state, studio, rng, airSeason * WeeksPerSeason, paid: true);
            }
        }

        CompetitionSystem.SnipeCommissions(state, rng); // v0.27 5.3：对手抢公告板上的委托

        int season = Season(state.WeekIndex);
        if (season > market.LastSeason)
        {
            market.LastSeason = season;
            SettleSeason(state, rng);
        }

        FashionSystem.SettleHegemon(state, rng); // 每季第 1 周结算上一季播完作品的霸权（hegemonDelayWeeks 已不用）
    }

    // ---- 熟练度（v0.27.2，同玩家：GenreMasterySystem） ----

    /// <summary>在制（立项了、还没开播）的作品给题材攒点：主题材 mainPointsPerWeek、副题材 subPointsPerWeek。</summary>
    private static void AccrueMastery(GameState state, RivalStudio studio)
    {
        GenreMasteryDef def = state.Data.Balance.GenreMastery;
        if (!def.Enabled)
        {
            return;
        }

        foreach (RivalWork w in state.Market!.Works)
        {
            if (w.StudioId != studio.Id || w.Aired)
            {
                continue;
            }

            for (int i = 0; i < w.ElementIds.Count; i++)
            {
                GenreMasterySystem.Ensure(studio.Mastery, w.ElementIds[i]).Points += i == 0 ? def.MainPointsPerWeek : def.SubPointsPerWeek;
            }
        }
    }

    /// <summary>作品的熟练度技能加成（主题材全额、副题材打折）。</summary>
    public static int MasteryBonus(GameState state, RivalStudio studio, IReadOnlyList<string> elementIds) =>
        GenreMasterySystem.SkillBonus(state, elementIds, id => GenreMasterySystem.Tier(state, studio, id));

    /// <summary>
    /// 开局熟练度：偏好权重最高的 masteryTopGenres 个题材（同权重按 ID），成立 ≥ veteranYears 年 3 档、≥ 一半 2 档、否则 1 档。
    /// 点数取那一档的门槛（之后照常累积）。
    /// </summary>
    private static void InitMastery(GameState state, RivalStudio studio)
    {
        GenreMasteryDef def = state.Data.Balance.GenreMastery;
        FashionDef fashion = state.Data.Rivals.Fashion;
        if (!def.Enabled || studio.Genres.Count == 0)
        {
            return;
        }

        var genres = new List<string>(studio.Genres.Keys); // 允许遍历：取出后立即排序
        genres.Sort((x, y) => studio.Genres[x] != studio.Genres[y] ? studio.Genres[y].CompareTo(studio.Genres[x]) : string.CompareOrdinal(x, y));
        int age = EraSystem.Year(state) - studio.FoundedYear;
        int tier = age >= fashion.VeteranYears ? 3 : age * 2 >= fashion.VeteranYears ? 2 : 1;
        int points = tier >= 2 ? def.Thresholds[Math.Min(tier - 2, def.Thresholds.Count - 1)] : 0;
        for (int i = 0; i < genres.Count && i < Math.Max(1, fashion.MasteryTopGenres); i++)
        {
            GenreMastery entry = GenreMasterySystem.Ensure(studio.Mastery, genres[i]);
            entry.Points = Math.Max(entry.Points, points);
        }
    }

    /// <summary>关系类型偏好：fashion.relationWeights 为底，随机挑一个 × favoriteRelationPermille‰。</summary>
    private static void InitRelations(GameState state, RivalStudio studio, Rng rng)
    {
        FashionDef fashion = state.Data.Rivals.Fashion;
        if (fashion.RelationWeights.Count == 0)
        {
            return;
        }

        CopySorted(fashion.RelationWeights, studio.Relations, qualify: false);
        string favorite = RelationIds.All[rng.Next(0, RelationIds.All.Count)];
        int w = studio.Relations.TryGetValue(favorite, out int v) ? v : 0;
        studio.Relations[favorite] = Math.Max(1, w) * fashion.FavoriteRelationPermille / 1000;
    }

    /// <summary>旧存档（v0.27.2 之前开张的对手）：没有熟练度和关系偏好的补上。</summary>
    private static void BackfillStudios(GameState state, Rng rng)
    {
        foreach (RivalStudio s in state.Market!.Studios)
        {
            if (!s.Closed && s.Mastery.Count == 0 && s.Relations.Count == 0)
            {
                InitMastery(state, s);
                InitRelations(state, s, rng);
            }
        }
    }

    // ---- 作品 ----

    private static void Premiere(GameState state, RivalStudio studio, RivalWork work, Rng rng)
    {
        RivalBalanceDef b = state.Data.Rivals.Balance;
        work.Aired = true;
        work.Strength = Strength(state, studio, work.ElementIds) + (work.BudgetPermille - 1000) / 100 * b.BudgetStrengthPer100
            + MasteryBonus(state, studio, work.ElementIds) // v0.27.2 熟练度：熟手做得好
            + rng.Next(-b.StrengthNoise, b.StrengthNoise + 1);
        // 评价是相对的（和玩家的「分数 ÷ 市场基准」同一思路）：比业界平均强多少。整体能力怎么漂，平均作品都在 C 档。
        // v0.27.2：题材饱和时偏离放大（扎堆的题材，好的更好、差的更差），同玩家 FashionSystem.Spread。
        int spread = FashionSystem.Spread(state, work.ElementIds, excludeRivalWork: work.Id);
        long delta = (long)(work.Strength - IndustrySkill(state)) * b.EvaluationScale / 1000 * (1000 + spread) / 1000;
        work.Evaluation = (int)Math.Max(5, Math.Min(98, b.EvaluationBase + delta));
        work.Viewers = Viewers(state, work);
        work.RevenueViewers = RevenueViewers(state, work);
        ChronicleSystem.RecordRival(state, ChronicleTypes.Premiere, studio, work, work.Evaluation); // v0.44 大事记
    }

    /// <summary>
    /// 算收入的观众：基准年之后的盘子增长折掉（收入另乘年代成本）；
    /// v0.27.13：再按 revenueReachCurve ÷ reachCurve 折（烂片观众多但不掏钱，弱社照样会倒）。
    /// 两样都没开 = 0（直接用 Viewers）。
    /// </summary>
    public static long RevenueViewers(GameState state, RivalWork work)
    {
        RivalBalanceDef b = state.Data.Rivals.Balance;
        int year = EraSystem.Year(state);
        bool eraScaled = b.PoolBaseYear > 0 && year != b.PoolBaseYear;
        bool paying = b.RevenueReachCurve.Count >= 2;
        if (!eraScaled && !paying)
        {
            return 0;
        }

        long viewers = work.Viewers;
        if (eraScaled)
        {
            long basePool = DemographicSystem.EstimatePool(state.Data, work.ElementIds, work.SlotId, b.PoolBaseYear);
            long pool = DemographicSystem.EstimatePool(state.Data, work.ElementIds, work.SlotId, year);
            viewers = pool <= 0 || basePool <= 0 ? viewers : viewers * basePool / pool;
        }

        if (paying)
        {
            int reach = Math.Max(1, Capacity.Interpolate(b.ReachCurve, work.Evaluation));
            viewers = viewers * Capacity.Interpolate(b.RevenueReachCurve, work.Evaluation) / reach;
        }

        return Math.Max(1, viewers);
    }

    /// <summary>
    /// 业界平均能力：在营业工作室的平均能力（不按人数加权——按人数加权会被几家大手拉高，普通工作室永远在 D 档、慢慢饿死）。
    /// </summary>
    public static int IndustrySkill(GameState state)
    {
        long sum = 0;
        int n = 0;
        foreach (RivalStudio s in state.Market!.Studios)
        {
            if (!s.Closed)
            {
                sum += AverageSkill(s);
                n++;
            }
        }

        return n == 0 ? 60 : (int)(sum / n);
    }

    /// <summary>
    /// 对手作品的首话观众 = referenceViewers × reachCurve(评价)‰ × 盘子系数 × 同季拥挤 × 同季同题材饱和 × 续作加成。
    ///   盘子系数 = √(人群盘子 ÷ referencePool)（和玩家同一套 DemographicSystem.EstimatePool；开平方压缩题材 / 时段差距，0.3～3 倍）；
    ///   v0.27.11 poolBaseYear：开平方只用在基准年的盘子上，之后的增长 × 本年盘子 ÷ 基准年盘子（线性，不封顶，同玩家）；
    ///   同季拥挤 = √(crowdReference ÷ 本季开播部数)，最多 1（新番越多，每部分到的人越少——业界总的注意力有限）。
    /// </summary>
    public static long Viewers(GameState state, RivalWork work)
    {
        RivalBalanceDef b = state.Data.Rivals.Balance;
        long viewers = (long)b.ReferenceViewers * Capacity.Interpolate(b.ReachCurve, work.Evaluation) / 1000;
        int year = EraSystem.Year(state);
        long pool = DemographicSystem.EstimatePool(state.Data, work.ElementIds, work.SlotId, year);
        if (b.PoolBaseYear > 0 && year != b.PoolBaseYear)
        {
            // v0.27.11：题材 / 时段之间的差距按基准年开平方（同旧版）；基准年之后的盘子增长按线性乘上，
            // 和玩家「盘子 × 期待」同口径——否则年代越晚、配信档海外越多，对手越吃不满盘子。
            long basePool = DemographicSystem.EstimatePool(state.Data, work.ElementIds, work.SlotId, b.PoolBaseYear);
            viewers = viewers * PoolFactor(b, basePool) / 1000;
            viewers = basePool <= 0 ? viewers : viewers * pool / basePool;
        }
        else
        {
            viewers = viewers * PoolFactor(b, pool) / 1000;
        }

        int season = Season(work.AirStartWeek);
        int sameSeason = 0;
        int sameGenre = 0;
        foreach (RivalWork other in state.Market!.Works)
        {
            if (Season(other.AirStartWeek) != season)
            {
                continue;
            }

            sameSeason++;
            if (other != work && other.ElementIds.Count > 0 && work.ElementIds.Count > 0 && other.ElementIds[0] == work.ElementIds[0])
            {
                sameGenre++;
            }
        }

        if (sameSeason > b.CrowdReference)
        {
            viewers = viewers * ISqrt((long)b.CrowdReference * 1_000_000 / sameSeason) / 1000;
        }

        // v0.27.2：同题材饱和不再统一扣观众（改为放大评价偏离，见 Premiere）；潮流题材 / 片类型进观众，同玩家的期待。
        if (FashionSystem.Enabled(state))
        {
            viewers = viewers * FashionSystem.RivalHype(state, work) / 1000;
            viewers = viewers * (1000 + FashionSystem.PoolBonus(state, work.ElementIds)) / 1000; // v0.27.3：潮流盘子，同玩家
        }
        else
        {
            for (int i = 0; i < sameGenre; i++)
            {
                viewers = viewers * (1000 - b.SaturationPermille) / 1000;
            }
        }

        if (work.SequelOf > 0)
        {
            viewers = viewers * (1000 + b.SequelViewerBonus) / 1000;
        }

        return Math.Max(1000, viewers);
    }

    /// <summary>
    /// 选时段的权重 = 本社时段偏好 × 跟涨系数（这组题材在该时段的盘子比基准年涨了多少 × slotFollowPermille，v0.27.11）：
    /// 配信 / 海外观众涨起来以后，对手也往配信档挪，不会把最大的盘子空给玩家。没开 = 原样的偏好。
    /// </summary>
    public static Dictionary<string, int> SlotWeights(GameState state, RivalStudio studio, IReadOnlyList<string> elementIds)
    {
        RivalBalanceDef b = state.Data.Rivals.Balance;
        int year = EraSystem.Year(state);
        if (b.PoolBaseYear <= 0 || b.SlotFollowPermille <= 0 || year == b.PoolBaseYear)
        {
            return studio.Slots;
        }

        var weights = new Dictionary<string, int>();
        // 本社从没做过的时段：盘子涨起来以后也会去试（权重 = slotNewWeight × 涨幅超出部分 × slotFollow）。
        foreach (BroadcastSlotDef slot in state.Data.Balance.Audience.Slots)
        {
            if (b.SlotNewWeight <= 0 || studio.Slots.ContainsKey(slot.Id))
            {
                continue;
            }

            long basePool = DemographicSystem.EstimatePool(state.Data, elementIds, slot.Id, b.PoolBaseYear);
            long pool = DemographicSystem.EstimatePool(state.Data, elementIds, slot.Id, year);
            long extra = basePool <= 0 ? 0 : pool * 1000 / basePool - 1000;
            int w = (int)Math.Min(int.MaxValue / 64, Math.Max(0, b.SlotNewWeight * extra / 1000 * b.SlotFollowPermille / 1000));
            if (w > 0)
            {
                weights[slot.Id] = w;
            }
        }

        foreach (KeyValuePair<string, int> kv in studio.Slots)
        {
            long basePool = DemographicSystem.EstimatePool(state.Data, elementIds, kv.Key, b.PoolBaseYear);
            long pool = DemographicSystem.EstimatePool(state.Data, elementIds, kv.Key, year);
            // 涨幅‰（1000 = 没涨）；跌了也照样按比例往下压，最少留 1。
            long growth = basePool <= 0 ? 1000 : pool * 1000 / basePool;
            long factor = Math.Max(100, 1000 + (growth - 1000) * b.SlotFollowPermille / 1000);
            weights[kv.Key] = (int)Math.Max(kv.Value > 0 ? 1 : 0, Math.Min(int.MaxValue / 64, kv.Value * factor / 1000));
        }

        return weights;
    }

    /// <summary>盘子系数‰ = √(盘子 ÷ referencePool)，限 0.3～3 倍；盘子 0 = 1 倍。</summary>
    private static int PoolFactor(RivalBalanceDef b, long pool) =>
        pool <= 0 ? 1000 : Math.Max(300, Math.Min(3000, ISqrt(pool * 1_000_000 / Math.Max(1, b.ReferencePool))));

    /// <summary>整数平方根（向下取整；确定性，不用浮点）。</summary>
    public static int ISqrt(long n)
    {
        if (n <= 0)
        {
            return 0;
        }

        // 整数牛顿迭代（全程不碰浮点，跨运行时逐位一致）。
        long x = n;
        long y = (x + 1) / 2;
        while (y < x)
        {
            x = y;
            y = (x + n / x) / 2;
        }

        return (int)Math.Min(int.MaxValue, x);
    }

    private static void Finish(GameState state, RivalStudio studio, RivalWork work, Rng rng)
    {
        RivalBalanceDef b = state.Data.Rivals.Balance;
        work.Finished = true;
        ChronicleSystem.RecordRival(state, ChronicleTypes.Finale, studio, work, work.Evaluation); // v0.44 大事记
        Earn(studio, work, work.Revenue * Capacity.Interpolate(b.AftermarketCurve, work.Evaluation) / 1000);
        studio.Reputation = (studio.Reputation * (1000 - b.ReputationWeight) + work.Evaluation * b.ReputationWeight) / 1000;
        studio.WorksDone++;
        studio.BestEvaluation = Math.Max(studio.BestEvaluation, work.Evaluation);
        string main = MainDimension(state, work.ElementIds);
        // 越高越难涨：概率 × (上限 − 当前) ÷ (上限 − 50)。
        int room = Math.Max(0, b.SkillMax - Skill(studio, main));
        int growChance = b.GrowthPermille * Math.Min(room, b.SkillMax - 50) / Math.Max(1, b.SkillMax - 50);
        if (work.Evaluation >= b.GrowthHighEvaluation && rng.ChancePermille(growChance))
        {
            Bump(state, studio, main, 1);
        }
        else if (work.Evaluation <= b.GrowthLowEvaluation && rng.ChancePermille(b.GrowthPermille))
        {
            Bump(state, studio, main, -1);
        }
        else if (Skill(studio, main) < IndustrySkill(state) && rng.ChancePermille(b.CatchUpPermille))
        {
            Bump(state, studio, main, 1); // 低于业界平均：边做边学、挖到有经验的人，慢慢追上来
        }

        if (work.Evaluation >= b.HitEvaluation)
        {
            studio.Hits++;
            News(state, $"{studio.Name}《{work.Title}》大热（{EventText.Grade(work.Evaluation)}，{ScoreText.Viewers(work.Viewers)}）");
        }

        // 爆款带热题材（v0.27.2 潮流启用后改由霸权重塑潮流，风向只表示供给饱和）。
        if (!FashionSystem.Enabled(state) && work.ElementIds.Count > 0 && work.Evaluation >= b.SequelMinEvaluation
            && state.Market!.Trends.TryGetValue(work.ElementIds[0], out int trend))
        {
            state.Market.Trends[work.ElementIds[0]] = Math.Min(b.TrendMax, trend + b.TrendHitBonus);
        }
    }

    /// <summary>作品强度 = 五维能力按题材权重加权（题材偏好话型的维度权重更高）。</summary>
    public static int Strength(GameState state, RivalStudio studio, IReadOnlyList<string> elementIds)
    {
        Dictionary<string, int> weights = DimensionWeights(state, elementIds);
        long sum = 0;
        long total = 0;
        foreach (string dim in Dims)
        {
            int w = weights[dim];
            sum += (long)Skill(studio, dim) * w;
            total += w;
        }

        return total == 0 ? 0 : (int)(sum / total);
    }

    /// <summary>题材的维度权重：每维基础 baseDimensionWeight，题材偏好话型的 dimensionWeights 加上去。</summary>
    public static Dictionary<string, int> DimensionWeights(GameState state, IReadOnlyList<string> elementIds)
    {
        var weights = new Dictionary<string, int>();
        foreach (string dim in Dims)
        {
            weights[dim] = state.Data.Rivals.Balance.BaseDimensionWeight;
        }

        foreach (string id in elementIds)
        {
            ElementDef? element = state.Data.GetElement(id);
            if (element is null)
            {
                continue;
            }

            foreach (string typeId in element.FavoredEpisodeTypes)
            {
                EpisodeTypeDef? type = state.Data.GetEpisodeType(typeId);
                if (type is null)
                {
                    continue;
                }

                foreach (string dim in Dims)
                {
                    if (type.DimensionWeights.TryGetValue(dim, out int w))
                    {
                        weights[dim] += w;
                    }
                }
            }
        }

        return weights;
    }

    private static string MainDimension(GameState state, IReadOnlyList<string> elementIds)
    {
        Dictionary<string, int> weights = DimensionWeights(state, elementIds);
        string best = Dims[0];
        foreach (string dim in Dims)
        {
            if (weights[dim] > weights[best])
            {
                best = dim;
            }
        }

        return best;
    }

    // ---- 立项 ----

    /// <summary>
    /// 同时能做几部：有效人数（人数 × 性格产能）÷ staffPerWork，向上取整——还有闲人就能再开一部（人少就外包多一点），
    /// 不然 13～23 人的工作室和 12 人一样只能做一部，扩招只是多发工资，中型工作室长不起来。
    /// </summary>
    public static int WorkCapacity(GameState state, RivalStudio studio)
    {
        int effective = studio.Staff * Personality(state, studio).CapacityPermille / 1000;
        int per = StaffPerWork(state);
        return Math.Max(1, (effective + per - 1) / per);
    }

    /// <summary>
    /// 一部作品要的人。v0.27.8 试过让对手也吃年代工作量：
    /// - 产能 × 工作量：对手人数封顶 140，第 30 年新番少一半、关门变多（和现实反了）；
    /// - 只有预算 × 工作量：利润被挤，新番也变少；预算和收入都 × 工作量：利润变厚，霸权 1.2 → 1.5 / 年。
    /// 对手是简化背景板，「人数」本来就含外包、分包，评价也是相对的，所以年代工作量不进对手，业界保持原样。
    /// </summary>
    public static int StaffPerWork(GameState state) => Math.Max(1, state.Data.Rivals.Balance.StaffPerWork);

    /// <summary>每话预算（万，未乘年代成本）。</summary>
    private static long BudgetPerEpisode(GameState state) => state.Data.Rivals.Balance.BudgetPerEpisode;

    public static int InProduction(GameState state, RivalStudio studio)
    {
        int n = 0;
        foreach (RivalWork w in state.Market!.Works)
        {
            if (w.StudioId == studio.Id && !w.Aired)
            {
                n++;
            }
        }

        return n;
    }

    private static bool CanGreenlight(GameState state, RivalStudio studio) =>
        InProduction(state, studio) < WorkCapacity(state, studio) && CanAfford(state, studio);

    /// <summary>钱够不够立项：储备 + 这部的预算（按 12 话估）。不然小社一立项就把自己压进负债。market 诊断也用。</summary>
    public static bool CanAfford(GameState state, RivalStudio studio)
    {
        long weekly = WeeklySalary(state, studio);
        long budget = EraSystem.Cost(state, BudgetPerEpisode(state) * 12 * Personality(state, studio).BudgetPermille / 1000 * CrewPermille(state, studio) / 1000);
        return studio.Funds >= weekly * Personality(state, studio).ReserveWeeks + budget;
    }

    /// <summary>
    /// 每部作品的班底规模‰：有效人数 ÷ 产能位 ÷ staffPerWork（封顶 1000，最低 crewMinPermille）。
    /// 人少的工作室一部作品的预算也小（更多是外包 / 小规模制作），不然 8 人的社和 140 人的社一部作品花一样的钱。
    /// </summary>
    public static int CrewPermille(GameState state, RivalStudio studio)
    {
        RivalBalanceDef b = state.Data.Rivals.Balance;
        int effective = studio.Staff * Personality(state, studio).CapacityPermille / 1000;
        int crew = effective * 1000 / Math.Max(1, WorkCapacity(state, studio)) / StaffPerWork(state);
        return Math.Max(b.CrewMinPermille, Math.Min(1000, crew));
    }

    private static void Greenlight(GameState state, RivalStudio studio, Rng rng, int airWeek, bool paid)
    {
        RivalMarket market = state.Market!;
        RivalBalanceDef b = state.Data.Rivals.Balance;
        RivalPersonalityDef personality = Personality(state, studio);
        var work = new RivalWork
        {
            Id = market.NextWorkId++,
            StudioId = studio.Id,
            GreenlitWeek = state.WeekIndex,
            AirStartWeek = Math.Max(state.WeekIndex, airWeek),
            BudgetPermille = personality.BudgetPermille,
            Episodes = rng.ChancePermille(studio.LongSeriesPermille) ? 24 : 12,
        };

        RivalWork? prequel = personality.SequelPermille > 0 && rng.ChancePermille(personality.SequelPermille) ? SequelCandidate(state, studio) : null;
        if (prequel is not null)
        {
            work.SequelOf = prequel.Id;
            work.SeasonNo = prequel.SeasonNo + 1;
            work.ElementIds.AddRange(prequel.ElementIds);
            work.SlotId = prequel.SlotId;
            work.Relation = prequel.Relation;
            work.Title = $"{BaseTitle(prequel.Title)} 第{Numeral(work.SeasonNo)}季";
        }
        else
        {
            string main = PickGenre(state, studio, rng, null);
            work.ElementIds.Add(main);
            if (state.Data.Elements.Count > 1 && rng.ChancePermille(600))
            {
                work.ElementIds.Add(PickGenre(state, studio, rng, main));
            }

            work.SlotId = PickWeighted(SlotWeights(state, studio, work.ElementIds), rng) ?? "late-night";
            work.Title = Title(state, work.ElementIds, rng);
            // v0.27.2 关系类型：按本社偏好抽（没有偏好 = 无感情线）。
            work.Relation = studio.Relations.Count > 0 ? PickWeighted(studio.Relations, rng) ?? RelationIds.Ensemble : RelationIds.Ensemble;
        }

        // v0.27.2：立项即 1 档（点数之后按在制周数攒）。
        if (state.Data.Balance.GenreMastery.Enabled)
        {
            foreach (string id in work.ElementIds)
            {
                GenreMasterySystem.Ensure(studio.Mastery, id);
            }
        }

        work.Cost = EraSystem.Cost(state, BudgetPerEpisode(state) * work.Episodes * work.BudgetPermille / 1000 * CrewPermille(state, studio) / 1000);
        if (paid)
        {
            Spend(studio, work.Cost);
        }

        market.Works.Add(work);
        if (paid)
        {
            ChronicleSystem.RecordRival(state, ChronicleTypes.Greenlit, studio, work, work.Episodes); // v0.44：开局排好的那批不记
        }
    }

    /// <summary>续作候选：本社已完结、评价 ≥ sequelMinEvaluation、还没有续作的作品里评价最高的。</summary>
    private static RivalWork? SequelCandidate(GameState state, RivalStudio studio)
    {
        RivalWork? best = null;
        foreach (RivalWork w in state.Market!.Works)
        {
            if (w.StudioId == studio.Id && w.Finished && w.Evaluation >= state.Data.Rivals.Balance.SequelMinEvaluation
                && !state.Market.Works.Exists(x => x.SequelOf == w.Id) && (best is null || w.Evaluation > best.Evaluation))
            {
                best = w;
            }
        }

        return best;
    }

    /// <summary>题材：偏好 × 热度^跟风（跟风 1000 = 偏好 × 热度 ÷ 基线；0 = 只看偏好）。</summary>
    private static string PickGenre(GameState state, RivalStudio studio, Rng rng, string? except)
    {
        RivalBalanceDef b = state.Data.Rivals.Balance;
        FashionDef fashion = state.Data.Rivals.Fashion;
        int follow = Personality(state, studio).TrendFollow;
        // v0.27.12：热度反馈的下限——专精型（150）也会躲开做烂了的题材（否则份额几乎全由预设定，机甲长期独大）。
        int heatFollow = Math.Max(follow, b.TrendFollowMin);
        long total = 0;
        var weights = new List<(string Id, long W)>();
        foreach (ElementDef element in state.Data.Elements)
        {
            // v0.34：对手不研究，按现实年份用题材（首次年份没到、或 minYear 没到的不做）。
            if (element.Id == except || !ResearchSystem.RealWorldAvailable(state, element.Id))
            {
                continue;
            }

            long w = studio.Genres.TryGetValue(element.Id, out int g) ? g : b.DefaultGenreWeight;
            int trend = state.Market!.Trends.TryGetValue(element.Id, out int t) ? t : b.TrendBase;
            // 跟风部分：权重 × (1000 + (热度 / 基线 − 1) × follow)‰
            long factor = 1000 + (long)(trend - b.TrendBase) * 1000 / Math.Max(1, b.TrendBase) * heatFollow / 1000;
            w = Math.Max(1, w * Math.Max(50, factor) / 1000);

            // v0.27.2：熟练的题材更愿意做；公告的显性潮流按跟风程度扎堆（隐性潮流对手不知道）。
            int tier = GenreMasterySystem.Tier(state, studio, element.Id);
            w = w * (1000 + tier * fashion.MasteryPickPermille) / 1000;
            if (FashionSystem.Enabled(state) && state.Market.Fashion?.Explicit == element.Id)
            {
                w = w * (1000 + (long)fashion.FollowBoost * follow / 1000) / 1000;
            }
            weights.Add((element.Id, w));
            total += w;
        }

        long roll = rng.Next(0, (int)Math.Min(int.MaxValue, Math.Max(1, total)));
        foreach ((string id, long w) in weights)
        {
            if (roll < w)
            {
                return id;
            }

            roll -= w;
        }

        return weights.Count > 0 ? weights[^1].Id : state.Data.Elements[0].Id;
    }

    // ---- 季度结算 ----

    private static void SettleSeason(GameState state, Rng rng)
    {
        RivalMarket market = state.Market!;
        RivalsDef rivals = state.Data.Rivals;
        RivalBalanceDef b = rivals.Balance;
        foreach (RivalStudio studio in market.Studios.ToArray())
        {
            if (studio.Closed)
            {
                continue;
            }

            studio.SeasonProfits.Add(studio.SeasonIncome);
            studio.SeasonIncome = 0;
            if (studio.SeasonProfits.Count > 4)
            {
                studio.SeasonProfits.RemoveAt(0);
            }

            long weekly = WeeklySalary(state, studio);
            long annual = 0;
            foreach (long p in studio.SeasonProfits)
            {
                annual += p;
            }

            if (studio.Funds < 0)
            {
                studio.DebtSeasons++;
                Cut(state, studio);
                Bump(state, studio, BestDimension(studio), -1); // 负债：骨干先走
            }
            else
            {
                studio.DebtSeasons = 0;
                if (annual < 0 && studio.Funds < weekly * b.CutReserveWeeks)
                {
                    Cut(state, studio); // 亏钱、储备见底：先裁员止血
                }
                else if (annual > 0 && studio.Funds >= weekly * b.GrowReserveWeeks && studio.Staff < b.StaffMax)
                {
                    int hire = Math.Max(1, studio.Staff * b.StaffGrowPermille / 1000);
                    Hire(state, studio, Math.Min(hire, b.StaffMax - studio.Staff)); // 赚钱、有储备：扩招
                }
            }

            if (rng.ChancePermille(b.DriftPermille))
            {
                Bump(state, studio, Dims[rng.Next(0, Dims.Length)], rng.ChancePermille(500) ? 1 : -1);
            }

            // 业界整体水平稳定在 skillAnchor 附近（行业培训、人员流动）：每维按 anchorPermille‰ 向它靠 1。
            // 否则新社、裁员、扩招稀释会让 30 年后全行业平均掉到 50，和玩家员工的技能口径对不上。
            foreach (string dim in Dims)
            {
                int v = Skill(studio, dim);
                if (v != b.SkillAnchor && rng.ChancePermille(b.AnchorPermille))
                {
                    Bump(state, studio, dim, v < b.SkillAnchor ? 1 : -1);
                }
            }

            // 顶尖人才留不住：高于 eliteSkill 的维度每季按 (当前 − eliteSkill) × eliteLossPermille‰ 掉 1（被挖、独立、退休）。
            foreach (string dim in Dims)
            {
                int over = Skill(studio, dim) - b.EliteSkill;
                if (over > 0 && rng.ChancePermille(over * b.EliteLossPermille))
                {
                    Bump(state, studio, dim, -1);
                }
            }

            // 钱多了分掉：资金超过 周薪 × surplusWeeks 的部分，每季付出 surplusPayoutPermille‰（分红 / 置业），不再滚雪球。
            long surplus = studio.Funds - weekly * b.SurplusWeeks;
            if (surplus > 0)
            {
                long payout = surplus * b.SurplusPayoutPermille / 1000;
                studio.Funds -= payout;
            }

            // 新社保护期：成立头 graceYears 年有人投钱撑着，负债照记但不倒。
            bool grace = EraSystem.Year(state) - studio.FoundedYear < b.GraceYears;
            if (!grace && studio.DebtSeasons >= b.BankruptSeasons && studio.Funds < -weekly * b.DebtWeeks)
            {
                RivalStudio? buyer = rng.ChancePermille(b.AcquirePermille) ? Buyer(state, studio) : null;
                if (buyer is not null)
                {
                    Acquire(state, buyer, studio);
                }
                else
                {
                    Close(state, studio);
                }

                continue;
            }

            string best = BestDimension(studio);
            if (Skill(studio, best) >= b.SpinOffSkill && studio.Staff >= b.StaffMin * 3 && Active(market) < b.ActiveMax
                && rng.ChancePermille(b.SpinOffPermille))
            {
                SpinOff(state, studio, best, rng);
            }
        }

        // 按年份开张；在营业太少时随机补小工作室。
        int year = EraSystem.Year(state);
        foreach (RivalStudioDef def in rivals.Studios)
        {
            if (def.Founded <= year && !market.Studios.Exists(s => s.DefId == def.Id))
            {
                RivalStudio opened = Open(state, def, rng);
                News(state, $"新工作室「{opened.Name}」成立");
                ChronicleSystem.RecordRivalStudio(state, ChronicleTypes.RivalFounded, opened); // v0.44 大事记
            }
        }

        int active = Active(market);
        if (active < b.ActiveMin || (active < b.ActiveMax && rng.ChancePermille(b.SpawnPermille)))
        {
            RivalStudio spawned = Spawn(state, rng, null, null);
            News(state, $"新工作室「{spawned.Name}」成立");
            ChronicleSystem.RecordRivalStudio(state, ChronicleTypes.RivalFounded, spawned);
        }

        SettleTrends(state, rng);
        market.PlayerFundsHistory.Add(state.Funds);
        if (market.PlayerFundsHistory.Count > 5)
        {
            market.PlayerFundsHistory.RemoveAt(0);
        }

        int keepFrom = state.WeekIndex - b.KeepWorkYears * GameClock.WeeksPerYear;
        market.Works.RemoveAll(w => w.Finished && w.AirEndWeek < keepFrom && !market.Works.Exists(x => x.SequelOf == w.Id && !x.Finished));
        ChronicleSystem.PruneRivalWorks(state); // v0.44：清掉的旧作品，大事记里也跟着删
        SettleValues(state);
    }

    /// <summary>题材热度：向基线回归；本季开播比平均多的题材降、少的升；偶尔一个题材爆火。</summary>
    private static void SettleTrends(GameState state, Rng rng)
    {
        RivalMarket market = state.Market!;
        RivalBalanceDef b = state.Data.Rivals.Balance;
        int season = Season(state.WeekIndex) - 1;
        var counts = new Dictionary<string, int>();
        int total = 0;
        foreach (RivalWork w in market.Works)
        {
            if (w.Aired && Season(w.AirStartWeek) == season)
            {
                foreach (string id in w.ElementIds)
                {
                    counts[id] = (counts.TryGetValue(id, out int c) ? c : 0) + 1;
                    total++;
                }
            }
        }

        // v0.27 5.3：玩家上一季开播的作品也算进风向（玩家扎堆做的题材同样会过气）。
        if (state.Data.Rivals.Competition.Enabled)
        {
            foreach (AnimeWork w in state.Works)
            {
                if (w.AirStartWeekIndex > 0 && Season(w.AirStartWeekIndex) == season)
                {
                    foreach (string id in w.ElementIds)
                    {
                        counts[id] = (counts.TryGetValue(id, out int c) ? c : 0) + 1;
                        total++;
                    }
                }
            }
        }

        var before = new Dictionary<string, int>(market.Trends); // v0.44 大事记：结算前后比，跨线才记
        int n = Math.Max(1, state.Data.Elements.Count);
        long homeSum = 0;
        foreach (ElementDef element in state.Data.Elements)
        {
            int home = HomeTrend(b, element);
            homeSum += home;
            int trend = market.Trends.TryGetValue(element.Id, out int t) ? t : home;
            trend += (home - trend) * b.TrendRevertPermille / 1000; // 回归各自的常态（恐龙天生冷门讨喜、异世界天生扎堆）
            int count = counts.TryGetValue(element.Id, out int c) ? c : 0;
            trend -= (count * n - total) * b.TrendSaturationPerWork / n; // 比平均多降、少升
            market.Trends[element.Id] = Math.Max(b.TrendMin, Math.Min(b.TrendMax, trend));
        }

        // 热度是相对的：整体平移回基线（爆款加成只让这个题材比别的热，不让所有题材一起涨）。
        long mean = 0;
        foreach (ElementDef element in state.Data.Elements)
        {
            mean += market.Trends[element.Id];
        }

        int shift = (int)(homeSum / n) - (int)(mean / n);
        foreach (ElementDef element in state.Data.Elements)
        {
            market.Trends[element.Id] = Math.Max(b.TrendMin, Math.Min(b.TrendMax, market.Trends[element.Id] + shift));
        }

        // 题材突然流行（v0.27.2 潮流启用后由年度潮流 / 霸权接管）。
        if (!FashionSystem.Enabled(state) && state.Data.Elements.Count > 0 && rng.ChancePermille(b.TrendBoomPermille))
        {
            ElementDef boom = state.Data.Elements[rng.Next(0, state.Data.Elements.Count)];
            market.Trends[boom.Id] = Math.Min(b.TrendMax, market.Trends[boom.Id] + b.TrendBoom);
            News(state, $"「{boom.Name}」题材突然流行起来");
        }

        ChronicleBalanceDef line = state.Data.Balance.Chronicle;
        foreach (ElementDef element in state.Data.Elements) // 按数据顺序，结果稳定
        {
            int now = market.Trends[element.Id];
            int was = before.TryGetValue(element.Id, out int w) ? w : HomeTrend(b, element);
            if (was < line.TrendHot && now >= line.TrendHot)
            {
                ChronicleSystem.RecordMarket(state, ChronicleTypes.TrendRise, element.Id, now);
            }
            else if (was > line.TrendCold && now <= line.TrendCold)
            {
                ChronicleSystem.RecordMarket(state, ChronicleTypes.TrendFall, element.Id, now);
            }
        }
    }

    // ---- 工作室开张 / 倒闭 / 出走 ----

    private static RivalStudio Open(GameState state, RivalStudioDef def, Rng rng)
    {
        RivalMarket market = state.Market!;
        var studio = new RivalStudio
        {
            Id = market.NextStudioId++,
            DefId = def.Id,
            Name = def.Name,
            FoundedYear = def.Founded,
            Personality = def.Personality,
            Staff = def.Staff,
            Funds = EraSystem.Cost(state, def.Funds),
            LongSeriesPermille = def.LongSeriesPermille,
        };
        foreach (string dim in Dims)
        {
            studio.Skills[dim] = def.Skills.TryGetValue(dim, out int v) ? v : state.Data.Rivals.Balance.HireSkill;
        }

        CopySorted(def.Genres, studio.Genres, qualify: true);
        CopySorted(def.Slots, studio.Slots, qualify: false);
        studio.Reputation = InitialReputation(studio);
        InitMastery(state, studio);
        InitRelations(state, studio, rng);
        market.Studios.Add(studio);
        return studio;
    }

    /// <summary>按键的序数顺序复制字典（不依赖字典遍历顺序，快照逐字节稳定）。</summary>
    private static void CopySorted(Dictionary<string, int> from, Dictionary<string, int> to, bool qualify)
    {
        var keys = new List<string>(from.Keys); // 允许遍历：取出后立即排序
        keys.Sort(StringComparer.Ordinal);
        foreach (string key in keys)
        {
            to[qualify ? ContentIds.Qualify(key) : key] = from[key];
        }
    }

    /// <summary>新开小工作室（按年份补位，或骨干出走：parent 不为空时继承一部分能力和偏好）。</summary>
    private static RivalStudio Spawn(GameState state, Rng rng, RivalStudio? parent, string? strongDim)
    {
        RivalMarket market = state.Market!;
        RivalsDef rivals = state.Data.Rivals;
        RivalBalanceDef b = rivals.Balance;
        var personalities = new List<string>(rivals.Personalities.Keys); // 允许遍历：取出后立即排序
        personalities.Sort(StringComparer.Ordinal);
        var studio = new RivalStudio
        {
            Id = market.NextStudioId++,
            Name = StudioName(state, rng),
            FoundedYear = EraSystem.Year(state),
            Personality = parent?.Personality ?? personalities[rng.Next(0, personalities.Count)],
            Staff = rng.Next(b.SpawnStaffMin, b.SpawnStaffMax + 1),
            Funds = EraSystem.Cost(state, b.SpawnFunds),
            LongSeriesPermille = parent?.LongSeriesPermille ?? rng.Next(0, 300),
        };
        // 新社多是有经验的人出来开的：能力在业界平均附近（spawnSkillMin～Max 是相对平均的偏移）。
        int baseSkill = IndustrySkill(state) + rng.Next(b.SpawnSkillMin, b.SpawnSkillMax + 1);
        foreach (string dim in Dims)
        {
            studio.Skills[dim] = baseSkill + rng.Next(-3, 4);
        }

        // 各有长短：一维擅长（+8～14）、一维短板（−6～10）。
        string strong = Dims[rng.Next(0, Dims.Length)];
        string weak = Dims[rng.Next(0, Dims.Length)];
        studio.Skills[strong] += rng.Next(8, 15);
        if (weak != strong)
        {
            studio.Skills[weak] -= rng.Next(6, 11);
        }

        foreach (string dim in Dims)
        {
            studio.Skills[dim] = Math.Max(b.SkillMin, Math.Min(b.SkillMax, studio.Skills[dim]));
        }

        if (parent is not null && strongDim is not null)
        {
            studio.Skills[strongDim] = Skill(parent, strongDim) - rng.Next(0, 4);
            CopySorted(parent.Genres, studio.Genres, qualify: false);
            CopySorted(parent.Slots, studio.Slots, qualify: false);
            CopySorted(parent.Relations, studio.Relations, qualify: false);

            // 出走的骨干带走手艺：母社的熟练度最多带到 2 档。
            GenreMasteryDef mastery = state.Data.Balance.GenreMastery;
            int cap = mastery.Thresholds.Count > 0 ? mastery.Thresholds[0] : 0;
            foreach (GenreMastery m in parent.Mastery)
            {
                studio.Mastery.Add(new GenreMastery { ElementId = m.ElementId, Points = Math.Min(m.Points, cap) });
            }
        }
        else
        {
            ElementDef favorite = state.Data.Elements[rng.Next(0, state.Data.Elements.Count)];
            studio.Genres[favorite.Id] = 60;
            List<BroadcastSlotDef> slots = state.Data.Balance.Audience.Slots;
            studio.Slots[slots.Count > 0 ? slots[rng.Next(0, slots.Count)].Id : "late-night"] = 100;
            InitMastery(state, studio); // 新社 1 档
            InitRelations(state, studio, rng);
        }

        studio.Reputation = InitialReputation(studio);
        market.Studios.Add(studio);
        return studio;
    }

    private static void SpinOff(GameState state, RivalStudio parent, string dim, Rng rng)
    {
        RivalStudio child = Spawn(state, rng, parent, dim);
        int moved = Math.Min(parent.Staff - state.Data.Rivals.Balance.StaffMin, child.Staff);
        parent.Staff -= Math.Max(0, moved);
        Bump(state, parent, dim, -2);
        News(state, $"{parent.Name}的{TalentSystem.DimensionName(dim)}骨干出走，成立「{child.Name}」");
        ChronicleSystem.RecordRivalStudio(state, ChronicleTypes.RivalSpinoff, child, parent.Id, parent.Name); // v0.44 大事记
    }

    /// <summary>
    /// 收购方：在营业、资金够还清对方债务后还剩 周薪 × acquireReserveWeeks、合并后人数不超上限的工作室里市值最高的（同值按 ID）。
    /// </summary>
    private static RivalStudio? Buyer(GameState state, RivalStudio target)
    {
        RivalBalanceDef b = state.Data.Rivals.Balance;
        RivalStudio? best = null;
        foreach (RivalStudio s in state.Market!.Studios)
        {
            if (s.Closed || s == target || s.Staff + target.Staff > b.StaffMax
                || s.Funds + target.Funds < WeeklySalary(state, s) * b.AcquireReserveWeeks)
            {
                continue;
            }

            if (best is null || s.MarketValue > best.MarketValue)
            {
                best = s;
            }
        }

        return best;
    }

    /// <summary>收购：人员并入（能力按人数加权）、债务和资金并入、作品库与在制作品归买方；被收购的工作室关门。</summary>
    private static void Acquire(GameState state, RivalStudio buyer, RivalStudio target)
    {
        foreach (string dim in Dims)
        {
            buyer.Skills[dim] = (Skill(buyer, dim) * buyer.Staff + Skill(target, dim) * target.Staff) / Math.Max(1, buyer.Staff + target.Staff);
        }

        buyer.Staff += target.Staff;
        buyer.Funds += target.Funds;
        buyer.WorksDone += target.WorksDone;
        buyer.Hits += target.Hits;
        foreach (GenreMastery m in target.Mastery)
        {
            GenreMastery mine = GenreMasterySystem.Ensure(buyer.Mastery, m.ElementId); // 并入对方的手艺（取高）
            mine.Points = Math.Max(mine.Points, m.Points);
        }
        foreach (RivalWork w in state.Market!.Works)
        {
            if (w.StudioId == target.Id)
            {
                w.StudioId = buyer.Id;
            }
        }

        target.Closed = true;
        target.ClosedWeek = state.WeekIndex;
        target.AcquiredBy = buyer.Id;
        target.MarketValue = 0;
        News(state, $"「{target.Name}」被{buyer.Name}收购");
        ChronicleSystem.RecordRivalStudio(state, ChronicleTypes.RivalAcquired, target, buyer.Id, buyer.Name); // v0.44 大事记
    }

    private static void Close(GameState state, RivalStudio studio)
    {
        studio.Closed = true;
        studio.ClosedWeek = state.WeekIndex;
        studio.MarketValue = 0;
        state.Market!.Works.RemoveAll(w => w.StudioId == studio.Id && !w.Aired);
        News(state, $"「{studio.Name}」资金链断裂，宣布解散");
        ChronicleSystem.RecordRivalStudio(state, ChronicleTypes.RivalClosed, studio); // v0.44 大事记
    }

    /// <summary>
    /// 扩招：新人比本社平均低 hireGap，名气高于 hireReputation 每 10 点少低 1（名气高招得到好人），
    /// 不低于 hireSkill；按人数加权并入现有能力（扩招总会稍微稀释一点）。
    /// </summary>
    private static void Hire(GameState state, RivalStudio studio, int count)
    {
        RivalBalanceDef b = state.Data.Rivals.Balance;
        if (count <= 0)
        {
            return;
        }

        foreach (string dim in Dims)
        {
            int v = Skill(studio, dim);
            int newcomer = Math.Max(b.HireSkill, v - b.HireGap + (studio.Reputation - b.HireReputation) / 10);
            studio.Skills[dim] = (v * studio.Staff + Math.Min(v, newcomer) * count) / (studio.Staff + count);
        }

        studio.Staff += count;
    }

    private static void Cut(GameState state, RivalStudio studio)
    {
        RivalBalanceDef b = state.Data.Rivals.Balance;
        int cut = Math.Max(1, studio.Staff * b.StaffCutPermille / 1000);
        studio.Staff = Math.Max(b.StaffMin, studio.Staff - cut);
    }

    // ---- 市值与分档 ----

    /// <summary>季末算所有工作室（和玩家）的市值。</summary>
    private static void SettleValues(GameState state)
    {
        foreach (RivalStudio studio in state.Market!.Studios)
        {
            if (studio.Closed)
            {
                continue;
            }

            long annual = 0;
            foreach (long p in studio.SeasonProfits)
            {
                annual += p;
            }

            if (studio.SeasonProfits.Count > 0 && studio.SeasonProfits.Count < 4)
            {
                annual = annual * 4 / studio.SeasonProfits.Count;
            }

            studio.MarketValue = Value(state, studio.Funds, studio.Staff, annual, studio.Reputation, studio.WorksDone);
            studio.ValueHistory.Add(studio.MarketValue);
            if (studio.ValueHistory.Count > 48)
            {
                studio.ValueHistory.RemoveAt(0);
            }
        }
    }

    /// <summary>
    /// 市值 = max(0, 资金) + 人数 × staffValue + 作品库（完结部数 × catalogValue）（都按年代成本）
    ///       + max(0, 近一年利润) × 倍数(名气)‰。
    /// </summary>
    public static long Value(GameState state, long funds, int staff, long annualProfit, int reputation, int worksDone)
    {
        RivalBalanceDef b = state.Data.Rivals.Balance;
        long value = Math.Max(0, funds) + staff * EraSystem.Cost(state, b.StaffValue) + worksDone * EraSystem.Cost(state, b.CatalogValue)
            + Math.Max(0, annualProfit) * Capacity.Interpolate(b.ProfitMultipleCurve, reputation) / 1000;
        return Math.Max(0, value);
    }

    /// <summary>玩家工作室的市值（同一公式，只读）：名气取最近 3 部完结作品的平均评价（没有作品按 30）。</summary>
    public static long PlayerValue(GameState state)
    {
        RivalMarket? market = state.Market;
        long annual = 0;
        if (market is not null && market.PlayerFundsHistory.Count >= 2)
        {
            int n = market.PlayerFundsHistory.Count - 1;
            annual = (market.PlayerFundsHistory[^1] - market.PlayerFundsHistory[0]) * 4 / n;
        }

        int worksDone = 0;
        foreach (AnimeWork w in state.Works)
        {
            worksDone += w.Evaluated ? 1 : 0;
        }

        return Value(state, state.Funds, state.Employees.Count, annual, PlayerReputation(state), worksDone);
    }

    public static int PlayerReputation(GameState state)
    {
        int sum = 0;
        int n = 0;
        for (int i = state.Works.Count - 1; i >= 0 && n < 3; i--)
        {
            if (state.Works[i].Evaluated)
            {
                sum += state.Works[i].Evaluation;
                n++;
            }
        }

        return n == 0 ? 30 : sum / n;
    }

    public const string TierMajor = "大手";
    public const string TierMid = "中坚";
    public const string TierNewcomer = "新锐";
    public const string TierSmall = "小作坊";

    /// <summary>一行排名：对手工作室或玩家（Studio 为 null）。</summary>
    public readonly struct Ranked
    {
        public Ranked(RivalStudio? studio, string name, long value, int rank, string tier)
        {
            Studio = studio;
            Name = name;
            Value = value;
            Rank = rank;
            Tier = tier;
        }

        public RivalStudio? Studio { get; }

        public string Name { get; }

        public long Value { get; }

        public int Rank { get; }

        public string Tier { get; }

        public bool IsPlayer => Studio is null;
    }

    /// <summary>业界排名（含玩家）：按市值降序，同值按 ID；前 majorCount 大手、再 midCount 中坚，其余按成立年数分新锐 / 小作坊。</summary>
    public static List<Ranked> Ranking(GameState state, string playerName)
    {
        var rows = new List<(RivalStudio? Studio, string Name, long Value, int FoundedYear, int Order)>();
        if (state.Market is not null)
        {
            foreach (RivalStudio s in state.Market.Studios)
            {
                if (!s.Closed)
                {
                    rows.Add((s, s.Name, s.MarketValue, s.FoundedYear, s.Id));
                }
            }
        }

        rows.Add((null, playerName, PlayerValue(state), state.StartYear, 0));
        rows.Sort((x, y) => x.Value != y.Value ? y.Value.CompareTo(x.Value) : x.Order.CompareTo(y.Order));
        RivalBalanceDef b = state.Data.Rivals.Balance;
        int year = EraSystem.Year(state);
        var result = new List<Ranked>();
        for (int i = 0; i < rows.Count; i++)
        {
            string tier = i < b.MajorCount ? TierMajor
                : i < b.MajorCount + b.MidCount ? TierMid
                : year - rows[i].FoundedYear <= b.NewcomerYears ? TierNewcomer : TierSmall;
            result.Add(new Ranked(rows[i].Studio, rows[i].Name, rows[i].Value, i + 1, tier));
        }

        return result;
    }

    /// <summary>擅长：最高的一维（显示用）。</summary>
    public static string BestDimension(RivalStudio studio)
    {
        string best = Dims[0];
        foreach (string dim in Dims)
        {
            if (Skill(studio, dim) > Skill(studio, best))
            {
                best = dim;
            }
        }

        return best;
    }

    public static int AverageSkill(RivalStudio studio)
    {
        int sum = 0;
        foreach (string dim in Dims)
        {
            sum += Skill(studio, dim);
        }

        return sum / Dims.Length;
    }

    /// <summary>本季在播的对手作品（开播季 = 当前季、已开播未完结或本周起播）。</summary>
    public static List<RivalWork> AiringThisSeason(GameState state)
    {
        var list = new List<RivalWork>();
        if (state.Market is null)
        {
            return list;
        }

        int season = Season(state.WeekIndex);
        foreach (RivalWork w in state.Market.Works)
        {
            if (w.Aired && !w.Finished && Season(w.AirStartWeek) == season)
            {
                list.Add(w);
            }
        }

        return list;
    }

    public static RivalStudio? Find(RivalMarket market, int studioId) => market.Studios.Find(s => s.Id == studioId);

    public static int Active(RivalMarket market)
    {
        int n = 0;
        foreach (RivalStudio s in market.Studios)
        {
            n += s.Closed ? 0 : 1;
        }

        return n;
    }

    // ---- 小工具 ----

    private static Rng WeekRng(GameState state, int week) =>
        new(state.WorldSeed ^ ((ulong)(uint)(week + 7) * 0xC2B2AE3D27D4EB4FUL), 9401);

    /// <summary>每周工资 = 人数 × 年薪（年代成本）÷ 48。</summary>
    public static long WeeklySalary(GameState state, RivalStudio studio) =>
        studio.Staff * EraSystem.Cost(state, state.Data.Rivals.Balance.YearlySalaryPerStaff) / GameClock.WeeksPerYear;

    /// <summary>题材的常态热度（风向回归的目标）：rare → trendRare，saturated → trendSaturated，其余 trendBase。</summary>
    public static int HomeTrend(RivalBalanceDef b, ElementDef element) =>
        element.Tags.Contains("rare") ? b.TrendRare : element.Tags.Contains("saturated") ? b.TrendSaturated : b.TrendBase;

    private static RivalPersonalityDef Personality(GameState state, RivalStudio studio) =>
        state.Data.Rivals.Personalities.TryGetValue(studio.Personality, out RivalPersonalityDef? p) ? p : new RivalPersonalityDef();

    private static int Skill(RivalStudio studio, string dim) => studio.Skills.TryGetValue(dim, out int v) ? v : 0;

    private static void Bump(GameState state, RivalStudio studio, string dim, int delta)
    {
        RivalBalanceDef b = state.Data.Rivals.Balance;
        studio.Skills[dim] = Math.Max(b.SkillMin, Math.Min(b.SkillMax, Skill(studio, dim) + delta));
    }

    private static int InitialReputation(RivalStudio studio) => Math.Max(10, Math.Min(90, AverageSkill(studio) - 15));

    private static void Spend(RivalStudio studio, long amount)
    {
        studio.Funds -= amount;
        studio.SeasonIncome -= amount;
    }

    private static void Earn(RivalStudio studio, RivalWork work, long amount)
    {
        studio.Funds += amount;
        studio.SeasonIncome += amount;
        work.Revenue += amount;
    }

    /// <summary>v0.27.8：每 5 年的第 1 周报一次年代工作量（「每话张数比 5 年前多了 N%」），让玩家知道成本为什么在涨。</summary>
    private static void EraNews(GameState state)
    {
        TalentBalanceDef t = state.Data.Balance.Talent;
        int year = EraSystem.Year(state);
        if (t.WorkloadYearGrowth <= 0 || year <= t.EraAnchorYear || (year - t.EraAnchorYear) % 5 != 0
            || GameClock.GetDate(state.WeekIndex, state.StartYear) is not { Month: 1, WeekOfMonth: 1 })
        {
            return;
        }

        int now = EraSystem.WorkloadFactor(state);
        int before = EraSystem.Compound(t.EraAnchorYear, year - 5, t.WorkloadYearGrowth);
        News(state, $"业界：{year}年每话平均作画张数比 5 年前多了 {(now - before) * 100 / Math.Max(1, before)}%，制作费跟着水涨船高");
    }

    /// <summary>加一条业界动态（CompetitionSystem 也用）。</summary>
    public static void AddNews(GameState state, string text) => News(state, text);

    private static void News(GameState state, string text)
    {
        RivalMarket market = state.Market!;
        market.News.Add(new RivalNews { WeekIndex = state.WeekIndex, Text = text });
        int keep = state.Data.Rivals.Balance.NewsKeep;
        if (market.News.Count > keep)
        {
            market.News.RemoveRange(0, market.News.Count - keep);
        }
    }

    private static string? PickWeighted(Dictionary<string, int> weights, Rng rng)
    {
        var keys = new List<string>(weights.Keys); // 允许遍历：取出后立即排序
        keys.Sort(StringComparer.Ordinal);
        int total = 0;
        foreach (string k in keys)
        {
            total += Math.Max(0, weights[k]);
        }

        if (total <= 0)
        {
            return null;
        }

        int roll = rng.Next(0, total);
        foreach (string k in keys)
        {
            int w = Math.Max(0, weights[k]);
            if (roll < w)
            {
                return k;
            }

            roll -= w;
        }

        return keys[^1];
    }

    private static string Title(GameState state, List<string> elementIds, Rng rng)
    {
        RivalNamesDef names = state.Data.Rivals.Names;
        for (int attempt = 0; attempt < 8; attempt++)
        {
            string g = GenreWord(names, elementIds, rng);
            string c = names.CommonWords[rng.Next(0, names.CommonWords.Count)];
            string title = names.TitlePatterns[rng.Next(0, names.TitlePatterns.Count)].Replace("{g}", g).Replace("{c}", c);
            if (!state.Market!.Works.Exists(w => w.Title == title))
            {
                return title;
            }
        }

        return $"{GenreWord(names, elementIds, rng)}{names.CommonWords[rng.Next(0, names.CommonWords.Count)]}{state.Market!.NextWorkId}";
    }

    private static string GenreWord(RivalNamesDef names, List<string> elementIds, Rng rng)
    {
        foreach (string id in elementIds)
        {
            string key = id.IndexOf(':') >= 0 ? id.Substring(id.IndexOf(':') + 1) : id;
            if ((names.GenreWords.TryGetValue(id, out List<string>? words) || names.GenreWords.TryGetValue(key, out words)) && words.Count > 0)
            {
                return words[rng.Next(0, words.Count)];
            }
        }

        return names.CommonWords[rng.Next(0, names.CommonWords.Count)];
    }

    private static string StudioName(GameState state, Rng rng)
    {
        RivalNamesDef names = state.Data.Rivals.Names;
        for (int attempt = 0; attempt < 12; attempt++)
        {
            string name = names.StudioPrefixes[rng.Next(0, names.StudioPrefixes.Count)] + names.StudioSuffixes[rng.Next(0, names.StudioSuffixes.Count)];
            if (!state.Market!.Studios.Exists(s => s.Name == name))
            {
                return name;
            }
        }

        return names.StudioPrefixes[rng.Next(0, names.StudioPrefixes.Count)] + names.StudioSuffixes[rng.Next(0, names.StudioSuffixes.Count)] + state.Market!.NextStudioId;
    }

    private static string BaseTitle(string title)
    {
        int i = title.IndexOf(" 第", StringComparison.Ordinal);
        return i > 0 ? title.Substring(0, i) : title;
    }

    private static string Numeral(int n) => n switch
    {
        2 => "二",
        3 => "三",
        4 => "四",
        5 => "五",
        6 => "六",
        7 => "七",
        8 => "八",
        9 => "九",
        _ => n.ToString(),
    };
}
