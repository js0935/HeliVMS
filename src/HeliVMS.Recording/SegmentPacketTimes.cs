using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using HeliVMS.Media;
using HeliVMS.Shared;
using HeliVMS.Storage;

namespace HeliVMS.Recording;

/// <summary>
/// 一個錄影段的封包時刻：每一格的呈現時刻，加上關鍵影格的（時刻、位元組位移）。
/// </summary>
/// <remarks>
/// <para>
/// <b>為什麼是一次探測而不是兩次。</b>「每一格是哪一刻」與「哪裡是關鍵影格」過去各自
/// 跑一個 ffprobe：<see cref="FrameTimestamps"/> 讀 <c>packet=pts_time</c>、
/// <see cref="KeyframeProbe"/> 讀 <c>packet=pts_time,pos,flags</c>。同一份檔案被從頭
/// demux 兩次，而第二道命令要的欄位本來就包含第一道的答案。單格回放感覺不到；
/// QCC 多分割回放一次開 12 路時就是 24 個 ffprobe 同時讀檔——現場實測開放延遲
/// 6.7 秒（其中一段 319 MB 的檔案冷讀一次就要 4.2 秒），操作員看到的是
/// 「按了回放，格子要等好幾秒才亮」。
/// </para>
/// <para>
/// <b>為什麼不順便「只探測這次用得到的那一半」。</b>沒有跳轉時關鍵影格表確實用不到，
/// 但跳轉（SEEKFILE）隨時會來，而判斷「這次用不到」等於把快取拆回兩份——下一次
/// 跳轉還是得再掃一次。多要兩個欄位對 ffprobe 的成本沒有可測差異（同一份 319 MB
/// 檔案：<c>pts_time</c> 1.156 秒、<c>pts_time,pos,flags</c> 1.063 秒）。
/// </para>
/// <para>
/// 失敗（ffprobe 不在、檔案毀損、逾時）一律回 <see cref="Empty"/> 而不是丟例外：
/// 這是最佳化路徑，探測失敗只該讓回放退回舊口徑，不該讓它開不起來。
/// </para>
/// </remarks>
public sealed class SegmentPacketTimes
{
    /// <summary>探測逾時：壞檔的兜底。實測最大的段（319 MB、冷讀）4.2 秒。</summary>
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(15);

    /// <summary>無法取得任何時間戳（檔案不在、ffprobe 失敗、沒有影片軌）。</summary>
    public static readonly SegmentPacketTimes Empty = new([], []);

    private static readonly ConcurrentDictionary<string, (long Length, DateTime Mtime, Lazy<SegmentPacketTimes> Times)> Cache = new();

    private SegmentPacketTimes(IReadOnlyList<double> frameTimes, IReadOnlyList<SegmentKeyframe> keyframes)
    {
        FrameTimes = frameTimes;
        Keyframes = keyframes;
        if (keyframes.Count == 0)
        {
            KeyframeTimes = [];
        }
        else
        {
            var times = new double[keyframes.Count];
            for (var i = 0; i < keyframes.Count; i++)
            {
                times[i] = keyframes[i].TimeSec;
            }

            KeyframeTimes = times;
        }
    }

    /// <summary>每一格的呈現時刻（秒，升冪）；讀不到時是空清單。</summary>
    public IReadOnlyList<double> FrameTimes { get; }

    /// <summary>關鍵影格（時刻與檔案內位元組位移，依時刻升冪）。</summary>
    public IReadOnlyList<SegmentKeyframe> Keyframes { get; }

    /// <summary><see cref="Keyframes"/> 的時刻，供只需要「哪裡可以跳」的呼叫端。</summary>
    public IReadOnlyList<double> KeyframeTimes { get; }

    /// <summary>
    /// 讀一段錄影的封包時刻（同一個路徑＋長度＋最後寫入時間只探測一次）。
    /// </summary>
    /// <remarks>
    /// 快取簽章刻意包含長度與 mtime：正在錄的 <c>.tmp</c> 段會持續長大，簽章一變就重探，
    /// 定稿的段則永遠命中。與 <c>PlaybackSession</c> 的其它探測共用同一條規則。
    /// </remarks>
    public static SegmentPacketTimes For(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        long length;
        DateTime mtime;
        try
        {
            var file = new FileInfo(path);
            if (!file.Exists)
            {
                // 檔案不在＝沒有任何時間戳可讀，不必白跑一個 ffprobe。
                return Empty;
            }

            length = file.Length;
            mtime = file.LastWriteTimeUtc;
        }
        catch (Exception)
        {
            return Read(path);
        }

        if (Cache.TryGetValue(path, out var hit) && hit.Length == length && hit.Mtime == mtime)
        {
            return hit.Times.Value;
        }

        if (Cache.Count > 4096)
        {
            // 與 PlaybackSession 的探測快取同一上限策略：長跑的機器會換代。
            Cache.Clear();
        }

        // 多格回放可能同時要求同一個檔案（同段分在兩格）：Lazy 保證只跑一次 ffprobe，
        // 後到的執行緒等同一份結果而不是各自再開一個行程。
        var probe = new Lazy<SegmentPacketTimes>(() => Read(path));
        var entry = Cache.AddOrUpdate(
            path,
            (length, mtime, probe),
            (_, existing) => existing.Length == length && existing.Mtime == mtime
                ? existing
                : (length, mtime, probe));
        return entry.Times.Value;
    }

    /// <summary>
    /// 以 ffprobe 探測一個區段；失敗、逾時或沒有影片軌回 <see cref="Empty"/>。
    /// </summary>
    public static SegmentPacketTimes Read(
        string path,
        string? ffprobePath = null,
        TimeSpan? timeout = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        if (!File.Exists(path))
        {
            return Empty;
        }

        var psi = new ProcessStartInfo
        {
            FileName = ffprobePath ?? FfmpegLocator.Ffprobe,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
        };
        psi.ArgumentList.Add("-v");
        psi.ArgumentList.Add("error");
        psi.ArgumentList.Add("-select_streams");
        psi.ArgumentList.Add("v:0");
        psi.ArgumentList.Add("-show_entries");
        // 一道命令同時回答兩個問題（見型別備註）。ffprobe 8.x 忽略這裡的欄序，Parse 兩種都認。
        psi.ArgumentList.Add("packet=pts_time,pos,flags");
        psi.ArgumentList.Add("-of");
        psi.ArgumentList.Add("csv=p=0");
        psi.ArgumentList.Add(path);

        try
        {
            using var proc = Process.Start(psi);
            if (proc is null)
            {
                return Empty;
            }

            // 同時抽乾 stdout/stderr，避免任一管線填滿而使進程阻塞。
            var stdout = proc.StandardOutput.ReadToEndAsync();
            var stderr = proc.StandardError.ReadToEndAsync();
            if (!proc.WaitForExit((int)(timeout ?? DefaultTimeout).TotalMilliseconds))
            {
                TryKill(proc);
                return Empty;
            }

            // WaitForExit 之後非同步讀取可能還差最後一段。
            if (!stdout.IsCompleted)
            {
                _ = stdout.Wait(TimeSpan.FromSeconds(2));
            }

            _ = stderr;
            return proc.ExitCode == 0 && stdout.IsCompletedSuccessfully
                ? Parse(stdout.Result)
                : Empty;
        }
        catch (Exception)
        {
            // ffprobe 不在、被防毒擋下等啟動失敗：語意同「探不到」。
            return Empty;
        }
    }

    /// <summary>
    /// 解析 ffprobe <c>csv=p=0</c> 的封包輸出（每行 <c>pts_time,pos,flags</c> 或其舊版欄序）。
    /// </summary>
    /// <remarks>
    /// 影格時刻與 <see cref="FrameTimestamps.Parse"/> 同一口徑：讀不到時間戳的列略過、
    /// 最後排序成呈現順序、超過 <see cref="FrameTimestamps.MaxPackets"/> 視為異常檔案整份丟棄
    /// （拿半份表去對格比完全沒有表更糟）。關鍵影格與 <see cref="KeyframeProbe.Parse"/> 同一口徑：
    /// 只收 <c>flags</c> 含 <c>K</c>、位移非負的列，同一時刻的重複列只留第一筆
    /// （<c>segment_keyframes</c> 對 <c>(segment_id, time_sec)</c> 有 UNIQUE 約束）。
    /// </remarks>
    public static SegmentPacketTimes Parse(string stdout)
    {
        ArgumentNullException.ThrowIfNull(stdout);

        var times = new List<double>();
        var keyframes = new List<SegmentKeyframe>();
        using var reader = new StringReader(stdout);
        while (reader.ReadLine() is { } line)
        {
            var parts = line.Split(',');
            if (parts.Length == 0
                || !double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var timeSec)
                || double.IsNaN(timeSec)
                || double.IsInfinity(timeSec))
            {
                continue;
            }

            times.Add(timeSec);
            if (times.Count > FrameTimestamps.MaxPackets)
            {
                return Empty;
            }

            if (parts.Length >= 3
                && timeSec >= 0
                && KeyframeProbe.TryReadPacketColumns(parts[1], parts[2], out var pos, out var flags)
                && pos >= 0
                && flags.Contains('K'))
            {
                keyframes.Add(new SegmentKeyframe(timeSec, pos));
            }
        }

        times.Sort();
        keyframes.Sort(static (a, b) => a.TimeSec.CompareTo(b.TimeSec));

        var distinct = new List<SegmentKeyframe>(keyframes.Count);
        foreach (var row in keyframes)
        {
            if (distinct.Count == 0 || distinct[^1].TimeSec != row.TimeSec)
            {
                distinct.Add(row);
            }
        }

        return new SegmentPacketTimes(times, distinct);
    }

    private static void TryKill(Process proc)
    {
        try
        {
            if (!proc.HasExited)
            {
                proc.Kill(entireProcessTree: true);
            }
        }
        catch (Exception)
        {
            // 進程已結束或無權限；逾時仍視為探不到。
        }
    }
}
