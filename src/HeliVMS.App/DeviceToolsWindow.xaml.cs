using System.Globalization;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using HeliVMS.App.Services;
using HeliVMS.Devices.Onvif;
using HeliVMS.Media;
using HeliVMS.Shared;
using HeliVMS.Shared.Models;
using HeliVMS.Storage;
using Microsoft.Win32;

namespace HeliVMS.App;

/// <summary>
/// 設備工具列（§7.4）：對單一攝影機做遠端維運——ONVIF 診斷、音視探測、
/// 遠端重啟與韌體升級，並列出這台設備的操作歷史（v51 <c>device_operations</c>）。
///
/// <para>
/// 這支視窗直接動到現場設備，因此兩個破壞性命令（重啟、韌體升級）都要求管理員且二次確認；
/// 診斷與音視探測是唯讀，任何角色皆可執行。每個命令都會留下操作紀錄與稽核，失敗也照記——
/// 「按了沒反應」正是這張歷史表存在的理由。
/// </para>
///
/// <para>
/// 韌體升級採 ONVIF <c>StartFirmwareUpgrade</c>（將檔案內嵌於 <c>Upload</c>）；多數設備
/// 升級後仍需重啟才生效，故成功後會提示操作員再按「重啟」。
/// </para>
/// </summary>
public partial class DeviceToolsWindow : Window
{
    private readonly DeviceOperationRepository _operations;
    private readonly DeviceRepository _devices;
    private readonly int _deviceId;
    private readonly DeviceRecord? _device;
    private bool _rebootArm;
    private bool _busy;

    /// <summary>§50：最近一次套用影像參數的對照快照路徑（null＝還沒有可看的）。</summary>
    private string? _compareBefore;
    private string? _compareAfter;

    /// <summary>§51：最近一次讀取到的影像參數可調範圍（null＝還沒讀／設備沒回報）。</summary>
    private OnvifImagingOptions? _imagingOptions;

    /// <summary>§56：最近一次讀取到的影像參數（null＝還沒讀／已清空），套用時只送有變動的欄位。</summary>
    private OnvifImagingSettings? _imagingBaseline;

    public DeviceToolsWindow(SqliteStore store, int deviceId)
    {
        var audit = new AuditLogRepository(store);
        _devices = new DeviceRepository(store, audit);
        _operations = new DeviceOperationRepository(store, audit);
        _deviceId = deviceId;
        _device = _devices.Get(deviceId);

        InitializeComponent();
        ApplyI18n();

        if (_device is null)
        {
            // 設備可能在視窗開啟前被刪除；停用全部命令，避免對不存在的設備送 SOAP。
            SetCommandsEnabled(false);
            StatusText.Text = Localizer.T("DeviceTools.NoDevice");
            return;
        }

        ToolsDesc.Text = string.Format(
            Localizer.T("DeviceTools.DeviceLine"), _device.Name, _device.Ip, _device.Port);
        StatusText.Text = Localizer.T("DeviceTools.StatusIdle");
        ReloadHistory();
    }

    private void ApplyI18n()
    {
        Title = Localizer.T("DeviceTools.Title");
        ToolsHeader.Text = Localizer.T("DeviceTools.Header");
        DiagnosticsButton.Content = Localizer.T("DeviceTools.Diagnostics");
        DiagnosticsButton.ToolTip = Localizer.T("DeviceTools.DiagnosticsTip");
        AvTestButton.Content = Localizer.T("DeviceTools.AvTest");
        AvTestButton.ToolTip = Localizer.T("DeviceTools.AvTestTip");
        RebootButton.Content = Localizer.T("DeviceTools.Reboot");
        RebootButton.ToolTip = Localizer.T("DeviceTools.RebootTip");
        FirmwareButton.Content = Localizer.T("DeviceTools.Firmware");
        FirmwareButton.ToolTip = Localizer.T("DeviceTools.FirmwareTip");
        RefreshButton.Content = Localizer.T("DeviceTools.Refresh");
        RefreshButton.ToolTip = Localizer.T("DeviceTools.RefreshTip");
        CloseButton.Content = Localizer.T("DeviceTools.Close");
        ReportHeader.Text = Localizer.T("DeviceTools.ReportHeader");
        HistoryHeader.Text = Localizer.T("DeviceTools.HistoryHeader");
        ColTime.Header = Localizer.T("DeviceTools.ColTime");
        ColOp.Header = Localizer.T("DeviceTools.ColOp");
        ColResult.Header = Localizer.T("DeviceTools.ColResult");
        ColDetail.Header = Localizer.T("DeviceTools.ColDetail");
        ImagingHeader.Text = Localizer.T("DeviceTools.ImagingHeader");
        ImagingBrightnessLabel.Text = Localizer.T("DeviceTools.ImagingBrightness");
        ImagingContrastLabel.Text = Localizer.T("DeviceTools.ImagingContrast");
        ImagingSaturationLabel.Text = Localizer.T("DeviceTools.ImagingSaturation");
        ImagingSharpnessLabel.Text = Localizer.T("DeviceTools.ImagingSharpness");
        ImagingWhiteBalanceLabel.Text = Localizer.T("DeviceTools.ImagingWhiteBalance");
        ImagingCrGainLabel.Text = Localizer.T("DeviceTools.ImagingCrGain");
        ImagingCbGainLabel.Text = Localizer.T("DeviceTools.ImagingCbGain");
        ImagingWbUnchangedItem.Content = Localizer.T("DeviceTools.ImagingWbUnchanged");
        ImagingWbAutoItem.Content = Localizer.T("DeviceTools.ImagingWbAuto");
        ImagingWbManualItem.Content = Localizer.T("DeviceTools.ImagingWbManual");
        ImagingWhiteBalanceCombo.SelectedIndex = 0;
        ImagingWdrLabel.Text = Localizer.T("DeviceTools.ImagingWdr");
        ImagingWdrLevelLabel.Text = Localizer.T("DeviceTools.ImagingWdrLevel");
        ImagingIrCutLabel.Text = Localizer.T("DeviceTools.ImagingIrCut");
        ImagingWdrUnchangedItem.Content = Localizer.T("DeviceTools.ImagingWbUnchanged");
        ImagingWdrOnItem.Content = Localizer.T("DeviceTools.ImagingWbOn");
        ImagingWdrOffItem.Content = Localizer.T("DeviceTools.ImagingWbOff");
        ImagingIrCutUnchangedItem.Content = Localizer.T("DeviceTools.ImagingWbUnchanged");
        ImagingIrCutOnItem.Content = Localizer.T("DeviceTools.ImagingWbOn");
        ImagingIrCutOffItem.Content = Localizer.T("DeviceTools.ImagingWbOff");
        ImagingIrCutAutoItem.Content = Localizer.T("DeviceTools.ImagingWbAuto");
        ImagingWdrCombo.SelectedIndex = 0;
        ImagingIrCutCombo.SelectedIndex = 0;
        ImagingReadButton.Content = Localizer.T("DeviceTools.ImagingRead");
        ImagingReadButton.ToolTip = Localizer.T("DeviceTools.ImagingReadTip");
        ImagingApplyButton.Content = Localizer.T("DeviceTools.ImagingApply");
        ImagingApplyButton.ToolTip = Localizer.T("DeviceTools.ImagingApplyTip");
        ImagingCompareButton.Content = Localizer.T("DeviceTools.ImagingCompareButton");
        ImagingCompareButton.ToolTip = Localizer.T("DeviceTools.ImagingCompareButtonTip");
        ImagingResetButton.Content = Localizer.T("DeviceTools.ImagingReset");
        ImagingResetButton.ToolTip = Localizer.T("DeviceTools.ImagingResetTip");
        ImagingHintText.Text = Localizer.T("DeviceTools.ImagingHint");
    }

    private void OnCloseClicked(object sender, RoutedEventArgs e) => Close();

    private void OnRefreshHistoryClicked(object sender, RoutedEventArgs e) => ReloadHistory();

    /// <summary>ONVIF 診斷（唯讀）：設備資訊、Profile 數、時鐘偏差與已探測能力/端點事實。</summary>
    private async void OnDiagnosticsClicked(object sender, RoutedEventArgs e)
    {
        if (_device is null)
        {
            return;
        }

        await RunExclusiveAsync(async () =>
        {
            try
            {
                using var service = CreateService(_device);
                var info = await service.GetInfoAsync();
                var profiles = await service.GetProfilesAsync();
                var snapshotProfileToken = profiles.FirstOrDefault()?.Token;
                var caps = await service.ProbeCapabilityDiagnosticsAsync(snapshotProfileToken: snapshotProfileToken);

                var sb = new StringBuilder();
                sb.AppendLine(string.Format(
                    Localizer.T("DeviceTools.DiagInfo"),
                    info.Manufacturer, info.Model, info.FirmwareVersion, info.SerialNumber));
                sb.AppendLine(string.Format(Localizer.T("DeviceTools.DiagProfiles"), profiles.Count));
                sb.AppendLine(info.SystemDateTimeUtc is DateTimeOffset deviceUtc
                    ? string.Format(Localizer.T("DeviceTools.DiagClock"), (deviceUtc.UtcDateTime - DateTime.UtcNow).TotalSeconds)
                    : Localizer.T("DeviceTools.DiagClockUnknown"));
                AppendCapabilityDiagnostics(sb, caps);

                ReportText.Text = sb.ToString();
                Record(DeviceOperationTypes.Diagnostics, DeviceOperationResults.Ok, null);
                StatusText.Text = Localizer.T("DeviceTools.DiagnosticsDone");
            }
            catch (Exception ex)
            {
                ReportText.Text = ex.Message;
                Record(DeviceOperationTypes.Diagnostics, DeviceOperationResults.Failed, ex.Message);
                StatusText.Text = string.Format(Localizer.T("DeviceTools.DiagnosticsFailed"), ex.Message);
            }
        });
    }

    private static void AppendCapabilityDiagnostics(StringBuilder sb, OnvifCapabilityDiagnostics caps)
    {
        sb.AppendLine();
        sb.AppendLine(Localizer.T("DeviceTools.DiagCapabilities"));
        sb.AppendLine(string.Format(Localizer.T("DeviceTools.DiagDeviceXAddr"), caps.DeviceXAddr));
        sb.AppendLine(string.Format(Localizer.T("DeviceTools.DiagMediaXAddr"), FormatEndpoint(caps.MediaXAddr)));
        sb.AppendLine(string.Format(Localizer.T("DeviceTools.DiagPtz"), FormatCapability(caps.HasPtz, caps.PtzXAddr, caps.PtzProbeError)));
        sb.AppendLine(string.Format(Localizer.T("DeviceTools.DiagIo"), FormatCapability(caps.HasIo, caps.IoXAddr, caps.IoProbeError)));
        sb.AppendLine(string.Format(Localizer.T("DeviceTools.DiagEvents"), FormatCapability(caps.HasEvents, caps.EventXAddr, caps.EventProbeError)));
        sb.AppendLine(string.Format(Localizer.T("DeviceTools.DiagImaging"), FormatCapability(caps.HasImaging, caps.ImagingXAddr, caps.ImagingProbeError)));
        sb.AppendLine(string.Format(Localizer.T("DeviceTools.DiagSnapshot"), FormatSnapshot(caps)));
        sb.AppendLine(string.Format(Localizer.T("DeviceTools.DiagWsSecurity"), FormatValue(caps.WsSecurityMode)));
        sb.AppendLine(string.Format(Localizer.T("DeviceTools.DiagHttpAuth"), FormatValue(caps.HttpAuthScheme)));
        sb.AppendLine(string.Format(Localizer.T("DeviceTools.DiagClockSkew"), FormatClockSkew(caps)));
    }

    private static string FormatSnapshot(OnvifCapabilityDiagnostics caps)
    {
        if (!string.IsNullOrWhiteSpace(caps.SnapshotProbeError))
        {
            return string.Format(Localizer.T("DeviceTools.DiagCapError"), caps.SnapshotProbeError);
        }

        if (!string.IsNullOrWhiteSpace(caps.SnapshotUri))
        {
            return caps.SnapshotUri;
        }

        return string.IsNullOrWhiteSpace(caps.SnapshotProfileToken)
            ? Localizer.T("DeviceTools.DiagCapUnknown")
            : Localizer.T("DeviceTools.DiagSnapshotUnsupported");
    }

    private static string FormatCapability(bool? supported, string? xAddr, string? probeError)
    {
        if (!string.IsNullOrWhiteSpace(probeError))
        {
            return string.Format(Localizer.T("DeviceTools.DiagCapError"), probeError);
        }

        return supported switch
        {
            true => string.Format(Localizer.T("DeviceTools.DiagCapYes"), FormatEndpoint(xAddr)),
            false => Localizer.T("DeviceTools.DiagCapNo"),
            _ => Localizer.T("DeviceTools.DiagCapUnknown"),
        };
    }

    private static string FormatEndpoint(string? xAddr)
        => string.IsNullOrWhiteSpace(xAddr) ? "-" : xAddr;

    private static string FormatValue(string? value)
        => string.IsNullOrWhiteSpace(value) ? "-" : value;

    private static string FormatClockSkew(OnvifCapabilityDiagnostics caps)
    {
        if (!caps.ClockSkewResolved || caps.ClockSkewSeconds is null)
        {
            return Localizer.T("DeviceTools.DiagCapUnknown");
        }

        return string.Format(CultureInfo.InvariantCulture, "{0:+0.#;-0.#;0} s", caps.ClockSkewSeconds.Value);
    }

    /// <summary>音視探測（唯讀）：以 ffprobe 探測主碼流的解析度、編碼與音訊。</summary>
    private async void OnAvTestClicked(object sender, RoutedEventArgs e)
    {
        if (_device is null)
        {
            return;
        }

        var url = await ResolveStreamUrlAsync();
        if (string.IsNullOrWhiteSpace(url))
        {
            ReportText.Text = Localizer.T("DeviceTools.AvNoStream");
            StatusText.Text = Localizer.T("DeviceTools.AvNoStream");
            return;
        }

        var device = _device;
        await RunExclusiveAsync(async () =>
        {
            try
            {
                var (user, pass) = _devices.GetRtspCredentials(device.Id);
                var probeUrl = string.IsNullOrEmpty(user) || string.IsNullOrEmpty(pass)
                    ? url
                    : RtspUri.WithCredentials(url!, user, pass);

                var info = await Task.Run(() =>
                    StreamProbe.Probe(probeUrl, timeout: TimeSpan.FromSeconds(12)));

                var summary = string.Format(
                    Localizer.T("DeviceTools.AvDone"),
                    info.Width, info.Height, info.VideoCodec, info.AudioCodec ?? "-", info.Fps);
                ReportText.Text = summary;
                Record(DeviceOperationTypes.AvTest, DeviceOperationResults.Ok, null);
                StatusText.Text = summary;
            }
            catch (Exception ex)
            {
                ReportText.Text = string.Format(Localizer.T("DeviceTools.AvFailed"), ex.Message);
                Record(DeviceOperationTypes.AvTest, DeviceOperationResults.Failed, ex.Message);
                StatusText.Text = string.Format(Localizer.T("DeviceTools.AvFailed"), ex.Message);
            }
        });
    }

    /// <summary>讀取影像參數（ONVIF Imaging GetImagingSettings；唯讀，不寫操作紀錄）。</summary>
    private async void OnImagingReadClicked(object sender, RoutedEventArgs e)
    {
        if (_device is null)
        {
            return;
        }

        var device = _device;
        await RunExclusiveAsync(async () =>
        {
            try
            {
                using var service = CreateService(device);
                var token = await ResolveVideoSourceTokenAsync(service);
                var settings = await service.GetImagingSettingsAsync(token);
                _imagingBaseline = settings;
                ImagingBrightnessBox.Text = FormatImagingValue(settings.Brightness);
                ImagingContrastBox.Text = FormatImagingValue(settings.Contrast);
                ImagingSaturationBox.Text = FormatImagingValue(settings.ColorSaturation);
                ImagingSharpnessBox.Text = FormatImagingValue(settings.Sharpness);
                SelectWhiteBalanceMode(settings.WhiteBalanceMode);
                ImagingCrGainBox.Text = FormatImagingValue(settings.CrGain);
                ImagingCbGainBox.Text = FormatImagingValue(settings.CbGain);
                SelectWdrMode(settings.WideDynamicRangeMode);
                ImagingWdrLevelBox.Text = FormatImagingValue(settings.WideDynamicRangeLevel);
                SelectIrCutFilter(settings.IrCutFilter);
                ImagingHintText.Text = Localizer.T("DeviceTools.ImagingReadDone");

                // §51：順手問一次可調範圍（設備不回報就算了，不影響讀取結果）。
                _imagingOptions = null;
                try
                {
                    _imagingOptions = await service.GetImagingOptionsAsync(token);
                }
                catch (Exception)
                {
                    _imagingOptions = null;
                }

                ImagingRangeText.Text = FormatImagingRanges(_imagingOptions);
                StatusText.Text = Localizer.T("DeviceTools.ImagingReadDone");
            }
            catch (Exception ex)
            {
                var summary = string.Format(Localizer.T("DeviceTools.ImagingFailed"), ex.Message);
                ImagingHintText.Text = summary;
                StatusText.Text = summary;
            }
        });
    }

    /// <summary>
    /// 套用影像參數（ONVIF Imaging SetImagingSettings）：空白欄位＝不改，至少填一個才送。
    /// 影像設定是即時可逆的（再調回來就好），不做二次確認。
    /// </summary>
    private async void OnImagingApplyClicked(object sender, RoutedEventArgs e)
    {
        if (_device is null)
        {
            return;
        }

        var brightness = ParseImagingInput(ImagingBrightnessBox.Text, out var badBrightness);
        var contrast = ParseImagingInput(ImagingContrastBox.Text, out var badContrast);
        var saturation = ParseImagingInput(ImagingSaturationBox.Text, out var badSaturation);
        var sharpness = ParseImagingInput(ImagingSharpnessBox.Text, out var badSharpness);
        var crGain = ParseImagingInput(ImagingCrGainBox.Text, out var badCrGain);
        var cbGain = ParseImagingInput(ImagingCbGainBox.Text, out var badCbGain);
        var wdrLevel = ParseImagingInput(ImagingWdrLevelBox.Text, out var badWdrLevel);
        if (badBrightness || badContrast || badSaturation || badSharpness ||
            badCrGain || badCbGain || badWdrLevel)
        {
            ImagingHintText.Text = Localizer.T("DeviceTools.ImagingInvalid");
            StatusText.Text = Localizer.T("DeviceTools.ImagingInvalid");
            return;
        }

        var whiteBalanceMode = SelectedWhiteBalanceMode();
        var wdrMode = SelectedWdrMode();
        var irCutFilter = SelectedIrCutFilter();
        if (ValidateImagingRanges(brightness, contrast, saturation, sharpness, wdrLevel) is { } rangeError)
        {
            ImagingHintText.Text = rangeError;
            StatusText.Text = rangeError;
            return;
        }

        if (brightness is null && contrast is null && saturation is null && sharpness is null &&
            whiteBalanceMode is null && crGain is null && cbGain is null &&
            wdrMode is null && wdrLevel is null && irCutFilter is null)
        {
            ImagingHintText.Text = Localizer.T("DeviceTools.ImagingEmpty");
            StatusText.Text = Localizer.T("DeviceTools.ImagingEmpty");
            return;
        }

        var settings = new OnvifImagingSettings(
            brightness, contrast, saturation, sharpness, whiteBalanceMode, crGain, cbGain,
            wdrMode, wdrLevel, irCutFilter);

        // §56：有讀取過才比對——與讀取值相同的欄位不送（只改亮度時不會把其他欄位一起送出）。
        var effective = OnvifImagingDiff.SelectChanges(settings, _imagingBaseline);
        if (OnvifImagingDiff.IsEmpty(effective))
        {
            ImagingHintText.Text = Localizer.T("DeviceTools.ImagingNoChanges");
            StatusText.Text = Localizer.T("DeviceTools.ImagingNoChanges");
            return;
        }

        var device = _device;
        await RunExclusiveAsync(async () =>
        {
            string? beforeShot = null;
            string? afterShot = null;
            string? shotError = null;
            try
            {
                // §48：套用前先抓一張，套用後再抓一張——改參數是盲的，有前後圖才看得出有沒有效。
                beforeShot = await CaptureImagingSnapshotAsync(device, "before");
            }
            catch (Exception ex)
            {
                shotError = ex.Message;
            }

            try
            {
                using var service = CreateService(device);
                var token = await ResolveVideoSourceTokenAsync(service);
                await service.SetImagingSettingsAsync(token, effective);
                // §58：設備已接受這份表單值；基準換成現在的表單值，否則同一份表單再按一次
                // 「套用」仍會與讀取時的舊值比對、把剛送過的欄位重送一次。
                _imagingBaseline = settings;
                var detail = FormatImagingSummary(effective);
                Record(DeviceOperationTypes.Imaging, DeviceOperationResults.Ok, detail);
                var summary = string.Format(Localizer.T("DeviceTools.ImagingDone"), detail);
                ImagingHintText.Text = summary;
                StatusText.Text = summary;
            }
            catch (Exception ex)
            {
                Record(DeviceOperationTypes.Imaging, DeviceOperationResults.Failed, ex.Message);
                var summary = string.Format(Localizer.T("DeviceTools.ImagingFailed"), ex.Message);
                ImagingHintText.Text = summary;
                StatusText.Text = summary;
                return;
            }

            // 設備套用參數需要一點時間，立刻抓會拍到舊畫面。
            await Task.Delay(ImagingSnapshotDelayMs);
            try
            {
                afterShot = await CaptureImagingSnapshotAsync(device, "after");
            }
            catch (Exception ex)
            {
                shotError ??= ex.Message;
            }

            if (beforeShot is not null && afterShot is not null)
            {
                _compareBefore = beforeShot;
                _compareAfter = afterShot;
                ReportText.Text = string.Format(
                    Localizer.T("DeviceTools.ImagingCompareHint"), beforeShot, afterShot);
                ImagingHintText.Text = Localizer.T("DeviceTools.ImagingCompareDone");
                ShowImagingCompare();
            }
            else
            {
                ReportText.Text = string.Format(
                    Localizer.T("DeviceTools.ImagingCompareFailed"),
                    shotError ?? Localizer.T("DeviceTools.ImagingNoStream"));
                ImagingHintText.Text = Localizer.T("DeviceTools.ImagingCompareFailedShort");
            }
        });
    }

    /// <summary>§50 開前後對照視窗（非模態；沒有兩張快照就不開）。</summary>
    private void ShowImagingCompare()
    {
        if (_compareBefore is null || _compareAfter is null)
        {
            return;
        }

        var window = new ImagingCompareWindow(_compareBefore, _compareAfter) { Owner = this };
        window.Show();
    }

    private void OnImagingCompareClicked(object sender, RoutedEventArgs e) => ShowImagingCompare();

    private void OnImagingResetClicked(object sender, RoutedEventArgs e) => ResetImagingInputs();

    /// <summary>
    /// §53 清空影像調整欄位回「不改」：讀取回填的值／上一次填的值若留在欄位裡，
    /// 下一次只想調一項時會把其他欄位一起送出去。範圍提示留著（還是這台設備的範圍）。
    /// </summary>
    private void ResetImagingInputs()
    {
        _imagingBaseline = null;
        ImagingBrightnessBox.Clear();
        ImagingContrastBox.Clear();
        ImagingSaturationBox.Clear();
        ImagingSharpnessBox.Clear();
        ImagingCrGainBox.Clear();
        ImagingCbGainBox.Clear();
        ImagingWdrLevelBox.Clear();
        ImagingWhiteBalanceCombo.SelectedIndex = 0;
        ImagingWdrCombo.SelectedIndex = 0;
        ImagingIrCutCombo.SelectedIndex = 0;
        ImagingHintText.Text = Localizer.T("DeviceTools.ImagingResetDone");
        StatusText.Text = Localizer.T("DeviceTools.ImagingResetDone");
    }

    /// <summary>套用後等多久再抓後快照（毫秒）：設備套用影像參數不是瞬時。</summary>
    private const int ImagingSnapshotDelayMs = 1200;

    /// <summary>
    /// §48 對照快照：以主碼流抓一張 JPEG 到 <c>%TEMP%\helivms-imaging</c>，
    /// 檔名 <c>dev&lt;id&gt;-&lt;時間&gt;-before/after.jpg</c>。沒有串流位址回 null。
    /// </summary>
    private async Task<string?> CaptureImagingSnapshotAsync(DeviceRecord device, string suffix)
    {
        var url = await ResolveStreamUrlAsync();
        if (string.IsNullOrWhiteSpace(url))
        {
            return null;
        }

        var (user, pass) = _devices.GetRtspCredentials(device.Id);
        var probeUrl = string.IsNullOrEmpty(user) || string.IsNullOrEmpty(pass)
            ? url
            : RtspUri.WithCredentials(url, user, pass);

        var dir = Path.Combine(Path.GetTempPath(), ImagingSnapshotRetention.FolderName);
        Directory.CreateDirectory(dir);
        var file = Path.Combine(
            dir,
            string.Format(
                CultureInfo.InvariantCulture,
                "dev{0}-{1:yyyyMMdd-HHmmss}-{2}.jpg",
                device.Id,
                DateTime.Now,
                suffix));

        await Task.Run(() => SnapshotGrabber.Grab(probeUrl, file, timeout: TimeSpan.FromSeconds(12)));
        PruneImagingSnapshots(dir);
        return file;
    }

    /// <summary>§52 對照快照只留最近 <see cref="ImagingSnapshotRetention.KeepFiles"/> 張，舊的刪掉（刪不掉就算了，不影響套用）。</summary>
    private static void PruneImagingSnapshots(string dir)
    {
        try
        {
            var files = Directory.EnumerateFiles(dir, "*.jpg")
                .Select(p => (Path: p, LastWriteUtc: File.GetLastWriteTimeUtc(p)))
                .ToList();
            foreach (var path in ImagingSnapshotRetention.SelectObsolete(files))
            {
                try
                {
                    File.Delete(path);
                }
                catch (IOException)
                {
                }
                catch (UnauthorizedAccessException)
                {
                }
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    /// <summary>影像來源 token：Imaging 服務吃的是它，不是 profile token。</summary>
    private static async Task<string> ResolveVideoSourceTokenAsync(OnvifDeviceService service)
    {
        var profiles = await service.GetProfilesAsync();
        return profiles
            .Select(p => p.VideoSourceToken)
            .FirstOrDefault(t => !string.IsNullOrWhiteSpace(t))
            ?? throw new InvalidOperationException(Localizer.T("DeviceTools.ImagingNoSource"));
    }

    private static double? ParseImagingInput(string? text, out bool invalid)
    {
        invalid = false;
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        if (double.TryParse(text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var value))
        {
            return value;
        }

        invalid = true;
        return null;
    }

    private static string FormatImagingValue(double? value)
        => value is { } v ? v.ToString("0.###", CultureInfo.InvariantCulture) : string.Empty;

    private static string FormatImagingSummary(OnvifImagingSettings settings)
    {
        var parts = new List<string>();
        if (settings.Brightness is { } b) parts.Add($"brightness={FormatImagingValue(b)}");
        if (settings.Contrast is { } c) parts.Add($"contrast={FormatImagingValue(c)}");
        if (settings.ColorSaturation is { } s) parts.Add($"saturation={FormatImagingValue(s)}");
        if (settings.Sharpness is { } sh) parts.Add($"sharpness={FormatImagingValue(sh)}");
        if (settings.WhiteBalanceMode is { } wb) parts.Add($"whiteBalance={wb}");
        if (settings.CrGain is { } cr) parts.Add($"crGain={FormatImagingValue(cr)}");
        if (settings.CbGain is { } cb) parts.Add($"cbGain={FormatImagingValue(cb)}");
        if (settings.WideDynamicRangeMode is { } wdr) parts.Add($"wdr={wdr}");
        if (settings.WideDynamicRangeLevel is { } wdrLevel) parts.Add($"wdrLevel={FormatImagingValue(wdrLevel)}");
        if (settings.IrCutFilter is { } irCut) parts.Add($"irCut={irCut}");
        return string.Join(", ", parts);
    }

    private void SelectWhiteBalanceMode(string? mode)
    {
        var normalized = OnvifImagingXml.NormalizeWhiteBalanceMode(mode);
        ImagingWhiteBalanceCombo.SelectedIndex = normalized switch
        {
            "Auto" => 1,
            "Manual" => 2,
            _ => 0,
        };
    }

    private string? SelectedWhiteBalanceMode()
    {
        var tag = (ImagingWhiteBalanceCombo.SelectedItem as ComboBoxItem)?.Tag as string;
        return tag is "Auto" or "Manual" ? tag : null;
    }

    private void SelectWdrMode(string? mode)
        => ImagingWdrCombo.SelectedIndex = OnvifImagingXml.NormalizeOnOff(mode) switch
        {
            "ON" => 1,
            "OFF" => 2,
            _ => 0,
        };

    private string? SelectedWdrMode()
    {
        var tag = (ImagingWdrCombo.SelectedItem as ComboBoxItem)?.Tag as string;
        return tag is "ON" or "OFF" ? tag : null;
    }

    private void SelectIrCutFilter(string? mode)
        => ImagingIrCutCombo.SelectedIndex = OnvifImagingXml.NormalizeIrCutFilter(mode) switch
        {
            "ON" => 1,
            "OFF" => 2,
            "AUTO" => 3,
            _ => 0,
        };

    private string? SelectedIrCutFilter()
    {
        var tag = (ImagingIrCutCombo.SelectedItem as ComboBoxItem)?.Tag as string;
        return tag is "ON" or "OFF" or "AUTO" ? tag : null;
    }

    /// <summary>§51 把設備回報的可調範圍排成一行；設備沒回報任何範圍時說明「未回報」。</summary>
    private static string FormatImagingRanges(OnvifImagingOptions? options)
    {
        if (options is null)
        {
            return string.Empty;
        }

        var parts = new List<string>();
        AddRangePart(parts, "DeviceTools.ImagingBrightness", options.Brightness);
        AddRangePart(parts, "DeviceTools.ImagingContrast", options.Contrast);
        AddRangePart(parts, "DeviceTools.ImagingSaturation", options.ColorSaturation);
        AddRangePart(parts, "DeviceTools.ImagingSharpness", options.Sharpness);
        AddRangePart(parts, "DeviceTools.ImagingWdrLevel", options.WideDynamicRangeLevel);
        if (options.IrCutFilterModes is { Count: > 0 } modes)
        {
            parts.Add($"{Localizer.T("DeviceTools.ImagingIrCut")} {string.Join("/", modes)}");
        }

        return parts.Count == 0
            ? Localizer.T("DeviceTools.ImagingRangeNone")
            : string.Format(Localizer.T("DeviceTools.ImagingRange"), string.Join("、", parts));
    }

    private static void AddRangePart(List<string> parts, string labelKey, OnvifImagingRange? range)
    {
        if (range is { } r)
        {
            parts.Add($"{Localizer.T(labelKey)} {r.Format()}");
        }
    }

    /// <summary>§51 套用前先用設備回報的範圍檢查：超界先擋下來，不要送出去等設備退件。</summary>
    private string? ValidateImagingRanges(
        double? brightness,
        double? contrast,
        double? saturation,
        double? sharpness,
        double? wdrLevel)
    {
        if (_imagingOptions is not { } options)
        {
            return null;
        }

        return CheckRange(brightness, options.Brightness, "DeviceTools.ImagingBrightness")
            ?? CheckRange(contrast, options.Contrast, "DeviceTools.ImagingContrast")
            ?? CheckRange(saturation, options.ColorSaturation, "DeviceTools.ImagingSaturation")
            ?? CheckRange(sharpness, options.Sharpness, "DeviceTools.ImagingSharpness")
            ?? CheckRange(wdrLevel, options.WideDynamicRangeLevel, "DeviceTools.ImagingWdrLevel");
    }

    private static string? CheckRange(double? value, OnvifImagingRange? range, string labelKey)
    {
        if (value is not { } v || range is not { } r || r.Contains(v))
        {
            return null;
        }

        return string.Format(
            Localizer.T("DeviceTools.ImagingOutOfRange"),
            Localizer.T(labelKey),
            FormatImagingValue(v),
            FormatImagingValue(r.Min),
            FormatImagingValue(r.Max));
    }

    /// <summary>遠端重啟（破壞性）：管理員、兩段式確認。</summary>
    private async void OnRebootClicked(object sender, RoutedEventArgs e)
    {
        if (_device is null)
        {
            return;
        }

        if (!SessionContext.IsAdmin)
        {
            StatusText.Text = Localizer.T("DeviceTools.AdminOnly");
            return;
        }

        if (!_rebootArm)
        {
            // 兩段式：第一次只改按鈕文字，第二次才真的送命令——重啟會中斷現場畫面，誤觸代價高。
            _rebootArm = true;
            RebootButton.Content = Localizer.T("DeviceTools.RebootConfirm");
            StatusText.Text = Localizer.T("DeviceTools.RebootConfirmHint");
            return;
        }

        _rebootArm = false;
        RebootButton.Content = Localizer.T("DeviceTools.Reboot");

        await RunExclusiveAsync(async () =>
        {
            try
            {
                using var service = CreateService(_device);
                var message = await service.RebootAsync();
                Record(DeviceOperationTypes.Reboot, DeviceOperationResults.Ok, message);
                var summary = string.Format(Localizer.T("DeviceTools.RebootDone"), message);
                ReportText.Text = summary;
                StatusText.Text = summary;
            }
            catch (Exception ex)
            {
                Record(DeviceOperationTypes.Reboot, DeviceOperationResults.Failed, ex.Message);
                var summary = string.Format(Localizer.T("DeviceTools.RebootFailed"), ex.Message);
                ReportText.Text = summary;
                StatusText.Text = summary;
            }
        });
    }

    /// <summary>韌體遠端升級（破壞性、不可逆）：管理員、選檔、明確確認。</summary>
    private async void OnFirmwareClicked(object sender, RoutedEventArgs e)
    {
        if (_device is null)
        {
            return;
        }

        if (!SessionContext.IsAdmin)
        {
            StatusText.Text = Localizer.T("DeviceTools.AdminOnly");
            return;
        }

        var dialog = new OpenFileDialog
        {
            Title = Localizer.T("DeviceTools.FirmwarePickTitle"),
            Filter = Localizer.T("DeviceTools.FirmwareFilter"),
            CheckFileExists = true,
        };
        if (dialog.ShowDialog(this) != true)
        {
            return;
        }

        byte[] firmware;
        try
        {
            firmware = await Task.Run(() => File.ReadAllBytes(dialog.FileName));
        }
        catch (Exception ex)
        {
            StatusText.Text = string.Format(Localizer.T("DeviceTools.FirmwareFailed"), ex.Message);
            return;
        }

        var fileName = Path.GetFileName(dialog.FileName);
        var confirmed = MessageBox.Show(
            this,
            string.Format(Localizer.T("DeviceTools.FirmwareConfirm"), fileName, _device.Name),
            Localizer.T("DeviceTools.Firmware"),
            MessageBoxButton.OKCancel,
            MessageBoxImage.Warning);
        if (confirmed != MessageBoxResult.OK)
        {
            return;
        }

        var device = _device;
        await RunExclusiveAsync(async () =>
        {
            try
            {
                using var service = CreateService(device);
                await service.StartFirmwareUpgradeAsync(firmware);
                Record(DeviceOperationTypes.FirmwareUpgrade, DeviceOperationResults.Ok, fileName);
                var summary = string.Format(Localizer.T("DeviceTools.FirmwareDone"), fileName);
                ReportText.Text = summary + Environment.NewLine + Localizer.T("DeviceTools.FirmwareRebootHint");
                StatusText.Text = summary;
            }
            catch (Exception ex)
            {
                Record(DeviceOperationTypes.FirmwareUpgrade, DeviceOperationResults.Failed, ex.Message);
                var summary = string.Format(Localizer.T("DeviceTools.FirmwareFailed"), ex.Message);
                ReportText.Text = summary;
                StatusText.Text = summary;
            }
        });
    }

    /// <summary>主碼流位址：優先用設備已存的裸位址，否則以 ONVIF GetStreamUri 取得。</summary>
    private async Task<string?> ResolveStreamUrlAsync()
    {
        if (_device is null)
        {
            return null;
        }

        if (!string.IsNullOrWhiteSpace(_device.MainStreamUrl))
        {
            return _device.MainStreamUrl;
        }

        try
        {
            using var service = CreateService(_device);
            var profiles = await service.GetProfilesAsync();
            return profiles.Select(p => p.StreamUri).FirstOrDefault(u => !string.IsNullOrWhiteSpace(u));
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>建立 ONVIF 服務端點；密碼以 DPAPI 解密後使用。</summary>
    private static OnvifDeviceService CreateService(DeviceRecord device)
    {
        var host = $"http://{device.Ip}:{device.Port}/onvif/device_service";
        var password = string.IsNullOrEmpty(device.PasswordEncrypted)
            ? null
            : DeviceRepository.SafeUnprotect(device.PasswordEncrypted);
        return new OnvifDeviceService(host, device.Username, password);
    }

    private void Record(string opType, string result, string? detail)
    {
        try
        {
            _operations.Record(_deviceId, opType, null, result, detail, Actor());
        }
        catch (Exception)
        {
            // 紀錄失敗不應蓋掉命令本身的結果（命令可能已送達設備）。
        }

        ReloadHistory();
    }

    private void ReloadHistory()
    {
        var rows = _operations.List(_deviceId, 50)
            .Select(o => new HistoryRow(
                o.CreatedAt.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
                OpLabel(o.OpType),
                ResultLabel(o.Result),
                o.Detail ?? o.Param ?? string.Empty))
            .ToList();

        HistoryList.ItemsSource = rows;
    }

    private static string OpLabel(string opType) => Localizer.T(opType switch
    {
        DeviceOperationTypes.Reboot => "DeviceTools.OpReboot",
        DeviceOperationTypes.FirmwareUpgrade => "DeviceTools.OpFirmware",
        DeviceOperationTypes.Diagnostics => "DeviceTools.OpDiagnostics",
        DeviceOperationTypes.AvTest => "DeviceTools.OpAvTest",
        DeviceOperationTypes.Imaging => "DeviceTools.OpImaging",
        _ => "DeviceTools.OpOther",
    });

    private static string ResultLabel(string result) => Localizer.T(
        result == DeviceOperationResults.Ok ? "DeviceTools.ResultOk" : "DeviceTools.ResultFailed");

    /// <summary>命令期間停用按鈕並顯示「執行中」，避免同一命令被連按兩次。</summary>
    private async Task RunExclusiveAsync(Func<Task> action)
    {
        if (_busy)
        {
            return;
        }

        _busy = true;
        SetCommandsEnabled(false);
        StatusText.Text = Localizer.T("DeviceTools.StatusRunning");
        try
        {
            await action();
        }
        finally
        {
            _busy = false;
            if (_device is not null)
            {
                SetCommandsEnabled(true);
            }
        }
    }

    private void SetCommandsEnabled(bool enabled)
    {
        DiagnosticsButton.IsEnabled = enabled;
        AvTestButton.IsEnabled = enabled;
        RebootButton.IsEnabled = enabled;
        FirmwareButton.IsEnabled = enabled;
        RefreshButton.IsEnabled = enabled;
        ImagingReadButton.IsEnabled = enabled;
        ImagingApplyButton.IsEnabled = enabled;
        ImagingResetButton.IsEnabled = enabled;
        // §50：對照鈕只在真的有兩張快照時才可按（命令執行中也一起停用）。
        ImagingCompareButton.IsEnabled = enabled && _compareBefore is not null && _compareAfter is not null;
    }

    private static string Actor() => SessionContext.CurrentUser?.Username ?? "system";

    /// <summary>操作歷史一列（供清單繫結）。</summary>
    private sealed record HistoryRow(string Time, string Op, string Result, string Detail);
}
