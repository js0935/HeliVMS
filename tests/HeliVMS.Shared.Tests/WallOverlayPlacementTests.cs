using HeliVMS.Shared;
using Xunit;

namespace HeliVMS.Shared.Tests;

/// <summary>
/// §28 牆上浮動面板的位置：夾在監看區內、存檔字串可往返、壞字回 null（用預設位置）。
/// </summary>
public class WallOverlayPlacementTests
{
    [Fact]
    public void 拖到邊界外會被夾回區域內()
    {
        Assert.Equal((0, 0), WallOverlayPlacement.Clamp(-50, -10, 280, 260, 1920, 1080));
        Assert.Equal((1640, 820), WallOverlayPlacement.Clamp(5000, 5000, 280, 260, 1920, 1080));
        Assert.Equal((100, 200), WallOverlayPlacement.Clamp(100, 200, 280, 260, 1920, 1080));
    }

    [Fact]
    public void 區域比面板還小時貼左上角不是負值()
    {
        Assert.Equal((0, 0), WallOverlayPlacement.Clamp(30, 30, 280, 260, 100, 100));
        Assert.Equal((0, 0), WallOverlayPlacement.Clamp(double.NaN, double.PositiveInfinity, 280, 260, 1920, 1080));
    }

    [Fact]
    public void 存檔字串可往返而壞字回空()
    {
        var text = WallOverlayPlacement.Format(123.45, 67.8);
        Assert.Equal("123.5,67.8", text);
        Assert.Equal((123.5, 67.8), WallOverlayPlacement.Parse(text));

        Assert.Equal((0, 0), WallOverlayPlacement.Parse("0,0"));
        Assert.Null(WallOverlayPlacement.Parse(null));
        Assert.Null(WallOverlayPlacement.Parse("  "));
        Assert.Null(WallOverlayPlacement.Parse("10"));
        Assert.Null(WallOverlayPlacement.Parse("a,b"));
        Assert.Null(WallOverlayPlacement.Parse("NaN,5"));
    }
}
