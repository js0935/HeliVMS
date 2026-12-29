using System.Diagnostics;
using System.Text;
using HeliVMS.Recording;
using HeliVMS.Shared;
using HeliVMS.Shared.Models;
using HeliVMS.Storage;

namespace HeliVMS.Recording.Tests;

/// <summary>
/// SegmentRecorder 收尾補救與判斷接縫的邊界（§326）：以真實暫存檔與鎖檔模擬
/// 「改名成功後失敗」「被鎖住」「空檔」等沒有執行期錯誤可看的形狀。
/// </summary>
[Collection(RecordingIoCollection.Name)]
public sealed class SegmentRecorderEdgeTests : IDisposable
{
    private const string RtspUrl = "rtsp://example.invalid/live";

    private readonly string _dbPath;
    private readonly string _recordingsRoot;
    private readonly SqliteStore _store;
    private readonly SegmentRepository _segments;
    private readonly int _channelId;

    public SegmentRecorderEdgeTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"helivms-recedge-{Guid.NewGuid():N}.db");
        _recordingsRoot = Path.Combine(Path.GetTempPath(), $"helivms-recedge-out-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_recordingsRoot);
        _store = new SqliteStore(_dbPath);
        _store.Initialize();
        _segments = new SegmentRepository(_store);
        _channelId = new ChannelRepository(_store).Add("測試頻道", RtspUrl);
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

        if (Directory.Exists(_recordingsRoot))
        {
            Directory.Delete(_recordingsRoot, recursive: true);
        }
    }

    private static FakeFactory NoopFactory() => new();

    [Fact]
    public void 補救收尾遇到空檔會回報false()
    {
        var t = new DateTime(2026, 4, 5, 10, 0, 0, DateTimeKind.Utc);
        var finalPath = Path.Combine(_recordingsRoot, "seg-empty.mp4");
        File.WriteAllBytes(finalPath, []);
        var id = _segments.BeginSegment(_channelId, "main", finalPath, t);

        Assert.False(SegmentRecorder.TryCompleteMovedSegment(
            _segments, id, finalPath, finalPath + ".tmp", t, _ => 10));

        Assert.Equal(SegmentStatus.Temporary, Assert.IsType<SegmentRecord>(_segments.Get(id)).Status);
    }

    [Fact]
    public void 補救收尾在檔案時間早於起點時夾回起點並走預設探測()
    {
        var t = new DateTime(2026, 4, 5, 10, 0, 0, DateTimeKind.Utc);
        var finalPath = Path.Combine(_recordingsRoot, "seg-old-mtime.mp4");
        File.WriteAllBytes(finalPath, Encoding.UTF8.GetBytes("fake-mp4-payload"));
        File.SetLastWriteTimeUtc(finalPath, t.AddSeconds(-30));
        var id = _segments.BeginSegment(_channelId, "main", finalPath, t);

        // 不傳 probeDuration：走 MediaDurationProbe 預設探測（假檔探測不到 → 退回牆鐘 0 秒）。
        Assert.True(SegmentRecorder.TryCompleteMovedSegment(
            _segments, id, finalPath, finalPath + ".tmp", t));

        var row = Assert.IsType<SegmentRecord>(_segments.Get(id));
        Assert.Equal(SegmentStatus.Final, row.Status);
        Assert.Equal(t, row.EndUtc!.Value);
        Assert.Equal(0d, row.DurationSec!.Value, 3);
    }

    [Fact]
    public void 補救收尾遇到檔案被鎖住會回報false()
    {
        var t = new DateTime(2026, 4, 5, 10, 0, 0, DateTimeKind.Utc);
        var finalPath = Path.Combine(_recordingsRoot, "seg-locked.mp4");
        File.WriteAllBytes(finalPath, Encoding.UTF8.GetBytes("fake-mp4-payload"));
        var id = _segments.BeginSegment(_channelId, "main", finalPath, t);

        using (new FileStream(finalPath, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Assert.False(SegmentRecorder.TryCompleteMovedSegment(
                _segments, id, finalPath, finalPath + ".tmp", t, _ => 10));
        }

        Assert.Equal(SegmentStatus.Temporary, Assert.IsType<SegmentRecord>(_segments.Get(id)).Status);
    }

    [Fact]
    public void 硬砍後的暫存檔空檔或探測例外不收()
    {
        var empty = Path.Combine(_recordingsRoot, "empty.mp4.tmp");
        File.WriteAllBytes(empty, []);
        Assert.False(SegmentRecorder.CanAdoptKilledSegment(empty, _ => 12.5));

        var locked = Path.Combine(_recordingsRoot, "locked.mp4.tmp");
        File.WriteAllBytes(locked, [0x00, 0x01, 0x02]);
        Assert.False(SegmentRecorder.CanAdoptKilledSegment(locked, _ => throw new IOException("locked")));
    }

    [Fact]
    public async Task 尚未開錄時收檔回false且LastExitCode可讀寫()
    {
        await using var recorder = new SegmentRecorder(_segments, NoopFactory(), _ => string.Empty);

        Assert.False(await recorder.CutAsync(TimeSpan.FromSeconds(1)));

        recorder.LastExitCode = 7;
        Assert.Equal(7, recorder.LastExitCode);
    }

    private sealed class FakeFactory : IProcessFactory
    {
        public IProcess Start(ProcessStartInfo startInfo)
            => throw new InvalidOperationException("這個測試不啟動行程");
    }
}
