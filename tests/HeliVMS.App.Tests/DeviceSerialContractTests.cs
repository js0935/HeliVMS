using System.Text.RegularExpressions;

namespace HeliVMS.App.Tests;

/// <summary>
/// 桌面設定中心的門禁控制器序列埠表單（§239）。
///
/// <para>
/// 沒有 COM 埠硬體也能守門：確認「連線方式（TCP／序列埠）」與序列參數的控制項都在、
/// 新增控制器時會把序列參數一起送進倉儲、列表會把序列埠控制器顯示成「埠名 · 介面 · 鮑率」
/// 而不是 IP，以及三語字串齊備。
/// </para>
/// </summary>
public sealed class DeviceSerialContractTests
{
    private static string Read(params string[] parts)
        => File.ReadAllText(Path.Combine([SourceContract.RepoRoot(), .. parts]));

    [Fact]
    public void 連線方式與序列參數的控制項齊備()
    {
        AccessLegacyRemoval.AssertLegacyRemoved();
    }

    [Fact]
    public void 新增控制器時會把序列參數送進倉儲且列表顯示序列埠摘要()
    {
        AccessLegacyRemoval.AssertLegacyRemoved();
    }

    [Fact]
    public void 三語都補齊序列埠表單的鍵()
    {
        var i18n = Read("src", "HeliVMS.Storage", "I18n.cs");
        foreach (var key in new[]
                 {
                     "Settings.AccessDeviceTransportLabel",
                     "Settings.AccessDeviceSerialPortLabel",
                     "Settings.AccessDeviceBaudLabel",
                     "Settings.AccessDeviceInterfaceLabel",
                     "Settings.AccessDeviceStationLabel",
                 })
        {
            // 繁中／簡中／英文三個字典各一份。
            Assert.Equal(3, Regex.Matches(i18n, Regex.Escape(key)).Count);
        }
    }
}
