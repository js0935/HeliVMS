using HeliVMS.Recording;
using HeliVMS.Storage;

namespace HeliVMS.Recording.Tests;

/// <summary>
/// 遮蔽（<see cref="RedactionService"/>）與魚眼矯正（<see cref="DewarpService"/>）的前置守門（§217）。
///
/// <para>
/// 這兩支服務的真實輸出都要跑 ffmpeg，但「還沒有開始跑 ffmpeg 之前」的拒絕條件才是操作員最常撞到的：
/// 選到的範圍沒有 final 段、索引有段而檔案早就被刪、遮蔽沒畫任何區域。這些情況若不擋下來，
/// 使用者看到的是 ffmpeg 一行 exit=1 的錯誤，而不是「這個範圍沒有錄影」這種能直接行動的訊息。
/// 因此這裡只釘前置條件（不啟動任何外部進程），把四條訊息與部分缺檔的略過回報固定住。
/// </para>
/// </summary>
public sealed class RedactionAndDewarpGuardTests : IDisposable
{
    private readonly string _dbPath;
    private readonly SqliteStore _store;
    private readonly SegmentRepository _segments;
    private readonly List<string> _tempFiles = [];

    public RedactionAndDewarpGuardTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"helivms-redactguard-{Guid.NewGuid():N}.db");
        _store = new SqliteStore(_dbPath);
        _store.Initialize();
        _segments = new SegmentRepository(_store);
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

        foreach (var file in _tempFiles)
        {
            try { File.Delete(file); } catch { }
        }
    }

    // ---- 遮蔽（RedactionService） ----

    [Fact]
    public async Task 遮蔽範圍沒有錄影段落時明確拒絕且訊息指出無段落()
    {
        var service = new RedactionService(_segments);
        var request = new RedactionRequest(
            ChannelId: 1,
            StartUtc: new DateTime(2026, 12, 27, 0, 0, 0, DateTimeKind.Utc),
            EndUtc: new DateTime(2026, 12, 27, 1, 0, 0, DateTimeKind.Utc),
            OutputPath: Path.Combine(Path.GetTempPath(), "helivms-never.mp4"),
            RoIs: [new RedactionRoi(0, 0, 10, 10)]);

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => service.RedactAsync(request));

        Assert.Equal("所選範圍無錄影段落可供遮蔽。", ex.Message);
    }

    [Fact]
    public async Task 遮蔽索引有段但檔案全不在磁碟時訊息指出檔案已不存在()
    {
        var start = new DateTime(2026, 12, 27, 0, 0, 0, DateTimeKind.Utc);
        FinalSegment(start, TimeSpan.FromSeconds(60), Path.Combine(Path.GetTempPath(), $"missing-{Guid.NewGuid():N}.mp4"));
        var service = new RedactionService(_segments);
        var request = new RedactionRequest(
            ChannelId: 1,
            StartUtc: start,
            EndUtc: start.AddMinutes(2),
            OutputPath: Path.Combine(Path.GetTempPath(), "helivms-never.mp4"),
            RoIs: [new RedactionRoi(0, 0, 10, 10)]);

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => service.RedactAsync(request));

        Assert.Equal("所選範圍的錄影檔案已不存在於磁碟。", ex.Message);
    }

    [Fact]
    public async Task 遮蔽沒有畫任何區域時拒絕且不進入ffmpeg()
    {
        var start = new DateTime(2026, 12, 27, 0, 0, 0, DateTimeKind.Utc);
        var file = RealFile();
        FinalSegment(start, TimeSpan.FromSeconds(60), file);
        var service = new RedactionService(_segments);
        var request = new RedactionRequest(
            ChannelId: 1,
            StartUtc: start,
            EndUtc: start.AddMinutes(2),
            OutputPath: Path.Combine(Path.GetTempPath(), "helivms-never.mp4"),
            RoIs: []);

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => service.RedactAsync(request));

        Assert.Equal("至少需一個遮蔽區域。", ex.Message);
    }

    // ---- 魚眼矯正（DewarpService） ----

    [Fact]
    public async Task 矯正範圍沒有錄影段落時明確拒絕且訊息指出無段落()
    {
        var service = new DewarpService(_segments);
        var request = new DewarpRequest(
            ChannelId: 1,
            StartUtc: new DateTime(2026, 12, 27, 0, 0, 0, DateTimeKind.Utc),
            EndUtc: new DateTime(2026, 12, 27, 1, 0, 0, DateTimeKind.Utc),
            OutputPath: Path.Combine(Path.GetTempPath(), "helivms-never.mp4"),
            Settings: DewarpSettings.Default);

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => service.DewarpAsync(request));

        Assert.Equal("所選範圍無錄影段落可供矯正。", ex.Message);
    }

    [Fact]
    public async Task 矯正索引有段但檔案全不在磁碟時訊息指出檔案已不存在()
    {
        var start = new DateTime(2026, 12, 27, 0, 0, 0, DateTimeKind.Utc);
        FinalSegment(start, TimeSpan.FromSeconds(60), Path.Combine(Path.GetTempPath(), $"missing-{Guid.NewGuid():N}.mp4"));
        var service = new DewarpService(_segments);
        var request = new DewarpRequest(
            ChannelId: 1,
            StartUtc: start,
            EndUtc: start.AddMinutes(2),
            OutputPath: Path.Combine(Path.GetTempPath(), "helivms-never.mp4"),
            Settings: DewarpSettings.Default);

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => service.DewarpAsync(request));

        Assert.Equal("所選範圍的錄影檔案已不存在於磁碟。", ex.Message);
    }

    [Fact]
    public async Task 矯正部分段落缺檔時先回報略過段數再往下走()
    {
        var start = new DateTime(2026, 12, 27, 0, 0, 0, DateTimeKind.Utc);
        FinalSegment(start, TimeSpan.FromSeconds(60), RealFile());
        FinalSegment(start.AddSeconds(60), TimeSpan.FromSeconds(60), Path.Combine(Path.GetTempPath(), $"missing-{Guid.NewGuid():N}.mp4"));
        var service = new DewarpService(_segments);

        // 輸出目錄指到一個「檔案」底下：CreateDirectory 會拋例外，於是流程停在啟動 ffmpeg 之前，
        // 這正是我們要觀察的「已略過 N 段」回報點（不需要真的跑 ffmpeg）。
        var blocker = Path.Combine(Path.GetTempPath(), $"helivms-blocker-{Guid.NewGuid():N}");
        File.WriteAllText(blocker, "x");
        _tempFiles.Add(blocker);
        var request = new DewarpRequest(
            ChannelId: 1,
            StartUtc: start,
            EndUtc: start.AddMinutes(5),
            OutputPath: Path.Combine(blocker, "sub", "out.mp4"),
            Settings: DewarpSettings.Default);
        var progress = new List<string>();

        await Assert.ThrowsAnyAsync<IOException>(() => service.DewarpAsync(
            request,
            new SyncProgress<ExportProgress>(p => progress.Add(p.Status))));

        Assert.Contains("已略過 1 段不存在的錄影。", progress);
    }

    private long FinalSegment(DateTime start, TimeSpan duration, string filePath)
    {
        var id = _segments.BeginSegment(1, "main", filePath, start);
        _segments.CompleteSegment(id, start + duration, 1024, duration.TotalSeconds, "deadbeef");
        return id;
    }

    private string RealFile()
    {
        var path = Path.Combine(Path.GetTempPath(), $"helivms-seg-{Guid.NewGuid():N}.mp4");
        File.WriteAllBytes(path, [0, 0, 0, 0]);
        _tempFiles.Add(path);
        return path;
    }

    private sealed class SyncProgress<T>(Action<T> onReport) : IProgress<T>
    {
        public void Report(T value) => onReport(value);
    }
}
