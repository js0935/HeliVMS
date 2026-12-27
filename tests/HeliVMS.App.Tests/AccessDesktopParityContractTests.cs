using HeliVMS.Storage;

namespace HeliVMS.App.Tests;

/// <summary>
/// 桌面門禁頁對稱補齊（§189）：把 §174（一進一出／重複讀卡）、§178（互鎖狀態與作用中緊急全開）、
/// §181（開門原因）補進設定中心「門禁」頁；三語字串齊備。
/// </summary>
public sealed class AccessDesktopParityContractTests
{
    private const string Xaml = "src/HeliVMS.App/SettingsWindow.xaml";
    private const string Code = "src/HeliVMS.App/SettingsWindow.xaml.cs";

    private static readonly string[] Keys =
    [
        "Settings.AccessColInterlockState",
        "Settings.AccessRefresh",
        "Settings.AccessInterlockActive",
        "Settings.AccessEmergencyStatus",
        "Settings.AccessDoorAntiPassbackLabel",
        "Settings.AccessDoorAntiPassbackOff",
        "Settings.AccessDoorAntiPassbackSingle",
        "Settings.AccessDoorAntiPassbackMulti",
        "Settings.AccessDoorRepeatCardLabel",
        "Settings.AccessTestReasonLabel",
    ];

    [Fact]
    public void 門設定頁可設一進一出模式與重複讀卡間隔()
    {
        var xaml = SourceContract.Read(Xaml);
        Assert.Contains("x:Name=\"AccessDoorAntiPassbackLabel\"", xaml);
        Assert.Contains("x:Name=\"AccessDoorAntiPassbackCombo\"", xaml);
        Assert.Contains("x:Name=\"AccessDoorRepeatCardLabel\"", xaml);
        Assert.Contains("x:Name=\"AccessDoorRepeatCardBox\"", xaml);

        var code = SourceContract.Read(Code);
        var selection = SourceContract.BodyOf(code, "OnAccessDoorSelectionChanged");
        Assert.Contains("AccessDoorAntiPassbackCombo.SelectedIndex = door.AntiPassbackMode switch", selection);
        Assert.Contains("\"single\" => 1,", selection);
        Assert.Contains("\"multi\" => 2,", selection);
        Assert.Contains("AccessDoorRepeatCardBox.Text = door.RepeatCardSeconds.ToString", selection);

        var apply = SourceContract.BodyOf(code, "OnAccessApplyDoorSettingsClicked");
        Assert.Contains("AccessDoorRepeatCardBox.Text.Trim()", apply);
        Assert.Contains("repeatCardSeconds > 600", apply);
        Assert.Contains("AccessDoorAntiPassbackCombo.SelectedIndex switch", apply);
        Assert.Contains("_accessDoors.SetAntiPassback(door.Id, antiPassbackMode, repeatCardSeconds)", apply);
        Assert.Contains("ap={antiPassbackMode} repeat={repeatCardSeconds}", apply);

        // 下拉選項的文字在三語對照裡（不是寫死在 XAML）。
        var localize = SourceContract.BodyOf(code, "ApplyI18n");
        Assert.Contains("Settings.AccessDoorAntiPassbackOff", localize);
        Assert.Contains("Settings.AccessDoorAntiPassbackSingle", localize);
        Assert.Contains("Settings.AccessDoorAntiPassbackMulti", localize);
    }

    [Fact]
    public void 測試開門可填原因並寫進稽核明細()
    {
        var xaml = SourceContract.Read(Xaml);
        Assert.Contains("x:Name=\"AccessTestReasonLabel\"", xaml);
        Assert.Contains("x:Name=\"AccessTestReasonBox\"", xaml);

        var code = SourceContract.Read(Code);
        var open = SourceContract.BodyOf(code, "OnAccessTestOpenClicked");
        Assert.Contains("AccessTestReasonBox.Text.Trim()", open);
        Assert.Contains("reason.Length > 200", open);
        Assert.Contains("；原因：{reason}", open);
        Assert.Contains("\"access.door.open\"", open);
        Assert.Contains("AuditCategories.Access", open);
    }

    [Fact]
    public void 互鎖頁顯示開啟中狀態與作用中緊急全開數()
    {
        var xaml = SourceContract.Read(Xaml);
        Assert.Contains("x:Name=\"AccessColInterlockState\"", xaml);
        Assert.Contains("x:Name=\"AccessRefreshInterlockButton\"", xaml);
        Assert.Contains("Click=\"OnAccessRefreshInterlockClicked\"", xaml);
        Assert.Contains("x:Name=\"AccessEmergencyStatusText\"", xaml);

        var code = SourceContract.Read(Code);
        var reload = SourceContract.BodyOf(code, "ReloadAccessInterlockPage");
        Assert.Contains("BuildAccessInterlockRows()", reload);
        Assert.Contains("_accessEmergency.ListActive().Count", reload);
        Assert.Contains("Settings.AccessEmergencyStatus", reload);

        var rows = SourceContract.BodyOf(code, "BuildAccessInterlockRows");
        Assert.Contains("InterlockStateText(members, now)", rows);

        var state = SourceContract.BodyOf(code, "InterlockStateText");
        Assert.Contains("_accessInterlock.GetOpening(doorId)", state);
        Assert.Contains("opening.IsOpenAt(utcNow)", state);
        Assert.Contains("Settings.AccessInterlockActive", state);

        var refresh = SourceContract.BodyOf(code, "OnAccessRefreshInterlockClicked");
        Assert.Contains("ReloadAccessInterlockPage()", refresh);
    }

    [Fact]
    public void 補齊的門禁字串三語齊備()
    {
        foreach (var lang in I18n.Languages)
        {
            foreach (var key in Keys)
            {
                Assert.NotEqual(key, I18n.Get(lang, key));
            }
        }
    }
}
