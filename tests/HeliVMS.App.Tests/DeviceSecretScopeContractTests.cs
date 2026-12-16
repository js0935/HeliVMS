namespace HeliVMS.App.Tests;

/// <summary>
/// 裝置密碼的 DPAPI 範圍與舊資料遷移契約（2026-12-16 現場：服務 LocalSystem 解不開 CurrentUser 舊密文 → 全 401）。
/// </summary>
public sealed class DeviceSecretScopeContractTests
{
    private const string MainWindow = "src/HeliVMS.App/MainWindow.xaml.cs";
    private const string DeviceRepository = "src/HeliVMS.Storage/DeviceRepository.cs";

    [Fact]
    public void 桌面啟動會把裝置密碼改寫成LocalMachine範圍()
    {
        // 只有「能解開舊 CurrentUser 密文」的桌面行程能做這個遷移；
        // 少了這一步，LocalSystem 的服務永遠拿到 Base64 亂碼當密碼（401）。
        var loaded = SourceContract.BodyOf(SourceContract.Read(MainWindow), "OnLoaded");
        Assert.NotEqual(string.Empty, loaded);
        Assert.Contains("ReencryptSecretsToLocalMachine", loaded);
    }

    [Fact]
    public void 裝置密碼以LocalMachine加密並相容解CurrentUser舊資料()
    {
        var source = SourceContract.Read(DeviceRepository);
        Assert.NotEqual(string.Empty, source);

        var protect = SourceContract.BodyOf(source, "Protect");
        Assert.Contains("DataProtectionScope.LocalMachine", protect);

        var unprotect = SourceContract.BodyOf(source, "Unprotect");
        Assert.Contains("DataProtectionScope.LocalMachine", unprotect);
        Assert.Contains("DataProtectionScope.CurrentUser", unprotect);
    }
}
