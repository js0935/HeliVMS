using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using HeliVMS.Recording;
using HeliVMS.Shared;
using HeliVMS.Shared.Models;
using HeliVMS.Storage;

namespace HeliVMS.Recording.Tests;

/// <summary>
/// §344 Media 濾鏡層真實路徑：以真正的 ffmpeg（SkippableFact，缺少 ffmpeg／libx264／v360／ffprobe 時略過）
/// 驗證 <see cref="DewarpService"/>（v360 矯正與 PNG 預覽）與 <see cref="RedactionService"/>（區域模糊／實心遮罩）
/// 的濾鏡字串可實際執行並產出可探測的檔案，補齊過去只有假行程與濾鏡字串測試的缺口。
/// </summary>
public sealed class RedactionAndDewarpFfmpegTests : IDisposable
{
    private static readonly Lazy<bool> FfprobeAvailable = new(DetectFfprobe, isThreadSafe: true);
    private static readonly Lazy<bool> V360Available = new(DetectV360, isThreadSafe: true);
    private static readonly Lazy<string> SampleClip = new(GenerateSample, isThreadSafe: true);

    private readonly string _dbPath;
    private readonly SqliteStore _store;
    private readonly SegmentRepository _segments;
    private readonly string _workDir;

    public RedactionAndDewarpFfmpegTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"helivms-redactffmpeg-{Guid.NewGuid():N}.db");
        _store = new SqliteStore(_dbPath);
        _store.Initialize();
        _segments = new SegmentRepository(_store);
        _store.Execute(
            "INSERT OR IGNORE INTO channels (id, name, main_rtsp, recording_mode) VALUES (1, 'ch-1', 'rtsp://test/1', 0);");
        _workDir = Path.Combine(Path.GetTempPath(), $"helivms-redactffmpeg-out-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_workDir);
    }

    public void Dispose()
    {
        _store.Dispose();
        foreach (var suffix in new[] { string.Empty, "-wal", "-shm" })
        {
            try { File.Delete(_dbPath + suffix); } catch (IOException) { }
        }

        try { Directory.Delete(_workDir, recursive: true); } catch { }
    }

    private DateTime RegisterSampleSegment()
    {
        var start = new DateTime(2026, 12, 30, 0, 0, 0, DateTimeKind.Utc);
        var clip = SampleClip.Value;
        var id = _segments.BeginSegment(1, "main", clip, start);
        _segments.CompleteSegment(id, start.AddSeconds(2), new FileInfo(clip).Length, 2, "deadbeef");
        return start;
    }

    private static string Sha256Hex(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
    }

    private static double? ProbeDurationSeconds(string path)
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = FfmpegLocator.Ffprobe,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            psi.ArgumentList.Add("-v");
            psi.ArgumentList.Add("error");
            psi.ArgumentList.Add("-show_entries");
            psi.ArgumentList.Add("format=duration");
            psi.ArgumentList.Add("-of");
            psi.ArgumentList.Add("default=noprint_wrappers=1:nokey=1");
            psi.ArgumentList.Add(path);

            using var proc = Process.Start(psi);
            if (proc is null)
            {
                return null;
            }

            var stdout = proc.StandardOutput.ReadToEnd();
            _ = proc.StandardError.ReadToEnd();
            if (!proc.WaitForExit(30_000))
            {
                proc.Kill(entireProcessTree: true);
                return null;
            }

            return proc.ExitCode == 0
                && double.TryParse(stdout.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var seconds)
                ? seconds
                : null;
        }
        catch (Win32Exception)
        {
            return null;
        }
    }

    private static bool DetectFfprobe()
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = FfmpegLocator.Ffprobe,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            psi.ArgumentList.Add("-version");
            using var probe = Process.Start(psi);
            if (probe is null)
            {
                return false;
            }

            _ = probe.StandardOutput.ReadToEnd();
            _ = probe.StandardError.ReadToEnd();
            return probe.WaitForExit(20_000) && probe.ExitCode == 0;
        }
        catch (Win32Exception)
        {
            return false;
        }
    }

    private static bool DetectV360()
    {
        if (!RecordingVideoProbe.FfmpegAvailable)
        {
            return false;
        }

        try
        {
            using var probe = RecordingVideoProbe.Start("-hide_banner", "-filters");
            var stdout = probe.StandardOutput.ReadToEnd();
            _ = probe.StandardError.ReadToEnd();
            probe.WaitForExit(20_000);
            return stdout.Contains(" v360 ", StringComparison.Ordinal);
        }
        catch (Win32Exception)
        {
            return false;
        }
    }

    private static string GenerateSample()
    {
        var file = Path.Combine(Path.GetTempPath(), $"helivms-redactffmpeg-sample-{Environment.ProcessId}.mp4");
        using var ffmpeg = RecordingVideoProbe.Start(
            "-hide_banner", "-loglevel", "error",
            "-f", "lavfi",
            "-i", "testsrc=duration=2:size=160x120:rate=10",
            "-c:v", "libx264",
            "-preset", "ultrafast",
            "-pix_fmt", "yuv420p",
            "-movflags", "+faststart",
            "-y", file);

        if (!ffmpeg.WaitForExit(60_000))
        {
            try { ffmpeg.Kill(entireProcessTree: true); } catch { }
            throw new InvalidOperationException("產生測試片段逾時。");
        }

        if (ffmpeg.ExitCode != 0 || !File.Exists(file))
        {
            throw new InvalidOperationException("產生測試片段失敗。");
        }

        return file;
    }

    [SkippableFact]
    public async Task 魚眼矯正以真實ffmpeg執行v360濾鏡並產出可探測檔案()
    {
        Skip.IfNot(RecordingVideoProbe.FfmpegAvailable && RecordingVideoProbe.Libx264Available, "PATH 上沒有 ffmpeg 或 libx264，略過真實矯正。");
        Skip.IfNot(V360Available.Value, "此 ffmpeg 沒有 v360 濾鏡，略過。");
        Skip.IfNot(FfprobeAvailable.Value, "PATH 上沒有 ffprobe，略過。");

        var start = RegisterSampleSegment();
        var output = Path.Combine(_workDir, "dewarp.mp4");
        var settings = DewarpSettings.Default with { Width = 160, Height = 120 };
        var service = new DewarpService(_segments);

        var result = await service.DewarpAsync(new DewarpRequest(1, start, start.AddSeconds(5), output, settings));

        Assert.Equal(output, result.OutputPath);
        Assert.True(File.Exists(output), "矯正輸出檔不存在");
        var fi = new FileInfo(output);
        Assert.True(fi.Length > 1000, $"矯正輸出檔太小：{fi.Length}");
        Assert.Equal(fi.Length, result.FileSizeBytes);
        Assert.Equal(2, result.DurationSeconds);
        Assert.NotNull(result.Sha256);
        Assert.Equal(64, result.Sha256!.Length);
        Assert.Equal(Sha256Hex(output), result.Sha256);
        var probed = ProbeDurationSeconds(output);
        Assert.NotNull(probed);
        Assert.InRange(probed!.Value, 1.0, 5.0);
    }

    [SkippableFact]
    public async Task 遮蔽以真實ffmpeg執行區域模糊與實心遮罩並產出可探測檔案()
    {
        Skip.IfNot(RecordingVideoProbe.FfmpegAvailable && RecordingVideoProbe.Libx264Available, "PATH 上沒有 ffmpeg 或 libx264，略過真實遮蔽。");
        Skip.IfNot(FfprobeAvailable.Value, "PATH 上沒有 ffprobe，略過。");

        var start = RegisterSampleSegment();
        var output = Path.Combine(_workDir, "redacted.mp4");
        var rois = new[]
        {
            new RedactionRoi(10, 10, 40, 40),
            new RedactionRoi(80, 40, 30, 30, Filled: true),
        };
        var service = new RedactionService(_segments);

        var result = await service.RedactAsync(new RedactionRequest(1, start, start.AddSeconds(5), output, rois));

        Assert.Equal(output, result.OutputPath);
        Assert.True(File.Exists(output), "遮蔽輸出檔不存在");
        var fi = new FileInfo(output);
        Assert.True(fi.Length > 1000, $"遮蔽輸出檔太小：{fi.Length}");
        Assert.Equal(fi.Length, result.FileSizeBytes);
        Assert.Equal(2, result.DurationSeconds);
        Assert.NotNull(result.Sha256);
        Assert.Equal(Sha256Hex(output), result.Sha256);
        var probed = ProbeDurationSeconds(output);
        Assert.NotNull(probed);
        Assert.InRange(probed!.Value, 1.0, 5.0);
    }

    [SkippableFact]
    public void 魚眼矯正預覽以真實ffmpeg產出PNG()
    {
        Skip.IfNot(RecordingVideoProbe.FfmpegAvailable && RecordingVideoProbe.Libx264Available, "PATH 上沒有 ffmpeg 或 libx264，略過真實預覽。");
        Skip.IfNot(V360Available.Value, "此 ffmpeg 沒有 v360 濾鏡，略過。");

        var clip = SampleClip.Value;
        var png = Path.Combine(_workDir, "preview.png");
        var settings = DewarpSettings.Default with { Width = 160, Height = 120 };

        DewarpService.RenderPreview(clip, settings, png);

        Assert.True(File.Exists(png), "預覽 PNG 不存在");
        var bytes = File.ReadAllBytes(png);
        Assert.True(bytes.Length > 100, $"預覽 PNG 太小：{bytes.Length}");
        Assert.Equal(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }, bytes[..8]);
    }
}
