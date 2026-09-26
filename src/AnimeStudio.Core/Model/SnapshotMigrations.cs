using System;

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
    public const int CurrentVersion = 1;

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
}
