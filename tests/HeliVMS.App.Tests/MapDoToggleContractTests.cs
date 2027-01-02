namespace HeliVMS.App.Tests;

/// <summary>
/// §432 地圖 DO 圖釘左鍵切換 ON／OFF：點 DO 圖釘不再開即時畫面，而是走 IoMonitorHost 寫出 Modbus 線圈，
/// 狀態列回報結果，圖釘外框以綠色表示 ON；主視窗開地圖時把 _ioHost 傳進去。
/// </summary>
public sealed class MapDoToggleContractTests
{
    [Fact]
    public void 地圖DO圖釘點擊可切換ON與OFF()
    {
        var map = SourceContract.Read("src/HeliVMS.App/MapWindow.xaml.cs");
        foreach (var needle in new[]
                 {
                     "IoMonitorHost? ioHost = null)",
                     "_ioHost = ioHost;",
                     "root.MouseLeftButtonUp += ioKind == \"do\" ? OnDoPinClick : OnPinLiveClick;",
                     "root.ToolTip = root.ToolTip + \"\\n\" + Localizer.T(\"Map.DoTip\");",
                     "private async void OnDoPinClick(object sender, MouseButtonEventArgs e)",
                     "private bool CurrentDoState(int channelId)",
                     "private static bool TryDoChannelId(FrameworkElement root, out int channelId)",
                 })
        {
            Assert.Contains(needle, map);
        }

        var handler = SourceContract.BodyOf(map, "OnDoPinClick");
        Assert.False(string.IsNullOrWhiteSpace(handler), "找不到 OnDoPinClick");
        foreach (var needle in new[]
                 {
                     "!TryDoChannelId(fe, out var channelId)",
                     "Localizer.T(\"Map.DoNoHost\")",
                     "var next = !(_doOn.TryGetValue(channelId, out var cached) ? cached : CurrentDoState(channelId));",
                     "var ok = await _ioHost.WriteOutputByIoChannelAsync(channelId, next);",
                     "Localizer.T(\"Map.DoFailed\")",
                     "_doOn[channelId] = next;",
                     "pin.Shape.Stroke = new SolidColorBrush(next ? ColorGreen : Colors.White);",
                     "Localizer.T(\"Map.DoToggled\")",
                 })
        {
            Assert.Contains(needle, handler);
        }

        var state = SourceContract.BodyOf(map, "CurrentDoState");
        Assert.False(string.IsNullOrWhiteSpace(state), "找不到 CurrentDoState");
        Assert.Contains("_io.GetChannel(channelId)", state);
        Assert.Contains("_ioHost.States(channel.DeviceId)", state);

        var refresh = SourceContract.BodyOf(map, "RefreshEventColors");
        Assert.Contains("TryDoChannelId(pin.Root, out var doChannelId)", refresh);
        Assert.Contains("pin.Shape.Stroke = new SolidColorBrush(doOn ? ColorGreen : Colors.White);", refresh);

        var main = SourceContract.Read("src/HeliVMS.App/MainWindow.xaml.cs");
        Assert.Contains(
            "new MapWindow(_store!, locateChannelId, \"camera\", manager: _manager, playbackFinalizer: _playbackFinalizer, ioHost: _ioHost);",
            main);

        var i18n = SourceContract.Read("src/HeliVMS.Storage/I18n.cs");
        foreach (var key in new[]
                 {
                     "Map.DoTip",
                     "Map.DoToggled",
                     "Map.DoFailed",
                     "Map.DoNoHost",
                     "Map.DoWriteFailed",
                 })
        {
            var literal = i18n.Split($"\"{key}\"").Length - 1;
            Assert.True(literal == 3, $"{key} 應有 zh-TW／zh-CN／en 三語，實際 {literal}");
        }

        var redesign = SourceContract.Read("docs/ACCESS-REDESIGN.md");
        var architecture = SourceContract.Read("docs/ARCHITECTURE.md");
        var readme = SourceContract.Read("README.md");
        var changelog = SourceContract.Read("CHANGELOG.md");
        var qcv = SourceContract.Read("docs/QCV8001-BEHAVIOUR-SPEC.md");
        var remaining = SourceContract.Read("docs/REMAINING-WORK.md");
        foreach (var doc in new[] { redesign, architecture, readme, changelog, qcv, remaining })
        {
            Assert.Contains("7,821", doc);
            Assert.Contains("App 1,412", doc);
            Assert.Contains("§432", doc);
        }
        Assert.Contains("### 12.33 地圖 DO 圖釘點擊切換 ON／OFF（§432）", redesign);
        Assert.Contains("| 測試 | .NET **7,941**（App 1,427）＋ vitest **116 檔 786** | §470 |", redesign);
        Assert.Contains("§432 地圖 DO 圖釘點擊切換 ON／OFF", architecture);
        Assert.Contains("## 432. 地圖 DO 圖釘點擊切換 ON／OFF（schema 維持 v92，2027-01-02）", qcv);
        Assert.Contains("地圖 DO 圖釘點擊切換 ON／OFF（§432）", readme);
        Assert.Contains("地圖 DO 圖釘點擊切換 ON／OFF（§432）", changelog);
        Assert.Contains("地圖 DO 圖釘點擊切換 ON／OFF（§432）", remaining);
    }
}
