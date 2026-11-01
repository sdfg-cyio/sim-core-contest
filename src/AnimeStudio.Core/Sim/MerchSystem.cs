using System;
using System.Collections.Generic;
using AnimeStudio.Core.Common;
using AnimeStudio.Core.Data;
using AnimeStudio.Core.Model;

namespace AnimeStudio.Core.Sim;

/// <summary>
/// 周边（v0.41，docs/设计稿/新部门设计.md 第五节；参数 balance.merch、题材加成 merch_genres.json）。不模拟生产和售卖流程，商品「从货架上长出来」，只算盈利。
/// 前提：周边一切都要市场部（没有市场部只有 BD）；只有自主出资的作品挂的 IP 能出（承包作品的 IP 归委托方）。
/// 开线（OpenMerchLineCommand）：选类、印什么、底本（唱片 / 出版）、数量、售价（参考价 × [priceMin, priceMax]‰，参考价 × 年代成本）；
///   一次付清 开线费 + 数量 × 单件成本；锁定 lockWeeks 周（数量、价格不能改，卖爆了只能怪自己定少了），之后可追加或改价（再锁一期），关线不退钱。
/// 需求（这条线一共能卖多少件，按当前状态现算）= 买家盘子 × 覆盖‰ × 吸引力‰ × (1 + 题材加成‰) × 价格因子‰ × 年代‰ ÷ 钱包分摊‰：
///   买家盘子 = (IP 动画粉丝 + 还没完结作品的当前观众 × airingPoolPermille) × 周边付费意愿（最新一部的观众构成，merchSpend）；
///   吸引力：印人物 = 人气 ÷ referencePopularity；人物 × 人物 = 两人平均 + 官方 CP / CP 之争 pairCpBonus；印题材 = 按 IP 评级；人物 + 题材 = 各一半；
///     唱片 / 出版再 × 底本作品那一维质量 ÷ referenceQuality，唱片另加 原创配乐 / 神曲（SoundtrackPermille）、角色歌（Character.RecordBonus）；
///   价格因子 = (参考价 ÷ 售价)^(弹性 ÷ 1000)；年代：eraFromYear 那年各类按 eraStart，到 eraToYear 线性回到 1000；
///   钱包分摊 = 1000 + Σ 同 IP 其他在售线（同类同对象 / 同类不同对象 / 不同类 三层重叠）。
/// 每周卖出 = min(库存, (需求 − 这个组合已经卖掉的) × weeklyPacePermille‰，至少 1)；收入（日元）攒够 1 万进资金。
/// 不抽随机数；没有在售线时什么都不做。
/// </summary>
public static class MerchSystem
{
    private static MerchBalanceDef B(GameState state) => state.Data.Balance.Merch;

    // ---- 前提 ----

    /// <summary>市场部在岗人数（休假不算）。</summary>
    public static int Marketers(GameState state) =>
        state.Employees.FindAll(e => e.LeaveWeeks <= 0 && CoverageSystem.IsKind(state, state.GetTeam(e.TeamId), CoverageSystem.Market)).Count;

    public static bool HasMarketDepartment(GameState state) => state.Teams.Exists(t => CoverageSystem.IsKind(state, t, CoverageSystem.Market));

    /// <summary>同时在售线数上限 = 市场部在岗人数 × linesPerMarketer。</summary>
    public static int LineCap(GameState state) => Marketers(state) * B(state).LinesPerMarketer;

    public static List<MerchLine> OpenLines(GameState state) => state.MerchLines.FindAll(l => !l.Closed);

    public static List<MerchLine> LinesOf(GameState state, int ipId) => state.MerchLines.FindAll(l => l.IpId == ipId);

    /// <summary>这个 IP 能出周边：不归委托方，且有自主出资、已开播的作品。不能 = 原因。</summary>
    public static string? IpError(GameState state, IpRecord? ip)
    {
        if (ip is null)
        {
            return "没有这个 IP。";
        }

        if (ip.ClientOwned)
        {
            return $"「{ip.Name}」的 IP 归委托方，我们不能出周边。";
        }

        bool aired = state.Works.Exists(w => w.IpId == ip.Id && w.Commission is null && w.PremiereViewers > 0);
        return aired ? null : $"「{ip.Name}」还没有我们自己出资、已经开播的作品。";
    }

    /// <summary>能出周边的 IP（界面列表）。</summary>
    public static List<IpRecord> EligibleIps(GameState state) => state.Ips.FindAll(ip => IpError(state, ip) is null);

    // ---- 价格 ----

    /// <summary>参考价（日元）= 2003 年价格 × 年代成本。</summary>
    public static int ReferencePrice(GameState state, MerchKindDef kind) => (int)Math.Max(1, (long)kind.Price * EraSystem.CostFactor(state) / 1000);

    public static (int Min, int Max) PriceRange(GameState state, MerchKindDef kind)
    {
        int reference = ReferencePrice(state, kind);
        return ((int)Math.Max(1, (long)reference * B(state).PriceMinPermille / 1000), (int)((long)reference * B(state).PriceMaxPermille / 1000));
    }

    /// <summary>单件成本（日元）= 参考价 × unitCostPermille。</summary>
    public static long UnitCostYen(GameState state, MerchKindDef kind) => (long)ReferencePrice(state, kind) * B(state).UnitCostPermille / 1000;

    /// <summary>做 quantity 件的成本（万，向上取整）。</summary>
    public static long GoodsCost(GameState state, MerchKindDef kind, int quantity) => (UnitCostYen(state, kind) * quantity + 9_999) / 10_000;

    /// <summary>开线总价（万）= 开线费 × 年代成本 + 数量 × 单件成本。</summary>
    public static long OpenCost(GameState state, MerchKindDef kind, int quantity) => EraSystem.Cost(state, kind.OpenFee) + GoodsCost(state, kind, quantity);

    // ---- 开线 / 追加 / 改价 / 关线 ----

    public static string? ValidateOpen(GameState state, MerchLine draft, int quantity)
    {
        if (!HasMarketDepartment(state))
        {
            return "出周边要先有市场部（没有市场部时只有 BD）。";
        }

        if (OpenLines(state).Count >= LineCap(state))
        {
            return $"在售的线满了（{LineCap(state)} 条：每名在岗市场员工管 {B(state).LinesPerMarketer} 条）。";
        }

        IpRecord? ip = state.GetIp(draft.IpId);
        string? ipError = IpError(state, ip);
        if (ipError is not null)
        {
            return ipError;
        }

        MerchKindDef? kind = state.Data.GetMerchKind(draft.Kind);
        if (kind is null)
        {
            return $"没有这类周边：{draft.Kind}";
        }

        if (!kind.Targets.Contains(draft.Target))
        {
            return $"{kind.Name}不能印这个（可以印：{string.Join("、", kind.Targets.ConvertAll(TargetName))}）。";
        }

        string? targetError = TargetError(state, ip!, kind, draft);
        if (targetError is not null)
        {
            return targetError;
        }

        (int min, int max) = PriceRange(state, kind);
        if (draft.Price < min || draft.Price > max)
        {
            return $"售价要在 {min}～{max} 日元之间（参考价 {ReferencePrice(state, kind)} 日元的 {B(state).PriceMinPermille / 10}%～{B(state).PriceMaxPermille / 10}%）。";
        }

        if (quantity <= 0 || quantity > B(state).MaxQuantity)
        {
            return $"数量要在 1～{B(state).MaxQuantity} 件之间。";
        }

        return BankSystem.CanSpend(state, OpenCost(state, kind, quantity), "开周边线");
    }

    private static string? TargetError(GameState state, IpRecord ip, MerchKindDef kind, MerchLine d)
    {
        int needCharacters = d.Target switch
        {
            MerchTargets.Character or MerchTargets.CharacterElement => 1,
            MerchTargets.Pair => 2,
            _ => 0,
        };
        if (d.CharacterIds.Count != needCharacters)
        {
            return needCharacters == 0 ? "这种印法不印人物。" : $"要选 {needCharacters} 个角色。";
        }

        foreach (int id in d.CharacterIds)
        {
            Character? c = state.GetCharacter(id);
            if (c is null || c.IpId != ip.Id)
            {
                return "角色不属于这个 IP。";
            }
        }

        if (needCharacters == 2 && d.CharacterIds[0] == d.CharacterIds[1])
        {
            return "人物 × 人物要选两个不同的角色。";
        }

        bool needElement = d.Target is MerchTargets.Element or MerchTargets.CharacterElement;
        if (needElement != (d.ElementId.Length > 0))
        {
            return needElement ? "要选印哪个题材。" : "这种印法不印题材。";
        }

        if (needElement && !ip.ElementIds.Contains(d.ElementId))
        {
            return "只能印这个 IP 的题材。";
        }

        if (kind.BaseDimension.Length > 0)
        {
            AnimeWork? work = state.Works.Find(w => w.Id == d.BaseWorkId);
            if (work is null || work.IpId != ip.Id || AiredQuality(work, kind.BaseDimension) < 0)
            {
                return $"{kind.Name}要从这个 IP 已经播出的作品里选一部当底本。";
            }
        }
        else if (d.BaseWorkId != 0)
        {
            return $"{kind.Name}不要底本。";
        }

        return null;
    }

    public static MerchLine Open(GameState state, MerchLine draft, int quantity)
    {
        string? error = ValidateOpen(state, draft, quantity);
        if (error is not null)
        {
            throw new ArgumentException(error);
        }

        MerchKindDef kind = state.Data.GetMerchKind(draft.Kind)!;
        long cost = OpenCost(state, kind, quantity);
        var line = new MerchLine
        {
            Id = state.NextMerchLineId++,
            IpId = draft.IpId,
            Kind = draft.Kind,
            Target = draft.Target,
            ElementId = draft.ElementId,
            BaseWorkId = draft.BaseWorkId,
            Price = draft.Price,
            Produced = quantity,
            OpenedWeek = state.WeekIndex,
            LockedUntilWeek = state.WeekIndex + B(state).LockWeeks,
            Cost = cost,
        };
        line.CharacterIds.AddRange(draft.CharacterIds);
        state.Funds -= cost;
        state.MerchLines.Add(line);
        state.PendingEvents.Add(new MerchLineOpenedEvent(state.WeekIndex, line.Id, state.GetIp(line.IpId)!.Name, LineName(state, line), quantity, line.Price, cost));
        return line;
    }

    private static MerchLine? Find(GameState state, int lineId) => state.MerchLines.Find(l => l.Id == lineId && !l.Closed);

    public static string? ValidateChange(GameState state, int lineId, int addQuantity, int newPrice)
    {
        MerchLine? line = Find(state, lineId);
        if (line is null)
        {
            return "没有这条在售的线。";
        }

        if (state.WeekIndex < line.LockedUntilWeek)
        {
            return $"还在锁定期（W{line.LockedUntilWeek} 起才能追加或改价）。";
        }

        MerchKindDef? kind = state.Data.GetMerchKind(line.Kind);
        if (kind is null)
        {
            return "这类周边已经没有了。";
        }

        if (addQuantity < 0 || (long)line.Produced + addQuantity > B(state).MaxQuantity)
        {
            return $"累计数量不能超过 {B(state).MaxQuantity} 件。";
        }

        if (newPrice != 0)
        {
            (int min, int max) = PriceRange(state, kind);
            if (newPrice < min || newPrice > max)
            {
                return $"售价要在 {min}～{max} 日元之间。";
            }
        }

        if (addQuantity == 0 && (newPrice == 0 || newPrice == line.Price))
        {
            return "没有改动。";
        }

        return addQuantity > 0 ? BankSystem.CanSpend(state, GoodsCost(state, kind, addQuantity), "追加周边") : null;
    }

    /// <summary>锁定期过后追加数量 / 改价（newPrice = 0 不改价）：付追加件数的成本，再锁一期。</summary>
    public static void Change(GameState state, int lineId, int addQuantity, int newPrice)
    {
        string? error = ValidateChange(state, lineId, addQuantity, newPrice);
        if (error is not null)
        {
            throw new ArgumentException(error);
        }

        MerchLine line = Find(state, lineId)!;
        if (addQuantity > 0)
        {
            long cost = GoodsCost(state, state.Data.GetMerchKind(line.Kind)!, addQuantity);
            state.Funds -= cost;
            line.Cost += cost;
            line.Produced += addQuantity;
        }

        if (newPrice != 0)
        {
            line.Price = newPrice;
        }

        line.LockedUntilWeek = state.WeekIndex + B(state).LockWeeks;
    }

    /// <summary>关线（随时可以，不退钱）：没卖完的件数成本亏掉。</summary>
    public static void Close(GameState state, int lineId)
    {
        MerchLine line = Find(state, lineId) ?? throw new ArgumentException("没有这条在售的线。");
        line.Closed = true;
        state.PendingEvents.Add(new MerchLineClosedEvent(state.WeekIndex, line.Id, state.GetIp(line.IpId)?.Name ?? string.Empty, LineName(state, line), line.Stock, line.Revenue - line.Cost));
    }

    // ---- 每周 ----

    public static void RunWeek(GameState state)
    {
        List<MerchLine> open = OpenLines(state);
        if (open.Count == 0)
        {
            return;
        }

        int units = 0;
        long revenue = 0;
        int selling = 0;
        foreach (MerchLine line in open)
        {
            if (line.Stock <= 0)
            {
                continue;
            }

            int sold = WeeklySales(state, line);
            if (sold <= 0)
            {
                continue;
            }

            line.Sold += sold;
            long yen = line.YenCarry + (long)sold * line.Price;
            long wan = yen / 10_000;
            line.YenCarry = yen % 10_000;
            line.Revenue += wan;
            revenue += wan;
            units += sold;
            selling++;
            if (line.Stock <= 0)
            {
                state.PendingEvents.Add(new MerchSoldOutEvent(state.WeekIndex, line.Id, state.GetIp(line.IpId)?.Name ?? string.Empty, LineName(state, line), state.WeekIndex < line.LockedUntilWeek));
            }
        }

        if (units > 0)
        {
            state.Funds += revenue;
            state.PendingEvents.Add(new MerchSalesEvent(state.WeekIndex, units, revenue, selling));
        }
    }

    /// <summary>这条线这周卖几件 = min(库存, (需求 − 这个组合已经卖掉的) × weeklyPacePermille‰，至少 1)。</summary>
    public static int WeeklySales(GameState state, MerchLine line)
    {
        long left = Demand(state, line) - SoldOfCombo(state, line);
        if (left <= 0 || line.Stock <= 0)
        {
            return 0;
        }

        long pace = Math.Max(1, left * B(state).WeeklyPacePermille / 1000);
        return (int)Math.Min(line.Stock, pace);
    }

    /// <summary>同一 IP、同类、同对象的线（含已关的）一共卖掉多少件：关了重开不会重新长出买家。</summary>
    public static long SoldOfCombo(GameState state, MerchLine line)
    {
        long sum = 0;
        foreach (MerchLine l in state.MerchLines)
        {
            if (l.IpId == line.IpId && l.Kind == line.Kind && SameTarget(l, line))
            {
                sum += l.Sold;
            }
        }

        return sum;
    }

    /// <summary>预计锁定期内卖多少件（不改状态，开线界面用）：按现在的需求逐周推 lockWeeks 周。line 可以是还没开的草稿。</summary>
    public static int ForecastUnits(GameState state, MerchLine line, int quantity)
    {
        long demand = Demand(state, line);
        long sold = SoldOfCombo(state, line);
        long total = 0;
        for (int w = 0; w < Math.Max(1, B(state).LockWeeks) && total < quantity; w++)
        {
            long left = demand - sold - total;
            if (left <= 0)
            {
                break;
            }

            total += Math.Min(quantity - total, Math.Max(1, left * B(state).WeeklyPacePermille / 1000));
        }

        return (int)total;
    }

    /// <summary>「这个价预计卖多少件」的区间（市场部覆盖率越高越窄，见 MarketSystem.Range）。</summary>
    public static (long Min, long Max) ForecastRange(GameState state, MerchLine line, int quantity)
    {
        (long min, long max) = MarketSystem.Range(state, ForecastUnits(state, line, quantity), ComboKey(line));
        return (Math.Min(min, quantity), Math.Min(max, quantity));
    }

    private static long ComboKey(MerchLine line)
    {
        long key = line.IpId * 131L + (line.Kind.Length > 0 ? line.Kind[0] : 0);
        foreach (int c in line.CharacterIds)
        {
            key = key * 31 + c;
        }

        foreach (char ch in line.ElementId)
        {
            key = key * 31 + ch;
        }

        return key * 31 + line.Price;
    }

    // ---- 需求 ----

    /// <summary>这条线一共能卖多少件（按当前状态现算）。</summary>
    public static long Demand(GameState state, MerchLine line)
    {
        MerchKindDef? kind = state.Data.GetMerchKind(line.Kind);
        IpRecord? ip = state.GetIp(line.IpId);
        if (kind is null || ip is null)
        {
            return 0;
        }

        long d = BuyerPool(state, ip);
        d = d * kind.Reach / 1000;
        d = d * Attraction(state, ip, kind, line) / 1000;
        d = d * (1000 + GenreBonus(state, ip, kind, line)) / 1000;
        d = d * PriceFactor(kind, ReferencePrice(state, kind), line.Price) / 1000;
        d = d * EraPermille(state, kind) / 1000;
        return d * 1000 / Wallet(state, line);
    }

    /// <summary>买家盘子（人）= (IP 动画粉丝 + 没完结作品的当前观众 × airingPoolPermille) × 最新一部的周边付费意愿。</summary>
    public static long BuyerPool(GameState state, IpRecord ip)
    {
        long pool = ip.Fans;
        AnimeWork? latest = null;
        foreach (AnimeWork w in state.Works)
        {
            if (w.IpId != ip.Id || w.PremiereViewers <= 0)
            {
                continue;
            }

            if (!w.Evaluated)
            {
                pool += w.Viewers * B(state).AiringPoolPermille / 1000;
            }

            latest = latest is null || w.Id > latest.Id ? w : latest;
        }

        int spend = latest is null ? 1000 : DemographicSystem.SpendPermille(state, latest, merch: true);
        return pool * spend / 1000;
    }

    /// <summary>吸引力‰（1000 = 刚好按 reach 卖）。</summary>
    public static int Attraction(GameState state, IpRecord ip, MerchKindDef kind, MerchLine line)
    {
        MerchBalanceDef b = B(state);
        long a = line.Target switch
        {
            MerchTargets.Character => CharacterAttraction(state, line.CharacterIds[0]),
            MerchTargets.Pair => (CharacterAttraction(state, line.CharacterIds[0]) + CharacterAttraction(state, line.CharacterIds[1])) / 2
                + (IsCp(state, line.CharacterIds[0], line.CharacterIds[1]) ? b.PairCpBonus : 0),
            MerchTargets.Element => ElementAttraction(state, ip),
            MerchTargets.CharacterElement => (CharacterAttraction(state, line.CharacterIds[0]) + ElementAttraction(state, ip)) / 2,
            _ => 1000,
        };

        if (kind.BaseDimension.Length > 0)
        {
            AnimeWork? work = state.Works.Find(w => w.Id == line.BaseWorkId);
            int quality = work is null ? 0 : Math.Max(0, AiredQuality(work, kind.BaseDimension));
            a = a * quality * 1000 / Math.Max(1, b.ReferenceQuality) / 1000;
            if (work is not null && line.Target == MerchTargets.Work)
            {
                a = a * (1000 + RecordBonus(state, work)) / 1000;
            }
        }

        return (int)Math.Min(b.MaxAttraction, Math.Max(0, a));
    }

    private static int CharacterAttraction(GameState state, int characterId)
    {
        Character? c = state.GetCharacter(characterId);
        return c is null ? 0 : (int)Math.Min(B(state).MaxAttraction, (long)c.Popularity * 1000 / Math.Max(1, B(state).ReferencePopularity));
    }

    private static int ElementAttraction(GameState state, IpRecord ip)
    {
        List<int> table = B(state).ElementByRating;
        if (table.Count == 0)
        {
            return 1000;
        }

        int rating = IpSystem.Rating(state.Data.Balance, ip.Fans);
        return table[Math.Min(rating, table.Count - 1)];
    }

    /// <summary>官方 CP，或两人在 CP 之争里互为对象。</summary>
    public static bool IsCp(GameState state, int a, int b)
    {
        Character? ca = state.GetCharacter(a);
        if (ca is null)
        {
            return false;
        }

        return CpSystem.OfficialPartner(state, ca) == b || CpSystem.DisputeRivals(state, ca).Contains(b);
    }

    /// <summary>唱片线：原创配乐 / 神曲（底本作品的 SoundtrackPermille + 神曲数 × godSongSoundtrack）+ 演员表里角色的角色歌（RecordBonus）。</summary>
    public static int RecordBonus(GameState state, AnimeWork work)
    {
        int godSongs = work.Episodes.FindAll(e => e.EpisodeNo > 0 && e.GodSong).Count;
        long bonus = work.SoundtrackPermille + (long)godSongs * state.Data.Balance.Department.GodSongSoundtrack;
        foreach (CastMember m in work.Cast)
        {
            bonus += state.GetCharacter(m.CharacterId)?.RecordBonus ?? 0;
        }

        return (int)Math.Min(10_000, bonus);
    }

    /// <summary>底本作品已播正片的那一维平均质量（0～100）；没播过 = −1。</summary>
    public static int AiredQuality(AnimeWork work, string dimension)
    {
        int index = ((IList<string>)Dimensions.All).IndexOf(dimension);
        long sum = 0;
        int n = 0;
        foreach (Episode e in work.Episodes)
        {
            if (e.EpisodeNo > 0 && e.DeliveryStatus == DeliveryStatus.Aired && index >= 0 && index < e.Quality.Count)
            {
                sum += e.Quality[index];
                n++;
            }
        }

        return n == 0 ? -1 : (int)(sum / n);
    }

    /// <summary>题材加成‰（IP 主题材，merch_genres.json）：类在「适合周边」里 + suitableBonus；印法对上「印法偏好」+ printBonus。只加不减。</summary>
    public static int GenreBonus(GameState state, IpRecord ip, MerchKindDef kind, MerchLine line)
    {
        MerchGenreDef? g = ip.ElementIds.Count > 0 ? state.Data.GetMerchGenre(ip.ElementIds[0]) : null;
        if (g is null)
        {
            return 0;
        }

        int bonus = g.Kinds.Contains(kind.Id) ? B(state).SuitableBonus : 0;
        string print = line.Target == MerchTargets.Pair ? MerchTargets.Character : line.Target;
        return bonus + (g.Print == print ? B(state).PrintBonus : 0);
    }

    /// <summary>价格因子‰ = (参考价 ÷ 售价)^(弹性 ÷ 1000)：整数部分连乘，小数部分在 1 次方和 0.5 次方（平方根）之间按比例插值。</summary>
    public static int PriceFactor(MerchKindDef kind, int reference, int price)
    {
        if (price <= 0)
        {
            return 0;
        }

        long ratio = (long)reference * 1000 / price;
        long result = 1000;
        int e = kind.Elasticity;
        for (; e >= 1000; e -= 1000)
        {
            result = result * ratio / 1000;
        }

        if (e > 0)
        {
            long root = ISqrt(ratio * 1000);
            long partial = e >= 500
                ? root + (ratio - root) * (e - 500) / 500
                : 1000 + (root - 1000) * e / 500;
            result = result * partial / 1000;
        }

        return (int)Math.Min(100_000, Math.Max(0, result));
    }

    /// <summary>整数平方根（向下取整，牛顿迭代）。</summary>
    private static long ISqrt(long n)
    {
        if (n <= 0)
        {
            return 0;
        }

        long x = n;
        long y = (x + 1) / 2;
        while (y < x)
        {
            x = y;
            y = (x + n / x) / 2;
        }

        return x;
    }

    /// <summary>年代系数‰：eraFromYear 那年 = eraStart，到 eraToYear 线性回到 1000（eraStart = 0 不变）。</summary>
    public static int EraPermille(GameState state, MerchKindDef kind)
    {
        if (kind.EraStart <= 0)
        {
            return 1000;
        }

        MerchBalanceDef b = B(state);
        int year = EraSystem.Year(state);
        if (year <= b.EraFromYear)
        {
            return kind.EraStart;
        }

        if (year >= b.EraToYear || b.EraToYear <= b.EraFromYear)
        {
            return 1000;
        }

        return kind.EraStart + (1000 - kind.EraStart) * (year - b.EraFromYear) / (b.EraToYear - b.EraFromYear);
    }

    /// <summary>钱包分摊‰ = 1000 + Σ 同 IP 其他在售线的重叠（同类同对象 / 同类不同对象 / 不同类）。</summary>
    public static int Wallet(GameState state, MerchLine line)
    {
        MerchBalanceDef b = B(state);
        long w = 1000;
        foreach (MerchLine other in state.MerchLines)
        {
            if (other.Closed || other.IpId != line.IpId || (line.Id != 0 && other.Id == line.Id))
            {
                continue;
            }

            w += other.Kind != line.Kind ? b.OverlapOtherKind : SameTarget(other, line) ? b.OverlapSameTarget : b.OverlapSameKind;
        }

        return (int)Math.Min(1_000_000, w);
    }

    private static bool SameTarget(MerchLine a, MerchLine b)
    {
        if (a.Target != b.Target || a.ElementId != b.ElementId || a.BaseWorkId != b.BaseWorkId || a.CharacterIds.Count != b.CharacterIds.Count)
        {
            return false;
        }

        var x = new List<int>(a.CharacterIds);
        var y = new List<int>(b.CharacterIds);
        x.Sort();
        y.Sort();
        for (int i = 0; i < x.Count; i++)
        {
            if (x[i] != y[i])
            {
                return false;
            }
        }

        return true;
    }

    // ---- 汇总 / 文本 ----

    /// <summary>IP 的周边累计利润（万，收入 − 成本，含已关的线）。</summary>
    public static long IpProfit(GameState state, int ipId)
    {
        long sum = 0;
        foreach (MerchLine l in LinesOf(state, ipId))
        {
            sum += l.Revenue - l.Cost;
        }

        return sum;
    }

    public static long IpRevenue(GameState state, int ipId)
    {
        long sum = 0;
        foreach (MerchLine l in LinesOf(state, ipId))
        {
            sum += l.Revenue;
        }

        return sum;
    }

    /// <summary>算到这部作品头上的周边收入（拆账用）：底本是它的线；不要底本的线算给开线时这个 IP 最新开播的那部。</summary>
    public static long WorkRevenue(GameState state, AnimeWork work)
    {
        long sum = 0;
        foreach (MerchLine l in state.MerchLines)
        {
            if (l.IpId != work.IpId)
            {
                continue;
            }

            int owner = l.BaseWorkId;
            if (owner == 0)
            {
                foreach (AnimeWork w in state.Works)
                {
                    if (w.IpId == l.IpId && w.AirStartWeekIndex > 0 && w.AirStartWeekIndex <= l.OpenedWeek && w.Id > owner)
                    {
                        owner = w.Id;
                    }
                }
            }

            sum += owner == work.Id ? l.Revenue : 0;
        }

        return sum;
    }

    public static string TargetName(string target) => target switch
    {
        MerchTargets.Work => "作品本身",
        MerchTargets.Character => "人物",
        MerchTargets.Pair => "人物 × 人物",
        MerchTargets.Element => "题材",
        MerchTargets.CharacterElement => "人物 + 题材",
        _ => target,
    };

    /// <summary>「谷子 · 某某」「唱片与收藏版 · 《作品》」。</summary>
    public static string LineName(GameState state, MerchLine line)
    {
        string kind = state.Data.GetMerchKind(line.Kind)?.Name ?? line.Kind;
        var parts = new List<string>();
        foreach (int id in line.CharacterIds)
        {
            parts.Add(state.GetCharacter(id)?.Name ?? $"#{id}");
        }

        string what = string.Join(" × ", parts);
        if (line.ElementId.Length > 0)
        {
            string element = state.Data.GetElement(line.ElementId)?.Name ?? line.ElementId;
            what = what.Length > 0 ? what + " + " + element : element;
        }

        if (line.BaseWorkId != 0)
        {
            string title = state.Works.Find(w => w.Id == line.BaseWorkId)?.Title ?? string.Empty;
            what = what.Length > 0 ? $"{what}（《{title}》）" : $"《{title}》";
        }

        return $"{kind} · {what}";
    }
}
