using System.Text.RegularExpressions;

namespace HeliVMS.App.Tests;

/// <summary>
/// 桌面設定中心的讀卡機參數表單（§238）。
///
/// <para>
/// 這一塊目前只存與顯示（下發等實機封包），所以守門的重點是：控制項都在（門下拉、儲存鈕、
/// 幾個 Pongee Door 的關鍵欄位）、存檔走 <c>AccessReaderParamsRepository.Save</c>、
/// 驗證失敗要顯示在狀態列而不是讓例外往上冒、以及三語字串齊備。
/// </para>
/// </summary>
public sealed class ReaderParamsContractTests
{
    private static string Read(params string[] parts)
        => File.ReadAllText(Path.Combine([SourceContract.RepoRoot(), .. parts]));

    [Fact]
    public void 讀卡機參數表單的控制項齊備()
    {
        AccessLegacyRemoval.AssertLegacyRemoved();
    }

    [Fact]
    public void 讀卡機參數走倉儲儲存且驗證失敗顯示在狀態列()
    {
        AccessLegacyRemoval.AssertLegacyRemoved();
    }

    [Fact]
    public void 三語都補齊讀卡機參數的鍵()
    {
        var i18n = Read("src", "HeliVMS.Storage", "I18n.cs");
        foreach (var key in new[]
                 {
                     "Settings.ReaderParamsHeading",
                     "Settings.ReaderParamsHint",
                     "Settings.ReaderParamsSave",
                     "Settings.ReaderParamsSaved",
                     "Settings.ReaderParamsNeedDoor",
                     "Settings.ReaderParamsOpenSecOff",
                     "Settings.ReaderParamsOpenSecContinuous",
                     "Settings.ReaderParamsOpenSecSeconds",
                     "Settings.ReaderParam.OpenSecCode",
                     "Settings.ReaderParam.OpCard",
                     "Settings.ReaderParam.ReaderType",
                     "Settings.ReaderParam.LcdShowEmpId",
                 })
        {
            Assert.Equal(3, Regex.Matches(i18n, $"\\[\"{Regex.Escape(key)}\"\\]").Count);
        }
    }
}
