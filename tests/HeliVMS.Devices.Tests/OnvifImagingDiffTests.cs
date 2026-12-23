using HeliVMS.Devices.Onvif;

namespace HeliVMS.Devices.Tests;

/// <summary>
/// §56 只送與上次讀取值不同的欄位：讀取後只改一項時，其餘欄位不重送；
/// 沒讀取過時原樣送出；顯示捨入造成的小數差異不算改動。
/// </summary>
public class OnvifImagingDiffTests
{
    [Fact]
    public void 沒讀取過時照常送出所有填了值的欄位()
    {
        var current = new OnvifImagingSettings(Brightness: 55, Contrast: 60, WhiteBalanceMode: "Manual");

        var changes = OnvifImagingDiff.SelectChanges(current, baseline: null);

        Assert.Equal(current, changes);
    }

    [Fact]
    public void 與讀取值相同的欄位不送而只送改動的那一項()
    {
        var baseline = new OnvifImagingSettings(
            Brightness: 50, Contrast: 60, ColorSaturation: 40, Sharpness: 30,
            WhiteBalanceMode: "Auto", CrGain: 100, CbGain: 120,
            WideDynamicRangeMode: "OFF", WideDynamicRangeLevel: 50, IrCutFilter: "AUTO");
        var current = baseline with { Brightness = 55 };

        var changes = OnvifImagingDiff.SelectChanges(current, baseline);

        Assert.Equal(55, changes.Brightness);
        Assert.Null(changes.Contrast);
        Assert.Null(changes.ColorSaturation);
        Assert.Null(changes.Sharpness);
        Assert.Null(changes.WhiteBalanceMode);
        Assert.Null(changes.CrGain);
        Assert.Null(changes.CbGain);
        Assert.Null(changes.WideDynamicRangeMode);
        Assert.Null(changes.WideDynamicRangeLevel);
        Assert.Null(changes.IrCutFilter);
    }

    [Fact]
    public void 完全沒改動時視為沒有變更且空白欄位維持不改()
    {
        var baseline = new OnvifImagingSettings(Brightness: 50, WhiteBalanceMode: "Manual");
        var current = baseline with { Contrast = 12, WhiteBalanceMode = null };

        var changes = OnvifImagingDiff.SelectChanges(current, baseline);

        Assert.Equal(12, changes.Contrast);
        Assert.Null(changes.WhiteBalanceMode);
        Assert.True(OnvifImagingDiff.IsEmpty(OnvifImagingDiff.SelectChanges(baseline, baseline)));
        Assert.False(OnvifImagingDiff.IsEmpty(changes));
    }

    [Fact]
    public void 設備小數被顯示捨入後不算改動()
    {
        var baseline = new OnvifImagingSettings(Brightness: 42.1234, Sharpness: 0.5);
        var current = new OnvifImagingSettings(Brightness: 42.123, Sharpness: 0.5);

        Assert.True(OnvifImagingDiff.IsEmpty(OnvifImagingDiff.SelectChanges(current, baseline)));
    }
}
