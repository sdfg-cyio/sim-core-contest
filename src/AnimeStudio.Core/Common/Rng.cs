using System;
using System.Collections.Generic;

namespace AnimeStudio.Core.Common;

/// <summary>
/// 全游戏唯一的随机数来源（PCG32，自带实现）。
/// 不包装 System.Random：其实现不保证跨运行时一致（.NET 8 与 Unity Mono/IL2CPP 可能不同）。
/// 注意：永远不要用 string.GetHashCode() 做种子或排序（.NET 每次进程启动随机化）。
/// 存档时用 <see cref="Capture"/> 保存状态，读档后用 <see cref="FromState"/> 恢复。
/// </summary>
public sealed class Rng
{
    private const ulong Multiplier = 6364136223846793005UL;

    private ulong _state;
    private readonly ulong _increment;

    /// <param name="seed">整局种子。</param>
    /// <param name="stream">流编号：同一种子可派生多条互不相同的随机流。</param>
    public Rng(ulong seed, ulong stream = 54)
    {
        _increment = (stream << 1) | 1UL;
        _state = 0UL;
        Step();
        _state += seed;
        Step();
    }

    private Rng(RngState state)
    {
        _state = state.State;
        _increment = state.Increment;
    }

    public static Rng FromState(RngState state) => new(state);

    public RngState Capture() => new(_state, _increment);

    private void Step() => _state = _state * Multiplier + _increment;

    /// <summary>[0, 2^32) 均匀随机。</summary>
    public uint NextUInt32()
    {
        ulong old = _state;
        Step();
        uint xorshifted = (uint)(((old >> 18) ^ old) >> 27);
        int rot = (int)(old >> 59);
        return (xorshifted >> rot) | (xorshifted << (-rot & 31));
    }

    /// <summary>[minValue, maxValue) 均匀随机整数（Lemire 乘移位 + 拒绝采样，无偏）。</summary>
    public int Next(int minValue, int maxValue)
    {
        if (minValue > maxValue)
        {
            throw new ArgumentOutOfRangeException(nameof(maxValue), "maxValue 必须不小于 minValue。");
        }

        if (minValue == maxValue)
        {
            return minValue;
        }

        uint range = (uint)((long)maxValue - minValue);
        uint x = NextUInt32();
        ulong m = (ulong)x * range;
        uint low = (uint)m;
        if (low < range)
        {
            uint threshold = unchecked(0u - range);
            while (low < threshold)
            {
                x = NextUInt32();
                m = (ulong)x * range;
                low = (uint)m;
            }
        }

        return minValue + (int)(m >> 32);
    }

    /// <summary>[0, maxValue) 均匀随机整数。</summary>
    public int Next(int maxValue) => Next(0, maxValue);

    /// <summary>
    /// [0, 1) 双精度浮点。只取 24 位尾数，保证在 double 中精确表示、跨平台位级一致。
    /// 仅供表现层使用；Sim/ 禁止调用（GuardTests 守护），模拟内一律用 ChancePermille。
    /// </summary>
    public double NextDouble() => (NextUInt32() >> 8) * (1.0 / (1 << 24)); // 允许浮点：表现层专用

    /// <summary>千分比概率判定：permille/1000 的概率返回 true（0 必假，≥1000 必真）。</summary>
    public bool ChancePermille(int permille) => Next(1000) < permille;

    /// <summary>从集合中等概率挑一个。</summary>
    public T Pick<T>(IReadOnlyList<T> items)
    {
        if (items.Count == 0)
        {
            throw new ArgumentException("集合不能为空。", nameof(items));
        }

        return items[Next(items.Count)];
    }
}

/// <summary>Rng 的可序列化状态（快照的一部分）。</summary>
public readonly struct RngState
{
    public ulong State { get; }

    public ulong Increment { get; }

    [Newtonsoft.Json.JsonConstructor]
    public RngState(ulong state, ulong increment)
    {
        State = state;
        Increment = increment;
    }
}
