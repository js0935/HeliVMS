namespace HeliVMS.App.Tests;

/// <summary>
/// §465 設定中心可編輯下拉（連接埠等）空白修正：隱式 ComboBox 範本必須含
/// <c>PART_EditableTextBox</c> 並在 <c>IsEditable</c> 時顯示，否則 <c>IsEditable="True"</c> 的下拉
/// （WebPortBox、QctekPortBox、SharePortBox、NotifySmtpPortBox…）只看得到空白框。
/// </summary>
public sealed class SettingsEditableComboTemplateContractTests
{
    [Fact]
    public void 設定中心與主視窗的可編輯下拉範本都含可編輯文字方塊()
    {
        var settingsTheme = SourceContract.Read("src/HeliVMS.App/SettingsTheme.xaml");
        foreach (var needle in new[]
                 {
                     "x:Name=\"ContentSite\"",
                     "<TextBox x:Name=\"PART_EditableTextBox\"",
                     "<Trigger Property=\"IsEditable\" Value=\"True\">",
                     "<Setter TargetName=\"PART_EditableTextBox\" Property=\"Visibility\" Value=\"Visible\" />",
                     "<Setter TargetName=\"ContentSite\" Property=\"Visibility\" Value=\"Collapsed\" />",
                     "Margin=\"10,0,26,0\"",
                 })
        {
            Assert.Contains(needle, settingsTheme);
        }

        var app = SourceContract.Read("src/HeliVMS.App/App.xaml");
        foreach (var needle in new[]
                 {
                     "<TextBox x:Name=\"PART_EditableTextBox\"",
                     "<Trigger Property=\"IsEditable\" Value=\"True\">",
                     "<Setter TargetName=\"PART_EditableTextBox\" Property=\"Visibility\" Value=\"Visible\" />",
                 })
        {
            Assert.Contains(needle, app);
        }

        var window = SourceContract.Read("src/HeliVMS.App/SettingsWindow.xaml");
        Assert.Contains("x:Name=\"WebPortBox\" IsEditable=\"True\"", window);
        Assert.Contains("x:Name=\"QctekPortBox\" IsEditable=\"True\"", window);

        // §466：IO 連動規則的秒數可編輯下拉原本 Width=46（扣掉左右留白只剩 8px，文字被裁成殘影），改 64 並移除誤留的黑色前景。
        Assert.DoesNotContain("Width=\"46\"", window);
        string ElementOf(string name)
        {
            var open = window.IndexOf($"x:Name=\"{name}\" IsEditable=\"True\"", StringComparison.Ordinal);
            Assert.True(open >= 0, $"找不到 {name}");
            var start = window.LastIndexOf("<ComboBox", open, StringComparison.Ordinal);
            var end = window.IndexOf("/>", open, StringComparison.Ordinal);
            Assert.True(start >= 0 && end > open, $"找不到 {name} 的元素結尾");
            return window[start..(end + 2)];
        }
        foreach (var name in new[] { "IoRuleRetriggerBox", "IoRuleOutputSecBox", "IoRuleResetBox", "IoRuleDelayBox" })
        {
            var element = ElementOf(name);
            Assert.Contains("Width=\"64\"", element);
            Assert.DoesNotContain("Foreground=\"Black\"", element);
        }
        foreach (var name in new[] { "IoRuleEventTypeBox", "IoRuleParamBox" })
        {
            Assert.DoesNotContain("Foreground=\"Black\"", ElementOf(name));
        }
    }
}
