using AnimeStudio.Core.Model;
using AnimeStudio.Core.Sim;
using Xunit;

namespace AnimeStudio.Core.Tests;

/// <summary>
/// 黄金指纹（v0.4.2 引入）：固定种子 + 固定场景（min 团队、前置 12 周、落下选 Delay）跑完整季，
/// 与 Console `--fingerprint` 同算法的三层 sha256 必须等于记录值。
/// 任何改动了数值结果的提交都会在这里红——这是预期：确认改动有意后，
/// 用 Console `--team min --preweeks 12 --fingerprint` 重新取值并更新下方常量，
/// 同时在版本文档里写明「指纹变更」及原因。
/// 分层用途：rng 不同 → 随机数/推进层；curves 不同 → 曲线插值；只有 snapshot 不同 → 其余逻辑。
/// </summary>
public class GoldenFingerprintTests
{
    // v0.7：事件系统每周消耗 EventRng 抽触发、快照新增事件字段与作品评价 → Rng 与 Snapshot 变更；曲线不变。
    // v0.8：话型卡 ID 带命名空间、快照新增角色 / 演员表 / 观众印象 → 仅 Snapshot 变更；
    //       Rng 不变（人气不抽随机数；粉丝呼声在此场景没有候选，不抽 EventRng），曲线不变。
    // v0.19：分数体系（技能分值、相对质量、因子层）改变了质量 → 崩坏判定与事件触发随之变化 → rng、snapshot 变更；曲线不变。
    // v0.19.1：声优表演改为凸曲线、基准 620 → 720 → rng、snapshot 变更。
    // v0.27 5.3（竞争轻度接入）：同季竞品改读对手、题材新鲜度读风向 → 基准 / 期待变 → 质量 → 崩坏判定 → rng、snapshot 变；curves 不变。
    // v0.27.2（潮流与题材熟练度）：熟练度让有效技能 + 加成、个人波动收窄；潮流 / 季初导视改期待；饱和放大评价偏离
    //       → 质量 → 崩坏判定 → rng、snapshot 变；SchemaVersion 27 → 28；curves 不变。
    // v0.28（事件第一批）：正式数据有了 25 个事件 → 每周按候选抽事件随机流（时间刻用稳定哈希，不抽）→ rng 变更；curves 不变。
    // v0.31（累加制）：波动改为每人每周每次分配抽一次 PipelineRng；崩坏改为记贡献时每 10 点按人的状态判一次（也抽 PipelineRng）→ rng 变更；curves 不变。
    // v0.35（题材 26 → 83）：竞争平均撞车、饱和度改按「这一年已经出现的题材数」摊，对手题材分布变（83 个题材、默认权重 10 → 3）
    //       → 同季竞品 / 期待 → 质量 → 崩坏判定 → rng、snapshot 变；curves 不变。
    private const string ExpectedRng = "cfea249758a027d92941798f1e9fbf95a81bc13a94c9f5db391cf11d2f7c646f";
    private const string ExpectedCurves = "4e31451967fc35ffa18da5ce840599b5573f1ca3440ebfebc85553e458d47caa";
    // v0.9：快照新增资金、周薪、作品收支、余裕打磨 → 仅 Snapshot 变更（此场景评价 45 < 50，不触发涨薪，不抽 EventRng；
    //       士气保持默认 500，产能不变）。
    // v0.10：快照新增作品题材 ElementIds → 仅 Snapshot 变更（评论不进快照、不推进 ContentRng；此场景没有播出类事件）。
    // v0.13：只有 SchemaVersion 8 → 9（外包字段为空时不写进快照，其余内容逐字节相同）。
    // v0.16：SchemaVersion 11 → 12、快照新增 WorldSeed；角色周边让完结收益变化（纪子 / 学姐 2 星）。
    //       rng、curves 不变（此场景不签声优，谈判以外不抽随机数）。
    // v0.20：SchemaVersion 13 → 14、快照新增期待 / 观众 / 核心粉丝 / 分渠道收入；收入改为三个渠道。
    //       rng、curves 不变（热度不抽随机数）。
    // v0.21：SchemaVersion 14 → 15、快照新增 IP、版权池（本地 Rng 派生）、作品 IpId / SeasonNo、角色 IpId。
    //       rng、curves 不变（版权池不消耗三路随机流）。
    // v0.22：SchemaVersion 15 → 16；观众改为人群盘子（题材 × 时段 × 年份）、关系 / 调性判定、付费意愿；默认演员带定位。
    //       rng、curves 不变（受众不抽随机数）。
    // v0.22.1：收入 / 口碑 / 核心粉丝曲线重标定（试玩：C+ 赚翻倍太多、一线声优 +50% 太夸张）→ snapshot 变更；rng、curves 不变。
    // v0.23：SchemaVersion 16 → 17（宣传字段为空时不写进快照；此场景不宣传，数值不变）→ 只有 snapshot 变更。
    // v0.23.2：SchemaVersion 17 → 18、每话新增口碑因子 WomFactors（各条之和 = 观众变化）；公式不变（batch 输出逐字节相同）→ 只有 snapshot 变更。
    // v0.24：SchemaVersion 18 → 19；员工新增天赋上限 / 入行年份，快照带人才市场候选人（本地 Rng 派生，不消耗三路随机流）。
    //       基准不再随年份涨，但此场景 46 周没跨年 → 数值不变；rng、curves 不变，只有 snapshot 变更。
    // v0.24.1：SchemaVersion 19 → 20；员工边干边学（46 周里最小团队技能涨了 1～3）→ 质量 → 崩坏 / 事件判定变化 → rng、snapshot 变更；curves 不变。
    // v0.25：SchemaVersion 20 → 21（预算档 / 大制作字段为默认值时不写进快照；此场景全标准档）→ 只有 snapshot 变更（逐字段对比只差版本号）。
    // v0.26：SchemaVersion 21 → 22；快照带委托公告板（本地 Rng 派生，不消耗三路随机流；此场景不接委托）
    //       → 只有 snapshot 变更（逐字段对比：只差版本号 + 公告板一块）。
    // v0.27（承包调整）：公告板委托书的制作费（按实绩报价、每话基准 395 → 430）、每张多一条交付底线 → 只有 snapshot 变更；
    //       此场景不接委托，作品数值不变；rng、curves 不变。schema 不升（新字段默认值不写）。
    // v0.27（工作室评级）：SchemaVersion 22 → 23；快照带星数 / 进度 / 评级日志（不抽随机数）；此场景完结评价 45 → 评级进度 +50。
    //       rng、curves 不变，只有 snapshot 变更。
    // v0.27（事件清空 + 士气 0～100）：SchemaVersion 23 → 24；正式数据里的事件全部移除 → 不再抽事件随机数 → rng 变更；
    //       士气改 0～100、每周回到基线 50 → snapshot 变更。curves 不变。续作观众此场景不涉及。
    // v0.27（委托制作费 = 成本 + 薄利）：档次倍率压到 950 / 1000 / 1050 / 1100‰、高两档参股分成 → 公告板委托书制作费变
    //       → 只有 snapshot 变更（此场景不接委托）；rng、curves 不变，schema 不升（新字段默认值不写）。
    // v0.27（删除制作进行 + 原声碟按比例）：SchemaVersion 24 → 25（迁移把旧档制作进行改成演出家）；此场景没有制作进行、
    //       不做原创配乐 → 只有版本号变 → 只有 snapshot 变更；rng、curves 不变。
    // v0.27（对手工作室模拟）：SchemaVersion 25 → 26、快照多了业界 Market（本地 Rng 派生，不消耗三路随机流；玩家数值不读它）
    //       → 只有 snapshot 变更；rng、curves 不变；batch / career 输出逐字节不变。
    // v0.27 第 5 批 5.1（对手别死太快：保护期、收购、接外包、预算按班底）：只有快照里的业界变 → 只有 snapshot 变更；rng、curves 不变。
    // v0.27 5.2（20 个新题材）：版权池 / 公告板 / 对手选题都从 26 个题材里抽 → snapshot 变；此场景作品题材不变，rng、curves 不变。
    // v0.27 5.5（录音棚）：SchemaVersion 26 → 27（此场景不建房间，Rooms 为空不写）→ 只有 snapshot 变；rng、curves 不变。
    // v0.27 第 6 批（续作回流、委托按成本报价）：此场景没有续作、不接委托；公告板委托书的制作费变 → 只有 snapshot 变；rng、curves 不变。
    // v0.27.3（潮流扩大盘子 + 余热、续作只罚比上一季差）：对手作品观众乘潮流盘子、潮流记下去年 → 快照里的业界变 → 只有 snapshot 变；
    //       此场景没有续作，rng、curves 不变。schema 不升（新字段默认值不写）。
    // v0.27.5（自然经济 A：福利偏好、质量敏感度、角色卖相、配信买断）：此场景有泳装回（福利度改人群盘子）、做差了的话流失按观众构成，
    //       角色收入单独记 CharacterRevenue → 观众 / 收入 / 快照变；rng、curves 不变（这些机制都不抽随机数）。schema 不升。
    // v0.27.10（季度榜、霸权隔季）：业界多记季度榜（SeasonCharts）、同一家霸权隔两季 → 只有 snapshot 变；rng、curves 不变。
    // v0.27.11（对手观众和玩家同口径）：对手观众随年代线性涨、选时段跟盘子、评价曲线低端抬高、霸权中位数门槛 2.5 → 1.8 倍
    //       → 快照里的业界变 → 只有 snapshot 变；rng、curves 不变。schema 不升（RevenueViewers 默认 0 不写）。
    // v0.27.12（对手题材分散）：预设工作室补新题材偏好、热度反馈下限 → 业界选题变 → 只有 snapshot 变；rng、curves 不变。
    // v0.27.13（对手收入按评价折、榜单点数按评价打折）：对手收入观众 RevenueViewers 基准年也写（按 revenueReachCurve 折）→ 业界资金 / 倒闭变
    //       → 只有 snapshot 变；rng、curves 不变。schema 不升。
    // v0.27.14（榜单点数曲线放宽中段、对手收入曲线放宽 40 分附近）：业界资金变 → 只有 snapshot 变；rng、curves 不变。
    // v0.28（事件第一批）：事件按默认结算进快照（事件日志、冷却、员工士气 / 周薪 / 疲劳、工序暂停等）→ snapshot 变；
    //       事件实例多了时间刻 / 标题 / 正文，完美主义特质进人才市场（候选人多抽一次本地 Rng）。schema 不升（新字段默认值不写或旧档为空）。
    // v0.28.1（事件时间刻去掉周几 / 时段窗口，改为种子哈希 mod 28）：快照里事件实例的 Tick 变 → 只有 snapshot 变；rng、curves 不变。
    // v0.29（资金与破产）：SchemaVersion 28 → 29、声优池记下年度更新年份（VoicePoolYear）→ 只有 snapshot 变；rng、curves 不变。
    //       此场景是 new GameState（不开银行）、不签声优（无名声优演技 45 → 35 与曲线零点同步，表演分不变）、不建部门；
    //       人才市场保证每次刷新都有宣传可招（候选人多一个，本地 Rng）→ 快照里的候选人变。
    // v0.31（累加制）：SchemaVersion 29 → 30；工序记分数 / 基准工作量 / 崩坏处数，单话分改为比值‰，五档预算、自动精修、
    //       崩坏按处数（比例扣分、缺工作量 × 40% 折算）→ snapshot 变更。
    //       之后：崩坏扣分改为整话修正（完成度层）、维度合成加底权重（底 1 + 卡上权重 × 2）、配音外包水平 50 → 66 → 只有 snapshot 变。
    // v0.32（质量底座）：SchemaVersion 30 → 31；精修修崩坏改按概率（抽 PipelineRng）。此场景最小团队做不完、没有精修，
    //       PipelineRng 终态不变 → rng、curves 不变，只有 snapshot 变。
    // v0.33（职种）：SchemaVersion 31 → 32；仕上 → 摄影·CG（年代系数 2003 年 400‰，画面分降）、员工八项属性、班长只往上拉 + 超门槛加分。
    //       此场景没有班长、不进人才市场 → rng、curves 不变，只有 snapshot 变。
    // v0.34（研究）：SchemaVersion 32 → 33。此场景 new GameState 不开研究（题材全部可用、工艺不乘），没有业界 → 只有 snapshot 变。
    // v0.35（题材扩充）：竞争平均撞车的分母变成当年已出现的题材数 → 期待 → 质量 → 崩坏判定 → rng、snapshot 变；curves 不变。
    // v0.36（看点）：SchemaVersion 33 → 34。此场景不选看点，校园日常 × 史前不在搭配表里 → rng、curves 不变，只有 snapshot 变。
    // v0.37（看点·机制）：SchemaVersion 34 → 35。此场景不选技法 → 不判定、不抽 EventRng → rng、curves 不变，只有 snapshot 变。
    // v0.38（人物）：SchemaVersion 35 → 36；角色存人物设定、演员按叙事定位、关系类型声明百合、人气读适配度 × 市场系数、
    //       CP 每对每话涨、删撞型 / 人数扣分。人气和 CP 不抽随机数，此场景不生成原作 → rng、curves 不变，只有 snapshot 变。
    // v0.39（专业部门）：SchemaVersion 36 → 37；房间并入部门升级、外单按星级和单子类型、品牌 / 音效库 / 选角豁免等存档字段。
    //       此场景无部门、不下工程包 → rng、curves 不变，只有 snapshot 变。
    // v0.40（质量部 + 人力部）：SchemaVersion 37 → 38；检查 / 人事进人才市场（候选人变）、取消 70 封顶（成长变）。
    //       此场景无部门、不进人才市场招人 → rng、curves 不变，只有 snapshot 变。
    // v0.41（市场部 + 周边）：SchemaVersion 38 → 39；完结收入删掉人气第 1 角色 / 角色星级周边 / 角色付费意愿那一块（作品收入、资金变），
    //       不再记 CharacterRevenue。此场景不抽随机数的地方变了、rng 序列不变 → rng、curves 不变，只有 snapshot 变。
    // v0.42（版权合作）：SchemaVersion 39 → 40；快照多记邀约刷到的季、邀约编号（播出中来过邀约，没签、已过期）。邀约用本地 Rng → rng、curves 不变，只有 snapshot 变。
    // v0.43（委托判定层）：条款不再存 Timing（全部完结时判）→ 公告板委托书少一个字段 → 只有 snapshot 变；rng、curves 不变，schema 不升。
    // v0.44（大事记）：SchemaVersion 40 → 41；快照多一份大事记（本作开播 / 完结、对手立项 / 开播 / 完结等）。记录不抽随机数 → rng、curves 不变，只有 snapshot 变。
    private const string ExpectedSnapshot = "b3c1c699efb51f97d464854fc47ce6db02d1da8674f8abca76393033e8370449";

    [Trait("Data", "Full")]
    [Fact]
    public void MinTeamSeason_MatchesGoldenFingerprints()
    {
        // v0.17：场景与算法抽到 Core 的 GoldenScenario，Console 与 Unity 冒烟共用。
        Fingerprints fp = GoldenScenario.Compute(GoldenScenario.Run(TestEnv.LoadRealData()));

        Assert.Equal(ExpectedCurves, fp.Curves);
        Assert.Equal(ExpectedRng, fp.Rng);
        Assert.Equal(ExpectedSnapshot, fp.Snapshot);
    }
}
