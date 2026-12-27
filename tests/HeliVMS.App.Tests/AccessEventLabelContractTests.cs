using HeliVMS.Storage;

namespace HeliVMS.App.Tests;

/// <summary>
/// 門禁事件在事件中心的分類標籤（§173）：EventTypeText 認得全部 access_* 事件類型、規則編輯器的
/// KnownTypes 也列出來，且三語譯文齊備（類型標籤與詳情格式）。
/// </summary>
public sealed class AccessEventLabelContractTests
{
    private static readonly (string Code, string Key)[] Types =
    [
        ("access_denied", "EventCenter.TypeAccessDenied"),
        ("access_device_offline", "EventCenter.TypeAccessDeviceOffline"),
        ("access_device_online", "EventCenter.TypeAccessDeviceOnline"),
        ("access_door_offline", "EventCenter.TypeAccessDoorOffline"),
        ("access_door_online", "EventCenter.TypeAccessDoorOnline"),
        ("access_emergency_release", "EventCenter.TypeAccessEmergencyRelease"),
        ("access_emergency_clear", "EventCenter.TypeAccessEmergencyClear"),
        ("access_card_expiring", "EventCenter.TypeAccessCardExpiring"),
        ("access_card_expired", "EventCenter.TypeAccessCardExpired"),
        ("access_clock_drift", "EventCenter.TypeAccessClockDrift"),
    ];

    private static readonly string[] DetailKeys =
    [
        "EventCenter.AccessKindDevice",
        "EventCenter.AccessKindDoor",
        "EventCenter.AccessStateOffline",
        "EventCenter.AccessStateOnline",
        "EventCenter.AccessScopeAll",
        "EventCenter.AccessScopeGroup",
        "EventCenter.DetailAccessHeartbeat",
        "EventCenter.DetailAccessDenied",
        "EventCenter.DetailEmergencyRelease",
        "EventCenter.DetailEmergencyClear",
        "EventCenter.DetailCardExpiring",
        "EventCenter.DetailCardExpired",
        "EventCenter.DetailClockDrift",
    ];

    [Fact]
    public void 事件類型顯示名認得全部門禁事件且規則下拉列得出來()
    {
        var source = SourceContract.Read("src/HeliVMS.App/Services/AlertText.cs");

        foreach (var (code, key) in Types)
        {
            // KnownTypes 是屬性初始設定式（不是方法），直接對整份原始碼斷言。
            Assert.Contains($"\"{code}\"", source);
            Assert.Contains($"\"{code}\" => Localizer.T(\"{key}\")", source);
        }
    }

    [Fact]
    public void 門禁事件類型與詳情譯文三語齊備()
    {
        foreach (var lang in I18n.Languages)
        {
            foreach (var (_, key) in Types)
            {
                Assert.NotEqual(key, I18n.Get(lang, key));
            }

            foreach (var key in DetailKeys)
            {
                Assert.NotEqual(key, I18n.Get(lang, key));
            }
        }
    }
}
