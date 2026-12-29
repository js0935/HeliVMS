using HeliVMS.Shared.Models;
using HeliVMS.Storage;

namespace HeliVMS.Alarms.Tests;

/// <summary>
/// 運動與遮蔽事件引擎的冷卻收尾、持續累計、種類切換與快照失敗路徑（§328）：
/// 以假時鐘與真實 SqliteStore 驅動，不需攝影機或硬體。
/// </summary>
public sealed class MotionTamperEngineEdgeTests : IDisposable
{
    private readonly string _dbPath;
    private readonly string _snapRoot;
    private readonly SqliteStore _store;
    private readonly AlarmEventRepository _repo;

    public MotionTamperEngineEdgeTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"helivms-eng-edge-{Guid.NewGuid():N}.db");
        _snapRoot = Path.Combine(Path.GetTempPath(), $"helivms-eng-edge-snap-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_snapRoot);
        _store = new SqliteStore(_dbPath);
        _store.Initialize();
        _repo = new AlarmEventRepository(_store);
        _store.Execute(
            """
            INSERT INTO channels (device_id, name, main_rtsp, sub_rtsp, codec, audio_enabled, audio_encoder)
            VALUES (NULL, $n, $m, NULL, 'h264', 1, 'copy');
            """,
            cmd =>
            {
                cmd.Parameters.AddWithValue("$n", "引擎邊界頻道");
                cmd.Parameters.AddWithValue("$m", "rtsp://127.0.0.1:8554/eng-edge");
            });
    }

    public void Dispose()
    {
        _store.Dispose();
        try { Directory.Delete(_snapRoot, recursive: true); } catch (IOException) { }
        foreach (var suffix in new[] { string.Empty, "-wal", "-shm" })
        {
            var path = _dbPath + suffix;
            if (File.Exists(path))
            {
                try { File.Delete(path); } catch (IOException) { }
            }
        }
    }

    private static VideoFrame Uniform(byte value)
    {
        var px = new byte[160 * 120 * 3];
        Array.Fill(px, value);
        return new VideoFrame
        {
            Width = 160,
            Height = 120,
            Pixels = px,
            TimestampUtc = DateTime.UtcNow,
            PtsMs = 0,
        };
    }

    private static VideoFrame Checker()
    {
        const int w = 160;
        const int h = 120;
        var px = new byte[w * h * 3];
        for (var y = 0; y < h; y++)
        {
            for (var x = 0; x < w; x++)
            {
                var v = ((x / 8) + (y / 8)) % 2 == 0 ? (byte)200 : (byte)40;
                var i = ((y * w) + x) * 3;
                px[i] = v;
                px[i + 1] = v;
                px[i + 2] = v;
            }
        }

        return new VideoFrame
        {
            Width = w,
            Height = h,
            Pixels = px,
            TimestampUtc = DateTime.UtcNow,
            PtsMs = 0,
        };
    }

    [Fact]
    public void 運動冷卻後靜止幀會收尾寫事件()
    {
        var now = new DateTime(2026, 12, 27, 10, 0, 0, DateTimeKind.Utc);
        using var engine = new MotionEventEngine(1, _repo, _snapRoot, utcNow: () => now);

        engine.OnFrame(Uniform(80)); // 預熱
        engine.OnFrame(Uniform(80));
        engine.OnFrame(Uniform(150)); // 運動
        now = now.AddMilliseconds(900); // 超過冷卻 800ms
        engine.OnFrame(Uniform(150)); // 與前一幀相同 → 無運動 → 冷卻收尾

        var row = Assert.Single(_repo.ListByRange(null, DateTime.MinValue, DateTime.MaxValue));
        Assert.Equal("motion", row.EventType);
        Assert.Contains("duration=", row.Detail);
    }

    [Fact]
    public void 運動快照目錄無法建立時仍寫事件但不帶快照()
    {
        var notADir = Path.Combine(_snapRoot, "blocker");
        File.WriteAllBytes(notADir, [1, 2, 3]);
        var now = new DateTime(2026, 12, 27, 10, 0, 0, DateTimeKind.Utc);
        using var engine = new MotionEventEngine(1, _repo, notADir, utcNow: () => now);

        engine.OnFrame(Uniform(80));
        engine.OnFrame(Uniform(80));
        engine.OnFrame(Uniform(150));
        now = now.AddMilliseconds(900);
        engine.OnFrame(Uniform(150));

        var row = Assert.Single(_repo.ListByRange(null, DateTime.MinValue, DateTime.MaxValue));
        Assert.Equal("motion", row.EventType);
        Assert.Null(row.SnapshotPath);
    }

    [Fact]
    public async Task 遮蔽同類持續會累計亮度與邊緣並在太短時丟棄()
    {
        using (var engine = new TamperEventEngine(1, _repo, _snapRoot))
        {
            // 8 幀同類黑畫面：前 6 幀開窗，第 7、8 幀走「同類持續累計」分支。
            for (var i = 0; i < 8; i++)
            {
                engine.OnFrame(Uniform(0));
            }

            await Task.Delay(400);
            engine.Flush();
        }

        var black = Assert.Single(_repo.ListByRange(null, DateTime.MinValue, DateTime.MaxValue));
        Assert.Contains("kind=blackout", black.Detail);
        Assert.Contains("brightness=0", black.Detail ?? string.Empty);

        using (var engine = new TamperEventEngine(1, _repo, _snapRoot))
        {
            for (var i = 0; i < 8; i++)
            {
                engine.OnFrame(Uniform(255));
            }

            await Task.Delay(400);
            engine.Flush();
        }

        var rows = _repo.ListByRange(null, DateTime.MinValue, DateTime.MaxValue);
        Assert.Equal(2, rows.Count);
        Assert.Contains(rows, r => (r.Detail ?? string.Empty).Contains("kind=whiteout", StringComparison.Ordinal));

        // 開窗後立刻收尾（短於最短事件時長 300ms）：丟棄、不寫事件。
        var before = rows.Count;
        using (var engine = new TamperEventEngine(1, _repo, _snapRoot))
        {
            for (var i = 0; i < 6; i++)
            {
                engine.OnFrame(Uniform(0));
            }

            engine.Flush();
        }

        Assert.Equal(before, _repo.ListByRange(null, DateTime.MinValue, DateTime.MaxValue).Count);
    }

    [Fact]
    public async Task 遮蔽中途換成不同類遮蔽會先結算舊窗口()
    {
        using var engine = new TamperEventEngine(1, _repo, _snapRoot);

        for (var i = 0; i < 6; i++)
        {
            engine.OnFrame(Uniform(0));
        }

        await Task.Delay(350);
        engine.OnFrame(Uniform(255)); // 不同類遮蔽：先結算黑畫面窗口，再累積白畫面候選

        for (var i = 0; i < 5; i++)
        {
            engine.OnFrame(Uniform(255));
        }

        await Task.Delay(350);
        engine.Flush();

        var rows = _repo.ListByRange(null, DateTime.MinValue, DateTime.MaxValue);
        Assert.Equal(2, rows.Count);
        Assert.Contains(rows, r => (r.Detail ?? string.Empty).Contains("kind=blackout", StringComparison.Ordinal));
        Assert.Contains(rows, r => (r.Detail ?? string.Empty).Contains("kind=whiteout", StringComparison.Ordinal));
    }

    [Fact]
    public async Task 遮蔽快照目錄無法建立時仍寫事件但不帶快照()
    {
        var notADir = Path.Combine(_snapRoot, "blocker");
        File.WriteAllBytes(notADir, [1, 2, 3]);
        using var engine = new TamperEventEngine(1, _repo, notADir);

        for (var i = 0; i < 6; i++)
        {
            engine.OnFrame(Uniform(0));
        }

        await Task.Delay(400);
        engine.Flush();

        var row = Assert.Single(_repo.ListByRange(null, DateTime.MinValue, DateTime.MaxValue));
        Assert.Equal("tamper", row.EventType);
        Assert.Null(row.SnapshotPath);
    }
}
