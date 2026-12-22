using HeliVMS.Shared;
using Xunit;

namespace HeliVMS.Shared.Tests;

/// <summary>
/// §41 移動偵測區域遮罩：16×16 網格的 hex 格式（64 字元、MSB 先）、壞字回 null（全幅）、
/// 全開判斷與格數計算。
/// </summary>
public class MotionMaskTests
{
    [Fact]
    public void 全開與全關可往返且全開字串是64個f()
    {
        Assert.Equal(64, MotionMask.HexLength);
        Assert.Equal(new string('f', 64), MotionMask.AllOn);

        var all = MotionMask.Parse(MotionMask.AllOn);
        Assert.NotNull(all);
        Assert.True(MotionMask.IsAllOn(all));
        Assert.Equal(MotionMask.Cells, MotionMask.CountOn(all));

        var none = new bool[MotionMask.Cells];
        Assert.Equal(new string('0', 64), MotionMask.Format(none));
        Assert.False(MotionMask.IsAllOn(none));
        Assert.Equal(0, MotionMask.CountOn(none));
    }

    [Fact]
    public void 第一格是第一個hex的最高位且可往返()
    {
        var cells = new bool[MotionMask.Cells];
        cells[0] = true; // 第 0 格 → hex[0] bit3 → 0x8
        cells[5] = true; // 第 5 格 → hex[1] bit2 → 0x4

        var hex = MotionMask.Format(cells);
        Assert.StartsWith("84", hex);

        var back = MotionMask.Parse(hex);
        Assert.NotNull(back);
        Assert.True(back![0]);
        Assert.True(back[5]);
        Assert.Equal(2, MotionMask.CountOn(back));
        Assert.False(MotionMask.IsAllOn(back));
    }

    [Fact]
    public void 空白或壞字回null代表全幅()
    {
        Assert.Null(MotionMask.Parse(null));
        Assert.Null(MotionMask.Parse("  "));
        Assert.Null(MotionMask.Parse("fff"));
        Assert.Null(MotionMask.Parse(new string('z', 64)));

        Assert.True(MotionMask.IsAllOn(null));
        Assert.Equal(MotionMask.Cells, MotionMask.CountOn(null));
    }
}
