using System.Diagnostics;

namespace HeliVMS.Rtc;

/// <summary>
/// 問攝影機「有沒有音軌」——publisher 要不要開第二個 RTP 輸出，全看這個答案。
/// </summary>
/// <remarks>
/// <para>
/// 為什麼需要先問：ffmpeg 的 RTP muxer 一個輸出只能帶一條串流，所以音訊必須是第二個輸出
/// （<c>-map 0:a:0 -f rtp …</c>）。而沒有麥克風的攝影機上，那個輸出<b>沒有可用的串流</b>，
/// ffmpeg 會直接以「Output file does not contain any stream」結束——連視訊都一起沒了。
/// 實測（ffmpeg 8.0.1）即使把 map 寫成 <c>0:a:0?</c>（可選）也一樣失敗，所以只能先問。
/// </para>
/// <para>
/// 用 ffprobe 的 DESCRIBE 而不是先開一條 RTSP 播放：DESCRIBE 不會建立媒體工作階段，
/// 對「同時連線數有限」的攝影機幾乎沒有成本；而先播放再探測會多佔一條連線，
/// 正是本專案已知會讓部分攝影機（ch115／ch119）連不上的那件事。
/// </para>
/// <para>
/// 任何失敗（ffprobe 不存在、逾時、認證失敗、輸出看不懂）一律回 <c>false</c>：
/// 退化成「純視訊」是舊行為，畫面照樣出得來；回 <c>true</c> 猜錯則整條 publisher 起不來。
/// </para>
/// </remarks>
public static class AudioPresenceProbe
{
    /// <summary>ffprobe 最多等多久；逾時視為沒有音軌。</summary>
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(5);

    /// <summary>從 ffmpeg 的路徑推 ffprobe：同目錄優先，找不到才用 <see cref="HeliVMS.Shared.FfmpegLocator.Ffprobe"/>。</summary>
    public static string FfprobeFor(string ffmpegPath)
    {
        if (!string.IsNullOrWhiteSpace(ffmpegPath))
        {
            try
            {
                var directory = Path.GetDirectoryName(ffmpegPath);
                if (!string.IsNullOrEmpty(directory))
                {
                    var candidate = Path.Combine(directory, OperatingSystem.IsWindows() ? "ffprobe.exe" : "ffprobe");
                    if (File.Exists(candidate))
                    {
                        return candidate;
                    }
                }
            }
            catch (ArgumentException)
            {
                // 路徑含非法字元：退回全域定位，讓下面的啟動失敗自己處理。
            }
        }

        return HeliVMS.Shared.FfmpegLocator.Ffprobe;
    }

    /// <summary>
    /// 這條 RTSP 有沒有音軌。逾時、探測失敗或輸出不含 <c>audio</c> 都回 <c>false</c>。
    /// </summary>
    public static bool HasAudio(string ffmpegPath, string rtspUrl, TimeSpan? timeout = null)
    {
        if (string.IsNullOrWhiteSpace(rtspUrl))
        {
            return false;
        }

        var limit = timeout ?? DefaultTimeout;
        var probe = FfprobeFor(ffmpegPath);

        var psi = new ProcessStartInfo
        {
            FileName = probe,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };

        // 只問「有沒有音軌」：-select_streams a 讓沒有音軌時輸出為空，
        // -show_entries stream=codec_type -of csv=p=0 讓答案是一行 "audio"。
        psi.ArgumentList.Add("-hide_banner");
        psi.ArgumentList.Add("-loglevel");
        psi.ArgumentList.Add("error");
        psi.ArgumentList.Add("-rtsp_transport");
        psi.ArgumentList.Add("tcp");
        psi.ArgumentList.Add("-select_streams");
        psi.ArgumentList.Add("a");
        psi.ArgumentList.Add("-show_entries");
        psi.ArgumentList.Add("stream=codec_type");
        psi.ArgumentList.Add("-of");
        psi.ArgumentList.Add("csv=p=0");
        psi.ArgumentList.Add(rtspUrl);

        Process? process;
        try
        {
            process = Process.Start(psi);
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or PlatformNotSupportedException)
        {
            return false;
        }

        if (process is null)
        {
            return false;
        }

        try
        {
            // 先非同步讀 stdout 與 stderr，再等結束：不這樣做的話，逾時路徑會因為管線滿了而讀不到東西。
            var output = process.StandardOutput.ReadToEndAsync();
            _ = process.StandardError.ReadToEndAsync();

            if (!process.WaitForExit((int)Math.Max(1, limit.TotalMilliseconds)))
            {
                try
                {
                    process.Kill(entireProcessTree: true);
                }
                catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException)
                {
                }

                return false;
            }

            if (process.ExitCode != 0)
            {
                return false;
            }

            var text = output.GetAwaiter().GetResult();
            return text.Contains("audio", StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or ObjectDisposedException or System.ComponentModel.Win32Exception)
        {
            return false;
        }
        finally
        {
            process.Dispose();
        }
    }
}
