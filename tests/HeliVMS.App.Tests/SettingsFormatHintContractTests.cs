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
        var code = SourceContract.Read(Code);
        var hints = SourceContract.BodyOf(code, "ApplyFormatHints");
        Assert.False(string.IsNullOrEmpty(hints));

        var pairs = new (string Control, string Key)[]
        {
            ("RemotePlaybackBaseUrlBox", "Settings.FormatUrlHint"),
            ("ShareBaseUrlBox", "Settings.FormatUrlHint"),
            ("NotifyWebhookUrlBox", "Settings.FormatUrlHint"),
            ("NotifyPushEndpointBox", "Settings.FormatUrlHint"),
            ("NotifyTeamPlusApiUrlBox", "Settings.FormatUrlHint"),
            ("NotifySmtpHostBox", "Settings.FormatHostHint"),
            ("NotifyMqttHostBox", "Settings.FormatHostHint"),
            ("NotifySnmpHostBox", "Settings.FormatHostHint"),
            ("AccessDeviceHostBox", "Settings.FormatHostHint"),
            ("NtpServerBox", "Settings.FormatHostHint"),
            ("BackupTargetBox", "Settings.FormatPathHint"),
            ("OffsiteSourceBox", "Settings.FormatPathHint"),
            ("OffsiteDestBox", "Settings.FormatPathHint"),
            ("DbMaintLegacyPathBox", "Settings.FormatPathHint"),
            ("WallWallpaperBox", "Settings.FormatPathHint"),
            ("IoRuleSoundBox", "Settings.FormatPathHint"),
            ("AccessEmployeePhotoBox", "Settings.FormatPathHint"),
        };
        foreach (var (control, key) in pairs)
        {
            Assert.Contains($"{control}.ToolTip = Localizer.T(\"{key}\");", hints);
        }
        Assert.Contains("ApplyFormatHints();", SourceContract.BodyOf(code, "ApplyI18n"));
        Assert.Contains("IoHostBox.ToolTip = Localizer.T(\"Settings.IoHostTip\");", code);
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
