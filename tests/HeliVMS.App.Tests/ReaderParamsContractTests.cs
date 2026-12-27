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
        var xaml = Read("src", "HeliVMS.App", "SettingsWindow.xaml");

        Assert.Contains("x:Name=\"AccessReaderDoorCombo\"", xaml);
        Assert.Contains("x:Name=\"AccessReaderParamsSaveButton\"", xaml);
        Assert.Contains("x:Name=\"AccessReaderParamsStatus\"", xaml);
        foreach (var name in new[]
                 {
                     "OpenSecCode", "RepeatCardTime", "TrialError", "AntiCollision", "CardDigits", "ReaderType",
                     "OpCard", "Polling", "ConnectMode", "Watch", "Safety", "Support24G", "NoAutoClear8700",
                     "ShowName", "MultiController", "KeypadLock", "LcdShowEmpId",
                 })
        {
            var suffix = name is "ReaderType" or "OpCard" or "Polling" or "ConnectMode" ? "Combo" : "Box";
            if (name is "Watch" or "Safety" or "Support24G" or "NoAutoClear8700" or "ShowName"
                or "MultiController" or "KeypadLock" or "LcdShowEmpId")
            {
                suffix = "Check";
            }

            Assert.Contains($"x:Name=\"AccessReaderParam{name}{suffix}\"", xaml);
        }

        // 開門方式四個選項。
        foreach (var mode in new[] { "card_only", "card_password", "card_or_pin", "pin_only" })
        {
            Assert.Contains($"Tag=\"{mode}\"", xaml);
        }
    }

    [Fact]
    public void 讀卡機參數走倉儲儲存且驗證失敗顯示在狀態列()
    {
        var code = Read("src", "HeliVMS.App", "SettingsWindow.xaml.cs");

        Assert.Contains("new AccessReaderParamsRepository(store)", code);
        Assert.Contains("_accessReaderParams.Save(doorId, next)", code);
        Assert.Contains("void OnAccessReaderParamsSaveClicked(", code);
        Assert.Contains("catch (ArgumentException ex)", code);
        Assert.Contains("AccessReaderParamsStatus.Text = ex.Message;", code);
        Assert.Contains("ReloadAccessReaderParams();", code);
        // 不下發：這一頁不應呼叫任何上傳參數的服務。
        Assert.DoesNotContain("UploadReaderParameter", code);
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
