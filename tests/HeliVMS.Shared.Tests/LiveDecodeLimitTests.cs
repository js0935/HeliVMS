using HeliVMS.Shared;
using Xunit;

namespace HeliVMS.Shared.Tests;

/// <summary>
/// F6：live 解碼上限（<see cref="LiveWallBudget.Limit"/>）套在依格數算出的預算上。
/// 上限只能往下壓、不能放大；沒設定時自動策略的結果必須與原本完全相同。
/// </summary>
public class LiveDecodeLimitTests
{
    [Fact]
    public void 沒有設定上限時自動策略不變()
    {
        Assert.Equal(LiveWallBudget.For(4), LiveWallBudget.For(4, hardwareDecode: false, LiveWallBudget.Limit.None));
        Assert.Equal(LiveWallBudget.For(9), LiveWallBudget.For(9, hardwareDecode: false, LiveWallBudget.Limit.None));
        Assert.Equal(LiveWallBudget.For(16, hardwareDecode: true), LiveWallBudget.For(16, true, LiveWallBudget.Limit.None));
        Assert.True(LiveWallBudget.Limit.None.IsNone);
    }

    [Fact]
    public void 寬度上限只會往下壓不會放大()
    {
        // 1–4 格原本不縮（0＝原生）：設了上限就直接取上限。
        var small = LiveWallBudget.For(4, hardwareDecode: false, new LiveWallBudget.Limit(640, 0));
        Assert.Equal(640, small.DecodeWidth);
        Assert.Equal(LiveWallBudget.DefaultMaxFramesPerSecond, small.MaxFramesPerSecond);

        // 9 格原本 640：上限 1280 不該把它放大回 1280。
        var big9 = LiveWallBudget.For(9, hardwareDecode: false, new LiveWallBudget.Limit(1280, 0));
        Assert.Equal(640, big9.DecodeWidth);

        // 16 格原本 480：上限 320 要壓下去。
        var big16 = LiveWallBudget.For(16, hardwareDecode: false, new LiveWallBudget.Limit(320, 0));
        Assert.Equal(320, big16.DecodeWidth);
    }

    [Fact]
    public void 更新率上限可以鎖到每秒一次()
    {
        var one = LiveWallBudget.For(4, hardwareDecode: false, new LiveWallBudget.Limit(0, 1));
        Assert.Equal(0, one.DecodeWidth);
        Assert.Equal(1, one.MaxFramesPerSecond);

        // 9 格硬解原本 20fps：上限 1 要壓到 1；上限 25 不該放大。
        Assert.Equal(1, LiveWallBudget.For(9, true, new LiveWallBudget.Limit(0, 1)).MaxFramesPerSecond);
        Assert.Equal(20, LiveWallBudget.For(9, true, new LiveWallBudget.Limit(0, 25)).MaxFramesPerSecond);
    }

    [Fact]
    public void 設定字串讀不懂就當成自動()
    {
        Assert.True(LiveWallBudget.ParseLimit(null, null).IsNone);
        Assert.True(LiveWallBudget.ParseLimit("abc", "x").IsNone);
        Assert.True(LiveWallBudget.ParseLimit("-5", "0").IsNone);
        Assert.True(LiveWallBudget.ParseLimit("0", "  ").IsNone);

        var parsed = LiveWallBudget.ParseLimit(" 640 ", "1");
        Assert.Equal(640, parsed.MaxWidth);
        Assert.Equal(1, parsed.MaxFramesPerSecond);
    }
}
