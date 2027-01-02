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
    }
}
