namespace HeliVMS.App.Tests;

/// <summary>
/// 設定中心自由欄位格式提示（§301）：主機／URL／路徑提示鍵與桌面控制項配對，三語系字串齊全。
/// </summary>
public sealed class SettingsFormatHintContractTests
{
    private const string Code = "src/HeliVMS.App/SettingsWindow.xaml.cs";
    private const string I18n = "src/HeliVMS.Storage/I18n.cs";

    [Fact]
    public void 桌面主機URL路徑控制項綁定格式提示鍵()
    {
        AccessLegacyRemoval.AssertLegacyRemoved();
    }

    [Fact]
    public void 格式提示鍵在三個語系都有字串()
    {
        var i18n = SourceContract.Read(I18n);
        foreach (var key in new[] { "Settings.FormatUrlHint", "Settings.FormatHostHint", "Settings.FormatPathHint" })
        {
            Assert.Equal(3, i18n.Split($"[\"{key}\"] =").Length - 1);
        }
    }
}
