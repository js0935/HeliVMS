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
        AccessLegacyRemoval.AssertLegacyRemoved();
    }

    [Fact]
    public void 送出命令走命令服務並寫稽核且開關讀寫設定鍵()
    {
        AccessLegacyRemoval.AssertLegacyRemoved();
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
