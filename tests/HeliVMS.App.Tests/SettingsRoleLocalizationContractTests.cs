namespace HeliVMS.App.Tests;

/// <summary>
/// §471 設定中心「身份與權限」角色欄在地化：使用者清單「角色」欄、新增使用者角色下拉與
/// 企業身份預設角色下拉原本顯示 <c>admin</c>／<c>viewer</c> 代碼，改成「管理員」／「監看者」，
/// 下拉選項以 <c>Tag</c> 保留原始代碼（存檔與權限判斷不受影響）。
/// </summary>
public sealed class SettingsRoleLocalizationContractTests
{
    [Fact]
    public void 設定中心角色欄與角色下拉顯示繁中名稱且以Tag保留代碼()
    {
        var xaml = SourceContract.Read("src/HeliVMS.App/SettingsWindow.xaml");
        foreach (var needle in new[]
                 {
                     "<ComboBoxItem Content=\"\" Tag=\"admin\"/>",
                     "<ComboBoxItem Content=\"\" Tag=\"viewer\"/>",
                 })
        {
            Assert.Contains(needle, xaml);
        }
        Assert.DoesNotContain("<ComboBoxItem Content=\"admin\"/>", xaml);
        Assert.DoesNotContain("<ComboBoxItem Content=\"viewer\"/>", xaml);

        var code = SourceContract.Read("src/HeliVMS.App/SettingsWindow.xaml.cs");
        Assert.Contains("LocalizeRoleCombo(UserAddRoleCombo);", code);
        Assert.Contains("LocalizeRoleCombo(EntDefaultRoleCombo);", code);

        var label = SourceContract.BodyOf(code, "RoleLabel");
        Assert.Contains("\"admin\" => Localizer.T(\"Settings.RoleAdmin\")", label);
        Assert.Contains("\"viewer\" => Localizer.T(\"Settings.RoleViewer\")", label);

        var localize = SourceContract.BodyOf(code, "LocalizeRoleCombo");
        Assert.Contains("if (item is ComboBoxItem { Tag: string role } ci)", localize);
        Assert.Contains("ci.Content = RoleLabel(role);", localize);

        Assert.Contains("RoleLabel(u.Role),", code);
        Assert.Contains("(UserAddRoleCombo.SelectedItem as ComboBoxItem)?.Tag as string ?? \"viewer\"", code);
        Assert.Contains("(EntDefaultRoleCombo.SelectedItem as ComboBoxItem)?.Tag as string ?? \"viewer\"", code);
        Assert.Contains("string.Format(Localizer.T(\"Settings.UserAdded\"), name, RoleLabel(role))", code);

        var i18n = SourceContract.Read("src/HeliVMS.Storage/I18n.cs");
        foreach (var pair in new[]
                 {
                     ("Settings.RoleAdmin", "管理員"),
                     ("Settings.RoleViewer", "監看者"),
                 })
        {
            Assert.Contains($"[\"{pair.Item1}\"] = \"{pair.Item2}\"", i18n);
        }

        // 稽核詳情 role=admin／role=viewer 也要翻成中文。
        Assert.Equal("管理員", HeliVMS.Storage.IdentifierText.Label("zh-Hant", "admin"));
        Assert.Equal("監看者", HeliVMS.Storage.IdentifierText.Label("zh-Hant", "viewer"));
    }
}
