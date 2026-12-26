using System.Text.RegularExpressions;

namespace HeliVMS.App.Tests;

/// <summary>
/// §144 WPF 非同步衛生：<c>System.Threading.Timer</c> 的回呼跑在執行緒池上，
/// <c>DispatcherUnhandledException</c> 接不到——那裡拋例外就是行程直接結束。
/// 這幾條把「計時器回呼要有防護」與「fire-and-forget 的例外要留痕」釘住。
/// </summary>
public sealed class WpfAsyncHygieneContractTests
{
    private const string MainCode = "src/HeliVMS.App/MainWindow.xaml.cs";
    private const string AppCode = "src/HeliVMS.App/App.xaml.cs";
    private const string ChannelManagerCode = "src/HeliVMS.App/Services/ChannelManager.cs";
    private const string MaintenanceHostCode = "src/HeliVMS.App/Services/MaintenanceTaskHost.cs";

    /// <summary>允許的計時器回呼寫法（每種都已經有防護；新增寫法要先想清楚例外去哪裡）。</summary>
    private static readonly string[] AllowedTimerCallbacks =
    [
        "Dispatcher.InvokeAsync(",
        "OnNotifyBacklogTick()",
        "OnHealthTick",
        "_ = TickAsync()",
    ];

    [Fact]
    public void 地圖視窗關閉時會停掉三個計時器()
    {
        // §144：DispatcherTimer 由 Dispatcher 持有；MapWindow 原本 Start 了 _eventTimer（15 秒）
        // 卻沒有任何 Closed 處理常式——視窗關了還在跑，而且 Tick 委派把視窗留在記憶體裡。
        var code = SourceContract.Read("src/HeliVMS.App/MapWindow.xaml.cs");
        var closedAt = code.IndexOf("Closed += (_, _) =>", StringComparison.Ordinal);
        Assert.True(closedAt >= 0, "MapWindow 沒有 Closed 處理常式");
        var block = code.Substring(closedAt, Math.Min(400, code.Length - closedAt));
        Assert.Contains("_eventTimer.Stop()", block);
        Assert.Contains("_flashTimer.Stop()", block);
        Assert.Contains("_pulseTimer.Stop()", block);
    }

    [Fact]
    public void 音訊測試視窗的事件只訂閱一次()
    {
        // §144：原本在 OnFeedClicked 裡 `_coordinator.EventInserted += ...`，每按一次就多掛一個，
        // 事件計數被重複累加、處理常式也隨按鍵次數成長。改成建構子訂一次、OnFeedClicked 不再訂。
        var code = SourceContract.Read("src/HeliVMS.App/AudioWindow.xaml.cs");
        var subscribes = Regex.Matches(code, @"_coordinator\.EventInserted\s*\+=").Count;
        Assert.Equal(1, subscribes);

        var feed = SourceContract.BodyOf(code, "OnFeedClicked");
        Assert.False(string.IsNullOrEmpty(feed));
        Assert.DoesNotContain("EventInserted", feed);
    }

    [Fact]
    public void 未觀察的工作例外會寫進當機紀錄()
    {
        var code = SourceContract.Read(AppCode);
        Assert.Contains("TaskScheduler.UnobservedTaskException", code);
        Assert.Contains("SetObserved()", code);
        Assert.Contains("WriteCrash(args.Exception)", code);
    }

    [Fact]
    public void 執行緒池計時器回呼都有例外防護()
    {
        var main = SourceContract.Read(MainCode);
        var tick = SourceContract.BodyOf(main, "OnNotifyBacklogTick");
        Assert.False(string.IsNullOrEmpty(tick));
        Assert.Contains("try", tick);
        Assert.Contains("catch (Exception)", tick);
        Assert.Contains("_ => OnNotifyBacklogTick()", main);

        var manager = SourceContract.Read(ChannelManagerCode);
        var health = SourceContract.BodyOf(manager, "OnHealthTick");
        Assert.False(string.IsNullOrEmpty(health));
        Assert.Contains("try", health);
        Assert.Contains("catch (Exception)", health);
        Assert.Contains("_offline.MarkOffline(", health);

        var host = SourceContract.Read(MaintenanceHostCode);
        var hostTick = SourceContract.BodyOf(host, "TickAsync");
        Assert.False(string.IsNullOrEmpty(hostTick));
        Assert.Contains("catch (Exception)", hostTick);
    }

    [Fact]
    public void 所有執行緒池計時器都走受防護的回呼()
    {
        var root = SourceContract.RepoRoot();
        var offenders = new List<string>();
        var seen = 0;
        foreach (var file in Directory.EnumerateFiles(Path.Combine(root, "src", "HeliVMS.App"), "*.cs", SearchOption.AllDirectories))
        {
            var relative = file.Replace('\\', '/');
            if (relative.Contains("/obj/", StringComparison.Ordinal) || relative.Contains("/bin/", StringComparison.Ordinal))
            {
                continue;
            }

            var lines = File.ReadAllLines(file);
            for (var i = 0; i < lines.Length; i++)
            {
                if (!lines[i].Contains("new System.Threading.Timer(", StringComparison.Ordinal))
                {
                    continue;
                }

                seen++;
                var window = string.Join("\n", lines.Skip(i).Take(3));
                if (!AllowedTimerCallbacks.Any(allowed => window.Contains(allowed, StringComparison.Ordinal)))
                {
                    offenders.Add($"{Path.GetRelativePath(root, file).Replace('\\', '/')}:{i + 1} {lines[i].Trim()}");
                }
            }
        }

        Assert.True(seen >= 4, $"掃到的計時器只有 {seen} 個，掃描範圍可能壞了");
        Assert.True(
            offenders.Count == 0,
            "這些計時器回呼沒有例外防護（會在執行緒池上把行程帶走）：\n" + string.Join("\n", offenders));
    }
}
