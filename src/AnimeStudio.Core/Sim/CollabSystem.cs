using System;
using System.Collections.Generic;
using AnimeStudio.Core.Common;
using AnimeStudio.Core.Data;
using AnimeStudio.Core.Model;

namespace AnimeStudio.Core.Sim;

/// <summary>
/// 版权合作（v0.42，docs/设计稿/新部门设计.md 第六节；参数 balance.collab）。合作方上门报价，玩家决定接不接。几乎不会亏钱，风险是伤 IP。
/// 邀约：每季第一次推进时刷新（世界种子 × 季序号派生的本地 Rng，<b>不消耗三路随机流</b>），挂 offerWeeks 周。
///   能收邀约的 IP 同周边（MerchSystem.IpError：不归委托方，有自主出资、已开播的作品）；没有市场部也会有人上门。
///   每个 IP 掷 rollsPerIp 次（+ 市场部覆盖率每档 rollsPerMarketTier 次 + 商务拓展有效期内 bizDevRolls 次），每次概率按 IP 声量的评级；全工作室每季最多 maxOffersPerSeason 份。
///   IP 声量 = 动画粉丝 + 没完结作品的当前观众 × airingFansPermille（第一部在播时也有人找上门）。独占合约在约时，同 IP 同类的别家不来。
/// 报价 = IP 价值 × 热度 × 类系数 × (1 + 次要因素加成) × 合作方档次 × (1 + 独占) × (1 + 商务拓展) × 年代成本：
///   IP 价值 = IP 声量 ÷ 1 万 × valuePerTenThousandFans + valueBase（万）；热度：在播最高，完结后按季衰减（Heat）。
/// 签约（AcceptCollabOfferCommand）：授权金当场到账；掷合作方表现、是否翻车和翻车周（同样是本地 Rng）。同 IP 在约超过 maxActivePerIp 份，每多一份掉一点粉。
/// 分成：每 shareEveryWeeks 周结一次 = 授权金 × salesPermille × 表现 × (当前热度 ÷ 签约热度) × 分成比例 × 分成口径；翻车后只拿 flopSharePermille。
/// 翻车：到翻车周公开，IP 动画粉丝 −flopFanPermille‰（封顶 maxFanLossPermille）。地方旅游每期分成时 IP 粉丝 +fanGainPermille‰。
/// 不会导致破产：合作本身不花钱，掉粉有上限。
/// </summary>
public static class CollabSystem
{
    private static CollabBalanceDef B(GameState state) => state.Data.Balance.Collab;

    public static bool Enabled(GameState state) => B(state).Kinds.Count > 0 && B(state).Tiers.Count > 0;

    public static List<CollabDeal> ActiveDeals(GameState state) => state.CollabDeals.FindAll(d => d.Active);

    public static List<CollabDeal> DealsOf(GameState state, int ipId) => state.CollabDeals.FindAll(d => d.IpId == ipId);

    public static int ActiveCount(GameState state, int ipId) => state.CollabDeals.FindAll(d => d.Active && d.IpId == ipId).Count;

    /// <summary>商务拓展（市场部工程包，bizDev 效果）在有效期内。</summary>
    public static bool BizDevActive(GameState state) => state.BizDevUntilWeek > state.WeekIndex;

    /// <summary>同 IP 同类有独占合约在约（别家不来、也签不了）。</summary>
    public static bool ExclusiveHeld(GameState state, int ipId, string kind) =>
        state.CollabDeals.Exists(d => d.Active && d.IpId == ipId && d.Kind == kind && d.Exclusive);

    // ---- 每周 ----

    /// <summary>AdvanceWeek：撤掉过期邀约、换季补新邀约、翻车、分成、到期。</summary>
    public static void RunWeek(GameState state)
    {
        if (!Enabled(state))
        {
            return;
        }

        state.CollabOffers.RemoveAll(o => o.ExpiresWeek <= state.WeekIndex);
        Refresh(state);
        Settle(state);
    }

    public static void Refresh(GameState state)
    {
        int season = VoiceSystem.Season(Math.Max(1, state.WeekIndex));
        if (season <= state.CollabSeason)
        {
            return;
        }

        state.CollabSeason = season;
        var rng = new Rng(state.WorldSeed ^ ((ulong)(uint)season * 0x9E3779B97F4A7C15UL), 9421);
        int made = 0;
        foreach (IpRecord ip in MerchSystem.EligibleIps(state))
        {
            int rolls = Rolls(state);
            for (int i = 0; i < rolls && made < B(state).MaxOffersPerSeason; i++)
            {
                if (rng.Next(1000) >= OfferChance(state, ip))
                {
                    continue;
                }

                CollabDeal? offer = Generate(state, ip, rng);
                if (offer is not null)
                {
                    state.CollabOffers.Add(offer);
                    made++;
                }
            }
        }

        if (made > 0)
        {
            state.PendingEvents.Add(new CollabOffersEvent(state.WeekIndex, made));
        }
    }

    /// <summary>每个 IP 每季掷几次 = rollsPerIp + 市场部档数 × rollsPerMarketTier + 商务拓展 bizDevRolls。</summary>
    public static int Rolls(GameState state) =>
        B(state).RollsPerIp + CoverageSystem.Tier(state, CoverageSystem.Market) * B(state).RollsPerMarketTier + (BizDevActive(state) ? B(state).BizDevRolls : 0);

    /// <summary>IP 声量（人）= 动画粉丝 + 没完结作品的当前观众 × airingFansPermille‰。</summary>
    public static long Reach(GameState state, IpRecord ip)
    {
        long reach = ip.Fans;
        foreach (AnimeWork w in state.Works)
        {
            if (w.IpId == ip.Id && w.PremiereViewers > 0 && !w.Evaluated)
            {
                reach += w.Viewers * B(state).AiringFansPermille / 1000;
            }
        }

        return reach;
    }

    /// <summary>按声量算的 IP 评级（0～5）。</summary>
    public static int Rating(GameState state, IpRecord ip) => IpSystem.Rating(state.Data.Balance, Reach(state, ip));

    /// <summary>每次掷的来单概率‰（按声量评级）。</summary>
    public static int OfferChance(GameState state, IpRecord ip)
    {
        List<int> table = B(state).OfferChanceByRating;
        if (table.Count == 0)
        {
            return 0;
        }

        return table[Math.Min(Rating(state, ip), table.Count - 1)];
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

    private static CollabDeal? Generate(GameState state, IpRecord ip, Rng rng)
    {
        CollabBalanceDef b = B(state);
        int rating = Rating(state, ip);
        CollabKindDef? kind = Pick(rng, b.Kinds, k => ExclusiveHeld(state, ip.Id, k.Id) ? 0 : k.Weight);
        CollabTierDef? tier = Pick(rng, b.Tiers, t => t.MinRating <= rating ? t.Weight : 0);
        if (kind is null || tier is null)
        {
            return null;
        }

        bool exclusive = rng.Next(1000) < b.ExclusiveChance;
        string partner = kind.Partners.Count == 0 ? kind.Name : kind.Partners[rng.Next(kind.Partners.Count)];
        long fee = Quote(state, ip, kind, tier, exclusive);
        if (fee <= 0)
        {
            return null;
        }

        return new CollabDeal
        {
            Id = state.NextCollabId++,
            IpId = ip.Id,
            Kind = kind.Id,
            Partner = partner,
            Tier = tier.Id,
            Fee = fee,
            SharePermille = kind.SharePermille,
            Exclusive = exclusive,
            TermWeeks = b.TermWeeks,
            ExpiresWeek = state.WeekIndex + b.OfferWeeks,
            FlopChance = (int)Math.Min(1000, (long)kind.FlopChance * tier.FlopPermille / 1000),
            FlopFanPermille = kind.FlopFanPermille,
        };
    }

    // ---- 报价 ----

    /// <summary>IP 价值（万）= IP 声量 ÷ 1 万 × valuePerTenThousandFans + valueBase。</summary>
    public static long Value(GameState state, IpRecord ip) => Reach(state, ip) / 10_000 * B(state).ValuePerTenThousandFans + B(state).ValueBase;

    /// <summary>热度‰：有作品在播 = heatAiring；最近一部完结后 freshWeeks 周内 = heatFresh，之后每季 −heatDecayPerSeason，不低于 heatFloor。</summary>
    public static int Heat(GameState state, IpRecord ip)
    {
        CollabBalanceDef b = B(state);
        int lastEnd = -1;
        foreach (AnimeWork w in state.Works)
        {
            if (w.IpId != ip.Id || w.PremiereViewers <= 0)
            {
                continue;
            }

            if (!w.Evaluated)
            {
                return b.HeatAiring;
            }

            lastEnd = Math.Max(lastEnd, w.AirStartWeekIndex + w.Episodes.FindAll(e => e.EpisodeNo > 0).Count);
        }

        if (lastEnd < 0)
        {
            return b.HeatFloor;
        }

        int since = Math.Max(0, state.WeekIndex - lastEnd);
        if (since < b.FreshWeeks)
        {
            return b.HeatFresh;
        }

        int seasons = (since - b.FreshWeeks) / 13 + 1;
        return Math.Max(b.HeatFloor, b.HeatFresh - seasons * b.HeatDecayPerSeason);
    }

    /// <summary>授权金（万）。</summary>
    public static long Quote(GameState state, IpRecord ip, CollabKindDef kind, CollabTierDef tier, bool exclusive)
    {
        CollabBalanceDef b = B(state);
        long fee = Value(state, ip) * Heat(state, ip) / 1000;
        fee = fee * kind.FeePermille / 1000;
        fee = fee * (1000 + Boost(state, ip, kind)) / 1000;
        fee = fee * tier.QuotePermille / 1000;
        if (exclusive)
        {
            fee = fee * (1000 + b.ExclusiveQuotePermille) / 1000;
        }

        if (BizDevActive(state))
        {
            fee = fee * (1000 + b.BizDevQuotePermille) / 1000;
        }

        return EraSystem.Cost(state, fee);
    }

    /// <summary>次要因素加成‰（只加不减，合计封顶 maxBoostPermille）。</summary>
    public static int Boost(GameState state, IpRecord ip, CollabKindDef kind)
    {
        long sum = 0;
        foreach (CollabBoostDef boost in kind.Boosts)
        {
            sum += BoostPart(state, ip, boost);
        }

        return (int)Math.Min(B(state).MaxBoostPermille, Math.Max(0, sum));
    }

    public static int BoostPart(GameState state, IpRecord ip, CollabBoostDef boost)
    {
        CollabBalanceDef b = B(state);
        switch (boost.Type)
        {
            case CollabBoostTypes.Popularity:
            {
                int best = 0;
                foreach (Character c in IpSystem.CharactersOf(state, ip.Id))
                {
                    best = Math.Max(best, c.Popularity);
                }

                return (int)Math.Min(boost.Weight, (long)boost.Weight * best / Math.Max(1, b.ReferencePopularity));
            }

            case CollabBoostTypes.Element:
                return HasElement(state, ip, boost.Value) ? boost.Weight : 0;

            case CollabBoostTypes.Group:
                return (int)((long)boost.Weight * DemographicSystem.BaseAppeal(state.Data, ip.ElementIds, boost.Value) / 1000);

            case CollabBoostTypes.Dimension:
            {
                AnimeWork? latest = LatestAired(state, ip);
                int q = latest is null ? 0 : Math.Max(0, MerchSystem.AiredQuality(latest, boost.Value));
                return (int)Math.Min(boost.Weight * 3L / 2, (long)boost.Weight * q / Math.Max(1, b.ReferenceQuality));
            }

            case CollabBoostTypes.VoiceFame:
            {
                AnimeWork? latest = LatestAired(state, ip);
                int fame = 0;
                if (latest is not null)
                {
                    foreach (CastMember m in latest.Cast)
                    {
                        VoiceActorDef? def = m.VoiceActorId is null ? null : state.GetVoiceActor(m.VoiceActorId);
                        fame = def is null ? fame : Math.Max(fame, VoiceSystem.Fame(state, def));
                    }
                }

                return (int)((long)boost.Weight * Math.Min(1000, fame) / 1000);
            }
        }

        return 0;
    }

    /// <summary>IP 的题材（主 + 副）里有这个：题材 id、大类、标签都认。</summary>
    public static bool HasElement(GameState state, IpRecord ip, string value)
    {
        foreach (string id in ip.ElementIds)
        {
            ElementDef? e = state.Data.GetElement(id);
            if (id == value || ContentIds.Qualify(value) == id || (e is not null && (e.Category == value || e.Tags.Contains(value))))
            {
                return true;
            }
        }

        return false;
    }

    private static AnimeWork? LatestAired(GameState state, IpRecord ip)
    {
        AnimeWork? latest = null;
        foreach (AnimeWork w in state.Works)
        {
            if (w.IpId == ip.Id && w.PremiereViewers > 0 && (latest is null || w.Id > latest.Id))
            {
                latest = w;
            }
        }

        return latest;
    }

    // ---- 签约 / 拒绝 ----

    public static string? ValidateAccept(GameState state, int offerId)
    {
        CollabDeal? offer = state.CollabOffers.Find(o => o.Id == offerId);
        if (offer is null)
        {
            return "没有这份邀约（可能已经过期）。";
        }

        string? ipError = MerchSystem.IpError(state, state.GetIp(offer.IpId));
        if (ipError is not null)
        {
            return ipError;
        }

        if (state.Data.Balance.Collab.Kinds.Find(k => k.Id == offer.Kind) is null)
        {
            return "这类合作已经没有了。";
        }

        return ExclusiveHeld(state, offer.IpId, offer.Kind) ? "这个 IP 同类合作有独占合约在约，签不了。" : null;
    }

    public static CollabDeal Accept(GameState state, int offerId)
    {
        string? error = ValidateAccept(state, offerId);
        if (error is not null)
        {
            throw new ArgumentException(error);
        }

        CollabBalanceDef b = B(state);
        CollabDeal deal = state.CollabOffers.Find(o => o.Id == offerId)!;
        IpRecord ip = state.GetIp(deal.IpId)!;
        state.CollabOffers.Remove(deal);

        // 签约时掷表现、翻车（本地 Rng，不消耗三路随机流）。
        var rng = new Rng(state.WorldSeed ^ ((ulong)(uint)deal.Id * 0xBF58476D1CE4E5B9UL) ^ (ulong)(uint)state.WeekIndex, 9422);
        deal.SignedWeek = state.WeekIndex;
        deal.SignHeat = Math.Max(1, Heat(state, ip));
        deal.Performance = b.PerformanceMin + rng.Next(Math.Max(1, b.PerformanceMax - b.PerformanceMin + 1));
        if (rng.Next(1000) < deal.FlopChance)
        {
            deal.FlopWeek = state.WeekIndex + 1 + rng.Next(Math.Max(1, deal.TermWeeks - 1));
        }

        state.Funds += deal.Fee;
        long lost = 0;
        if (ActiveCount(state, ip.Id) >= b.MaxActivePerIp)
        {
            lost = LoseFans(state, ip, b.OverSignFanPermille);
            deal.FansLost += lost;
        }

        state.CollabDeals.Add(deal);
        state.PendingEvents.Add(new CollabSignedEvent(state.WeekIndex, deal.Id, ip.Name, KindName(state, deal), deal.Partner, deal.Fee, lost));
        return deal;
    }

    public static void Decline(GameState state, int offerId)
    {
        if (state.CollabOffers.RemoveAll(o => o.Id == offerId) == 0)
        {
            throw new ArgumentException("没有这份邀约（可能已经过期）。");
        }
    }

    /// <summary>IP 动画粉丝 −permille‰（封顶 maxFanLossPermille），返回掉了多少人。</summary>
    private static long LoseFans(GameState state, IpRecord ip, int permille)
    {
        long lost = ip.Fans * Math.Min(Math.Max(0, permille), B(state).MaxFanLossPermille) / 1000;
        ip.Fans -= lost;
        return lost;
    }

    // ---- 结算 ----

    private static void Settle(GameState state)
    {
        CollabBalanceDef b = B(state);
        long revenue = 0;
        long gained = 0;
        int paid = 0;
        foreach (CollabDeal deal in state.CollabDeals)
        {
            if (!deal.Active)
            {
                continue;
            }

            IpRecord? ip = state.GetIp(deal.IpId);
            if (ip is null)
            {
                deal.Ended = true;
                continue;
            }

            if (deal.FlopWeek > 0 && !deal.Flopped && state.WeekIndex >= deal.FlopWeek)
            {
                deal.Flopped = true;
                long lost = LoseFans(state, ip, deal.FlopFanPermille);
                deal.FansLost += lost;
                state.PendingEvents.Add(new CollabFlopEvent(state.WeekIndex, deal.Id, ip.Name, KindName(state, deal), deal.Partner, lost));
            }

            int elapsed = state.WeekIndex - deal.SignedWeek;
            if (elapsed > 0 && b.ShareEveryWeeks > 0 && elapsed % b.ShareEveryWeeks == 0)
            {
                long share = PeriodShare(state, deal, ip);
                deal.ShareRevenue += share;
                revenue += share;
                paid++;
                CollabKindDef? kind = b.Kinds.Find(k => k.Id == deal.Kind);
                if (kind is not null && kind.FanGainPermille > 0 && !deal.Flopped)
                {
                    long gain = ip.Fans * kind.FanGainPermille / 1000;
                    ip.Fans += gain;
                    deal.FansGained += gain;
                    gained += gain;
                }
            }

            if (state.WeekIndex >= deal.EndWeek)
            {
                deal.Ended = true;
                state.PendingEvents.Add(new CollabEndedEvent(state.WeekIndex, deal.Id, ip.Name, KindName(state, deal), deal.Partner, deal.Fee + deal.ShareRevenue));
            }
        }

        if (paid > 0)
        {
            state.Funds += revenue;
            state.PendingEvents.Add(new CollabShareEvent(state.WeekIndex, revenue, paid, gained));
        }
    }

    /// <summary>这一期分成（万）= 授权金 × salesPermille × 表现 × (当前热度 ÷ 签约热度) × 分成比例 × 分成口径（翻车后 × flopSharePermille）。</summary>
    public static long PeriodShare(GameState state, CollabDeal deal, IpRecord ip)
    {
        CollabKindDef? kind = B(state).Kinds.Find(k => k.Id == deal.Kind);
        if (kind is null)
        {
            return 0;
        }

        long sales = deal.Fee * kind.SalesPermille / 1000;
        sales = sales * deal.Performance / 1000;
        sales = sales * Heat(state, ip) / Math.Max(1, deal.SignHeat);
        long share = sales * deal.SharePermille / 1000 * deal.ShareBasisPermille / 1000;
        return deal.Flopped ? share * B(state).FlopSharePermille / 1000 : share;
    }

    // ---- 汇总 / 文本 ----

    /// <summary>IP 的版权合作累计收入（万，授权金 + 分成，含已到期的）。</summary>
    public static long IpRevenue(GameState state, int ipId)
    {
        long sum = 0;
        foreach (CollabDeal d in DealsOf(state, ipId))
        {
            sum += d.Fee + d.ShareRevenue;
        }

        return sum;
    }

    public static string KindName(GameState state, CollabDeal deal) => B(state).Kinds.Find(k => k.Id == deal.Kind)?.Name ?? deal.Kind;

    public static string TierName(GameState state, CollabDeal deal) => B(state).Tiers.Find(t => t.Id == deal.Tier)?.Name ?? deal.Tier;
}
