namespace HeliVMS.App.Tests;

/// <summary>
/// 桌面帳號管理契約（§302）：建立／重複帳號／角色預設、停用／解鎖／刪除與最後管理員保護。
/// </summary>
public sealed class SettingsAccountContractTests
{
    private const string Xaml = "src/HeliVMS.App/SettingsWindow.xaml";
    private const string Code = "src/HeliVMS.App/SettingsWindow.xaml.cs";

    private static string Body(string method) => SourceContract.BodyOf(SourceContract.Read(Code), method);

    [Fact]
    public void 桌面帳號建立重複檢查與角色預設及清除密碼()
    {
        var xaml = SourceContract.Read(Xaml);
        foreach (var name in new[] { "UserAddNameBox", "UserAddPasswordBox", "UserAddRoleCombo", "UserList", "UserToggleButton", "UserDeleteButton", "UserUnlockButton" })
        {
            Assert.Contains($"x:Name=\"{name}\"", xaml);
        }

        var add = Body("OnUserAddClicked");
        Assert.Contains("UserAddNameBox.Text.Trim()", add);
        Assert.Contains("UserAddPasswordBox.Password", add);
        Assert.Contains("if (name.Length == 0 || password.Length == 0)", add);
        Assert.Contains("UserAddRoleCombo.SelectedItem as ComboBoxItem", add);
        Assert.Contains("?? \"viewer\"", add);
        Assert.Contains("_users.CreateUser(name, PasswordHasher.Hash(password), role)", add);
        Assert.Contains("catch (Microsoft.Data.Sqlite.SqliteException)", add);
        Assert.Contains("Settings.UserNameExists", add);
        var clearAt = add.IndexOf("UserAddNameBox.Clear();", StringComparison.Ordinal);
        var catchAt = add.IndexOf("catch (Microsoft.Data.Sqlite.SqliteException)", StringComparison.Ordinal);
        Assert.True(clearAt > catchAt, "建立失敗時不得清除輸入");
        Assert.Contains("UserAddPasswordBox.Clear();", add);
        Assert.Contains("ReloadUsers();", add);
        Assert.Contains("_users.ListUsers()", Body("ReloadUsers"));
    }

    [Fact]
    public void 桌面帳號停用解鎖刪除與最後管理員保護()
    {
        var toggle = Body("OnUserToggleClicked");
        Assert.Contains("WouldRemoveLastEnabledAdmin(row.Id)", toggle);
        Assert.Contains("Settings.CannotDisableLastAdmin", toggle);
        Assert.Contains("_users.SetEnabled(row.Id, !user.Enabled)", toggle);
        Assert.Contains("ReloadUsers();", toggle);

        var unlock = Body("OnUserUnlockClicked");
        Assert.Contains("_users.ClearLock(row.Id)", unlock);
        Assert.Contains("Settings.UserUnlocked", unlock);
        Assert.Contains("ReloadUsers();", unlock);

        var delete = Body("OnUserDeleteClicked");
        Assert.Contains("WouldRemoveLastEnabledAdmin(row.Id)", delete);
        Assert.Contains("Settings.CannotDeleteLastAdmin", delete);
        Assert.Contains("_users.DeleteUser(row.Id)", delete);
        Assert.Contains("ReloadUsers();", delete);

        var authToggle = Body("OnAuthEnabledChanged");
        Assert.Contains("HasEnabledAdmin()", authToggle);
        Assert.Contains("Settings.AuthNoAdmin", authToggle);
        Assert.Contains("_settings.Set(\"auth.enabled\", enabled ? \"1\" : \"0\")", authToggle);
    }
}
