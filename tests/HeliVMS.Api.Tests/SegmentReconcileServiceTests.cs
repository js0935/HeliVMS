using HeliVMS.Recording;
using HeliVMS.Storage;
using HeliVMS.WebApi;
using Microsoft.Extensions.Logging;

namespace HeliVMS.Api.Tests;

/// <summary>
/// 獨立 WebApi 部署的錄影索引對帳背景服務（<see cref="SegmentReconcileService"/>，§255）。
///
/// <para>
/// 原本它寫死延後 5 分鐘、每小時一輪，測試跑不到任何一輪；本節加了兩個尾端可選參數
/// （<c>initialDelay</c>／<c>interval</c>，DI 不傳＝沿用正式值），測試才能縮短等待、把
/// 「延遲期間取消」「跑一輪（對帳標 missing）」「三個協調器各自丟例外被吞並記警告」與
/// 「停止記日誌」全部走過。全部用暫存 SQLite 檔，不需要真的錄影或 ffmpeg。
/// </para>
/// </summary>
public sealed class SegmentReconcileServiceTests : IDisposable
{
    private readonly string _dbPath;
    private readonly SqliteStore _store;

    public SegmentReconcileServiceTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"helivms-reconcilesvc-{Guid.NewGuid():N}.db");
        _store = new SqliteStore(_dbPath);
        _store.Initialize();
        _store.Execute("INSERT OR IGNORE INTO channels (id, name, main_rtsp, recording_mode) VALUES (1, 'ch-1', 'rtsp://test/1', 0);");

        // 段長修正與失敗原因回填在測試裡關掉（batch=0）：這一支服務要驗的是「有沒有跑三個協調器」，
        // 探測段長會叫 ffprobe、回填需要特別造的稽核列，都不該讓這幾條測試變慢或變脆。
        var settings = new SettingsRepository(_store);
        settings.Set(SegmentDurationRepairCoordinator.BatchSizeKey, "0");
        settings.Set(SegmentFailureReasonBackfillCoordinator.BatchSizeKey, "0");
    }

    public void Dispose()
    {
        _store.Dispose();
        foreach (var suffix in new[] { string.Empty, "-wal", "-shm" })
        {
            try { File.Delete(_dbPath + suffix); } catch (IOException) { }
        }
    }

    private sealed class ListLogger<T> : ILogger<T>
    {
        public List<string> Lines { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            lock (Lines)
            {
                Lines.Add(formatter(state, exception));
            }
        }
    }

    private void InsertSegment(string filePath, string status = "final")
        => _store.Execute(
            """
            INSERT INTO segments (channel_id, stream, start_time, end_time, file_path, status, duration_sec)
            VALUES (1, 'main', '2026-12-27T00:00:00.000Z', '2026-12-27T00:01:00.000Z', $p, $s, 60);
            """,
            cmd =>
            {
                cmd.Parameters.AddWithValue("$p", filePath);
                cmd.Parameters.AddWithValue("$s", status);
            });

    private string SegmentStatus()
        => _store.Query("SELECT status FROM segments LIMIT 1;", static r => r.Read() ? r.GetString(0) : string.Empty);

    private static async Task WaitUntilAsync(Func<bool> condition, int timeoutMs = 8000)
    {
        var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        while (DateTime.UtcNow < deadline)
        {
            if (condition())
            {
                return;
            }

            await Task.Delay(25);
        }
    }

    [Fact]
    public async Task 延遲期間取消時直接結束且不跑任何一輪()
    {
        InsertSegment(Path.Combine(Path.GetTempPath(), $"missing-{Guid.NewGuid():N}.mp4"));
        var logger = new ListLogger<SegmentReconcileService>();
        using var service = new SegmentReconcileService(_store, logger, initialDelay: TimeSpan.FromSeconds(30), interval: TimeSpan.FromHours(1));

        using var cts = new CancellationTokenSource();
        await service.StartAsync(cts.Token);
        await WaitUntilAsync(() => logger.Lines.Any(l => l.Contains("worker starting")));
        cts.Cancel();
        await service.StopAsync(CancellationToken.None);

        Assert.Contains(logger.Lines, l => l.Contains("worker starting"));
        Assert.DoesNotContain(logger.Lines, l => l.Contains("marked missing"));
        Assert.DoesNotContain(logger.Lines, l => l.Contains("failed"));
        // 一輪都沒跑：段仍然是 final。
        Assert.Equal("final", SegmentStatus());
    }

    [Fact]
    public async Task 跑一輪會對帳標missing並記警告後停止()
    {
        InsertSegment(Path.Combine(Path.GetTempPath(), $"missing-{Guid.NewGuid():N}.mp4"));
        var logger = new ListLogger<SegmentReconcileService>();
        using var service = new SegmentReconcileService(_store, logger, initialDelay: TimeSpan.Zero, interval: TimeSpan.FromHours(1));

        using var cts = new CancellationTokenSource();
        await service.StartAsync(cts.Token);
        await WaitUntilAsync(() => SegmentStatus() == "missing");
        await WaitUntilAsync(() => logger.Lines.Any(l => l.Contains("marked missing")));
        cts.Cancel();
        await service.StopAsync(CancellationToken.None);

        Assert.Equal("missing", SegmentStatus());
        Assert.Contains(logger.Lines, l => l.Contains("marked missing"));
        Assert.Contains(logger.Lines, l => l.Contains("worker stopped"));
        Assert.DoesNotContain(logger.Lines, l => l.Contains("failed"));
    }

    [Fact]
    public async Task 三個協調器丟例外時各自記警告且服務不停擺()
    {
        // 先把兩支協調器的 batch 還原成會真的查表的量（建構子裡為了別的測試關成 0），
        // 再把 segments 表砍掉：三個協調器一查就丟 SqliteException，全部落在各自的 catch 分支。
        var settings = new SettingsRepository(_store);
        settings.Set(SegmentDurationRepairCoordinator.BatchSizeKey, "100");
        settings.Set(SegmentFailureReasonBackfillCoordinator.BatchSizeKey, "100");
        _store.Execute("DROP TABLE segments;");
        var logger = new ListLogger<SegmentReconcileService>();
        using var service = new SegmentReconcileService(_store, logger, initialDelay: TimeSpan.Zero, interval: TimeSpan.FromMilliseconds(50));

        using var cts = new CancellationTokenSource();
        await service.StartAsync(cts.Token);
        await WaitUntilAsync(() => logger.Lines.Count(l => l.Contains("failed; will retry next interval")) >= 3);
        cts.Cancel();
        await service.StopAsync(CancellationToken.None);

        Assert.Contains(logger.Lines, l => l.Contains("Segment index reconcile failed"));
        Assert.Contains(logger.Lines, l => l.Contains("Segment duration repair failed"));
        Assert.Contains(logger.Lines, l => l.Contains("Segment failure reason backfill failed"));
        Assert.Contains(logger.Lines, l => l.Contains("worker stopped"));
    }

    [Fact]
    public async Task 沒有要對帳的段時不記警告仍照常停止()
    {
        // 段存在且檔案存在 → reconcile 不會標 missing（AnyMarked 為 false），不該記警告。
        var file = Path.Combine(Path.GetTempPath(), $"present-{Guid.NewGuid():N}.mp4");
        File.WriteAllBytes(file, [1, 2, 3]);
        try
        {
            InsertSegment(file);
            var logger = new ListLogger<SegmentReconcileService>();
            using var service = new SegmentReconcileService(_store, logger, initialDelay: TimeSpan.Zero, interval: TimeSpan.FromMilliseconds(50));

            using var cts = new CancellationTokenSource();
            await service.StartAsync(cts.Token);
            await WaitUntilAsync(() => logger.Lines.Any(l => l.Contains("worker stopped")), timeoutMs: 1500).ContinueWith(_ => { });
            // 給它至少跑一輪再取消。
            await Task.Delay(200);
            cts.Cancel();
            await service.StopAsync(CancellationToken.None);

            Assert.Equal("final", SegmentStatus());
            Assert.DoesNotContain(logger.Lines, l => l.Contains("marked missing"));
            Assert.Contains(logger.Lines, l => l.Contains("worker stopped"));
        }
        finally
        {
            try { File.Delete(file); } catch (IOException) { }
        }
    }
}
