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
/// §346 Recording 真實 ffmpeg 路徑補強：<see cref="ExportService.ExportAsync"/> 以真正 ffmpeg 匯出
/// concat + 重新編碼 MP4（含 SHA-256 附檔與簽章收據）與套用遮蔽濾鏡，<c>SkippableFact</c> 缺 ffmpeg／
/// libx264／ffprobe 時略過（不需硬體）。
/// </summary>
public sealed class ExportServiceFfmpegTests : IDisposable
{
    private static readonly Lazy<bool> FfprobeAvailable = new(DetectFfprobe, isThreadSafe: true);
    private static readonly Lazy<string> SampleClip = new(GenerateSample, isThreadSafe: true);

    private readonly string _dbPath;
    private readonly SqliteStore _store;
    private readonly SegmentRepository _segments;
    private readonly string _workDir;

    public ExportServiceFfmpegTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"helivms-exportffmpeg-{Guid.NewGuid():N}.db");
        _store = new SqliteStore(_dbPath);
        _store.Initialize();
        _segments = new SegmentRepository(_store);
        _store.Execute(
            "INSERT OR IGNORE INTO channels (id, name, main_rtsp, recording_mode) VALUES (1, 'ch-1', 'rtsp://test/1', 0);");
        _workDir = Path.Combine(Path.GetTempPath(), $"helivms-exportffmpeg-out-{Guid.NewGuid():N}");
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

    private static (int ExitCode, string Stdout) RunFfprobe(params string[] args)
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
            foreach (var arg in args)
            {
                psi.ArgumentList.Add(arg);
            }

            using var proc = Process.Start(psi);
            if (proc is null)
            {
                return (-1, string.Empty);
            }

            var stdout = proc.StandardOutput.ReadToEnd();
            _ = proc.StandardError.ReadToEnd();
            if (!proc.WaitForExit(30_000))
            {
                proc.Kill(entireProcessTree: true);
                return (-1, string.Empty);
            }

            return (proc.ExitCode, stdout);
        }
        catch (Win32Exception)
        {
            return (-1, string.Empty);
        }
    }

    private static bool DetectFfprobe() => RunFfprobe("-version").ExitCode == 0;

    private static double? ProbeDurationSeconds(string path)
    {
        var (exitCode, stdout) = RunFfprobe(
            "-v", "error", "-show_entries", "format=duration",
            "-of", "default=noprint_wrappers=1:nokey=1", path);
        return exitCode == 0
            && double.TryParse(stdout.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var seconds)
            ? seconds
            : null;
    }

    private static string GenerateSample()
    {
        var file = Path.Combine(Path.GetTempPath(), $"helivms-exportffmpeg-sample-{Environment.ProcessId}.mp4");
        using var ffmpeg = RecordingVideoProbe.Start(
            "-hide_banner", "-loglevel", "error",
            "-f", "lavfi", "-i", "testsrc=duration=2:size=160x120:rate=10",
            "-f", "lavfi", "-i", "sine=frequency=440:duration=2",
            "-c:v", "libx264",
            "-preset", "ultrafast",
            "-pix_fmt", "yuv420p",
            "-c:a", "aac",
            "-shortest",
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
    public async Task 匯出以真實ffmpeg產生可探測MP4與SHA256及簽章收據()
    {
        Skip.IfNot(RecordingVideoProbe.FfmpegAvailable && RecordingVideoProbe.Libx264Available, "PATH 上沒有 ffmpeg 或 libx264，略過真實匯出。");
        Skip.IfNot(FfprobeAvailable.Value, "PATH 上沒有 ffprobe，略過。");

        var start = RegisterSampleSegment();
        var output = Path.Combine(_workDir, "export.mp4");
        var request = new ExportRequest(1, start, start.AddSeconds(2), output, WatermarkText: null, GenerateHash: true);
        var service = new ExportService(_store);

        var result = await service.ExportAsync(request);

        Assert.Equal(output, result.OutputPath);
        Assert.True(File.Exists(output), "匯出檔不存在");
        var fi = new FileInfo(output);
        Assert.True(fi.Length > 1000, $"匯出檔太小：{fi.Length}");
        Assert.Equal(fi.Length, result.FileSizeBytes);
        Assert.Equal(2, result.DurationSeconds, 1);
        Assert.NotNull(result.Sha256Hash);
        Assert.Equal(64, result.Sha256Hash!.Length);
        Assert.Equal(Sha256Hex(output), result.Sha256Hash);

        var hashFile = output + ".sha256";
        Assert.True(File.Exists(hashFile), "SHA-256 附檔不存在");
        var hashText = File.ReadAllText(hashFile);
        Assert.Contains(result.Sha256Hash!, hashText);
        Assert.Contains(Path.GetFileName(output), hashText);
        Assert.True(File.Exists(output + ".receipt.json"), "簽章收據不存在");

        var probed = ProbeDurationSeconds(output);
        Assert.NotNull(probed);
        Assert.InRange(probed!.Value, 1.0, 5.0);

        var (audioExit, audioOut) = RunFfprobe(
            "-v", "error", "-select_streams", "a:0", "-show_entries", "stream=codec_name",
            "-of", "default=noprint_wrappers=1:nokey=1", output);
        Assert.Equal(0, audioExit);
        Assert.Contains("aac", audioOut, StringComparison.OrdinalIgnoreCase);
    }

    [SkippableFact]
    public async Task 匯出套用真實ffmpeg遮蔽濾鏡並產出檔案()
    {
        Skip.IfNot(RecordingVideoProbe.FfmpegAvailable && RecordingVideoProbe.Libx264Available, "PATH 上沒有 ffmpeg 或 libx264，略過真實匯出。");
        Skip.IfNot(FfprobeAvailable.Value, "PATH 上沒有 ffprobe，略過。");

        var start = RegisterSampleSegment();
        var output = Path.Combine(_workDir, "export-redacted.mp4");
        var request = new ExportRequest(
            1,
            start,
            start.AddSeconds(2),
            output,
            WatermarkText: null,
            GenerateHash: true,
            RedactionRois: [new RedactionRoi(10, 10, 40, 40)]);
        var service = new ExportService(_store);

        var result = await service.ExportAsync(request);

        Assert.Equal(output, result.OutputPath);
        Assert.True(File.Exists(output), "遮蔽匯出檔不存在");
        var fi = new FileInfo(output);
        Assert.True(fi.Length > 1000, $"遮蔽匯出檔太小：{fi.Length}");
        Assert.Equal(fi.Length, result.FileSizeBytes);
        Assert.Equal(Sha256Hex(output), result.Sha256Hash);
        Assert.True(File.Exists(output + ".receipt.json"), "簽章收據不存在");

        var probed = ProbeDurationSeconds(output);
        Assert.NotNull(probed);
        Assert.InRange(probed!.Value, 1.0, 5.0);
    }
}
