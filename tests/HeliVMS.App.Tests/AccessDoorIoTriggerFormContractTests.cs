namespace HeliVMS.App.Tests;

/// <summary>
/// §450 門禁 IO 對應與觸發器表單：卡機抽屜可設五種 IO 角色（通道／active_low／pulse_seconds，寫入
/// access_door_io_links）與門的刷卡觸發器清單（新增／編輯／刪除，寫入 access_io_triggers）。
/// </summary>
public sealed class AccessDoorIoTriggerFormContractTests
{
    [Fact]
    public void 門禁抽屜可設IO角色與刷卡觸發器()
    {
        var xaml = SourceContract.Read("src/HeliVMS.App/AccessWindow.xaml");
        foreach (var needle in new[]
                 {
                     "x:Name=\"DoorIoSensorBox\"",
                     "x:Name=\"DoorIoExitBox\"",
                     "x:Name=\"DoorIoLockBox\"",
                     "x:Name=\"DoorIoAlarmBox\"",
                     "x:Name=\"DoorIoBeepBox\"",
                     "x:Name=\"DoorIoActiveLowCheck\"",
                     "x:Name=\"DoorIoPulseBox\"",
                     "x:Name=\"DoorIoApplyButton\" AutomationProperties.AutomationId=\"DoorIoApplyButton\" Click=\"OnDoorIoApplyClicked\"",
                     "x:Name=\"DoorIoClearButton\" AutomationProperties.AutomationId=\"DoorIoClearButton\" Click=\"OnDoorIoClearClicked\"",
                     "x:Name=\"DoorTriggerNameBox\"",
                     "x:Name=\"DoorTriggerEventBox\"",
                     "x:Name=\"DoorTriggerActionBox\"",
                     "x:Name=\"DoorTriggerChannelBox\"",
                     "x:Name=\"DoorTriggerPulseBox\"",
                     "x:Name=\"DoorTriggerDelayBox\"",
                     "x:Name=\"DoorTriggerCooldownBox\"",
                     "x:Name=\"DoorTriggerEnabledCheck\"",
                     "x:Name=\"DoorTriggerAddButton\" AutomationProperties.AutomationId=\"DoorTriggerAddButton\" Click=\"OnDoorTriggerAddClicked\"",
                     "x:Name=\"DoorTriggerUpdateButton\" AutomationProperties.AutomationId=\"DoorTriggerUpdateButton\" Click=\"OnDoorTriggerUpdateClicked\"",
                     "x:Name=\"DoorTriggerDeleteButton\" AutomationProperties.AutomationId=\"DoorTriggerDeleteButton\" Click=\"OnDoorTriggerDeleteClicked\"",
                     "x:Name=\"DoorTriggerList\" AutomationProperties.AutomationId=\"DoorTriggerList\" SelectionChanged=\"OnDoorTriggerSelectionChanged\"",
                 })
        {
            Assert.Contains(needle, xaml);
        }

        var code = SourceContract.Read("src/HeliVMS.App/AccessWindow.xaml.cs");
        foreach (var needle in new[]
                 {
                     "private readonly List<AccessIoTrigger> _doorTriggers = new();",
                     "private void ReloadDoorIoExtras()",
                     "private void LoadDoorIoSelection(int doorId)",
                     "private static void SelectIoChannel(ComboBox box, int? channelId)",
                     "private static int? SelectedIoChannel(ComboBox box)",
                     "private void OnDoorIoApplyClicked(object sender, RoutedEventArgs e)",
                     "private void OnDoorIoClearClicked(object sender, RoutedEventArgs e)",
                     "private void ReloadDoorTriggerList(int? doorId)",
                     "private void OnDoorTriggerAddClicked(object sender, RoutedEventArgs e)",
                     "private void OnDoorTriggerUpdateClicked(object sender, RoutedEventArgs e)",
                     "private void OnDoorTriggerDeleteClicked(object sender, RoutedEventArgs e)",
                     "private void OnDoorTriggerSelectionChanged(object sender, SelectionChangedEventArgs e)",
                     "LoadDoorIoSelection((int)doorId);",
                 })
        {
            Assert.Contains(needle, code);
        }

        var reload = SourceContract.BodyOf(code, "ReloadDoorIoExtras");
        Assert.False(string.IsNullOrWhiteSpace(reload), "找不到 ReloadDoorIoExtras");
        Assert.Contains("var channels = new IoRepository(_store).ListChannels();", reload);
        Assert.Contains("box.Items.Add(new ComboBoxItem { Content = Localizer.T(\"Access.IoNone\"), Tag = 0 });", reload);
        Assert.Contains("DoorTriggerEventBox.ItemsSource = AccessIoTriggerRepository.EventTypes;", reload);
        Assert.Contains("DoorTriggerActionBox.ItemsSource = AccessIoTriggerRepository.Actions;", reload);

        var load = SourceContract.BodyOf(code, "LoadDoorIoSelection");
        Assert.False(string.IsNullOrWhiteSpace(load), "找不到 LoadDoorIoSelection");
        foreach (var needle in new[]
                 {
                     "new AccessDoorIoRepository(_store).ListByDoor(doorId)",
                     "SelectIoChannel(DoorIoSensorBox, links.GetValueOrDefault(\"door_sensor\")?.IoChannelId);",
                     "SelectIoChannel(DoorIoExitBox, links.GetValueOrDefault(\"exit_button\")?.IoChannelId);",
                     "SelectIoChannel(DoorIoLockBox, links.GetValueOrDefault(\"lock_relay\")?.IoChannelId);",
                     "SelectIoChannel(DoorIoAlarmBox, links.GetValueOrDefault(\"alarm_relay\")?.IoChannelId);",
                     "SelectIoChannel(DoorIoBeepBox, links.GetValueOrDefault(\"reader_beep\")?.IoChannelId);",
                     "DoorIoActiveLowCheck.IsChecked =",
                     "DoorIoPulseBox.Text =",
                     "ReloadDoorTriggerList(doorId);",
                 })
        {
            Assert.Contains(needle, load);
        }

        var apply = SourceContract.BodyOf(code, "OnDoorIoApplyClicked");
        Assert.False(string.IsNullOrWhiteSpace(apply), "找不到 OnDoorIoApplyClicked");
        Assert.Contains("repo.Set((int)doorId, role, ioPortId: null, ioChannelId: channelId, activeLow: activeLow, pulseSeconds: pulse);", apply);
        Assert.Contains("repo.Delete((int)doorId, role);", apply);
        Assert.Contains("(\"door_sensor\", DoorIoSensorBox),", apply);
        Assert.Contains("(\"reader_beep\", DoorIoBeepBox),", apply);

        var clear = SourceContract.BodyOf(code, "OnDoorIoClearClicked");
        Assert.False(string.IsNullOrWhiteSpace(clear), "找不到 OnDoorIoClearClicked");
        Assert.Contains("foreach (var role in AccessDoorIoRepository.Roles)", clear);
        Assert.Contains("repo.Delete((int)doorId, role);", clear);

        var add = SourceContract.BodyOf(code, "OnDoorTriggerAddClicked");
        Assert.False(string.IsNullOrWhiteSpace(add), "找不到 OnDoorTriggerAddClicked");
        foreach (var needle in new[]
                 {
                     "new AccessIoTriggerRepository(_store).Add(",
                     "DoorTriggerEventBox.SelectedItem as string ?? AccessIoTriggerRepository.EventTypes[0]",
                     "DoorTriggerActionBox.SelectedItem as string ?? AccessIoTriggerRepository.Actions[0]",
                     "ioPortId: null,",
                     "ioChannelId: channelId,",
                     "pulseSeconds: ParseInt(DoorTriggerPulseBox.Text, 0),",
                     "delayMs: ParseInt(DoorTriggerDelayBox.Text, 0),",
                     "cooldownSec: ParseInt(DoorTriggerCooldownBox.Text, 0),",
                     "enabled: DoorTriggerEnabledCheck.IsChecked == true);",
                     "ReloadDoorTriggerList((int)doorId);",
                 })
        {
            Assert.Contains(needle, add);
        }

        var update = SourceContract.BodyOf(code, "OnDoorTriggerUpdateClicked");
        Assert.False(string.IsNullOrWhiteSpace(update), "找不到 OnDoorTriggerUpdateClicked");
        Assert.Contains("new AccessIoTriggerRepository(_store).Update(", update);
        Assert.Contains("trigger.Id,", update);

        var delete = SourceContract.BodyOf(code, "OnDoorTriggerDeleteClicked");
        Assert.False(string.IsNullOrWhiteSpace(delete), "找不到 OnDoorTriggerDeleteClicked");
        Assert.Contains("new AccessIoTriggerRepository(_store).Delete(trigger.Id);", delete);

        var i18n = SourceContract.Read("src/HeliVMS.Storage/I18n.cs");
        foreach (var key in new[]
                 {
                     "Access.IoRoleSensor", "Access.IoRoleExit", "Access.IoRoleLock", "Access.IoRoleAlarm",
                     "Access.IoRoleBeep", "Access.IoRoleApply", "Access.IoRoleClear", "Access.IoRoleSaved",
                     "Access.IoNone", "Access.TriggerName", "Access.TriggerEvent", "Access.TriggerAction",
                     "Access.TriggerChannel", "Access.TriggerAdd", "Access.TriggerUpdate", "Access.TriggerDelete",
                     "Access.TriggerNeedChannel", "Access.TriggerSaved",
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
            Assert.Contains("7,903", doc);
            Assert.Contains("App 1,423", doc);
            Assert.Contains("§450", doc);
        }
        Assert.Contains("### 12.51 門禁 IO 對應與觸發器表單（§450）", redesign);
        Assert.Contains("| 測試 | .NET **7,911**（App 1,423）＋ vitest **114 檔 779** | §451 |", redesign);
        Assert.Contains("§450 門禁 IO 對應與觸發器表單", architecture);
        Assert.Contains("## 450. 門禁 IO 對應與觸發器表單（schema 維持 v94，2027-01-02）", qcv);
        Assert.Contains("門禁 IO 對應與觸發器表單（§450）", readme);
        Assert.Contains("門禁 IO 對應與觸發器表單（§450）", changelog);
        Assert.Contains("門禁 IO 對應與觸發器表單（§450）", remaining);
    }
}
