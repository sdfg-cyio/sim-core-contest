using AnimeStudio.Core.Common;
using Xunit;

namespace AnimeStudio.Core.Tests;

/// <summary>W1 第一条守护测试：Rng 同种子序列必须一致。</summary>
public class RngTests
{
    [Fact]
    public void SameSeed_ProducesIdenticalSequence()
    {
        var a = new Rng(42);
        var b = new Rng(42);

        for (int i = 0; i < 1000; i++)
        {
            Assert.Equal(a.NextUInt32(), b.NextUInt32());
        }
    }

    [Fact]
    public void SameSeedDifferentStream_ProducesDifferentSequences()
    {
        var a = new Rng(42, stream: 1);
        var b = new Rng(42, stream: 2);

        Assert.NotEqual(a.NextUInt32(), b.NextUInt32());
    }

    [Fact]
    public void Next_RespectsBounds()
    {
        var rng = new Rng(7);

        for (int i = 0; i < 10000; i++)
        {
            int v = rng.Next(3, 8);
            Assert.InRange(v, 3, 7);
        }
    }

    [Fact]
    public void Next_SingleValueRange_ReturnsMinValue()
    {
        var rng = new Rng(7);

        Assert.Equal(5, rng.Next(5, 5));
        Assert.Equal(0, rng.Next(0));
    }

    [Fact]
    public void NextDouble_IsWithinUnitRange()
    {
        var rng = new Rng(9);

        for (int i = 0; i < 10000; i++)
        {
            double d = rng.NextDouble();
            Assert.True(d >= 0.0 && d < 1.0, $"越界：{d}");
        }
    }

    [Fact]
    public void CaptureAndRestore_ResumesExactStream()
    {
        var original = new Rng(123);
        original.NextUInt32();
        original.NextUInt32();

        Rng restored = Rng.FromState(original.Capture());

        for (int i = 0; i < 100; i++)
        {
            Assert.Equal(original.NextUInt32(), restored.NextUInt32());
        }
    }
}
