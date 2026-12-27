using System.Text.RegularExpressions;

namespace HeliVMS.App.Tests;

/// <summary>
/// 桌面設定中心的控制器管理命令面板與下發開關（§260）。
///
/// <para>
/// 守門重點：面板控制項與事件都在（控制器／命令下拉、位址／value／first／second、送出鈕、
/// 狀態列）、送出走 PongeeControllerCommandService 並寫
/// <c>access.controller.command</c> 稽核、下發開關讀寫 <c>access.command_dispatch</c>、
/// 三語字串齊備。
/// </para>
/// </summary>
public sealed class AccessCommandPanelContractTests
{
    private static string Read(params string[] parts)
        => File.ReadAllText(Path.Combine([SourceContract.RepoRoot(), .. parts]));

    [Fact]
    public void 控制器命令面板與下發開關的控制項齊備()
    {
        var xaml = Read("src", "HeliVMS.App", "SettingsWindow.xaml");

        foreach (var name in new[]
                 {
                     "AccessCommandDispatchCheck", "ApplyAccessCommandDispatchButton",
                     "AccessCommandDispatchStatusText", "AccessCommandDispatchHintText",
                     "AccessCommandHeading", "AccessCommandHint",
                     "AccessCommandDeviceCombo", "AccessCommandKindCombo",
                     "AccessCommandAddressLabel", "AccessCommandAddressBox",
                     "AccessCommandValueLabel", "AccessCommandValueBox",
                     "AccessCommandFirstLabel", "AccessCommandFirstBox",
                     "AccessCommandSecondLabel", "AccessCommandSecondBox",
                     "AccessCommandSendButton", "AccessCommandStatus",
                 })
        {
            Assert.Contains($"x:Name=\"{name}\"", xaml);
        }

        Assert.Contains("Click=\"OnApplyAccessCommandDispatchClicked\"", xaml);
        Assert.Contains("Click=\"OnAccessCommandSendClicked\"", xaml);
        foreach (var tag in new[]
                 {
                     "clock", "setholiday", "setholidayall", "functioncode", "dutycode", "buffercounter", "inquiry",
                     "timezone", "inquirytimezone", "floor", "pmcommand", "pmcommandover", "broadcast", "dateadjust",
                 })
        {
            Assert.Contains($"Tag=\"{tag}\"", xaml);
        }
    }

    [Fact]
    public void 送出命令走命令服務並寫稽核且開關讀寫設定鍵()
    {
        var code = Read("src", "HeliVMS.App", "SettingsWindow.xaml.cs");

        Assert.Contains("void OnAccessCommandSendClicked(", code);
        Assert.Contains("HeliVMS.Devices.Pongee.PongeeControllerCommandService", code);
        Assert.Contains("HeliVMS.Devices.Pongee.PongeeControllerCommands.TryParse(ComboTag(AccessCommandKindCombo)", code);
        Assert.Contains("await service.SendAsync(deviceId, command, address, value, first, second)", code);
        Assert.Contains("\"access.controller.command\"", code);
        Assert.Contains("Settings.AccessCommandNeedDevice", code);
        Assert.Contains("Settings.AccessCommandResult", code);

        Assert.Contains("AccessCommandDispatchPolicy.IsEnabled(_store)", code);
        Assert.Contains("AccessCommandDispatchPolicy.SettingKey", code);
        Assert.Contains("void OnApplyAccessCommandDispatchClicked(", code);
        Assert.Contains("ReloadAccessCommandDevices();", code);
        Assert.Contains("ReloadAccessCommandDispatch();", code);
    }

    [Fact]
    public void 三語都補齊控制器命令的鍵()
    {
        var i18n = Read("src", "HeliVMS.Storage", "I18n.cs");
        foreach (var key in new[]
                 {
                     "Settings.AccessCommandDispatchLabel",
                     "Settings.AccessCommandDispatchHint",
                     "Settings.AccessCommandDispatchApplied",
                     "Settings.ApplyAccessCommandDispatchTip",
                     "Settings.AccessCommandHeading",
                     "Settings.AccessCommandHint",
                     "Settings.AccessCommandDeviceLabel",
                     "Settings.AccessCommandKindLabel",
                     "Settings.AccessCommandAddressLabel",
                     "Settings.AccessCommandValueLabel",
                     "Settings.AccessCommandFirstLabel",
                     "Settings.AccessCommandSecondLabel",
                     "Settings.AccessCommandSend",
                     "Settings.AccessCommandNeedDevice",
                     "Settings.AccessCommandInvalid",
                     "Settings.AccessCommandResult",
                 })
        {
            Assert.Equal(3, Regex.Matches(i18n, $"\\[\"{Regex.Escape(key)}\"\\]").Count);
        }
    }
}
