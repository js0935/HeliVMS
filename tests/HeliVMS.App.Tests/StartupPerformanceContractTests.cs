namespace HeliVMS.App.Tests;

/// <summary>
/// 啟動與熱路徑效能契約（§175／§176）：HTTP 服務延後到 ApplicationIdle、音訊取樣率延後到建立工作階段才探測、
/// 頻道並行啟動、檢索視窗建構不重建 FTS、時段查詢有快取。
/// </summary>
public sealed class StartupPerformanceContractTests
{
    private const string MainWindow = "src/HeliVMS.App/MainWindow.xaml.cs";

    [Fact]
    public void 啟動時Web與分享服務都延後到視窗顯示後才套用()
    {
        var onLoaded = SourceContract.BodyOf(SourceContract.Read(MainWindow), "OnLoaded");
        Assert.NotEqual(string.Empty, onLoaded);

        // 兩個服務仍留在 OnLoaded 內（契約測試要求的呼叫字串），但包在 Dispatcher.BeginInvoke 的 Action 裡。
        Assert.Contains("new Action(() => _networkHost.Apply(new SettingsRepository(_store)))", onLoaded);
        Assert.Contains("new Action(() => _shareHost.ApplySettings(", onLoaded);
        Assert.Contains("DispatcherPriority.ApplicationIdle", onLoaded);
    }

    [Fact]
    public void 音訊取樣率改由建立工作階段時才探測()
    {
        var main = SourceContract.Read(MainWindow);
        var createManager = SourceContract.BodyOf(main, "CreateManager");
        Assert.Contains("audioSampleRateProvider: () => WaveOutPlayer.ProbeSampleRate()", createManager);

        var manager = SourceContract.Read("src/HeliVMS.App/Services/ChannelManager.cs");
        Assert.Contains("Func<int>? audioSampleRateProvider = null", manager);
        var createSession = SourceContract.BodyOf(manager, "CreateSession");
        Assert.Contains("_audioSampleRateProvider?.Invoke()", createSession);
    }

    [Fact]
    public void 頻道連線改為並行啟動()
    {
        var manager = SourceContract.Read("src/HeliVMS.App/Services/ChannelManager.cs");
        var connect = SourceContract.BodyOf(manager, "ConnectAsync");
        Assert.Contains("Task.WhenAll(starts)", connect);
        Assert.Contains("ApplyDisplayPolicyAsync(count)", connect);
    }

    [Fact]
    public void 檢索視窗建構時不重建FTS索引()
    {
        var search = SourceContract.Read("src/HeliVMS.Storage/UnifiedEventSearch.cs");
        var ctor = SourceContract.BodyOf(search, "UnifiedEventSearch");
        Assert.NotEqual(string.Empty, ctor);
        Assert.DoesNotContain("RebuildAll()", ctor);
        // 明確重建的入口仍在（SearchWindow 的重建鈕用）。
        Assert.Contains("public void RebuildAll()", search);
    }

    [Fact]
    public void 時段查詢有快取且寫入時失效()
    {
        var repo = SourceContract.Read("src/HeliVMS.Storage/AccessTimeRepository.cs");
        var list = SourceContract.BodyOf(repo, "ListWindowsForGroup");
        Assert.Contains("_windowsCache", list);
        foreach (var method in new[] { "SetSegments", "DeleteTimezone", "DeleteGroup", "AddZoneToGroup", "RemoveZoneFromGroup" })
        {
            Assert.Contains("InvalidateWindowsCache", SourceContract.BodyOf(repo, method));
        }
    }
}
