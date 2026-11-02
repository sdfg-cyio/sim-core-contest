using System.Linq;
using AnimeStudio.Core.Content;
using AnimeStudio.Core.Model;
using AnimeStudio.Core.Sim;
using UnityEngine.UIElements;
using static AnimeStudio.Unity.UiKit;

namespace AnimeStudio.Unity
{
    /// <summary>
    /// v0.42 版权合作：周边页下半部分。邀约卡片只显示数字（合作方、档次、授权金、分成、合约期、是否独占；协议文案 v0.43），在约 / 到期合约表。
    /// </summary>
    public sealed partial class GameUI
    {
        private VisualElement BuildCollab(GameState s)
        {
            VisualElement panel = Panel("版权合作");
            panel.name = "collab";
            if (!CollabSystem.Enabled(s))
            {
                panel.Add(Label("这一局没有版权合作。", "dim"));
                return panel;
            }

            panel.Add(Label($"合作方上门报价，签约时拿授权金，之后每 {s.Data.Balance.Collab.ShareEveryWeeks} 周按合作方卖得好坏分成，合约期 {s.Data.Balance.Collab.TermWeeks} 周。" +
                "合作本身不花钱，风险是伤 IP：小厂翻车多，翻车会掉粉；同一个 IP 签太多也会掉粉。独占签下后，同类别家不再来。", "dim", "small", "wrap-text"));
            string bizDev = CollabSystem.BizDevActive(s) ? $"商务拓展有效到 W{s.BizDevUntilWeek}（邀约更多、报价更高）" : "商务拓展没开（市场部可以做）";
            panel.Add(Label($"每个 IP 每季掷 {CollabSystem.Rolls(s)} 次来单（市场部覆盖率每档 +{s.Data.Balance.Collab.RollsPerMarketTier}）· {bizDev}", "small", "wrap-text"));

            panel.Add(Label("邀约", "panel-title"));
            if (s.CollabOffers.Count == 0)
            {
                panel.Add(Label("现在没有邀约。每季开头刷新：IP 越火、作品越热，来的越多。", "dim"));
            }

            foreach (CollabDeal offer in s.CollabOffers)
            {
                VisualElement row = Row("wrap");
                row.name = "collab-offer";
                IpRecord? ip = s.GetIp(offer.IpId);
                string share = offer.SharePermille > 0 ? $"分成 {offer.SharePermille / 10.0:0.#}%" : "不分成";
                row.Add(Cell($"「{ip?.Name}」{CollabSystem.KindName(s, offer)}", 220, "left"));
                row.Add(Cell($"{offer.Partner}（{CollabSystem.TierName(s, offer)}）", 200, "left"));
                row.Add(Cell($"授权金 {offer.Fee} 万", 110));
                row.Add(Cell(share, 80));
                row.Add(Cell($"{offer.TermWeeks} 周" + (offer.Exclusive ? " · 独占" : ""), 100, offer.Exclusive ? "warn" : "dim"));
                row.Add(Cell($"W{offer.ExpiresWeek} 前答复", 100, "dim"));
                int id = offer.Id;
                string? invalid = CollabSystem.ValidateAccept(s, id);
                Button sign = Button("签", () => { _session.Apply(new AcceptCollabOfferCommand { OfferId = id }); Refresh(); }, "primary");
                sign.name = "accept-collab";
                sign.SetEnabled(invalid == null);
                row.Add(sign);
                row.Add(Button("拒", () => { _session.Apply(new DeclineCollabOfferCommand { OfferId = id }); Refresh(); }));
                if (invalid != null)
                {
                    row.Add(Label(invalid, "dim", "small"));
                }

                panel.Add(row);
            }

            if (s.CollabDeals.Count > 0)
            {
                panel.Add(Label("合约", "panel-title"));
                foreach (CollabDeal deal in Enumerable.Reverse(s.CollabDeals).Take(20))
                {
                    VisualElement row = Row("wrap");
                    string state = deal.Ended ? "已到期" : $"到 W{deal.EndWeek}";
                    row.Add(Cell($"「{s.GetIp(deal.IpId)?.Name}」{CollabSystem.KindName(s, deal)}", 220, "left"));
                    row.Add(Cell(deal.Partner, 160, "left"));
                    row.Add(Cell($"授权金 {deal.Fee} 万 + 分成 {deal.ShareRevenue} 万", 200));
                    string fans = (deal.FansLost > 0 ? $"掉粉 {ScoreText.Viewers(deal.FansLost)}" : "") + (deal.FansGained > 0 ? $"涨粉 {ScoreText.Viewers(deal.FansGained)}" : "");
                    row.Add(Cell(deal.Flopped ? "翻车" + (fans.Length > 0 ? " · " + fans : "") : fans, 160, deal.Flopped ? "bad" : deal.FansGained > 0 ? "good" : "dim"));
                    row.Add(Cell(state, 90, "dim"));
                    panel.Add(row);
                }
            }

            return panel;
        }
    }
}
