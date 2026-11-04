using System;
using System.Collections.Generic;

namespace AnimeStudio.Core.Model;

/// <summary>
/// 快照迁移链：读档时把旧版本快照逐级迁移到当前 SchemaVersion（v1 → v2 → v3 …）。
/// 规则：
///   - 每个版本提升写一个 MigrateVnToVnPlus1，只做「补默认值 / 平移字段」，不删字段；
///   - 永不修改已发布版本的迁移函数（旧存档必须永远可读）；
///   - 每次提升 SchemaVersion 时，在 tests/fixtures/saves/ 保存一份新版本真实快照，
///     并保留全部旧版本快照（守护测试逐一验证可读且能继续运行）。
/// </summary>
public static class SnapshotMigrations
{
    /// <summary>当前快照结构版本。</summary>
    public const int CurrentVersion = 41;

    /// <summary>把快照迁移到当前版本（原地修改）。版本高于当前说明快照来自更新的游戏，直接拒绝。</summary>
    public static void Migrate(GameSnapshot snapshot)
    {
        if (snapshot is null)
        {
            throw new ArgumentNullException(nameof(snapshot));
        }

        if (snapshot.SchemaVersion > CurrentVersion)
        {
            throw new InvalidOperationException(
                $"快照 SchemaVersion = {snapshot.SchemaVersion} 高于当前支持的 {CurrentVersion}（来自更新版本的游戏？）。");
        }

        while (snapshot.SchemaVersion < CurrentVersion)
        {
            switch (snapshot.SchemaVersion)
            {
                case 0:
                    MigrateV0ToV1(snapshot);
                    break;
                case 1:
                    MigrateV1ToV2(snapshot);
                    break;
                case 2:
                    MigrateV2ToV3(snapshot);
                    break;
                case 3:
                    MigrateV3ToV4(snapshot);
                    break;
                case 4:
                    MigrateV4ToV5(snapshot);
                    break;
                case 5:
                    MigrateV5ToV6(snapshot);
                    break;
                case 6:
                    MigrateV6ToV7(snapshot);
                    break;
                case 7:
                    MigrateV7ToV8(snapshot);
                    break;
                case 8:
                    MigrateV8ToV9(snapshot);
                    break;
                case 9:
                    MigrateV9ToV10(snapshot);
                    break;
                case 10:
                    MigrateV10ToV11(snapshot);
                    break;
                case 11:
                    MigrateV11ToV12(snapshot);
                    break;
                case 12:
                    MigrateV12ToV13(snapshot);
                    break;
                case 13:
                    MigrateV13ToV14(snapshot);
                    break;
                case 14:
                    MigrateV14ToV15(snapshot);
                    break;
                case 15:
                    MigrateV15ToV16(snapshot);
                    break;
                case 16:
                    MigrateV16ToV17(snapshot);
                    break;
                case 17:
                    MigrateV17ToV18(snapshot);
                    break;
                case 18:
                    MigrateV18ToV19(snapshot);
                    break;
                case 19:
                    MigrateV19ToV20(snapshot);
                    break;
                case 20:
                    MigrateV20ToV21(snapshot);
                    break;
                case 21:
                    MigrateV21ToV22(snapshot);
                    break;
                case 22:
                    MigrateV22ToV23(snapshot);
                    break;
                case 23:
                    MigrateV23ToV24(snapshot);
                    break;
                case 24:
                    MigrateV24ToV25(snapshot);
                    break;
                case 25:
                    MigrateV25ToV26(snapshot);
                    break;
                case 26:
                    MigrateV26ToV27(snapshot);
                    break;
                case 27:
                    MigrateV27ToV28(snapshot);
                    break;
                case 28:
                    MigrateV28ToV29(snapshot);
                    break;
                case 29:
                    MigrateV29ToV30(snapshot);
                    break;
                case 30:
                    MigrateV30ToV31(snapshot);
                    break;
                case 31:
                    MigrateV31ToV32(snapshot);
                    break;
                case 32:
                    // v0.34 研究：快照只改版本号（Research = null）。新局旧档补研究要读 research.json，在 GameState.Restore 里做（ResearchSystem.SeedLegacy）。
                    snapshot.SchemaVersion = 33;
                    break;
                case 33:
                    // v0.36 看点：作品新增内核 / 技法列表（旧作品为空）、维度加成新增 Tenths（旧为 0）。快照只改版本号；
                    // 研究档补内核 / 技法的常识自带要读 research.json，在 GameState.Restore 里做（ResearchSystem.SeedSellingPoints）。
                    snapshot.SchemaVersion = 34;
                    break;
                case 34:
                    // v0.37 机制组技法：作品新增一人原画指定者、赞助费、隐形标签，话新增专属卡判定（旧档都为空）。快照只改版本号。
                    snapshot.SchemaVersion = 35;
                    break;
                case 35:
                    // v0.38 人物：角色的原型 / 定位在反序列化时就换成了性格 / 性别（Character、RightsCharacter 的旧字段 setter），
                    // 演员 Role 的数字沿用（旧 Main = 1 → 伙伴），声优擅长原型换成性格。快照只改版本号。
                    snapshot.SchemaVersion = 36;
                    break;
                case 36:
                    // v0.39 专业部门：部门名声删掉（旧字段读入时忽略）；录音棚换成音响部升级 / 退费、旧外单邀约清掉要读 departments.json，
                    // 在 GameState.Restore 里做（DepartmentSystem.MigrateLegacy）。声优选角的旧加成（VoiceCastingBonus）不再读。
                    // 旧外单邀约（买工程包的那种）接不了了，清掉；已经接下的照旧算完。
                    snapshot.ExternalOffers.Clear();
                    snapshot.SchemaVersion = 37;
                    break;
                case 37:
                    // v0.40 质量部 + 人力部：团队新增挂靠作品 / 修复点 / 猎头单，候选人新增专属，员工新增潜力课次数（旧档都为空）。
                    // 开研究的局「已建培养室 → 人力部已研究 + 补建人力部」要读 departments.json / research.json，在 GameState.Restore 里做
                    // （CoverageSystem.MigrateLegacy）。快照只改版本号。
                    snapshot.SchemaVersion = 38;
                    break;
                case 38:
                    // v0.41 市场部 + 周边：新增周边商品线、适配记录（旧档为空）；作品的角色收入（CharacterRevenue）不再记，旧字段读入时忽略。只改版本号。
                    snapshot.SchemaVersion = 39;
                    break;
                case 39:
                    // v0.42 版权合作：新增邀约、合约、商务拓展有效期（旧档为空 / 0）。只改版本号。
                    snapshot.SchemaVersion = 40;
                    break;
                case 40:
                    // v0.44 大事记：新增 Chronicle（旧档为空，旧的开播 / 霸权等不补记）。只改版本号。
                    snapshot.SchemaVersion = 41;
                    break;
                default:
                    throw new InvalidOperationException(
                        $"未知快照版本 {snapshot.SchemaVersion}，无法迁移。");
            }
        }
    }

    /// <summary>
    /// v0（v0.4 及以前，无 SchemaVersion 字段）→ v1：
    ///   - 补 SchemaVersion；
    ///   - 补每话 AirSlot。v0 的总集篇插入会整体重编号，播出顺序即列表顺序，
    ///     因此 AirSlot = 列表位置 + 1（字段缺失时反序列化为 0，仅在为 0 时补写）。
    /// </summary>
    private static void MigrateV0ToV1(GameSnapshot snapshot)
    {
        foreach (AnimeWork work in snapshot.Works)
        {
            int slot = 0;
            foreach (Episode episode in work.Episodes)
            {
                slot++;
                if (episode.AirSlot == 0)
                {
                    episode.AirSlot = slot;
                }
            }
        }

        snapshot.SchemaVersion = 1;
    }

    /// <summary>
    /// v1（v0.4.1）→ v2（v0.4.2）：
    ///   - Episode.Index 改名 EpisodeNo：由 Episode 上的只写别名属性在反序列化时平移，此处无需处理；
    ///   - 补 Episode.EpisodeId：按作品列表顺序、作品内 AirSlot 升序依次分配 1, 2, 3…（全局唯一，含总集篇）；
    ///   - PendingDecision.EpisodeIndex（制作编号）→ EpisodeId：在同作品内按 EpisodeNo 查找正片
    ///     （v1 待决事项只会指向正片；总集篇立即完成、不会落下）。
    ///   - 已删除字段（Episode.Priority、Employee.OverrideProcessId）反序列化时被忽略。
    /// </summary>
    private static void MigrateV1ToV2(GameSnapshot snapshot)
    {
        int nextId = 1;
        foreach (AnimeWork work in snapshot.Works)
        {
            var ordered = new System.Collections.Generic.List<Episode>(work.Episodes);
            // 稳定插入排序（AirSlot 升序）：不依赖 List.Sort 的不稳定实现。
            for (int i = 1; i < ordered.Count; i++)
            {
                Episode current = ordered[i];
                int j = i - 1;
                while (j >= 0 && ordered[j].AirSlot > current.AirSlot)
                {
                    ordered[j + 1] = ordered[j];
                    j--;
                }

                ordered[j + 1] = current;
            }

            foreach (Episode episode in ordered)
            {
                episode.EpisodeId = nextId++;
            }
        }

        foreach (PendingDecision decision in snapshot.PendingDecisions)
        {
            if (decision.EpisodeId != 0)
            {
                continue;
            }

            foreach (AnimeWork work in snapshot.Works)
            {
                if (work.Id != decision.WorkId)
                {
                    continue;
                }

                foreach (Episode episode in work.Episodes)
                {
                    if (episode.EpisodeNo == decision.LegacyEpisodeIndex && episode.EpisodeNo > 0)
                    {
                        decision.EpisodeId = episode.EpisodeId;
                        break;
                    }
                }
            }

            if (decision.EpisodeId == 0)
            {
                throw new InvalidOperationException(
                    $"v1→v2 迁移失败：待决事项 {decision.Id} 指向的作品 {decision.WorkId} 第 {decision.LegacyEpisodeIndex} 话不存在。");
            }
        }

        snapshot.SchemaVersion = 2;
    }

    /// <summary>
    /// v2（v0.4.2）→ v3（v0.5）：
    ///   - 补 Teams：v2 全员视为一个团队，补建团队 1（「一号团队」），
    ///     房间容量 = max(员工数, 20)（20 = v0.5 发布时 balance.startingRoomCapacity，写死以保证迁移结果不随配置变化）；
    ///   - Employee.TeamId / AnimeWork.TeamId 字段缺失时反序列化默认值即为 1，无需处理；
    ///   - 班长未设（LeaderId = 0）。
    /// </summary>
    private static void MigrateV2ToV3(GameSnapshot snapshot)
    {
        if (snapshot.Teams.Count == 0)
        {
            int capacity = snapshot.Employees.Count > 20 ? snapshot.Employees.Count : 20;
            snapshot.Teams.Add(new Team
            {
                Id = Team.StartingTeamId,
                Name = Team.StartingTeamName,
                RoomCapacity = capacity,
            });
        }

        snapshot.SchemaVersion = 3;
    }

    /// <summary>v0.6 发布时的职种 → 技能维度映射（写死，迁移结果不随配置变化）。</summary>
    private static readonly (string JobId, string Dimension)[] V4JobDimensions =
    {
        ("screenwriter", "script"),
        ("director", "direction"),
        ("key-animator", "animation"),
        ("inbetweener", "animation"),
        ("artist", "visual"),
        ("finisher", "visual"),
        ("cg-artist", "visual"),
    };

    /// <summary>
    /// v3（v0.5）→ v4（v0.6 质量系统）：
    ///   - 五维技能全 0 的员工（v0.6 前场景未设技能）：按职种把对应维度补为 60（v0.6 场景默认技能，写死）；
    ///   - 已交片 / 已播出的话标记 QualitySettled（质量为空，不补算）；
    ///   - 在制话中已完工且 Quality 为 0 的工序：确定性回填（见 V4BackfillQuality），避免交片时该维度为 0；
    ///   - 其余新字段（Episode.Quality / OverallQuality / Breakdown / GodAnimation）取反序列化默认值。
    /// </summary>
    private static void MigrateV3ToV4(GameSnapshot snapshot)
    {
        foreach (Employee employee in snapshot.Employees)
        {
            SkillSet s = employee.Skills;
            if (s.Script != 0 || s.Direction != 0 || s.Animation != 0 || s.Visual != 0 || s.Sound != 0)
            {
                continue;
            }

            foreach ((string jobId, string dimension) in V4JobDimensions)
            {
                if (employee.JobId == jobId)
                {
                    s.Set(dimension, 60);
                }
            }
        }

        foreach (AnimeWork work in snapshot.Works)
        {
            foreach (Episode episode in work.Episodes)
            {
                if (episode.DeliveryStatus != DeliveryStatus.InProduction)
                {
                    episode.QualitySettled = true;
                    continue;
                }

                foreach (ProcessState process in episode.Processes)
                {
                    if (process.IsCompleted && process.Quality == 0)
                    {
                        process.Quality = V4BackfillQuality(snapshot, process);
                    }
                }
            }
        }

        snapshot.SchemaVersion = 4;
    }

    /// <summary>
    /// 在制话中已完工工序的质量回填（不抽随机数、不含班长拉动）：
    /// 贡献者按点数加权的「最高技能」平均；无贡献（外包 / 总集篇）取 50（v0.6 outsourcedQuality，写死）。
    /// </summary>
    private static int V4BackfillQuality(GameSnapshot snapshot, ProcessState process)
    {
        long weighted = 0;
        long points = 0;
        foreach (Contribution contribution in process.Contributions)
        {
            int skill = 0;
            foreach (Employee employee in snapshot.Employees)
            {
                if (employee.Id == contribution.EmployeeId)
                {
                    SkillSet s = employee.Skills;
                    skill = Math.Max(Math.Max(Math.Max(s.Script, s.Direction), Math.Max(s.Animation, s.Visual)), s.Sound);
                    break;
                }
            }

            weighted += (long)skill * contribution.Points;
            points += contribution.Points;
        }

        return points <= 0 ? 50 : (int)(weighted / points);
    }

    /// <summary>
    /// v4（v0.6）→ v5（v0.7 事件系统）：新增字段全部取默认值——
    /// PendingIncidents / IncidentLog / IncidentCooldowns 为空；Employee.LeaveWeeks / HighFatigueWeeks = 0；
    /// ProcessState.PendingQualityBonus = 0。
    /// </summary>
    private static void MigrateV4ToV5(GameSnapshot snapshot)
    {
        snapshot.SchemaVersion = 5;
    }

    /// <summary>
    /// v5（v0.7）→ v6（v0.8 命名空间 ID + 角色）：
    ///   - Episode.EpisodeTypeId 补 core 命名空间（"intro" → "core:intro"；v5 之前只有 core 数据，已带冒号的不动）；
    ///   - 事件 ID 在 v0.7 已带 core: 前缀，无需处理；
    ///   - 新字段取默认值：Characters / Relationships / 作品 Cast、Impressions、Expectations 为空，Episode.CardSwaps = 0。
    ///     旧档的 Episode.CharacterIds 均为空（v0.8 前没有角色），没有悬空引用。
    /// </summary>
    private static void MigrateV5ToV6(GameSnapshot snapshot)
    {
        foreach (AnimeWork work in snapshot.Works)
        {
            foreach (Episode episode in work.Episodes)
            {
                if (episode.EpisodeTypeId.Length > 0 && episode.EpisodeTypeId.IndexOf(':') < 0)
                {
                    episode.EpisodeTypeId = "core:" + episode.EpisodeTypeId;
                }
            }
        }

        snapshot.SchemaVersion = 6;
    }

    /// <summary>
    /// v6（v0.8）→ v7（v0.9 经济）：
    ///   - 资金补为 3000 万日元（v0.9 发布时 balance.startingFunds，写死）；
    ///   - 员工周薪为 0：第一次发薪时按当时配置的市价补定（EconomySystem.RunWeek）；
    ///   - 作品成本 / 收入从 0 开始记账，已播出的话不补算授权费，已评价作品没有完结收益；
    ///   - Episode.PolishBonus = 0（在制话从下周起开始累积）。
    /// </summary>
    private static void MigrateV6ToV7(GameSnapshot snapshot)
    {
        snapshot.Funds = 3000;
        snapshot.SchemaVersion = 7;
    }

    /// <summary>
    /// v7（v0.9）→ v8（v0.10 评论）：只改版本号。AnimeWork.ElementIds 为空（旧作品没有题材，
    /// 评论只用不依赖题材素材的模板）。评论本身不进快照（由状态 + ContentRng 派生，随时可重算）。
    /// </summary>
    private static void MigrateV7ToV8(GameSnapshot snapshot)
    {
        snapshot.SchemaVersion = 8;
    }

    /// <summary>
    /// v8（v0.11）→ v9（v0.13 外包）：只改版本号。旧档没有外包：AnimeWork.Outsourcing 为空、
    /// Episode.GrossOutsourcerId 与 Contribution.OutsourcerId 为 null（这三个字段为空时不写进快照）。
    /// </summary>
    private static void MigrateV8ToV9(GameSnapshot snapshot)
    {
        snapshot.SchemaVersion = 9;
    }

    /// <summary>
    /// v9（v0.13）→ v10（v0.14 专业部门）：只改版本号。旧档的团队都是制作班（DepartmentTypeId = null、名声 0），
    /// 没有工程包订单与部门资产，作品没有工程包收益（这些字段为空时都不写进快照）。
    /// </summary>
    private static void MigrateV9ToV10(GameSnapshot snapshot)
    {
        snapshot.SchemaVersion = 10;
    }

    /// <summary>
    /// v10（v0.14）→ v11（v0.15 明星与外单）：只改版本号。
    ///   - 旧档员工的特质保持原样（不按技能补发明星特质，也不补收签约金）；
    ///   - 没有外单邀约；DepartmentJob.ExternalPayout / OfferId 为 0（本社工程包）。
    ///   - 员工的 Traits / StyleTags 为空时不再写进快照（读旧档的空数组不受影响）。
    /// </summary>
    private static void MigrateV10ToV11(GameSnapshot snapshot)
    {
        snapshot.SchemaVersion = 11;
    }

    /// <summary>
    /// v11（v0.15）→ v12（v0.16 声优）：
    ///   - 补 WorldSeed：旧档没有开局种子，由内容随机流状态确定性派生（ContentRng.State ^ 常量；内容流在模拟中从不前进，派生值稳定）；
    ///   - 没有声优状态；演员都没签声优；角色没有「上一部的声优」（第一次签不会触发换人反弹）。
    /// </summary>
    private static void MigrateV11ToV12(GameSnapshot snapshot)
    {
        if (snapshot.WorldSeed == 0)
        {
            snapshot.WorldSeed = snapshot.ContentRng.State ^ 0x5DEECE66DUL;
        }

        snapshot.SchemaVersion = 12;
    }

    /// <summary>
    /// v12（v0.18）→ v13（v0.19 分数体系）：旧的质量是技能加权平均（0～100），按 v0.19 默认技能分值曲线（固化在这里，
    /// 不随 balance.json 改动）换成分数：已完工工序 Score、已结算话的 DimensionScores / Score、已完结作品的 Score。
    /// 旧的质量字段保留原值（读档后这些已结算的数字不会重算）；作品 Benchmark 取 v0.19 默认基准。是近似换算。
    /// </summary>
    private static void MigrateV12ToV13(GameSnapshot snapshot)
    {
        foreach (AnimeWork work in snapshot.Works)
        {
            long sum = 0;
            int count = 0;
            foreach (Episode episode in work.Episodes)
            {
                foreach (ProcessState process in episode.Processes)
                {
                    if (process.IsCompleted && process.Score == 0)
                    {
                        process.Score = V13SkillValue(process.Quality);
                    }
                }

                if (episode.QualitySettled && episode.Quality.Count > 0 && episode.DimensionScores.Count == 0)
                {
                    foreach (int q in episode.Quality)
                    {
                        episode.DimensionScores.Add(V13SkillValue(q));
                    }

                    episode.Score = V13SkillValue(episode.OverallQuality);
                }

                if (episode.EpisodeNo > 0 && episode.Quality.Count > 0)
                {
                    sum += episode.Score;
                    count++;
                }
            }

            if (work.Evaluated && work.Score == 0)
            {
                work.Score = count == 0 ? 0 : (int)(sum / count);
                work.Benchmark = V13DefaultBenchmark;
            }
        }

        snapshot.SchemaVersion = 13;
    }

    /// <summary>
    /// v13（v0.19）→ v14（v0.20 热度与收入渠道）：新字段（期待、观众、核心粉丝、分渠道收入）缺省 0，不补算。
    /// 播出中的作品下一话播出时由 HeatSystem 补定期待（Hype = 0 视为还没开播）；已完结的作品没有观众记录。
    /// </summary>
    private static void MigrateV13ToV14(GameSnapshot snapshot)
    {
        snapshot.SchemaVersion = 14;
    }

    /// <summary>
    /// v14（v0.20）→ v15（v0.21 IP）：每部作品建一个原创 IP（IP 名 = 作品名）；共用角色的作品（旧的续作）归同一个 IP，
    /// 第几季按作品 Id 顺序；角色归入所在作品的 IP。IP 动画粉丝按作品顺序：粉丝 × 500‰ + 核心粉丝（固化在这里，不随 balance.json）。
    /// 版权池为空，下周按世界种子生成。
    /// </summary>
    /// <summary>
    /// v15（v0.21）→ v16（v0.22 受众与时段）：新字段缺省（时段空 = 深夜，盘子 0）。已开播的作品 PremierePool = 0，
    /// 读档后按「题材 × 时段 × 年份」现算参照人数（与开播时略有出入，只影响旧档里播出中的作品）。
    /// </summary>
    private static void MigrateV15ToV16(GameSnapshot snapshot)
    {
        snapshot.SchemaVersion = 16;
    }

    /// <summary>
    /// v16（v0.22）→ v17（v0.23 宣传）：作品宣传计划缺省 null（= 没宣传）、员工宣传技能 0。
    /// 旧档没有宣传部：开局送宣传部只发生在新游戏，旧档要自己建（部门页「新建部门」）。
    /// </summary>
    private static void MigrateV16ToV17(GameSnapshot snapshot)
    {
        snapshot.SchemaVersion = 17;
    }

    /// <summary>
    /// v17（v0.23）→ v18（v0.23.2 热度传导链）：每话新增口碑因子 WomFactors。旧档已播出的话没有逐条来源（为空，界面不列原因），
    /// 之后播出的话正常记录。数值公式不变。
    /// </summary>
    private static void MigrateV17ToV18(GameSnapshot snapshot)
    {
        snapshot.SchemaVersion = 18;
    }

    /// <summary>
    /// v18（v0.23.2）→ v19（v0.24 人才市场）：旧档员工的天赋上限 = 有技能的维度当前 + 5、其余 45（已接近顶点，不会凭空冒出天才）；
    /// 带明星特质的 = 知名员工；入行年份 = 开局年 − 5。人才市场在读档后第一次推进时刷新；没有外单、名气加成 0。
    /// </summary>
    private static void MigrateV18ToV19(GameSnapshot snapshot)
    {
        foreach (Employee e in snapshot.Employees)
        {
            Sim.TalentSystem.DefaultPotential(e);
            e.Famous |= e.Traits.Contains("star");
            if (e.CareerStartYear <= 0)
            {
                e.CareerStartYear = snapshot.StartYear - 5;
            }
        }

        snapshot.SchemaVersion = 19;
    }

    /// <summary>
    /// v19（v0.24）→ v20（v0.24.1 成长）：经验从 0 攒；定薪技能 = 当前主技能（读档不会立刻全员要求加薪）；
    /// 没有培养室、没有进修记录。员工主维度按职种的第一道工序 / jobs.json dimension（迁移里写死映射，不读配置）。
    /// </summary>
    private static void MigrateV19ToV20(GameSnapshot snapshot)
    {
        foreach (Employee e in snapshot.Employees)
        {
            if (e.SalarySkill <= 0)
            {
                e.SalarySkill = e.Skills.Get(V19MainDimension(e.JobId));
            }
        }

        snapshot.SchemaVersion = 20;
    }

    /// <summary>
    /// v20（v0.24.1）→ v21（v0.25 制作规格）：旧作品每话都是标准档（Episode.BudgetTier 空）；
    /// 已开播的旧作品不是大制作、没有缩水（AnimeWork.BigProduction / Shrunk = false）。全部是反序列化默认值，只升版本号。
    /// </summary>
    private static void MigrateV20ToV21(GameSnapshot snapshot)
    {
        snapshot.SchemaVersion = 21;
    }

    /// <summary>
    /// v21（v0.25）→ v22（v0.26 出资方式）：旧作品全部是自主出资（AnimeWork.Commission = null），旧 IP 都归自己
    /// （IpRecord.ClientOwned = false）；公告板空着，下一周按季生成。全部是反序列化默认值，只升版本号。
    /// </summary>
    private static void MigrateV21ToV22(GameSnapshot snapshot)
    {
        snapshot.SchemaVersion = 22;
    }

    /// <summary>
    /// v0.27：工作室评级（StudioStars / StarProgress / StarSinceWeek / StarLog）。
    /// 旧快照没有星数（= 0）；换算要读数据表和作品，在 GameState.Restore 里做（StudioRatingSystem.EnsureInitialized）。
    /// </summary>
    private static void MigrateV22ToV23(GameSnapshot snapshot)
    {
        snapshot.SchemaVersion = 23;
    }

    /// <summary>
    /// v0.27：士气改成 0～100（基线 50，每周慢慢回到基线），旧的 0～1000 ÷ 10（四舍五入）。员工和人才市场候选人都换算。
    /// </summary>
    private static void MigrateV23ToV24(GameSnapshot snapshot)
    {
        foreach (Employee e in snapshot.Employees)
        {
            e.Morale = (e.Morale + 5) / 10;
        }

        foreach (TalentCandidate c in snapshot.Candidates)
        {
            c.Employee.Morale = (c.Employee.Morale + 5) / 10;
        }

        snapshot.SchemaVersion = 24;
    }

    /// <summary>
    /// v24 → v25（v0.27）：删除职种「制作进行」（producer）。它不做工序、没有作用，
    /// 旧档里的制作进行（含人才市场候选）改成演出家——原本的转职路线就是制作进行 → 演出家，主维度同为演出。
    /// </summary>
    private static void MigrateV24ToV25(GameSnapshot snapshot)
    {
        foreach (Employee e in snapshot.Employees)
        {
            if (e.JobId == "producer")
            {
                e.JobId = "director";
            }
        }

        foreach (TalentCandidate c in snapshot.Candidates)
        {
            if (c.Employee.JobId == "producer")
            {
                c.Employee.JobId = "director";
            }
        }

        snapshot.SchemaVersion = 25;
    }

    /// <summary>
    /// v25 → v26（v0.27）：只改版本号。新增业界（对手工作室模拟）Market，旧档为 null，
    /// 读档后第一次推进时按当时年份开局（RivalSystem.EnsureInitialized）。
    /// </summary>
    private static void MigrateV25ToV26(GameSnapshot snapshot)
    {
        snapshot.SchemaVersion = 26;
    }

    /// <summary>v26 → v27（v0.27）：只改版本号。新增已建特殊房间 Rooms，旧档为空（没建录音棚）。</summary>
    private static void MigrateV26ToV27(GameSnapshot snapshot)
    {
        snapshot.SchemaVersion = 27;
    }

    /// <summary>
    /// v27 → v28（v0.27.2 潮流与题材熟练度）：玩家熟练度按已有作品回算——每部作品按「已交片 / 已播的正片数 × 2 周」
    /// 估制作周数，主题材每周 2 点、副题材 1 点（写死，不随 balance.json）。没选擅长题材。
    /// 对手的熟练度 / 关系偏好、本年潮流在读档后第一次推进时补（RivalSystem.BackfillStudios / FashionSystem.EnsureRolled）；
    /// 对手作品的关系类型为空 = 群像。
    /// </summary>
    private static void MigrateV27ToV28(GameSnapshot snapshot)
    {
        if (snapshot.GenreMastery.Count == 0)
        {
            foreach (AnimeWork work in snapshot.Works)
            {
                int done = 0;
                foreach (Episode e in work.Episodes)
                {
                    done += e.EpisodeNo > 0 && e.DeliveryStatus != DeliveryStatus.InProduction ? 1 : 0;
                }

                int weeks = done * 2;
                for (int i = 0; i < work.ElementIds.Count; i++)
                {
                    Sim.GenreMasterySystem.Ensure(snapshot.GenreMastery, work.ElementIds[i]).Points += weeks * (i == 0 ? 2 : 1);
                }
            }
        }

        snapshot.SchemaVersion = 28;
    }

    /// <summary>
    /// v28 → v29（v0.29 资金与破产）：只改版本号。新增银行（超额周数、破产，旧档 = 0 / 未破产；资金为负的旧档从读档那周起按额度判定）、
    /// 声优池（出道新人、年度更新年份；旧档为空 = 读档后第一次推进时按当时年份初始化）、声优引退年份（旧档 0 = 都在接戏）。
    /// 旧档已有的宣传部保留（新开局才不送）。
    /// </summary>
    private static void MigrateV28ToV29(GameSnapshot snapshot)
    {
        snapshot.SchemaVersion = 29;
    }

    /// <summary>
    /// v30 → v31（v0.32 质量底座）：新字段都有默认值（作品维度百分比加成为空、指定精修关、修掉处数 0），不用改数据。
    /// ProcessState.RepairPoints 的含义从「攒满 80 点必修 1 处的余数」变成「不够判一次修复的零头」：旧值（&lt; 80）原样当精修量，下周起按概率接着判。
    /// </summary>
    private static void MigrateV30ToV31(GameSnapshot snapshot)
    {
        snapshot.SchemaVersion = 31;
    }

    /// <summary>
    /// v31 → v32（v0.33 职种重修，写死、不读数据表、不抽随机数）：
    ///   - 职种 finisher、cg-artist → compositor（摄影·CG），员工和人才市场候选人都改；
    ///   - 旧宣传值在反序列化时已经并入交际（SkillSet.LegacyPromotion）；培养室课程 promotion → social；
    ///   - 研究、管理、（没有宣传值的）交际按主技能档次给起点：新人（&lt; 50）15、中坚（&lt; 70）20、骨干（&lt; 85）30、明星 35；
    ///     这三项的天赋上限 = max(当前 + 10, 45)（只在上限为 0 时补）。
    /// </summary>
    private static void MigrateV31ToV32(GameSnapshot snapshot)
    {
        foreach (Employee e in snapshot.Employees)
        {
            V32Migrate(e);
        }

        foreach (TalentCandidate c in snapshot.Candidates)
        {
            V32Migrate(c.Employee);
        }

        foreach (Team team in snapshot.Teams)
        {
            if (team.Course == Data.Dimensions.LegacyPromotion)
            {
                team.Course = Data.Dimensions.Social;
            }
        }

        snapshot.SchemaVersion = 32;
    }

    private static void V32Migrate(Employee e)
    {
        if (e.JobId is "finisher" or "cg-artist")
        {
            e.JobId = "compositor";
        }

        // 档次看主技能：宣传营销的主技能是交际（旧宣传），其他人看五项制作技能最高。
        int start = V32AttributeStart(e.JobId == "promoter" ? e.Skills.Social : e.Skills.TopProduction());
        foreach (string dim in Data.Dimensions.Attributes)
        {
            if (e.Skills.Get(dim) <= 0)
            {
                e.Skills.Set(dim, start);
            }

            if (e.Potential.Get(dim) <= 0)
            {
                e.Potential.Set(dim, Math.Max(e.Skills.Get(dim) + 10, 45));
            }
        }
    }

    private static int V32AttributeStart(int mainSkill) =>
        mainSkill < 50 ? 15 : mainSkill < 70 ? 20 : mainSkill < 85 ? 30 : 35;

    /// <summary>
    /// v29 → v30（v0.31 累加制）：只做不读数据表的部分——
    ///   预算档改成整部一档：取各正片档位的众数（平局取高档；按 id 写死高低，不读配置），标准档存 null；
    ///   档位 rank 插入泡面后整体后移：委托书的精良要求 2 → 3（普通要求 1 不变，现在表示「至少节约」）；
    ///   崩坏 bool → 1 处。
    /// 分数口径（贡献分、基准、比值）要读数据表，在 GameState.Restore 里做（QualitySystem.MigrateFromAverage）。
    /// </summary>
    private static void MigrateV29ToV30(GameSnapshot snapshot)
    {
        foreach (AnimeWork work in snapshot.Works)
        {
            var counts = new Dictionary<string, int>();
            foreach (Episode e in work.Episodes)
            {
                if (e.EpisodeNo > 0)
                {
                    string id = string.IsNullOrEmpty(e.LegacyBudgetTier) ? "standard" : e.LegacyBudgetTier!;
                    counts[id] = counts.TryGetValue(id, out int n) ? n + 1 : 1;
                }

                // 旧档的「作画崩坏」是上热搜那种（作画减半）→ 大崩坏；处数按默认大崩坏门槛记 5 处。
                if (e.Breakdown && e.BreakdownCount == 0)
                {
                    e.BreakdownCount = 5;
                    e.MajorBreakdown = true;
                }
            }

            string best = "standard";
            int bestCount = 0;
            foreach (KeyValuePair<string, int> kv in counts)
            {
                if (kv.Value > bestCount || (kv.Value == bestCount && V29TierOrder(kv.Key) > V29TierOrder(best)))
                {
                    best = kv.Key;
                    bestCount = kv.Value;
                }
            }

            work.BudgetTier = best == "standard" ? null : best;
            if (work.Commission is not null && work.Commission.MinTierRank >= 2)
            {
                work.Commission.MinTierRank++;
            }
        }

        foreach (Commission c in snapshot.Commissions)
        {
            if (c.MinTierRank >= 2)
            {
                c.MinTierRank++;
            }
        }

        snapshot.SchemaVersion = 30;
    }

    private static int V29TierOrder(string id) => id switch
    {
        "frugal" => 0,
        "standard" => 1,
        "premium" => 2,
        "theater" => 3,
        _ => -1,
    };

    private static string V19MainDimension(string jobId) => jobId switch
    {
        "screenwriter" => Data.Dimensions.Script,
        "director" or "producer" => Data.Dimensions.Direction,
        "artist" or "finisher" or "cg-artist" => Data.Dimensions.Visual,
        "sound-engineer" => Data.Dimensions.Sound,
        "promoter" => Data.Dimensions.Social, // 旧档的宣传读进来已并入交际（SkillSet.LegacyPromotion）
        _ => Data.Dimensions.Animation,
    };

    private static void MigrateV14ToV15(GameSnapshot snapshot)
    {
        var works = new List<AnimeWork>(snapshot.Works);
        works.Sort((a, b) => a.Id.CompareTo(b.Id));
        foreach (AnimeWork work in works)
        {
            if (work.IpId > 0)
            {
                continue;
            }

            IpRecord? ip = null;
            foreach (CastMember m in work.Cast)
            {
                Character? c = snapshot.Characters.Find(x => x.Id == m.CharacterId);
                if (c is not null && c.IpId > 0)
                {
                    ip = snapshot.Ips.Find(x => x.Id == c.IpId);
                    break;
                }
            }

            if (ip is null)
            {
                ip = new IpRecord { Id = snapshot.Ips.Count + 1, Name = work.Title, Source = IpSource.Original };
                ip.ElementIds.AddRange(work.ElementIds);
                snapshot.Ips.Add(ip);
            }

            work.IpId = ip.Id;
            work.SeasonNo = snapshot.Works.FindAll(w => w.IpId == ip.Id).Count;
            if (work.Evaluated)
            {
                ip.Fans = ip.Fans * 500 / 1000 + work.CoreFans;
            }

            foreach (CastMember m in work.Cast)
            {
                Character? c = snapshot.Characters.Find(x => x.Id == m.CharacterId);
                if (c is not null && c.IpId == 0)
                {
                    c.IpId = ip.Id;
                }
            }
        }

        snapshot.SchemaVersion = 15;
    }

    private const int V13DefaultBenchmark = 650;

    /// <summary>v0.19 默认技能分值曲线（0→0，40→300，60→600，80→1000，100→1500）。</summary>
    private static int V13SkillValue(int skill)
    {
        int[] xs = { 0, 40, 60, 80, 100 };
        int[] ys = { 0, 300, 600, 1000, 1500 };
        if (skill <= 0)
        {
            return 0;
        }

        for (int i = 1; i < xs.Length; i++)
        {
            if (skill <= xs[i])
            {
                return ys[i - 1] + (skill - xs[i - 1]) * (ys[i] - ys[i - 1]) / (xs[i] - xs[i - 1]);
            }
        }

        return ys[ys.Length - 1];
    }
}
