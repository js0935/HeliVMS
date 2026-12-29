namespace HeliVMS.App.Tests;

/// <summary>
/// §334 門禁重設計 P5：桌面門禁視窗「刷卡機設定」右鍵選單與即時進出記錄面板。
///
/// <para>
/// 守門重點：卡機清單右鍵選單（新增／刪除／內容、重置離線、時間設定／查詢、校時、讀取進出記錄、
/// 參數設定／查詢、樓層／人員門禁／群組／假日、三類時間區上傳、遠端開門、清除五項）控制項與 Tag 都在；
/// 選單送出走 <c>AccessDownloadJobRepository</c>（與 §333 端點同一套命令下發引擎，逐筆 pending-hardware），
/// 參數設定同時存 <c>AccessParameterDraftRepository</c> 草稿，並寫 <c>access.device.command</c> 稽核；
/// 即時進出記錄面板讀 <c>ListLoginRecords</c>；三語字串齊備。
/// </para>
/// </summary>
public sealed class AccessDeviceMenuContractTests
{
    private static string Read(params string[] parts)
        => File.ReadAllText(Path.Combine([SourceContract.RepoRoot(), .. parts]));

    [Fact]
    public void 卡機清單右鍵選單的控制項與命令標籤齊備()
    {
        var xaml = Read("src", "HeliVMS.App", "SettingsWindow.xaml");

        Assert.Contains("PreviewMouseRightButtonDown=\"OnAccessDeviceListPreviewMouseRightButtonDown\"", xaml);
        Assert.Contains("x:Name=\"AccessDeviceMenu\"", xaml);

        foreach (var name in new[]
                 {
                     "AccessMenuAddDevice", "AccessMenuDeleteDevice", "AccessMenuDetails",
                     "AccessMenuResetOffline", "AccessMenuSetTime", "AccessMenuQueryTime",
                     "AccessMenuSyncTime", "AccessMenuFetchRecords", "AccessMenuSetParameters",
                     "AccessMenuQueryParameters", "AccessMenuSetFloorParams", "AccessMenuSetPersonAccess",
                     "AccessMenuSetGroupParams", "AccessMenuSetHolidays", "AccessMenuUploadTimezones",
                     "AccessMenuUploadAutoSwitchTimezones", "AccessMenuUploadFreeTimezones",
                     "AccessMenuRemoteOpen", "AccessMenuClear", "AccessMenuClearBufferCount",
                     "AccessMenuClearPersonRecords", "AccessMenuClearTimezones",
                     "AccessMenuClearPermissionGroups", "AccessMenuClearHolidays",
                 })
        {
            Assert.Contains($"x:Name=\"{name}\"", xaml);
        }

        foreach (var tag in new[]
                 {
                     "reset_offline", "set_time", "query_time", "sync_time", "fetch_records",
                     "set_parameters", "query_parameters", "set_floor_params", "set_person_access",
                     "set_group_params", "set_holidays", "upload_timezones",
                     "upload_auto_switch_timezones", "upload_free_timezones", "remote_open",
                     "clear_buffer_count", "clear_person_records", "clear_timezones",
                     "clear_permission_groups", "clear_holidays",
                 })
        {
            Assert.Contains($"Tag=\"{tag}\"", xaml);
        }

        Assert.Contains("Click=\"OnAccessDeviceCommandMenuClicked\"", xaml);
        Assert.Contains("Click=\"OnAccessDeviceMenuDetailsClicked\"", xaml);

        foreach (var name in new[]
                 {
                     "AccessDeviceMenuStatus", "AccessLoginRecordsHeading", "AccessLoginRecordList",
                     "AccessLoginColTime", "AccessLoginColCard", "AccessLoginColDirection",
                     "AccessLoginColDoor", "RefreshAccessLoginRecordsButton", "AccessLoginRecordsStatus",
                 })
        {
            Assert.Contains($"x:Name=\"{name}\"", xaml);
        }

        Assert.Contains("Click=\"OnRefreshAccessLoginRecordsClicked\"", xaml);
    }

    [Fact]
    public void 右鍵選單接上命令下發與參數草稿並寫稽核()
    {
        var code = Read("src", "HeliVMS.App", "SettingsWindow.xaml.cs");

        Assert.Contains("_accessJobs = new AccessDownloadJobRepository(store);", code);
        Assert.Contains("_accessDrafts = new AccessParameterDraftRepository(store);", code);
        Assert.Contains("void OnAccessDeviceListPreviewMouseRightButtonDown(", code);
        Assert.Contains("ContainerFromElement(AccessDeviceList", code);
        Assert.Contains("void OnAccessDeviceMenuDetailsClicked(", code);
        Assert.Contains("void OnAccessDeviceCommandMenuClicked(", code);
        Assert.Contains("AccessCommandTypes.SetParameters", code);
        Assert.Contains("AccessParameterCategories.Device", code);
        Assert.Contains("_accessDrafts.Save(", code);
        Assert.Contains("_accessJobs.CreateJob(", code);
        Assert.Contains("\"access.device.command\"", code);
        Assert.Contains("Settings.AccessDeviceMenuPendingHardware", code);
        Assert.Contains("Settings.AccessDeviceMenuJobResult", code);
        Assert.Contains("Settings.AccessDeviceMenuDetailsFormat", code);
        Assert.Contains("Settings.AccessCommandNeedDevice", code);
        Assert.Contains("void ReloadAccessLoginRecords()", code);
        Assert.Contains("_accessJobs.ListLoginRecords(null, 50)", code);
        Assert.Contains("AccessLoginRecordList.ItemsSource", code);
        Assert.Contains("void OnRefreshAccessLoginRecordsClicked(", code);
        Assert.Contains("ReloadAccessLoginRecords();", code);
        Assert.Contains("AccessLoginRecordRow(", code);
    }

    [Fact]
    public void 三語都補齊卡機右鍵選單與即時記錄的鍵()
    {
        var i18n = Read("src", "HeliVMS.Storage", "I18n.cs");
        foreach (var key in new[]
                 {
                     "Settings.AccessDeviceMenuAdd", "Settings.AccessDeviceMenuDelete",
                     "Settings.AccessDeviceMenuDetails", "Settings.AccessDeviceMenuResetOffline",
                     "Settings.AccessDeviceMenuSetTime", "Settings.AccessDeviceMenuQueryTime",
                     "Settings.AccessDeviceMenuSyncTime", "Settings.AccessDeviceMenuFetchRecords",
                     "Settings.AccessDeviceMenuSetParameters", "Settings.AccessDeviceMenuQueryParameters",
                     "Settings.AccessDeviceMenuSetFloorParams", "Settings.AccessDeviceMenuSetPersonAccess",
                     "Settings.AccessDeviceMenuSetGroupParams", "Settings.AccessDeviceMenuSetHolidays",
                     "Settings.AccessDeviceMenuUploadTimezones", "Settings.AccessDeviceMenuUploadAutoSwitchTimezones",
                     "Settings.AccessDeviceMenuUploadFreeTimezones", "Settings.AccessDeviceMenuRemoteOpen",
                     "Settings.AccessDeviceMenuClear", "Settings.AccessDeviceMenuClearBufferCount",
                     "Settings.AccessDeviceMenuClearPersonRecords", "Settings.AccessDeviceMenuClearTimezones",
                     "Settings.AccessDeviceMenuClearPermissionGroups", "Settings.AccessDeviceMenuClearHolidays",
                     "Settings.AccessDeviceMenuPendingHardware", "Settings.AccessDeviceMenuJobResult",
                     "Settings.AccessDeviceMenuDetailsFormat", "Settings.AccessLoginRecordsHeading",
                     "Settings.AccessLoginColTime", "Settings.AccessLoginColCard",
                     "Settings.AccessLoginColDirection", "Settings.AccessLoginColDoor",
                     "Settings.RefreshAccessLoginRecords", "Settings.AccessLoginRecordsCount",
                     "Settings.AccessLoginRecordsEmpty",
                 })
        {
            Assert.Equal(3, i18n.Split($"\"{key}\"").Length - 1);
        }
    }
}
