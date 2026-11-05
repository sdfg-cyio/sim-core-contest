using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using AnimeStudio.Core.Data;
using AnimeStudio.Core.Model;
using AnimeStudio.Core.Sim;
using Newtonsoft.Json;
using Xunit;

namespace AnimeStudio.Core.Tests;

/// <summary>
/// v0.12（W8）：小样本批量模拟（20 种子）下的多种子锚点、优势策略检查，以及 v0.4.2 推迟的三项测试：
/// 区域设置无关、多种子不变量、「待决存档 → 读档 → 继续」一致性。
/// </summary>
public class BatchTests
{
    private const int Seeds = 20;

    private static readonly Lazy<List<BatchRun>> Runs = new(() => BatchSimulation.RunAll(TestEnv.LoadRealData(), Seeds));

    private static List<BatchRun> Of(string id) => Runs.Value.FindAll(r => r.StrategyId == id);

    [Fact]
    public void AllStrategies_FinishTheSeason_WithinTheWeekLimit()
    {
        Assert.All(Runs.Value, r => Assert.True(r.Completed, $"{r.StrategyId} 种子 {r.Seed} 未完结"));
    }

    /// <summary>
    /// 设计锚点（多种子）。经济目标：F / D 都亏、C 持平、C+ 小赚、B 明显赚。
    /// v0.22.1（试玩：C+ 赚翻倍太多）：标准团队 C ≈ 持平（±500）；懂行 + 声优（C+）多数盈利；一线声优（C+）明显赚但远低于成本翻倍。
    /// </summary>
    [Trait("Data", "Full")]
    [Fact]
    public void Anchor_StandardTeamProfits_MinimumTeamLoses()
    {
        double std = Of("std").Average(r => r.Profit);
        Assert.True(std > -500 && std < 500, $"std（C）应大致持平：{std}");
        Assert.True(Of("std-thoughtful-va").Count(r => r.Profit > 0) >= Seeds * 7 / 10);
        double top = Of("std-va-top").Average(r => r.Profit);
        Assert.True(top > 500 && top < Of("std-va-top").Average(r => r.Cost) * 5 / 10, $"一线声优（C+）明显赚，但不到成本的一半：{top}");
        Assert.True(Of("std-random").Average(r => r.Profit) < -500, "随机企划（F～D）平均要亏");
        Assert.True(Of("std-careless").All(r => r.Profit < 0), "随手企划（F）必须亏");
        Assert.True(Of("min").Count(r => r.Profit < 0) >= Seeds * 9 / 10);
        Assert.True(Of("min").Average(r => r.Forced + r.Unfinished) >= 6, "最小团队必须大量赶工");
        Assert.True(Of("std").Average(r => r.Forced + r.Unfinished) <= 2, "标准团队最多 1～2 话赶工");
    }

    /// <summary>
    /// v0.24 开局与年代：中等工作室用心做（懂行企划 + 外包）能小赚、随手做会亏、不外包硬做做不完；
    /// 2020 年标准团队和 2003 年同档（技能不通胀、基准不涨）；资金开局买得到人但第一部不赚（签约金、加价）。
    /// </summary>
    [Trait("Data", "Full")]
    [Fact]
    public void Anchor_MidStart_Rich_AndEra()
    {
        double careful = Of("mid-careful").Average(r => r.Profit);
        Assert.True(careful > 0 && careful < 1500, $"中等工作室用心做应小赚：{careful}");
        Assert.True(Of("mid-careful").Count(r => r.Profit > 0) >= Seeds / 2);
        Assert.True(Of("mid-careless").Average(r => r.Profit) < 0, "随手企划要亏");
        Assert.True(Of("mid-careless").Average(r => r.Evaluation) < Of("mid-careful").Average(r => r.Evaluation) - 8);
        Assert.True(Of("mid-solo").All(r => r.Profit < 0) && Of("mid-solo").Average(r => r.Forced + r.Unfinished) >= 5, "不外包做不完");

        Assert.InRange(Of("std-2020").Average(r => r.Evaluation), Of("std").Average(r => r.Evaluation) - 3, Of("std").Average(r => r.Evaluation) + 3);
        // v0.27.8 年代工作量：2020 年开局编制按工作量放大（19 → 26 人），单部要先垫 26 人 × 后期工资，单部批量略亏；
        // 连做多部看生涯（CareerTests.Era_LateStartStillWorks）。
        Assert.True(Of("std-2020").Average(r => r.Profit) > -1500, "2020 年标准团队不再是 17 分巨亏");

        Assert.True(Of("rich-hire").Average(r => r.Evaluation) > Of("mid-careful").Average(r => r.Evaluation), "钱买得到人");
        Assert.True(Of("rich-hire").Average(r => r.Profit) < Of("mid-careful").Average(r => r.Profit), "但第一部不赚（签约金、加价）");
        Assert.True(Of("rich-hire").Average(r => r.Evaluation) < Of("allstar").Average(r => r.Evaluation) - 15, "名气 0 凑不出全明星");
    }

    /// <summary>
    /// v0.25 制作规格：精良档要强团队（中等工作室硬上全精良会落下、评价更低）；节约档省事但掉评价；
    /// 懂行分配（吃作画的话精良、文戏节约）不亏；全明星全剧场级评价最高但不最赚；
    /// 24 话前置够就有得赚；大制作期待更高；缩水不比硬撑赚。
    /// </summary>
    [Trait("Data", "Full")]
    [Fact]
    public void Anchor_ProductionBudget()
    {
        double Eval(string id) => Of(id).Average(r => r.Evaluation);
        double Profit(string id) => Of(id).Average(r => r.Profit);

        Assert.True(Of("mid-premium-all").Average(r => r.Forced + r.Unfinished + r.Drops) >= 5, "中等工作室硬上全精良要赶工 / 落下");
        Assert.True(Eval("mid-premium-all") < Eval("mid-careful") - 3, "硬上高档吃亏");
        Assert.True(Profit("mid-premium-all") < Profit("mid-careful"));

        Assert.True(Of("mid-frugal").Average(r => r.Forced + r.Unfinished) <= Of("mid-careful").Average(r => r.Forced + r.Unfinished));
        Assert.True(Eval("mid-frugal") < Eval("mid-careful") - 1.5, "节约档掉评价");
        Assert.True(Eval("mid-budget-smart") >= Eval("mid-careful") - 1 && Profit("mid-budget-smart") > Profit("mid-careful") - 300, "懂行分配不亏");

        Assert.True(Eval("allstar-theater") > Eval("allstar"), "全明星全剧场级评价最高");
        Assert.True(Profit("allstar-theater") < Profit("allstar"), "但不最赚");

        Assert.True(Profit("std-24-safe") > Profit("std-safe") + 500, "24 话前置够就有得赚");
        Assert.True(Of("std-24").Average(r => r.Forced + r.Unfinished) > Of("std").Average(r => r.Forced + r.Unfinished), "24 话前置不够更容易赶工");

        Assert.True(Of("std-big").Average(r => r.PremiereViewers) > Of("std-premium-promo").Average(r => r.PremiereViewers) * 1.15, "大制作开播更热");
        Assert.True(Profit("std-shrink") <= Profit("std-big-rush") + 100, "缩水不比硬撑赚");
    }

    /// <summary>
    /// v0.26 出资方式（路线图验收：前期承包能稳住现金流；自主出资方差最大）：
    /// 同一团队同一企划，承包的利润几乎不波动、小团队稳赚；赶工 / 慢工都吃制作费；全明星承包血亏（赚的被封顶，工资照付）。
    /// </summary>
    [Fact]
    public void Anchor_Commission()
    {
        double Profit(string id) => Of(id).Average(r => r.Profit);
        long Spread(string id) => Of(id).Max(r => r.Profit) - Of(id).Min(r => r.Profit);

        foreach (string id in new[] { "std", "mid-careful", "tiny" })
        {
            Assert.True(Spread(id) > Spread(CmOf(id)) * 5 + 1, $"{id}：自主出资方差远大于承包");
            Assert.True(Of(CmOf(id)).All(r => r.Profit > 0), $"{CmOf(id)}：按时交片的承包稳赚");
            // 出资方式不改作品本身。v0.28：承包作品会多出「委托方临时加需求」这类事件（默认婉拒，但事件名额和随机流跟着变），
            // 评价允许差 1 分以内。
            Assert.True(Math.Abs(Eval(id) - Eval(CmOf(id))) <= 1, $"{id} 评价 {Eval(id)} vs 承包 {Eval(CmOf(id))}");
        }

        // v0.27 第 6 批：委托按成本 + 薄利报价后，承包的好处主要是稳（不亏），不是暴利：小作坊承包仍比自己出资多赚 200 以上。
        Assert.True(Profit("tiny-cm") > Profit("tiny") + 200, "小作坊接承包比自己出资划算");
        Assert.True(Profit("std-rush-cm") < Profit("std-cm") - 500, "承包时赶工硬交被扣钱，不比按时交划算");
        // v0.27 第 6 批：报价按这部作品的预测成本，慢工（前置长）的工资也算进报价，所以慢工不再一定亏；只要求它不比按时做多赚太多。
        Assert.True(Profit("std-safe-cm") < Profit("std-cm") + 400, "承包时慢工不划算到哪去（制作费按预算表报，利润率不变）");
        Assert.True(Profit("min-cm") < 0, "人手不够接承包也亏");
        Assert.True(Profit("allstar-cm") < Profit("allstar") - 3000, "强团队承包被封顶");
        Assert.InRange(Of("std-cm-kpi").Count(r => r.Profit > Profit("std-cm")), 4, 16); // 对赌：一半一半

        static string CmOf(string id) => id == "mid-careful" ? "mid-cm" : id + "-cm";
        double Eval(string id) => Of(id).Average(r => r.Evaluation);
    }

    /// <summary>
    /// v0.28：成长锚点只验「边干边学 / 培养室 / 买人」本身，关掉事件跑——外包拖稿（outsource_late 默认等一周）
    /// 这类事件会压低外包多的做法的评价，那是事件的代价，不是成长机制的问题（带事件的数看 `batch --growth`）。
    /// </summary>
    private static readonly Lazy<List<BatchRun>> GrowthRuns = new(() =>
    {
        GameData data = TestEnv.LoadRealData();
        data.Incidents.Clear();
        return BatchSimulation.RunAll(data, 20, BatchSimulation.GrowthStrategies);
    });

    private static List<BatchRun> Grow(string id) => GrowthRuns.Value.FindAll(r => r.StrategyId == id);

    /// <summary>
    /// v0.24.1 连做 6 部（20 种子；v0.27 去掉事件后 10 种子时培养室 / 买人差得太近，噪声会翻转）：谁都不超过天赋上限；光靠培养练不出 85 以上；
    /// 只靠边干边学也会慢慢变好；买人评价最高；培养比买人便宜（花得少）但比不上买人——培养是「没钱、招不到人」时的路。
    /// </summary>
    [Trait("Data", "Full")]
    [Fact]
    public void Anchor_Growth_OverSixWorks()
    {
        Assert.All(GrowthRuns.Value, r => Assert.True(r.Completed && r.Evaluations.Count == 6, $"{r.StrategyId} 种子 {r.Seed}"));
        Assert.All(GrowthRuns.Value, r => Assert.Equal(0, r.OverPotential));
        Assert.All(Grow("grow-ojt").Concat(Grow("grow-room")).Concat(Grow("grow-room-basic")), r => Assert.True(r.TopSkill < 85, $"{r.StrategyId} 练出了 {r.TopSkill}"));

        double Last(string id) => Grow(id).Average(r => r.Evaluations[5]);
        double First(string id) => Grow(id).Average(r => r.Evaluations[0]);
        Assert.True(Last("grow-ojt") > First("grow-ojt") + 4, "边干边学：6 部之后明显变好");
        // v0.27.4：培养室改成按档次花钱买时间（没有讲师）。
        Assert.True(Last("grow-room-basic") > Last("grow-ojt"), "培养室：评价高过只靠边干边学");
        Assert.True(Last("grow-buy") > Last("grow-room-basic"), "买现成的人评价最高");
        Assert.True(Grow("grow-buy").Average(r => r.Headcount) > Grow("grow-room-basic").Average(r => r.Headcount));
    }

    /// <summary>v0.13：小作坊（6 人）靠外包能做完一季、利润远好于不外包；不外包做不完、全部亏损（v0.19 临时经济下小作坊 ≈ D～C）。</summary>
    [Fact]
    public void Anchor_TinyStudio_NeedsOutsourcing()
    {
        Assert.True(Of("tiny").Average(r => r.Profit) > Of("tiny-solo").Average(r => r.Profit) + 1500);
        Assert.True(Of("tiny").Average(r => r.Forced + r.Unfinished) <= 4);
        Assert.True(Of("tiny-solo").All(r => r.Profit < 0));
        Assert.True(Of("tiny-short").All(r => r.Forced + r.Unfinished == 0), "3 话短片应当做得完");
    }

    /// <summary>
    /// v0.15：全明星评价更高，但签约金 + 内耗让它不是万能解。
    /// v0.19：比较对象换成「懂行企划 + 中坚声优」的标准团队——不靠堆人，靠企划和声优也能赚得一样多。
    /// v0.20：热度让好番有口碑、核心粉丝多，全明星（B+）利润允许高于普通团队（强团队就该更赚，代价在签约金和招聘门槛），
    ///        但不能高出一个量级，也不能在几乎所有种子里同时压倒「一线声优」的标准团队。
    /// </summary>
    [Trait("Data", "Full")]
    [Fact]
    public void Anchor_AllStar_IsBetterButNotMoreProfitable()
    {
        Assert.True(Of("allstar").Average(r => r.Evaluation) > Of("std").Average(r => r.Evaluation) + 10);
        // v0.27.2：饱和放大让强作更强（JK 扎堆时全明星 +，普通团队不变），利润倍数放宽到「不超过一线声优标准团队的 3 倍」。
        Assert.True(Of("allstar").Average(r => r.Profit) < Of("std-va-top").Average(r => r.Profit) * 3);
        Assert.True(BatchSimulation.DominancePermille(Runs.Value, "allstar", "std-va-top") < 900);
        // v0.22.1：全明星不能压倒任何一种「合理的标准团队做法」（标准、懂行 + 声优、一线声优）。根治在 v0.24 人才市场。
        // v0.27.2：熟练度（波动收窄，全明星少了崩盘的种子）+ 饱和放大（强作更强）后，全明星对普通标准团队 100% 占优（单部作品里这合理：
        //   它评价高 35 分）；仍要求它压不倒「一线声优」的标准团队（最强的标准做法，现在 85%）。
        foreach (string id in new[] { "std-va-top" })
        {
            Assert.True(BatchSimulation.DominancePermille(Runs.Value, "allstar", id) < 900, $"全明星压倒了 {id}");
        }
    }

    /// <summary>
    /// v0.21 改编：原作读者拉高首话观众；但版权费 + 原作党期待让「普通团队改编」不比原创更赚，
    /// 强团队（全明星）接得住期待，改编能赚大钱。
    /// v0.22：原创也可能正好对上时段的人群（默认 JK 百合番放深夜），所以不再要求「全明星改编 &gt; 全明星原创」，
    /// 改成：改编赚不赚钱取决于团队接不接得住（全明星改编比普通团队改编多赚一大截），且和全明星原创在同一量级。
    /// </summary>
    [Fact]
    public void Anchor_Adaptation_PaysOnlyIfYouCanDeliver()
    {
        Assert.True(Of("std-adapt").Average(r => r.PremiereViewers) > Of("std").Average(r => r.PremiereViewers) * 11 / 10);
        Assert.True(Of("std-adapt").Average(r => r.Profit) < Of("std").Average(r => r.Profit) + 300);
        // v0.27：版权池从 6 个题材扩到 26 个，抽到的原作盘子平均变小（改编做法利润整体下降），只断言「强团队做改编明显更赚」。
        Assert.True(Of("allstar-adapt").Average(r => r.Profit) > Of("std-adapt").Average(r => r.Profit) + 600);
    }

    /// <summary>
    /// v0.23 宣传是放大器：普通番宣传顶多回本，顶格亏；好番宣传赚得多；烂番顶格宣传亏得比不宣传多；
    /// 深夜档电视广告比全日档亏得多；宣传定位对得上 &gt; 不定位，骗错了比不定位差、开播后掉得更多。
    /// </summary>
    [Fact]
    public void Anchor_PromotionAmplifiesQuality()
    {
        double P(string id) => Of(id).Average(r => r.Profit);
        double Retention(string id) => Of(id).Average(r => r.FinalViewers * 1000.0 / System.Math.Max(1, r.PremiereViewers));

        Assert.True(Of("std-promo-mid").Average(r => r.PremiereViewers) > Of("std-promo-none").Average(r => r.PremiereViewers) * 12 / 10, "中档宣传首话 +20% 以上");
        Assert.True(P("std-promo-low") > P("std-promo-none"), "低档宣传（便宜）普通番也回本");
        Assert.True(P("std-promo-top") < P("std-promo-none") - 500, "普通番顶格宣传亏（盘子不够大）");
        Assert.True(P("allstar-promo-mid") - P("allstar") > P("std-promo-mid") - P("std-promo-none") + 1000, "好番的宣传增益远大于普通番");
        Assert.True(P("careless-promo-top") < P("std-careless") - 1000, "烂番顶格宣传亏得比不宣传多");
        Assert.True(P("std-promo-tv-night") - P("std-promo-mid") < P("thoughtful-day-tv") - P("thoughtful-day-mid"), "电视广告在全日档比深夜档划算");

        Assert.True(P("std-claim-match") > P("std-promo-mid"), "宣传定位对得上 > 不定位");
        // v0.27.5：角色周边按观众构成的周边付费意愿算后，骗错了和不定位的利润贴在一起（±10 万内的噪声）；
        // 骗错的代价看留存和对得上的定位（下面两条）。
        Assert.True(P("std-claim-lie") < P("std-claim-match"), "骗错了 < 定位对得上");
        Assert.True(Retention("std-claim-lie") < Retention("std-claim-match"), "骗错了开播后掉得更多");
        Assert.All(Of("std-claim-lie"), r => Assert.Equal(PromoJudgements.DeceivedBad, r.Work!.Promotion!.Judgement));
        Assert.All(Of("std-claim-match"), r => Assert.Equal(PromoJudgements.Match, r.Work!.Promotion!.Judgement));
    }

    /// <summary>v0.23 破圈：普通番不破圈；破圈配方（B+ 以上 + 顶格宣传 + 全日档大众向）破圈后最终观众 ≥ 首话 × 2；烂番顶格宣传不破圈。</summary>
    [Trait("Data", "Full")]
    [Fact]
    public void Anchor_BreakoutNeedsQualityAndBuzz()
    {
        int Breakout(BatchRun r) => r.Work?.Promotion?.Breakout ?? 0;
        Assert.True(Of("std-promo-top").Count(r => Breakout(r) > 500) <= Seeds / 10, "普通番顶格宣传也几乎不破圈");
        Assert.All(Of("careless-promo-top"), r => Assert.Equal(0, Breakout(r)));
        // 破圈是赌：配方也不保证破，但真破了（破圈度 ≥ 500）的那几局，最终观众 ≥ 首话 × 1.8（首话本来就是全日档 140 万级）。
        var broke = Of("allstar-day-top").FindAll(r => Breakout(r) >= 500);
        Assert.NotEmpty(broke);
        Assert.All(broke, r => Assert.True(r.FinalViewers >= r.PremiereViewers * 18 / 10, $"种子 {r.Seed}：破圈 {Breakout(r)}‰，首话 {r.PremiereViewers} → 最终 {r.FinalViewers}"));
        Assert.True(Of("allstar-day-top").Average(r => (double)Breakout(r)) > Of("allstar").Average(r => (double)Breakout(r)) * 3, "宣传加快破圈");
    }

    /// <summary>
    /// v0.22 时段：同一个企划换时段，结果明显不同，且没有一个时段对所有题材都最好。
    /// 儿童题材（恐龙 / 机甲）放全日档比深夜档赚；宅向的 JK 放全日档不如深夜档；2003 年的网络配信不如深夜档。
    /// 人群人数随年份增长：2020 年开播的同一部番首话观众更多。
    /// </summary>
    [Fact]
    public void Anchor_SlotFitsGenre()
    {
        double Profit(string id) => Of(id).Average(r => r.Profit);
        Assert.True(Profit("std-thoughtful") > Profit("std-thoughtful-night") + 500, "恐龙番放全日档应明显好于深夜档");
        Assert.True(Profit("mecha-day") > Profit("mecha-night"));
        Assert.True(Profit("std") > Profit("std-day"), "JK（宅向）放全日档不如深夜档");
        Assert.True(Profit("std") > Profit("std-web"), "2003 年网络配信还不成气候");
        Assert.True(Of("std-day").Average(r => r.PremiereViewers) > Of("std").Average(r => r.PremiereViewers), "全日档人多");
        Assert.True(Of("std-2020").Average(r => r.PremiereViewers) > Of("std").Average(r => r.PremiereViewers) * 115 / 100, "观众盘子随年份增长");
    }

    /// <summary>v0.20 热度：一线声优开播观众明显多；好番观众留得住（最终 / 首话更高），烂番掉得多。</summary>
    [Trait("Data", "Full")]
    [Fact]
    public void Anchor_HeatFollowsVoiceAndQuality()
    {
        // v0.22.1：一线声优开播 +15～20%（以前 +50%）。
        Assert.True(Of("std-va-top").Average(r => r.PremiereViewers) > Of("std").Average(r => r.PremiereViewers) * 112 / 100);
        Assert.True(Of("std-va-rookie").Average(r => r.PremiereViewers) < Of("std").Average(r => r.PremiereViewers) * 105 / 100, "新人声优拉不动开播观众");
        double Retention(string id) => Of(id).Average(r => r.FinalViewers * 1000.0 / Math.Max(1, r.PremiereViewers));
        Assert.True(Retention("allstar") > 1000, "好番中后期观众上涨");
        Assert.True(Retention("std-random") < Retention("std"), "烂番观众掉得更多");
        // v0.26：承包（-cm）的授权 / 配信归委员会，不算在内。
        Assert.All(Runs.Value.Where(r => !r.StrategyId.EndsWith("-cm") && !r.StrategyId.Contains("-cm-")),
            r => Assert.True(r.License > 0 && r.Streaming > 0, $"{r.StrategyId} 三个渠道都应有收入"));
    }

    /// <summary>
    /// v0.19 / v0.19.1：企划与声优的分量（同一支标准团队）。
    /// 企划：随机 / 随手企划比默认（本身已是合理构成）低 2 档左右；懂行企划高于默认。
    /// 声优（v0.29 开发者定）：市场上的声优都比不请加分，档次越高越多——不请 &lt; 新人 &lt; 中坚 &lt; 一线，一线比不请明显高。
    /// （批量新人 bot 按演技挑，挑到的是演技 58～70 的「潜力新人」，所以离中坚不远；差在名气带来的开播期待。）
    /// </summary>
    [Trait("Data", "Full")]
    [Fact]
    public void Anchor_PlanAndVoiceMatter()
    {
        double std = Of("std").Average(r => r.Evaluation);
        Assert.True(Of("std-careless").Average(r => r.Evaluation) < std - 15);
        Assert.True(Of("std-random").Average(r => r.Evaluation) < std - 10);
        Assert.True(Of("std-thoughtful").Average(r => r.Evaluation) > std);
        double rookie = Of("std-va-rookie").Average(r => r.Evaluation);
        double mid = Of("std-va-mid").Average(r => r.Evaluation);
        double top = Of("std-va-top").Average(r => r.Evaluation);
        Assert.True(rookie > std, $"新人声优 {rookie} 应比不请 {std} 高");
        Assert.True(mid > rookie, $"中坚 {mid} 应比新人 {rookie} 高");
        Assert.True(top > mid, $"一线 {top} 应比中坚 {mid} 高");
        Assert.True(top > std + 8, $"一线 {top} 应比不请 {std} 明显高");
    }

    /// <summary>v0.15：部门接外单后比不接明显更赚钱。</summary>
    [Fact]
    public void Anchor_ExternalOrders_PayForDepartments()
    {
        Assert.True(Of("dept-ext").Average(r => r.Profit) > Of("std-dept").Average(r => r.Profit) + 1000);
        Assert.All(Of("dept-ext"), r => Assert.True(r.ExternalIncome > 0));
    }

    /// <summary>设计 §10.1：人越多不一定越好——大团队的利润不应高于标准团队。</summary>
    [Fact]
    public void Anchor_BiggerTeam_IsNotMoreProfitable()
    {
        Assert.True(Of("big").Average(r => r.Profit) < Of("std").Average(r => r.Profit));
    }

    /// <summary>加班盈亏锚点：全程加班不划算；定档太紧（前置 6 周）必然大量赶工。</summary>
    [Fact]
    public void Anchor_FullOvertimeAndRushedSchedule_AreWorseThanStandard()
    {
        Assert.True(Of("std-ot").Average(r => r.Profit) < Of("std").Average(r => r.Profit));
        Assert.True(Of("std-rush").Average(r => r.Evaluation) < Of("std").Average(r => r.Evaluation));
        Assert.True(Of("std-rush").Average(r => r.Forced + r.Unfinished) >= 6);
    }

    /// <summary>
    /// W8 验收「没有明显的万能解」：没有一种做法在 ≥ 90% 的种子里同时压倒所有其他做法。
    /// v0.12 实测不通过（全明星压倒全部；保守定档压倒标准定档），原因与方案见测试报告，等开发者决定平衡方向。
    /// </summary>
    [Fact]
    public void NoStrategy_DominatesAllOthers()
    {
        foreach (BatchStrategy a in BatchSimulation.Strategies)
        {
            bool dominatesAll = BatchSimulation.Strategies
                .Where(b => b.Id != a.Id)
                .All(b => BatchSimulation.DominancePermille(Runs.Value, a.Id, b.Id) >= 900);
            Assert.False(dominatesAll, $"万能解：{a.Id}");
        }
    }

    /// <summary>推迟测试 1：区域设置无关——de-DE / ja-JP / ar-SA 下黄金场景快照与不变区域完全相同。</summary>
    [Fact]
    public void Simulation_IsCultureIndependent()
    {
        string expected = RunGoldenUnder(CultureInfo.InvariantCulture);
        foreach (string name in new[] { "de-DE", "ja-JP", "ar-SA", "tr-TR" })
        {
            Assert.Equal(expected, RunGoldenUnder(new CultureInfo(name)));
        }
    }

    /// <summary>推迟测试 2（缩小为 20 种子 × 3 落下策略）：播出不变量 + 账目守恒 + 快照无浮点。</summary>
    [Fact]
    public void MultiSeed_InvariantsHold()
    {
        GameData data = TestEnv.LoadRealData();
        foreach (DropOption option in new[] { DropOption.Delay, DropOption.Recap, DropOption.Unfinished })
        {
            for (ulong seed = 1; seed <= Seeds; seed++)
            {
                var state = new GameState(2003, seed, data);
                ScenarioSetup.AddMinimumTeam(state);
                AnimeWork work = ScenarioSetup.CreateSeason(state, "不变量", 12);
                var sim = new Simulation(state);
                long overhead = 0;
                long incidentFunds = 0;
                for (int i = 0; i < 150 && !work.Evaluated; i++)
                {
                    sim.AdvanceWeek();
                    foreach (Common.GameEvent e in state.PendingEvents)
                    {
                        if (e is WeeklyFinanceEvent f)
                        {
                            overhead += f.StudioOverhead;
                        }
                    }

                    state.PendingEvents.Clear();
                    while (state.PendingDecisions.Count > 0)
                    {
                        sim.ApplyCommand(new ResolveDeadlineCommand { DecisionId = state.PendingDecisions[0].Id, Option = option });
                    }
                }

                string where = $"种子 {seed} / {option}";
                Assert.True(work.Evaluated, where);

                // 播出：AirSlot 唯一且连续；播出周随 AirSlot 严格递增；每个正片都播出。
                List<Episode> bySlot = work.Episodes.OrderBy(e => e.AirSlot).ToList();
                for (int k = 0; k < bySlot.Count; k++)
                {
                    Assert.Equal(k + 1, bySlot[k].AirSlot);
                    Assert.Equal(DeliveryStatus.Aired, bySlot[k].DeliveryStatus);
                    if (k > 0)
                    {
                        Assert.True(bySlot[k].BroadcastWeekIndex > bySlot[k - 1].BroadcastWeekIndex, where);
                    }
                }

                Assert.Equal(12, work.Episodes.Count(e => e.EpisodeNo > 0));

                // 账目守恒：资金 = 开局 + 作品收入 − 作品成本 − 工作室开销（本场景没有涉及资金的事件效果）。
                Assert.Equal(3000 + work.Revenue - work.Cost - overhead - incidentFunds, state.Funds);

                // 人气、评价在合法范围。
                Assert.InRange(work.Evaluation, 0, 100);
                Assert.All(state.Characters, c => Assert.True(c.Attention >= 0 && c.Affection >= 0, where));
            }
        }
    }

    /// <summary>
    /// 推迟测试 3：「待决存档 → 读档 → 继续」与不存档直接继续结果完全相同
    /// （存档发生在有落下待决、有未处理事件的那一周）。
    /// </summary>
    [Fact]
    public void SaveDuringPendingDecision_ThenLoad_MatchesUninterruptedRun()
    {
        GameData data = TestEnv.LoadRealData();
        var state = new GameState(2003, 20260926UL, data);
        ScenarioSetup.AddMinimumTeam(state);
        AnimeWork work = ScenarioSetup.CreateSeason(state, "存档", 12);
        var sim = new Simulation(state);
        for (int i = 0; i < 80 && state.PendingDecisions.Count == 0; i++)
        {
            sim.AdvanceWeek();
            state.PendingEvents.Clear();
        }

        Assert.NotEmpty(state.PendingDecisions);
        Assert.Throws<InvalidOperationException>(() => sim.AdvanceWeek()); // 有待决时拒绝推进，状态不变

        string json = JsonConvert.SerializeObject(state.Capture());
        GameState loaded = GameState.Restore(JsonConvert.DeserializeObject<GameSnapshot>(json)!, data);
        Assert.Equal(json, JsonConvert.SerializeObject(loaded.Capture()));

        Finish(state);
        Finish(loaded);
        Assert.Equal(JsonConvert.SerializeObject(state.Capture()), JsonConvert.SerializeObject(loaded.Capture()));
        Assert.True(work.Evaluated);
    }

    private static void Finish(GameState state)
    {
        var sim = new Simulation(state);
        AnimeWork work = state.Works[0];
        for (int i = 0; i < 150 && !work.Evaluated; i++)
        {
            while (state.PendingDecisions.Count > 0)
            {
                sim.ApplyCommand(new ResolveDeadlineCommand { DecisionId = state.PendingDecisions[0].Id, Option = DropOption.Delay });
            }

            sim.AdvanceWeek();
            state.PendingEvents.Clear();
        }
    }

    private static string RunGoldenUnder(CultureInfo culture)
    {
        CultureInfo previous = Thread.CurrentThread.CurrentCulture;
        CultureInfo previousUi = Thread.CurrentThread.CurrentUICulture;
        try
        {
            Thread.CurrentThread.CurrentCulture = culture;
            Thread.CurrentThread.CurrentUICulture = culture;
            GameData data = TestEnv.LoadRealData(); // 加载也在该区域下进行
            var state = new GameState(2003, 20260926UL, data);
            ScenarioSetup.AddMinimumTeam(state);
            AnimeWork work = ScenarioSetup.CreateSeason(state, "区域", 12);
            Finish(state);
            string comments = string.Join("|", Content.CommentGenerator.ForEpisode(state, work, work.Episodes[3]).All().Select(c => c.Text));
            return JsonConvert.SerializeObject(state.Capture()) + comments;
        }
        finally
        {
            Thread.CurrentThread.CurrentCulture = previous;
            Thread.CurrentThread.CurrentUICulture = previousUi;
        }
    }
}
