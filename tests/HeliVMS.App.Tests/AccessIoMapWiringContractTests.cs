namespace HeliVMS.App.Tests;

/// <summary>
/// §443 門禁×IO×地圖 App 接線：MainWindow 共用 DoorEventBus、建立 AccessIoTriggerEngine／
/// AccessDoorIoMonitor、以計時器輪詢 IoMonitorHost.States 餵 DI 再 DrainDueAsync 收尾，
/// 並有 access.io_map.enabled 開關與無硬體／無資料時的安全降級。
/// </summary>
public sealed class AccessIoMapWiringContractTests
{
    [Fact]
    public void 主視窗接上門禁IO地圖匯流排與觸發引擎且可用開關停用()
    {
        var main = SourceContract.Read("src/HeliVMS.App/MainWindow.xaml.cs");
        foreach (var needle in new[]
                 {
                     "public const string AccessIoMapSettingKey = \"access.io_map.enabled\";",
                     "public const int AccessIoMapIntervalMs = 500;",
                     "private DoorEventBus? _doorEventBus;",
                     "private AccessIoTriggerEngine? _accessIoTriggerEngine;",
                     "private AccessDoorIoMonitor? _accessDoorIoMonitor;",
                     "private DispatcherTimer? _accessIoMapTimer;",
                     "_doorEventBus = new DoorEventBus();",
                     "notifications: _notify, bus: _doorEventBus)",
                     "_accessIoTriggerEngine = new AccessIoTriggerEngine(",
                     "(channelId, on) => _ioHost?.WriteOutputByIoChannelAsync(channelId, on) ?? Task.FromResult(false),",
                     "_accessDoorIoMonitor = new AccessDoorIoMonitor(",
                     "async (doorId, ct) => (await accessHostForAutoOpen.OpenDoorAsync(doorId, ct)).Opened,",
                     "_accessIoTriggerEngine,\n            _accessEmergency,",
                     "StartAccessIoMapTimer();",
                 })
        {
            Assert.Contains(needle, main);
        }

        var timer = SourceContract.BodyOf(main, "StartAccessIoMapTimer");
        Assert.False(string.IsNullOrWhiteSpace(timer), "找不到 StartAccessIoMapTimer");
        Assert.Contains("_accessIoMapTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(AccessIoMapIntervalMs) };", timer);
        Assert.Contains("_accessIoMapTimer.Tick += async (_, _) => await TickAccessIoMapAsync();", timer);
        Assert.Contains("_accessIoMapTimer.Start();", timer);

        var enabled = SourceContract.BodyOf(main, "IsAccessIoMapEnabled");
        Assert.False(string.IsNullOrWhiteSpace(enabled), "找不到 IsAccessIoMapEnabled");
        Assert.Contains("if (_store is null)", enabled);
        Assert.Contains("return new SettingsRepository(_store).Get(AccessIoMapSettingKey) is not \"0\";", enabled);
        Assert.Contains("catch (Exception)", enabled);
        Assert.Contains("return false;", enabled);

        var tick = SourceContract.BodyOf(main, "TickAccessIoMapAsync");
        Assert.False(string.IsNullOrWhiteSpace(tick), "找不到 TickAccessIoMapAsync");
        foreach (var needle in new[]
                 {
                     "if (_store is null || _accessDoorIoMonitor is null || _accessIoTriggerEngine is null)",
                     "_accessIoMapStatus = \"off\";",
                     "if (!IsAccessIoMapEnabled())",
                     "_accessIoMapStatus = \"disabled\";",
                     "if (_ioHost is { } ioHost)",
                     "foreach (var device in new IoRepository(_store).ListDevices())",
                     "foreach (var state in ioHost.States((int)device.Id))",
                     "ports.FindByIoChannel((int)state.ChannelId) is { Kind: IoPortKind.Di } port",
                     "diStates[(int)port.Id] = state.Active;",
                     "await _accessDoorIoMonitor.PollAsync(diStates, now);",
                     "await _accessIoTriggerEngine.DrainDueAsync(now);",
                     "_accessIoMapStatus = $\"ok:{diStates.Count}\";",
                     "catch (Exception ex)",
                     "OnIoRuleActionLog($\"門禁×IO×地圖輪詢失敗：{ex.Message}\");",
                 })
        {
            Assert.Contains(needle, tick);
        }

        foreach (var needle in new[]
                 {
                     "var accessIoMapTimer = _accessIoMapTimer;",
                     "var accessDoorIoMonitor = _accessDoorIoMonitor;",
                     "var accessIoTriggerEngine = _accessIoTriggerEngine;",
                     "var doorEventBus = _doorEventBus;",
                     "accessIoMapTimer?.Stop();",
                     "RunShutdownStep(\"關閉門禁IO地圖監看\"",
                     "RunShutdownStep(\"關閉門禁觸發引擎\"",
                     "doorEventBus?.Clear();",
                 })
        {
            Assert.Contains(needle, main);
        }

        var redesign = SourceContract.Read("docs/ACCESS-REDESIGN.md");
        var architecture = SourceContract.Read("docs/ARCHITECTURE.md");
        var readme = SourceContract.Read("README.md");
        var changelog = SourceContract.Read("CHANGELOG.md");
        var qcv = SourceContract.Read("docs/QCV8001-BEHAVIOUR-SPEC.md");
        var remaining = SourceContract.Read("docs/REMAINING-WORK.md");
        foreach (var doc in new[] { redesign, architecture, readme, changelog, qcv, remaining })
        {
            Assert.Contains("7,878", doc);
            Assert.Contains("App 1,416", doc);
            Assert.Contains("§443", doc);
        }
        Assert.Contains("### 12.44 門禁×IO×地圖 App 接線（§443）", redesign);
        Assert.Contains("| 測試 | .NET **7,902**（App 1,422）＋ vitest **114 檔 779** | §449 |", redesign);
        Assert.Contains("§443 門禁×IO×地圖 App 接線", architecture);
        Assert.Contains("## 443. 門禁×IO×地圖 App 接線（schema 維持 v94，2027-01-02）", qcv);
        Assert.Contains("門禁×IO×地圖 App 接線（§443）", readme);
        Assert.Contains("門禁×IO×地圖 App 接線（§443）", changelog);
        Assert.Contains("門禁×IO×地圖 App 接線（§443）", remaining);
    }
}
