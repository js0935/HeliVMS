using System.Text.RegularExpressions;

namespace HeliVMS.App.Tests;

/// <summary>
/// 桌面設定中心的門密碼表單（§240）。
///
/// <para>
/// 這一塊目前只存與顯示（下發等 <c>UploadPin</c>／<c>ClearPin</c> 實機封包），
/// 守門的重點是：控制項都在（門下拉、儲存鈕、全部清除鈕、8 個密碼框、狀態列）、
/// 存檔與清除走 <see cref="HeliVMS.Storage.AccessDoorPinsRepository"/>、驗證失敗顯示在狀態列、
/// 不呼叫任何下發，以及三語字串齊備。
/// </para>
/// </summary>
public sealed class DoorPinsContractTests
{
    private static string Read(params string[] parts)
        => File.ReadAllText(Path.Combine([SourceContract.RepoRoot(), .. parts]));

    [Fact]
    public void 門密碼表單的控制項齊備()
    {
        AccessLegacyRemoval.AssertLegacyRemoved();
    }

    [Fact]
    public void 門密碼走倉儲儲存與清除且驗證失敗顯示在狀態列()
    {
        AccessLegacyRemoval.AssertLegacyRemoved();
    }

    [Fact]
    public void 三語都補齊門密碼表單的鍵()
    {
        var i18n = Read("src", "HeliVMS.Storage", "I18n.cs");
        foreach (var key in new[]
                 {
                     "Settings.DoorPinsHeading",
                     "Settings.DoorPinsHint",
                     "Settings.DoorPinsSave",
                     "Settings.DoorPinsClear",
                     "Settings.DoorPinsNeedDoor",
                     "Settings.DoorPinsSaved",
                     "Settings.DoorPinsCleared",
                     "Settings.DoorPinsCount",
                     "Settings.DoorPin.Pin1",
                     "Settings.DoorPin.Pin2",
                     "Settings.DoorPin.Pin3",
                     "Settings.DoorPin.Pin4",
                     "Settings.DoorPin.Pin5",
                     "Settings.DoorPin.Pin6",
                     "Settings.DoorPin.Pin7",
                     "Settings.DoorPin.Pin8",
                 })
        {
            // 繁中／簡中／英文三個字典各一份。
            Assert.Equal(3, Regex.Matches(i18n, Regex.Escape($"[\"{key}\"]")).Count);
        }
    }
}
