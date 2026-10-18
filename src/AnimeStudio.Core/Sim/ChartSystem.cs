using System;
using System.Collections.Generic;
using AnimeStudio.Core.Model;

namespace AnimeStudio.Core.Sim;

/// <summary>
/// 每周排行榜（v0.27.10，只读：不进存档、不参与任何结算）。这一周播出的作品（对手 + 本社）按当周观众排，播完就撤出。
///   本社：这一周播出的那一话的观众（真实数字）。
///   对手：对手作品不逐话模拟，只有一个观众数（收入、霸权、季度榜都用它）。榜上的逐话观众是按评价画出来的走势——
///     评价高的越播越涨、低的越播越跌，再加一点固定的起伏；整部的平均 ≈ 那个观众数。
/// 季度榜（真实结算）见 FashionSystem.SettleHegemon / SeasonCharts。
/// </summary>
public static class ChartSystem
{
    public sealed class WeeklyRow
    {
        public int Rank { get; set; }

        public string Title { get; set; } = string.Empty;

        public string StudioName { get; set; } = string.Empty;

        /// <summary>对手工作室 ID（0 = 本社）。</summary>
        public int StudioId { get; set; }

        public int WorkId { get; set; }

        /// <summary>第几话（本社总集篇 = 0）；全部几话。</summary>
        public int EpisodeNo { get; set; }

        public int Episodes { get; set; }

        public long Viewers { get; set; }

        /// <summary>上周名次（0 = 上周不在榜上：新上榜）。</summary>
        public int LastRank { get; set; }

        /// <summary>这一话是最后一话（下周撤出）。</summary>
        public bool Final { get; set; }

        public bool IsPlayer => StudioId == 0;
    }

    /// <summary>第 week 周的周榜（带上周名次）。</summary>
    public static List<WeeklyRow> Weekly(GameState state, int week)
    {
        List<WeeklyRow> rows = Rows(state, week);
        List<WeeklyRow> last = Rows(state, week - 1);
        foreach (WeeklyRow r in rows)
        {
            WeeklyRow? prev = last.Find(p => p.StudioId == r.StudioId && p.WorkId == r.WorkId);
            r.LastRank = prev?.Rank ?? 0;
        }

        return rows;
    }

    /// <summary>
    /// 对手作品第 k 话（1 起）的展示观众：观众数 × (1000 + 走势 + 起伏)‰。
    /// 走势 = (评价 − 50) × 8‰（±240 封顶），从第 1 话的 −走势 线性走到最后一话的 +走势；起伏 = 按作品和话数固定的 ±40‰。
    /// </summary>
    public static long RivalEpisodeViewers(RivalWork work, int k)
    {
        int n = Math.Max(1, work.Episodes);
        int slope = Math.Max(-240, Math.Min(240, (work.Evaluation - 50) * 8));
        int trend = n == 1 ? 0 : slope * (2 * (k - 1) - (n - 1)) / (n - 1);
        uint h = unchecked((uint)work.Id * 2654435761u ^ (uint)k * 40503u);
        h ^= h >> 13;
        int wobble = (int)(h % 81) - 40;
        return Math.Max(0, work.Viewers * (1000 + trend + wobble) / 1000);
    }

    private static List<WeeklyRow> Rows(GameState state, int week)
    {
        var rows = new List<WeeklyRow>();
        if (state.Market is RivalMarket market)
        {
            foreach (RivalWork w in market.Works)
            {
                if (!w.Aired || week < w.AirStartWeek || week >= w.AirEndWeek)
                {
                    continue;
                }

                int k = week - w.AirStartWeek + 1;
                rows.Add(new WeeklyRow
                {
                    Title = w.Title,
                    StudioName = RivalSystem.Find(market, w.StudioId)?.Name ?? string.Empty,
                    StudioId = w.StudioId,
                    WorkId = w.Id,
                    EpisodeNo = k,
                    Episodes = w.Episodes,
                    Viewers = RivalEpisodeViewers(w, k),
                    Final = k == w.Episodes,
                });
            }
        }

        foreach (AnimeWork w in state.Works)
        {
            int regular = 0;
            int lastWeek = 0;
            foreach (Episode e in w.Episodes)
            {
                if (e.EpisodeNo > 0)
                {
                    regular++;
                    lastWeek = Math.Max(lastWeek, e.BroadcastWeekIndex);
                }
            }

            foreach (Episode e in w.Episodes)
            {
                if (e.DeliveryStatus == DeliveryStatus.Aired && e.BroadcastWeekIndex == week)
                {
                    rows.Add(new WeeklyRow
                    {
                        Title = w.Title,
                        StudioName = "本社",
                        StudioId = 0,
                        WorkId = w.Id,
                        EpisodeNo = e.EpisodeNo,
                        Episodes = regular,
                        Viewers = e.Viewers,
                        Final = e.EpisodeNo > 0 && e.BroadcastWeekIndex == lastWeek,
                    });
                    break;
                }
            }
        }

        rows.Sort((a, b) => a.Viewers != b.Viewers ? b.Viewers.CompareTo(a.Viewers)
            : a.StudioId != b.StudioId ? a.StudioId.CompareTo(b.StudioId) : a.WorkId.CompareTo(b.WorkId));
        for (int i = 0; i < rows.Count; i++)
        {
            rows[i].Rank = i + 1;
        }

        return rows;
    }
}
