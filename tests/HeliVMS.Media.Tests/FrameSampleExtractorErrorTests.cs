using System.Text;
using HeliVMS.Media;

namespace HeliVMS.Media.Tests;

/// <summary>
/// 抽樣幀管線的失敗與逾時路徑（§325）：以 cmd stub 取代 ffmpeg，不需攝影機或硬體。
/// 把守：沒有輸出要明確失敗（不是回傳空樣本）、逾時要砍行程樹並丟 TimeoutException、
/// 殘缺尾幀要丟棄、stderr 卡住時診斷最多等 2 秒。
/// </summary>
[Collection(MediaIoCollection.Name)]
public sealed class FrameSampleExtractorErrorTests
{
    private static string NewDir()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"helivms-sample-err-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        return dir;
    }

    private static string WriteStub(string dir, string name, string body)
    {
        var path = Path.Combine(dir, name);
        File.WriteAllText(path, body, Encoding.ASCII);
        return path;
    }

    [Fact]
    public void ffmpeg沒有輸出就結束時抽單幀回報沒有輸出()
    {
        var dir = NewDir();
        try
        {
            // 結束碼 0 但 stdout 一個位元組都沒有：不是「成功但空」，要明確失敗。
            var stub = WriteStub(dir, "ffmpeg.cmd", "@echo off\r\nexit /b 0\r\n");

            var ex = Assert.Throws<InvalidOperationException>(() =>
                FrameSampleExtractor.ExtractSingleFrame("in.mp4", ffmpegPath: stub, timeout: TimeSpan.FromSeconds(10)));

            Assert.Contains("沒有輸出", ex.Message);
        }
        finally
        {
            try { Directory.Delete(dir, recursive: true); } catch { }
        }
    }

    [Fact]
    public void 抽樣逾時會砍行程樹並回報逾時()
    {
        var dir = NewDir();
        try
        {
            // 完全沒有輸出又一直掛著：逾時要殺掉行程樹，並以 TimeoutException 區別於「ffmpeg 失敗」。
            var stub = WriteStub(dir, "ffmpeg.cmd", "@echo off\r\nping -n 30 127.0.0.1 >nul\r\n");

            var ex = Assert.Throws<TimeoutException>(() =>
                FrameSampleExtractor.ExtractSamples(
                    "in.mp4",
                    from: TimeSpan.Zero,
                    span: TimeSpan.FromSeconds(10),
                    intervalSeconds: 1,
                    maxSamples: 3,
                    _ => { },
                    ffmpegPath: stub,
                    timeout: TimeSpan.FromMilliseconds(300)));

            Assert.Contains("抽樣逾時", ex.Message);
        }
        finally
        {
            try { Directory.Delete(dir, recursive: true); } catch { }
        }
    }

    [Fact]
    public void 殘缺尾幀會丟棄且不會誤判成功()
    {
        var dir = NewDir();
        try
        {
            // 只吐 100 bytes（不足一格 1024）就卡住：殘缺尾幀要丟棄，回傳 0 個樣本。
            var partial = Path.Combine(dir, "partial.bin");
            File.WriteAllBytes(partial, new byte[100]);
            var stub = WriteStub(
                dir,
                "ffmpeg.cmd",
                $"@echo off\r\ntype \"{partial}\"\r\nping -n 4 127.0.0.1 >nul\r\n");

            var samples = new List<GraySample>();
            var count = FrameSampleExtractor.ExtractSamples(
                "in.mp4",
                from: TimeSpan.Zero,
                span: TimeSpan.FromSeconds(10),
                intervalSeconds: 1,
                maxSamples: 3,
                samples.Add,
                ffmpegPath: stub,
                timeout: TimeSpan.FromSeconds(10));

            Assert.Equal(0, count);
            Assert.Empty(samples);
        }
        finally
        {
            try { Directory.Delete(dir, recursive: true); } catch { }
        }
    }

    [Fact]
    public void 行程失敗且stderr卡住時診斷最多等兩秒()
    {
        var dir = NewDir();
        try
        {
            // 父行程 exit 1，但背景子行程還繼承著 stderr：SafeStderr 等 2 秒就放棄（不回空等），
            // 仍丟出帶結束碼的 InvalidOperationException。
            var stub = WriteStub(
                dir,
                "ffmpeg.cmd",
                "@echo off\r\nstart \"\" /b cmd /c \"ping -n 6 127.0.0.1 >nul\" >nul\r\nexit /b 1\r\n");

            var started = DateTime.UtcNow;
            var ex = Assert.Throws<InvalidOperationException>(() =>
                FrameSampleExtractor.ExtractSamples(
                    "in.mp4",
                    from: TimeSpan.Zero,
                    span: TimeSpan.FromSeconds(10),
                    intervalSeconds: 1,
                    maxSamples: 3,
                    _ => { },
                    ffmpegPath: stub,
                    timeout: TimeSpan.FromSeconds(10)));

            Assert.Contains("抽樣失敗", ex.Message);
            Assert.True(
                (DateTime.UtcNow - started).TotalSeconds < 8,
                "stderr 卡住時不該無限期等待");
        }
        finally
        {
            try { Directory.Delete(dir, recursive: true); } catch { }
        }
    }
}
