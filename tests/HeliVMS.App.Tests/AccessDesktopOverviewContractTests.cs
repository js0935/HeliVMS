using HeliVMS.Storage;

namespace HeliVMS.App.Tests;

/// <summary>
/// 桌面門禁總覽（§194）：設定中心門禁頁頂端的唯讀總覽，與 Web §178 共用 AccessOverviewBuilder，
/// 重新整理鈕重算；三語齊備。
/// </summary>
public sealed class AccessDesktopOverviewContractTests
{
    private const string Xaml = "src/HeliVMS.App/SettingsWindow.xaml";
    private const string Code = "src/HeliVMS.App/SettingsWindow.xaml.cs";

    private static readonly string[] Keys =
    [
        "Settings.AccessOverviewTitle",
        "Settings.AccessOverviewDevices",
        "Settings.AccessOverviewDoors",
        "Settings.AccessOverviewInterlocks",
        "Settings.AccessOverviewEmergency",
        "Settings.AccessOverviewAutoOpen",
        "Settings.AccessOverviewCards",
        "Settings.AccessOverviewToday",
    ];

    [Fact]
    public void 門禁頁頂端有總覽區塊與重新整理鈕()
    {
        var xaml = SourceContract.Read(Xaml);
        Assert.Contains("x:Name=\"AccessOverviewTitle\"", xaml);
        Assert.Contains("x:Name=\"AccessOverviewText\"", xaml);
        Assert.Contains("x:Name=\"AccessOverviewRefreshButton\"", xaml);
        Assert.Contains("Click=\"OnAccessOverviewRefreshClicked\"", xaml);
        Assert.True(xaml.IndexOf("AccessOverviewText", StringComparison.Ordinal) < xaml.IndexOf("AccessSubDeviceButton", StringComparison.Ordinal));

        var code = SourceContract.Read(Code);
        Assert.Contains("ReloadAccessOverview();", SourceContract.BodyOf(code, "ReloadAccessPage"));
        Assert.Contains("ReloadAccessOverview();", SourceContract.BodyOf(code, "OnAccessOverviewRefreshClicked"));
    }

    [Fact]
    public void 總覽用共用彙總並逐行格式化七項數字()
    {
        var code = SourceContract.Read(Code);
        var body = SourceContract.BodyOf(code, "ReloadAccessOverview");
        Assert.False(string.IsNullOrEmpty(body));
        Assert.Contains("AccessOverviewBuilder.Build(_store, DateTime.UtcNow)", body);
        foreach (var key in new[]
                 {
                     "Settings.AccessOverviewDevices",
                     "Settings.AccessOverviewDoors",
                     "Settings.AccessOverviewInterlocks",
                     "Settings.AccessOverviewEmergency",
                     "Settings.AccessOverviewAutoOpen",
                     "Settings.AccessOverviewCards",
                     "Settings.AccessOverviewToday",
                 })
        {
            Assert.Contains(key, body);
        }

        Assert.Contains("string.Join(Environment.NewLine, lines)", body);
        Assert.Contains("o.DevicesOnline, o.Devices", body);
        Assert.Contains("o.DoorsOnline, o.Doors", body);
        Assert.Contains("o.ActiveInterlocks", body);
        Assert.Contains("o.ActiveEmergencyReleases", body);
        Assert.Contains("o.AutoOpenActive", body);
        Assert.Contains("o.Cards, o.CardsExpiringSoon, o.CardsExpired", body);
        Assert.Contains("o.GrantedToday, o.DeniedToday", body);

        var localize = SourceContract.BodyOf(code, "ApplyI18n");
        Assert.Contains("Settings.AccessOverviewTitle", localize);
        Assert.Contains("Settings.AccessRefresh", localize);
    }

    [Fact]
    public void 總覽字串三語齊備()
    {
        foreach (var lang in I18n.Languages)
        {
            foreach (var key in Keys)
            {
                Assert.NotEqual(key, I18n.Get(lang, key));
            }
        }
    }
}
