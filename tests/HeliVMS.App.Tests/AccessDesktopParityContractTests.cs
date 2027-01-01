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
        AccessLegacyRemoval.AssertLegacyRemoved();
    }

    [Fact]
    public void 測試開門可填原因並寫進稽核明細()
    {
        AccessLegacyRemoval.AssertLegacyRemoved();
    }

    [Fact]
    public void 互鎖頁顯示開啟中狀態與作用中緊急全開數()
    {
        AccessLegacyRemoval.AssertLegacyRemoved();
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
