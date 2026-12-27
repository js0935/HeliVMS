using System.Text.RegularExpressions;

namespace HeliVMS.App.Tests;

/// <summary>
/// 快照差異比對與自動備份失敗通知門檻（§270）：桌面控制項與事件、code-behind 接線、三語字串齊備。
/// </summary>
public sealed class AccessDiffContractTests
{
    private static string Read(params string[] parts)
        => File.ReadAllText(Path.Combine([SourceContract.RepoRoot(), .. parts]));

    [Fact]
    public void 差異比對與通知門檻控制項齊備()
    {
        var xaml = Read("src", "HeliVMS.App", "SettingsWindow.xaml");
        foreach (var name in new[]
                 {
                     "AccessAutoBackupNotifyLabel", "AccessAutoBackupNotifyBox",
                     "AccessDiffFromLabel", "AccessDiffFromCombo", "AccessDiffToLabel", "AccessDiffToCombo",
                     "AccessDiffRunButton", "AccessDiffStatus",
                 })
        {
            Assert.Contains($"x:Name=\"{name}\"", xaml);
        }

        Assert.Contains("Click=\"OnAccessDiffRunClicked\"", xaml);

        var code = Read("src", "HeliVMS.App", "SettingsWindow.xaml.cs");
        Assert.Contains("private sealed record AccessDiffChoice(string Name, string Label);", code);
        Assert.Contains("void ReloadAccessBackupDiffChoices()", code);
        Assert.Contains("_accessBackupSnapshots.List().Select(s => new AccessDiffChoice(s.Name, s.Name))", code);
        Assert.Contains("new AccessConfigBackupDiff(_store).Compare(fromJson, toJson, fromName, toName)", code);
        Assert.Contains("void OnAccessDiffRunClicked(", code);
        Assert.Contains("Settings.AccessDiffSummary", code);
        Assert.Contains("Settings.AccessDiffNoChanges", code);
        Assert.Contains("Settings.AccessDiffFailed", code);
        Assert.Contains("Settings.AccessDiffMissing", code);
        Assert.Contains("AccessConfigAutoBackupPolicy.IsValidFailNotifyThreshold(notifyAfter)", code);
        Assert.Contains("AccessConfigAutoBackupPolicy.FailNotifyThresholdSettingKey", code);
        Assert.Contains("ReloadAccessBackupDiffChoices();", code);
    }

    [Fact]
    public void 三語都補齊差異比對與通知門檻的鍵()
    {
        var i18n = Read("src", "HeliVMS.Storage", "I18n.cs");
        foreach (var key in new[]
                 {
                     "Settings.AccessAutoBackupNotify",
                     "Settings.AccessDiffFrom",
                     "Settings.AccessDiffTo",
                     "Settings.AccessDiffCurrent",
                     "Settings.AccessDiffRun",
                     "Settings.AccessDiffNoChanges",
                     "Settings.AccessDiffSummary",
                     "Settings.AccessDiffMissing",
                     "Settings.AccessDiffFailed",
                 })
        {
            Assert.Equal(3, Regex.Matches(i18n, $"\\[\"{Regex.Escape(key)}\"\\]").Count);
        }
    }

    [Fact]
    public void 自動備份失敗事件類型與詳情三語齊備()
    {
        var source = Read("src", "HeliVMS.App", "Services", "AlertText.cs");
        Assert.Contains("\"access_config_backup_failed\"", source);
        Assert.Contains("\"access_config_backup_failed\" => Localizer.T(\"EventCenter.TypeAccessConfigBackupFailed\")", source);

        var i18n = Read("src", "HeliVMS.Storage", "I18n.cs");
        foreach (var key in new[] { "EventCenter.TypeAccessConfigBackupFailed", "EventCenter.DetailConfigBackupFailed" })
        {
            Assert.Equal(3, Regex.Matches(i18n, $"\\[\"{Regex.Escape(key)}\"\\]").Count);
        }

        var detail = Read("src", "HeliVMS.Alarms", "EventDetailText.cs");
        Assert.Contains("EventCenter.DetailConfigBackupFailed", detail);
        Assert.Contains("kind=config_backup;consecutive=", detail);
    }
}
