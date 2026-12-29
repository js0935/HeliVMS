using System.Collections;
using System.Reflection;
using HeliVMS.Media;
using HeliVMS.Recording;
using HeliVMS.Shared.Models;

namespace HeliVMS.Recording.Tests;

/// <summary>
/// <see cref="PlaybackSession"/> 的等待解除、診斷計數、關鍵影格／音訊參數與快取邊界（§328）。
/// 全部是純函式或反射接縫，不需要 ffmpeg。
/// </summary>
public sealed class PlaybackSessionEdgeTests
{
    private static SegmentRecord NewSegment() => new()
    {
        Id = 1,
        ChannelId = 1,
        Stream = "main",
        StartUtc = DateTime.UtcNow.AddHours(-1),
        EndUtc = DateTime.UtcNow,
        FilePath = "dummy.mp4",
        SizeBytes = 1000,
        DurationSec = 60,
    };

    [Fact]
    public void 等待解除後不再等待且結束事件可讀取區段()
    {
        var segment = NewSegment();
        var session = new PlaybackSession(segment);

        session.HoldUntil(DateTime.UtcNow.AddMinutes(5));
        Assert.True(session.IsHolding);

        session.ReleaseHold();
        Assert.False(session.IsHolding);

        var args = new PlaybackEndedEventArgs(segment, completed: true);
        Assert.Same(segment, args.Segment);
        Assert.True(args.Completed);
    }

    [Fact]
    public void 丟棄影格數預設為零()
    {
        var session = new PlaybackSession(NewSegment());

        Assert.Equal(0, session.FramesDropped);
    }

    [Fact]
    public void 解碼參數支援只解關鍵影格與音訊輸出()
    {
        var args = PlaybackSession.BuildDecodeArguments(
            "seg.mp4",
            seekSeconds: 1.5,
            durationSeconds: 30,
            audioPort: 5000,
            audioSampleRate: 48000,
            keyframesOnly: true);

        var list = args.ToList();
        var skip = list.IndexOf("-skip_frame");
        var input = list.IndexOf("-i");
        Assert.True(skip >= 0, "keyframesOnly 應帶 -skip_frame");
        Assert.Equal("nokey", args[skip + 1]);
        Assert.True(skip < input, "-skip_frame 是解碼器選項，必須在 -i 之前");
        Assert.Contains("-f", args);
        Assert.Contains("udp://127.0.0.1:5000", args);
    }

    [Fact]
    public void 時間戳快取遇到不合法路徑會退回探測_不存在則回空_超上限會清空()
    {
        var cacheField = typeof(PlaybackSession).GetField("TimesCache", BindingFlags.NonPublic | BindingFlags.Static)!;
        var cache = cacheField.GetValue(null)!;
        var method = typeof(PlaybackSession)
            .GetMethods(BindingFlags.NonPublic | BindingFlags.Static)
            .Single(m => m.Name == "TimesCached" && m.GetParameters().Length == 3);
        Func<string, IReadOnlyList<double>> read = _ => [1.0, 2.0];

        // 不合法路徑：FileInfo 失敗 → 退回探測委派。
        var invalid = (IReadOnlyList<double>)method.Invoke(null, [cache, "bad\0path", read])!;
        Assert.Equal([1.0, 2.0], invalid.ToArray());

        // 檔案不存在：直接回空，不呼叫探測。
        var missingPath = Path.Combine(Path.GetTempPath(), $"helivms-pb-missing-{Guid.NewGuid():N}.mp4");
        var missing = (IReadOnlyList<double>)method.Invoke(null, [cache, missingPath, read])!;
        Assert.Empty(missing);

        // 快取超上限：先塞 4097 筆假資料，下一次查詢要清空後只留這一筆。
        var dir = Path.Combine(Path.GetTempPath(), $"helivms-pb-cache-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        try
        {
            var file = Path.Combine(dir, "seg.mp4");
            File.WriteAllBytes(file, [0, 1, 2, 3]);
            var dict = (IDictionary)cache;
            var entryType = cacheField.FieldType.GetGenericArguments()[1];
            var lazy = new Lazy<IReadOnlyList<double>>(() => [9.0]);
            var entry = Activator.CreateInstance(entryType, 1L, DateTime.UnixEpoch, lazy)!;
            for (var i = 0; i < 4097; i++)
            {
                dict[$"dummy-{i}"] = entry;
            }

            _ = method.Invoke(null, [cache, file, read]);

            Assert.False(dict.Contains("dummy-0"));
        }
        finally
        {
            try { Directory.Delete(dir, recursive: true); } catch { }
        }
    }

    [Fact]
    public void 探測快取遇到不存在或不合法路徑會退回探測_超上限會清空()
    {
        var probeCalls = 0;
        var session = new PlaybackSession(
            NewSegment(),
            probe: _ =>
            {
                probeCalls++;
                return new StreamProbeInfo(320, 240, "h264", null);
            });

        var method = typeof(PlaybackSession).GetMethod("ProbeCached", BindingFlags.NonPublic | BindingFlags.Instance)!;

        var missingPath = Path.Combine(Path.GetTempPath(), $"helivms-pb-probe-missing-{Guid.NewGuid():N}.mp4");
        var missing = (StreamProbeInfo)method.Invoke(session, [missingPath])!;
        Assert.Equal(320, missing.Width);
        Assert.Equal(1, probeCalls);

        var invalid = (StreamProbeInfo)method.Invoke(session, ["bad\0path"])!;
        Assert.Equal(240, invalid.Height);
        Assert.Equal(2, probeCalls);

        var cacheField = typeof(PlaybackSession).GetField("ProbeCache", BindingFlags.NonPublic | BindingFlags.Static)!;
        var dict = (IDictionary)cacheField.GetValue(null)!;
        var entryType = cacheField.FieldType.GetGenericArguments()[1];
        var entry = Activator.CreateInstance(
            entryType, 1L, DateTime.UnixEpoch, new StreamProbeInfo(1, 1, "h264", null))!;
        for (var i = 0; i < 4097; i++)
        {
            dict[$"dummy-{i}"] = entry;
        }

        var dir = Path.Combine(Path.GetTempPath(), $"helivms-pb-probe-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        try
        {
            var file = Path.Combine(dir, "seg.mp4");
            File.WriteAllBytes(file, [0, 1, 2, 3]);
            _ = method.Invoke(session, [file]);

            Assert.False(dict.Contains("dummy-0"));
            Assert.Equal(3, probeCalls);
        }
        finally
        {
            try { Directory.Delete(dir, recursive: true); } catch { }
        }
    }
}
