namespace HeliVMS.App.Tests;

/// <summary>
/// §446 地圖選取資訊卡與統一狀態徽章：點圖釘／分區更新資訊卡（標題、狀態、操作鈕、最近 5 筆事件），
/// DI／DO 圖釘有徽章（OFF 灰／ON 綠／觸發橘、脈衝剩餘秒）。
/// </summary>
public sealed class MapInfoCardContractTests
{
    [Fact]
    public void 地圖選取資訊卡與IO徽章顯示狀態與操作()
    {
        var xaml = SourceContract.Read("src/HeliVMS.App/MapWindow.xaml");
        foreach (var needle in new[]
                 {
                     "x:Name=\"MapInfoCard\"",
                     "x:Name=\"MapInfoTitle\"",
                     "x:Name=\"MapInfoStatus\"",
                     "x:Name=\"MapInfoActions\"",
                     "x:Name=\"MapInfoEvents\"",
                     "Grid.Row=\"2\"",
                     "x:Name=\"MapHintText\" Grid.Row=\"4\"",
                 })
        {
            Assert.Contains(needle, xaml);
        }

        var map = SourceContract.Read("src/HeliVMS.App/MapWindow.xaml.cs");
        foreach (var needle in new[]
                 {
                     "private void RefreshIoBadges()",
                     "private readonly Dictionary<int, DateTime> _doPulseUntil = new();",
                     "Tag = $\"io-badge:{d.ChannelId}\"",
                     "Badge: badge, BadgeText: badgeText, IoKind: ioKind",
                     "private int? DoPulseRemainingSeconds(int channelId, DateTime nowUtc)",
                     "private bool CurrentDiState(int channelId)",
                     "private void ShowInfoCard(PinView? pin, int? zoneId)",
                     "private Button AddInfoAction(string label, Action onClick)",
                     "private void ShowDoorInfo(int doorId)",
                     "private void ShowCameraInfo(int channelId)",
                     "private void ShowIoInfo(PinView pin)",
                     "private void ShowZoneInfo(int zoneId)",
                     "private async Task WriteDoAsync(int channelId, bool on, int pulseSeconds = 0)",
                 })
        {
            Assert.Contains(needle, map);
        }

        Assert.Equal(3, map.Split("ShowInfoCard(_pins.FirstOrDefault(p => ReferenceEquals(p.Root, fe)), zoneId: null);").Length - 1);
        Assert.Contains("ShowInfoCard(pin: null, zoneId);", map);

        var refreshDoorPins = SourceContract.BodyOf(map, "RefreshDoorPins");
        Assert.False(string.IsNullOrWhiteSpace(refreshDoorPins), "找不到 RefreshDoorPins");
        Assert.Contains("RefreshIoBadges();", refreshDoorPins);

        var badges = SourceContract.BodyOf(map, "RefreshIoBadges");
        Assert.False(string.IsNullOrWhiteSpace(badges), "找不到 RefreshIoBadges");
        foreach (var needle in new[]
                 {
                     "string.Equals(pin.IoKind, \"do\", StringComparison.OrdinalIgnoreCase)",
                     "DoPulseRemainingSeconds(channelId, now)",
                     "Localizer.T(\"Map.BadgeDoRemaining\")",
                     "Localizer.T(\"Map.BadgeDoOn\")",
                     "Localizer.T(\"Map.BadgeDoOff\")",
                     "new SolidColorBrush(on ? ColorGreen : ColorGray)",
                     "CurrentDiState(channelId)",
                     "\"Map.BadgeDiTriggered\"",
                     "\"Map.BadgeDiOff\"",
                     "new SolidColorBrush(active ? ColorOrange : ColorGray)",
                     "pin.Badge.Visibility = Visibility.Visible;",
                 })
        {
            Assert.Contains(needle, badges);
        }

        var show = SourceContract.BodyOf(map, "ShowInfoCard");
        Assert.False(string.IsNullOrWhiteSpace(show), "找不到 ShowInfoCard");
        Assert.Contains("ShowZoneInfo(zid);", show);
        Assert.Contains("ShowDoorInfo(doorId);", show);
        Assert.Contains("ShowCameraInfo(channelId);", show);
        Assert.Contains("ShowIoInfo(pin);", show);

        var doorInfo = SourceContract.BodyOf(map, "ShowDoorInfo");
        Assert.False(string.IsNullOrWhiteSpace(doorInfo), "找不到 ShowDoorInfo");
        foreach (var needle in new[]
                 {
                     "Localizer.T(\"Map.InfoDoorTitle\")",
                     "new DoorEventQuery(DoorId: doorId, Limit: 5)",
                     "Localizer.T(\"Map.InfoDoorStatus\")",
                     "Localizer.T(\"Map.InfoDoorNoEvent\")",
                     "Localizer.T(\"Map.InfoActionOpenDoor\")",
                     "OpenDoorFromMapAsync(doorId)",
                     "Localizer.T(\"Map.InfoActionReplay\")",
                     "ReplayLatestDoorEvent(doorId)",
                     "Localizer.T(\"Map.InfoEventLine\")",
                 })
        {
            Assert.Contains(needle, doorInfo);
        }

        var ioInfo = SourceContract.BodyOf(map, "ShowIoInfo");
        Assert.False(string.IsNullOrWhiteSpace(ioInfo), "找不到 ShowIoInfo");
        foreach (var needle in new[]
                 {
                     "Localizer.T(\"Map.InfoDoStatus\")",
                     "Localizer.T(\"Map.InfoActionDoOn\")",
                     "WriteDoAsync(channelId, true)",
                     "Localizer.T(\"Map.InfoActionDoOff\")",
                     "WriteDoAsync(channelId, false)",
                     "Localizer.T(\"Map.InfoDiStatus\")",
                 })
        {
            Assert.Contains(needle, ioInfo);
        }

        var zoneInfo = SourceContract.BodyOf(map, "ShowZoneInfo");
        Assert.False(string.IsNullOrWhiteSpace(zoneInfo), "找不到 ShowZoneInfo");
        Assert.Contains("Localizer.T(\"Map.InfoZoneTitle\")", zoneInfo);
        Assert.Contains("Localizer.T(\"Map.InfoZoneStatus\")", zoneInfo);
        Assert.Contains("Localizer.T(\"Map.InfoActionZoneOpen\")", zoneInfo);
        Assert.Contains("OpenZoneAllAsync(zoneId)", zoneInfo);

        var writeDo = SourceContract.BodyOf(map, "WriteDoAsync");
        Assert.False(string.IsNullOrWhiteSpace(writeDo), "找不到 WriteDoAsync");
        Assert.Contains("_doOn[channelId] = on;", writeDo);
        Assert.Contains("RefreshIoBadges();", writeDo);

        var i18n = SourceContract.Read("src/HeliVMS.Storage/I18n.cs");
        foreach (var key in new[]
                 {
                     "Map.InfoDoorTitle", "Map.InfoZoneTitle", "Map.InfoZoneStatus",
                     "Map.InfoActionOpenDoor", "Map.InfoActionZoneOpen", "Map.InfoEventLine",
                     "Map.BadgeDiTriggered", "Map.BadgeDoOn", "Map.BadgeDoRemaining",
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
            Assert.Contains("7,899", doc);
            Assert.Contains("App 1,419", doc);
            Assert.Contains("§446", doc);
        }
        Assert.Contains("### 12.47 地圖選取資訊卡與統一狀態徽章（§446）", redesign);
        Assert.Contains("| 測試 | .NET **7,901**（App 1,421）＋ vitest **114 檔 779** | §448 |", redesign);
        Assert.Contains("§446 地圖選取資訊卡與統一狀態徽章", architecture);
        Assert.Contains("## 446. 地圖選取資訊卡與統一狀態徽章（schema 維持 v94，2027-01-02）", qcv);
        Assert.Contains("地圖選取資訊卡與統一狀態徽章（§446）", readme);
        Assert.Contains("地圖選取資訊卡與統一狀態徽章（§446）", changelog);
        Assert.Contains("地圖選取資訊卡與統一狀態徽章（§446）", remaining);
    }
}
