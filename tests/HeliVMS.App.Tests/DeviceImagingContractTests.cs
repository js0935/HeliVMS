using HeliVMS.Storage;

namespace HeliVMS.App.Tests;

/// <summary>
/// §45 影像調整（ONVIF Imaging）接線契約：設備工具列有四個參數欄＋讀取／套用、
/// 空白＝不改、套用寫操作紀錄（imaging）、不支援如實回報；三語字串齊備。
/// </summary>
public sealed class DeviceImagingContractTests
{
    private const string Xaml = "src/HeliVMS.App/DeviceToolsWindow.xaml";
    private const string Code = "src/HeliVMS.App/DeviceToolsWindow.xaml.cs";

    [Fact]
    public void 設備工具列有影像調整四個欄位與讀取套用()
    {
        var xaml = SourceContract.Read(Xaml);
        foreach (var name in new[]
        {
            "ImagingHeader", "ImagingBrightnessBox", "ImagingContrastBox", "ImagingSaturationBox",
            "ImagingSharpnessBox", "ImagingReadButton", "ImagingApplyButton", "ImagingHintText",
            "ImagingWhiteBalanceCombo", "ImagingWbUnchangedItem", "ImagingWbAutoItem", "ImagingWbManualItem",
            "ImagingCrGainBox", "ImagingCbGainBox",
            "ImagingWdrCombo", "ImagingWdrOnItem", "ImagingWdrOffItem", "ImagingWdrLevelBox",
            "ImagingIrCutCombo", "ImagingIrCutOnItem", "ImagingIrCutOffItem", "ImagingIrCutAutoItem",
            "ImagingRangeText",
            "ImagingResetButton",
        })
        {
            Assert.Contains($"x:Name=\"{name}\"", xaml);
        }

        var code = SourceContract.Read(Code);
        Assert.Contains("private async void OnImagingReadClicked", code);
        Assert.Contains("private async void OnImagingApplyClicked", code);
        Assert.Contains("service.GetImagingSettingsAsync(token)", code);
        Assert.Contains("service.SetImagingSettingsAsync(token, effective);", code);

        // 空白欄位＝不改（ParseImagingInput 空白回 null）；全空不送。
        var parse = SourceContract.BodyOf(code, "ParseImagingInput");
        Assert.Contains("if (string.IsNullOrWhiteSpace(text))", parse);
        Assert.Contains("return null;", parse);
        Assert.Contains("ImagingEmpty", code);

        // 套用要寫操作紀錄，且 OpLabel 認得 imaging。
        Assert.Contains("Record(DeviceOperationTypes.Imaging, DeviceOperationResults.Ok, detail);", code);
        Assert.Contains("DeviceOperationTypes.Imaging => \"DeviceTools.OpImaging\"", code);

        // 命令期間兩個按鈕一起停用。
        var setEnabled = SourceContract.BodyOf(code, "SetCommandsEnabled");
        Assert.Contains("ImagingReadButton.IsEnabled = enabled;", setEnabled);
        Assert.Contains("ImagingApplyButton.IsEnabled = enabled;", setEnabled);

        // 白平衡（§46）：讀取回填、套用帶入、摘要顯示。
        Assert.Contains("SelectWhiteBalanceMode(settings.WhiteBalanceMode);", code);
        Assert.Contains("var whiteBalanceMode = SelectedWhiteBalanceMode();", code);
        Assert.Contains("whiteBalance={wb}", code);
        Assert.Contains("crGain={FormatImagingValue(cr)}", code);

        // 寬動態與日夜切換（§47）：讀取回填、套用帶入、摘要顯示。
        Assert.Contains("SelectWdrMode(settings.WideDynamicRangeMode);", code);
        Assert.Contains("SelectIrCutFilter(settings.IrCutFilter);", code);
        Assert.Contains("var wdrMode = SelectedWdrMode();", code);
        Assert.Contains("var irCutFilter = SelectedIrCutFilter();", code);
        Assert.Contains("wdr={wdr}", code);
        Assert.Contains("irCut={irCut}", code);

        // 修改前後快照對比（§48）：套用前抓 before、套用後等一段時間抓 after、存 %TEMP%\helivms-imaging。
        Assert.Contains("beforeShot = await CaptureImagingSnapshotAsync(device, \"before\");", code);
        Assert.Contains("afterShot = await CaptureImagingSnapshotAsync(device, \"after\");", code);
        Assert.Contains("await Task.Delay(ImagingSnapshotDelayMs);", code);
        Assert.Contains("SnapshotGrabber.Grab(probeUrl, file, timeout: TimeSpan.FromSeconds(12))", code);
        Assert.Contains("ImagingSnapshotRetention.FolderName", code);
        Assert.Contains("PruneImagingSnapshots(dir);", code);
        Assert.Contains("ImagingSnapshotRetention.SelectObsolete(files)", code);
        Assert.Contains("ImagingCompareHint", code);
        Assert.Contains("ImagingCompareFailed", code);

        // 診斷報告加入 Imaging 能力列（§49）。
        var diag = SourceContract.BodyOf(code, "AppendCapabilityDiagnostics");
        Assert.Contains("DeviceTools.DiagImaging", diag);
        Assert.Contains("caps.HasImaging", diag);
        Assert.Contains("caps.ImagingXAddr", diag);
        Assert.Contains("caps.ImagingProbeError", diag);

        // 可調範圍（§51）：讀取時順手取 GetOptions、排成一行、套用前超界先擋下。
        Assert.Contains("service.GetImagingOptionsAsync(token)", code);
        Assert.Contains("FormatImagingRanges(_imagingOptions)", code);
        Assert.Contains("ValidateImagingRanges(brightness, contrast, saturation, sharpness, wdrLevel)", code);
        Assert.Contains("DeviceTools.ImagingOutOfRange", code);

        // 清空欄位回「不改」（§53）。
        Assert.Contains("private void OnImagingResetClicked", code);
        var reset = SourceContract.BodyOf(code, "ResetImagingInputs");
        foreach (var box in new[]
        {
            "ImagingBrightnessBox", "ImagingContrastBox", "ImagingSaturationBox", "ImagingSharpnessBox",
            "ImagingCrGainBox", "ImagingCbGainBox", "ImagingWdrLevelBox",
        })
        {
            Assert.Contains($"{box}.Clear();", reset);
        }

        Assert.Contains("ImagingWhiteBalanceCombo.SelectedIndex = 0;", reset);
        Assert.Contains("ImagingWdrCombo.SelectedIndex = 0;", reset);
        Assert.Contains("ImagingIrCutCombo.SelectedIndex = 0;", reset);
        Assert.Contains("ImagingResetButton.IsEnabled = enabled;", setEnabled);
        Assert.Contains("DeviceTools.ImagingReset", code);

        // 只送有變動的欄位（§56）：讀取記下基準、清空一併清基準、套用前與基準比對且真的送 effective。
        Assert.Contains("private OnvifImagingSettings? _imagingBaseline;", code);
        Assert.Contains("_imagingBaseline = settings;", code);
        Assert.Contains("_imagingBaseline = null;", reset);
        Assert.Contains("OnvifImagingDiff.SelectChanges(settings, _imagingBaseline)", code);
        Assert.Contains("OnvifImagingDiff.IsEmpty(effective)", code);
        Assert.Contains("DeviceTools.ImagingNoChanges", code);
        Assert.Contains("FormatImagingSummary(effective);", code);

        // 套用成功後基準換成現在的表單值（§58）：同一份表單再按一次會判沒有變更。
        var apply = SourceContract.BodyOf(code, "OnImagingApplyClicked");
        var setAt = apply.IndexOf("await service.SetImagingSettingsAsync(token, effective);", StringComparison.Ordinal);
        var rebaseAt = apply.IndexOf("_imagingBaseline = settings;", StringComparison.Ordinal);
        Assert.True(setAt >= 0, "套用應送 effective");
        Assert.True(rebaseAt > setAt, "套用成功後應更新基準，否則同一份表單會重送");

        // Imaging 服務位址解析失敗如實回 NotSupported。
        var service = SourceContract.Read("src/HeliVMS.Devices/Onvif/OnvifDeviceService.cs");
        Assert.Contains("OnvifException.NotSupported(\"設備不支援 ONVIF Imaging（影像調整）。\")", service);
    }

    [Fact]
    public void 影像調整三語字串齊備()
    {
        foreach (var key in new[]
        {
            "DeviceTools.OpImaging", "DeviceTools.ImagingHeader", "DeviceTools.ImagingBrightness",
            "DeviceTools.ImagingContrast", "DeviceTools.ImagingSaturation", "DeviceTools.ImagingSharpness",
            "DeviceTools.ImagingWhiteBalance", "DeviceTools.ImagingCrGain", "DeviceTools.ImagingCbGain",
            "DeviceTools.ImagingWbUnchanged", "DeviceTools.ImagingWbAuto", "DeviceTools.ImagingWbManual",
            "DeviceTools.ImagingWbOn", "DeviceTools.ImagingWbOff", "DeviceTools.ImagingWdr",
            "DeviceTools.ImagingWdrLevel", "DeviceTools.ImagingIrCut",
            "DeviceTools.ImagingCompareHint", "DeviceTools.ImagingCompareDone",
            "DeviceTools.ImagingCompareFailed", "DeviceTools.ImagingCompareFailedShort",
            "DeviceTools.ImagingNoStream",
            "DeviceTools.DiagImaging",
            "DeviceTools.ImagingRange", "DeviceTools.ImagingRangeNone", "DeviceTools.ImagingOutOfRange",
            "DeviceTools.ImagingReset", "DeviceTools.ImagingResetTip", "DeviceTools.ImagingResetDone",
            "DeviceTools.ImagingNoChanges",
            "DeviceTools.ImagingRead", "DeviceTools.ImagingReadTip", "DeviceTools.ImagingApply",
            "DeviceTools.ImagingApplyTip", "DeviceTools.ImagingHint", "DeviceTools.ImagingReadDone",
            "DeviceTools.ImagingDone", "DeviceTools.ImagingFailed", "DeviceTools.ImagingInvalid",
            "DeviceTools.ImagingEmpty", "DeviceTools.ImagingNoSource",
        })
        {
            foreach (var lang in I18n.Languages)
            {
                Assert.NotEqual(key, I18n.Get(lang, key));
            }
        }
    }
}
