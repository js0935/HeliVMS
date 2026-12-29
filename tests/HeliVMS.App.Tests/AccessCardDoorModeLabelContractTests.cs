using System.Text.RegularExpressions;

namespace HeliVMS.App.Tests;

/// <summary>
/// 門禁「卡號↔卡機權限」清單的權限狀態文字契約（§329）：清單不可直接顯示資料庫原始值
/// <c>allow</c>／<c>deny</c>，必須經由 <c>AccessCardDoorModeText</c> 轉成語系文字。
/// </summary>
public sealed class AccessCardDoorModeLabelContractTests
{
    private const string Code = "src/HeliVMS.App/SettingsWindow.xaml.cs";

    [Fact]
    public void 卡號卡機權限清單使用權限文字轉換而不是原始模式()
    {
        var body = SourceContract.BodyOf(SourceContract.Read(Code), "ReloadAccessCardDoors");

        Assert.NotEqual(string.Empty, body);
        Assert.Contains("AccessCardDoorModeText(p.Mode)", body);
        Assert.DoesNotContain("new AccessCardDoorRow(byId.TryGetValue(p.DoorId, out var label) ? label : $\"#{p.DoorId}\", p.Mode)", body);
    }

    [Fact]
    public void 權限文字轉換會把allow與deny對到語系鍵()
    {
        var body = SourceContract.BodyOf(SourceContract.Read(Code), "AccessCardDoorModeText");

        Assert.NotEqual(string.Empty, body);
        Assert.Contains("\"allow\"", body);
        Assert.Contains("Settings.AccessCardDoorModeAllow", body);
        Assert.Contains("\"deny\"", body);
        Assert.Contains("Settings.AccessCardDoorModeDeny", body);
        Assert.Contains("return mode;", body);
    }

    [Fact]
    public void 權限狀態語系鍵三語齊備()
    {
        var i18n = SourceContract.Read("src/HeliVMS.Storage/I18n.cs");

        foreach (var key in new[] { "Settings.AccessCardDoorModeAllow", "Settings.AccessCardDoorModeDeny" })
        {
            Assert.Equal(3, Regex.Matches(i18n, $"\"{Regex.Escape(key)}\"").Count);
        }

        Assert.Contains("[\"Settings.AccessCardDoorModeAllow\"] = \"允許\"", i18n);
        Assert.Contains("[\"Settings.AccessCardDoorModeDeny\"] = \"拒絕\"", i18n);
    }
}
