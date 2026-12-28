using System.Text.RegularExpressions;

namespace HeliVMS.App.Tests;

/// <summary>
/// 反脅迫脅迫碼（§280）：桌面控制項、code-behind 接線、三語字串與事件標籤。
/// </summary>
public sealed class AccessCoercionContractTests
{
    private static string Read(params string[] parts)
        => File.ReadAllText(Path.Combine([SourceContract.RepoRoot(), .. parts]));

    [Fact]
    public void 脅迫碼控制項與事件齊備()
    {
        var xaml = Read("src", "HeliVMS.App", "SettingsWindow.xaml");
        foreach (var name in new[]
                 {
                     "AccessDuressHeading", "AccessDuressHint", "AccessDuressCardLabel", "AccessDuressCardCombo",
                     "AccessDuressCodeLabel", "AccessDuressCodeBox", "AccessDuressSaveButton",
                     "AccessDuressClearButton", "AccessDuressStatus",
                 })
        {
            Assert.Contains($"x:Name=\"{name}\"", xaml);
        }

        Assert.Contains("Click=\"OnAccessDuressSaveClicked\"", xaml);
        Assert.Contains("Click=\"OnAccessDuressClearClicked\"", xaml);

        var code = Read("src", "HeliVMS.App", "SettingsWindow.xaml.cs");
        Assert.Contains("private readonly AccessDuressCodeRepository _duressCodes;", code);
        Assert.Contains("_duressCodes = new AccessDuressCodeRepository(store);", code);
        Assert.Contains("void ReloadAccessDuressCodes()", code);
        Assert.Contains("_duressCodes.Set(card, AccessDuressCodeBox.Text.Trim(), enabled: true)", code);
        Assert.Contains("_duressCodes.Delete(card)", code);
        Assert.Contains("void OnAccessDuressSaveClicked(", code);
        Assert.Contains("void OnAccessDuressClearClicked(", code);
        Assert.Contains("\"access.duress_code.set\"", code);
        Assert.Contains("\"access.duress_code.delete\"", code);
        Assert.Contains("Settings.DuressSaved", code);
        Assert.Contains("Settings.DuressInvalid", code);
    }

    [Fact]
    public void 重新載入門禁頁會刷新脅迫碼清單()
    {
        var code = Read("src", "HeliVMS.App", "SettingsWindow.xaml.cs");
        var pageStart = code.IndexOf("private void ReloadAccessPage()", StringComparison.Ordinal);
        Assert.True(pageStart > 0);
        var pageBody = code.Substring(pageStart, Math.Min(1400, code.Length - pageStart));
        Assert.Contains("ReloadAccessDuressCodes();", pageBody);
        Assert.Contains("AccessDuressSaveButton.Content = Localizer.T(\"Settings.DuressSave\");", code);
        Assert.Contains("AccessDuressHeading.Text = Localizer.T(\"Settings.DuressHeading\");", code);
    }

    [Fact]
    public void 三語都補齊脅迫碼與事件標籤的鍵()
    {
        var i18n = Read("src", "HeliVMS.Storage", "I18n.cs");
        foreach (var key in new[]
                 {
                     "Settings.DuressHeading",
                     "Settings.DuressHint",
                     "Settings.DuressCard",
                     "Settings.DuressCode",
                     "Settings.DuressSave",
                     "Settings.DuressClear",
                     "Settings.DuressNone",
                     "Settings.DuressSummary",
                     "Settings.DuressSaved",
                     "Settings.DuressCleared",
                     "Settings.DuressNeedCard",
                     "Settings.DuressInvalid",
                     "EventCenter.TypeAccessCoercion",
                     "EventCenter.DetailAccessCoercion",
                 })
        {
            Assert.Equal(3, Regex.Matches(i18n, $"\\[\"{Regex.Escape(key)}\"\\]").Count);
        }

        var alert = Read("src", "HeliVMS.App", "Services", "AlertText.cs");
        Assert.Contains("\"access_coercion\"", alert);
        Assert.Contains("\"access_coercion\" => Localizer.T(\"EventCenter.TypeAccessCoercion\")", alert);
        var detail = Read("src", "HeliVMS.Alarms", "EventDetailText.cs");
        Assert.Contains("EventCenter.DetailAccessCoercion", detail);
        Assert.Contains("kind=coercion;doorId=", detail);
    }
}
