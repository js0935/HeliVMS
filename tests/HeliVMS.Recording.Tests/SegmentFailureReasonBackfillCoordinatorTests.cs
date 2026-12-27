using HeliVMS.Storage;

namespace HeliVMS.Recording.Tests;

/// <summary>
/// 失敗原因回填的協調入口（<see cref="SegmentFailureReasonBackfillCoordinator"/>，§217）。
///
/// <para>
/// 這支的價值全在「設定怎麼翻成批次大小」：桌面與 Headless Agent 共用同一個入口，
/// 兩邊才不會一邊讀了設定、一邊用寫死的常數。所以要釘住的是 0／負值＝停用（不推進游標）、
/// 未設定＝用預設、設定值＝每輪實際掃幾段。
/// </para>
/// </summary>
public sealed class SegmentFailureReasonBackfillCoordinatorTests : IDisposable
{
    private readonly string _dbPath;
    private readonly SqliteStore _store;
    private readonly SegmentRepository _segments;
    private readonly SettingsRepository _settings;

    public SegmentFailureReasonBackfillCoordinatorTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"helivms-freaconfig-{Guid.NewGuid():N}.db");
        _store = new SqliteStore(_dbPath);
        _store.Initialize();
        _segments = new SegmentRepository(_store);
        _settings = new SettingsRepository(_store);
        _store.Execute(
            "INSERT OR IGNORE INTO channels (id, name, main_rtsp, recording_mode) VALUES (1, 'ch-1', 'rtsp://test/1', 0);");
    }

    public void Dispose()
    {
        _store.Dispose();
        foreach (var suffix in new[] { string.Empty, "-wal", "-shm" })
        {
            var path = _dbPath + suffix;
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
    }

    [Fact]
    public void 每輪段數設為零時停用回填且不推進游標()
    {
        _settings.Set(SegmentFailureReasonBackfillCoordinator.BatchSizeKey, "0");
        var now = new DateTime(2026, 12, 27, 0, 0, 0, DateTimeKind.Utc);

        var report = SegmentFailureReasonBackfillCoordinator.RunConfigured(_store, now);

        Assert.Equal(0, report.Examined);
        Assert.Equal(0, report.Backfilled);
        Assert.Equal(0, report.Cursor);
        Assert.False(report.Finished);
        Assert.Null(_segments.GetFailureBackfillCursor());
    }

    [Fact]
    public void 每輪段數設為負值時同樣停用回填()
    {
        _settings.Set(SegmentFailureReasonBackfillCoordinator.BatchSizeKey, "-5");
        var now = new DateTime(2026, 12, 27, 0, 0, 0, DateTimeKind.Utc);

        var report = SegmentFailureReasonBackfillCoordinator.RunConfigured(_store, now);

        Assert.Equal(0, report.Examined);
        Assert.Equal(0, report.Backfilled);
        Assert.Equal(0, report.Cursor);
    }

    [Fact]
    public void 未設定時採用預設段數並把空的索引一次掃完()
    {
        var now = new DateTime(2026, 12, 27, 0, 0, 0, DateTimeKind.Utc);

        var report = SegmentFailureReasonBackfillCoordinator.RunConfigured(_store, now);

        Assert.Equal(0, report.Examined);
        Assert.Equal(0, report.Backfilled);
        Assert.Equal(-1, report.Cursor);
        Assert.True(report.Finished);
        Assert.Equal(-1, _segments.GetFailureBackfillCursor());
    }

    [Fact]
    public void 設定值決定每輪掃描的段數並在最後一輪收尾()
    {
        _settings.Set(SegmentFailureReasonBackfillCoordinator.BatchSizeKey, "2");
        var now = new DateTime(2026, 12, 27, 0, 0, 0, DateTimeKind.Utc);
        var start = new DateTime(2026, 12, 26, 0, 0, 0, DateTimeKind.Utc);
        var ids = new List<long>();
        for (var i = 0; i < 3; i++)
        {
            var id = _segments.BeginSegment(1, "main", $@"D:\tmp\seg-{i}.mp4", start.AddMinutes(i));
            _segments.MarkCorrupt(id);
            ids.Add(id);
        }

        var first = SegmentFailureReasonBackfillCoordinator.RunConfigured(_store, now);

        Assert.Equal(2, first.Examined);
        Assert.Equal(0, first.Backfilled);
        Assert.Equal(ids[1], first.Cursor);
        Assert.False(first.Finished);

        var second = SegmentFailureReasonBackfillCoordinator.RunConfigured(_store, now.AddMinutes(1));

        Assert.Equal(1, second.Examined);
        Assert.Equal(-1, second.Cursor);
        Assert.True(second.Finished);
    }
}
