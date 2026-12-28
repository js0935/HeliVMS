using System.Diagnostics;
using System.Globalization;
using System.Text;
using HeliVMS.Media;
using HeliVMS.Shared;
using HeliVMS.Storage;

namespace HeliVMS.Recording;

/// <summary>
/// 以 ffprobe 探測 fMP4 區段的關鍵幀位置（§3.4「播放頭為關鍵幀吸附」）。
/// </summary>
/// <remarks>
/// <para>
/// 資料來源是 <c>-show_entries packet=pts_time,flags,pos</c>：每行 <c>pts_time,flags,pos</c>，
/// <c>flags</c> 含 <c>K</c> 即為關鍵幀。fMP4 的每個 moof 都從關鍵幀開始
/// （SegmentRecorder 以 <c>frag_keyframe</c> 輸出），所以封包的 <c>pos</c>（檔案內位元組位移）
/// 就是該關鍵幀的起始位元組——這是「跳轉前先 seek 到位元組」的地基。
/// </para>
/// <para>
/// 解析與行程本體分開（<see cref="Parse"/>）：單元測試不必真的跑 ffprobe。
/// 探測失敗（檔案損壞、無影片軌）一律回<b>空清單</b>而非丟例外——索引缺了只是時間軸少
/// 一層刻度，不該讓整個回放日載入失敗或整天看不到色帶。
/// </para>
/// </remarks>
public static class KeyframeProbe
{
    /// <summary>單一段探測逾時上限（本地檔案，正常在百毫秒內完成；30 秒是壞檔的兜底）。</summary>
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(30);

    /// <summary>
    /// 探測一個區段檔案的關鍵幀；失敗或逾時回空清單（見類別說明）。
    /// </summary>
    /// <param name="filePath">區段 MP4 路徑。</param>
    /// <param name="ffprobePath">ffprobe 執行檔路徑（預設由 <see cref="FfmpegLocator.Ffprobe"/> 解析）。</param>
    /// <param name="timeout">逾時上限；逾時會終止進程。</param>
    public static IReadOnlyList<SegmentKeyframe> Probe(
        string filePath,
        string? ffprobePath = null,
        TimeSpan? timeout = null)
        => ProbeCore(filePath, ffprobePath, timeout, DefaultMediaProcessFactory.Instance);

    /// <summary>探測主體（§294 抽出可注入行程工廠，正式路徑傳 <see cref="DefaultMediaProcessFactory"/>）。</summary>
    internal static IReadOnlyList<SegmentKeyframe> ProbeCore(
        string filePath,
        string? ffprobePath,
        TimeSpan? timeout,
        IMediaProcessFactory processFactory)
    {
        if (!File.Exists(filePath))
        {
            return [];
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
        // ffprobe 8.x 忽略這裡的欄序，固定照封包結構輸出 pts_time,pos,flags（實測
        // 三種 -show_entries 順序都一樣）。Parse 同時認得舊版的 pts_time,flags,pos。
        psi.ArgumentList.Add("packet=pts_time,pos,flags");
        psi.ArgumentList.Add("-of");
        psi.ArgumentList.Add("csv=p=0");
        psi.ArgumentList.Add(filePath);

        try
        {
            using var proc = processFactory.Start(psi);

            // 同時抽乾 stdout/stderr，避免任一管線填滿而使進程阻塞（同 StreamProbe）。
            var stdout = proc.StandardOutput.ReadToEndAsync();
            var stderr = proc.StandardError.ReadToEndAsync();
            var limit = timeout ?? DefaultTimeout;
            if (!proc.WaitForExit((int)limit.TotalMilliseconds))
            {
                TryKill(proc);
                return [];
            }

            var output = stdout.GetAwaiter().GetResult();
            _ = stderr;
            if (proc.ExitCode != 0)
            {
                return [];
            }

            return Parse(output);
        }
        catch (Exception)
        {
            // ffprobe 不在、被防毒擋下等啟動失敗：一律視為「探不到」，語意同探測失敗。
            return [];
        }
    }

    /// <summary>
    /// 解析 ffprobe 的 CSV 輸出（每行一個封包）：只取 <c>flags</c> 含 <c>K</c> 的列，
    /// 依 <c>TimeSec</c> 由小到大並去除同一時刻的重複列
    /// （<c>segment_keyframes</c> 表對 <c>(segment_id, time_sec)</c> 有 UNIQUE 約束，重複列會讓整批
    /// 取代交易失敗）。無法解析的列（<c>N/A</c> 等）靜默跳過：一列壞掉不該讓整段索引失效。
    /// </summary>
    /// <remarks>
    /// <b>欄序不能寫死。</b>本機 ffprobe 8.0.1 即使 <c>-show_entries packet=pts_time,flags,pos</c>
    /// 也固定輸出 <c>pts_time,pos,flags</c>（三種要求順序實測都一樣）。舊解析器把位移當成
    /// flags、把 <c>K__</c> 當成位移，於是關鍵影格表<b>永遠是空的</b>：桌面時間軸沒有關鍵影格刻度，
    /// 更關鍵的是 QCC 遠端回放跳轉時 <c>QctekFrameAnchor</c> 只能退回「第一格＝跳轉目標」，
    /// 踩中 <c>FUN_180002800</c> 的嚴格 <c>&lt;</c> 預捲閘而黑畫面，現場沒有任何錯誤訊息。
    /// 用「第二／第三欄哪一欄是整數位移」判別版本，而不是比對 ffprobe 版本字串。
    /// </remarks>
    public static IReadOnlyList<SegmentKeyframe> Parse(string stdout)
    {
        var rows = new List<SegmentKeyframe>();
        using var reader = new StringReader(stdout);
        while (reader.ReadLine() is { } line)
        {
            var parts = line.Split(',');
            if (parts.Length < 3
                || !double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var timeSec)
                || timeSec < 0 || double.IsNaN(timeSec) || double.IsInfinity(timeSec))
            {
                continue;
            }

            // 兩欄都能／都不能當位移時回 false：格式不是我們認識的，寧可跳過也不要猜錯欄位。
            if (!TryReadPacketColumns(parts[1], parts[2], out var pos, out var flags))
            {
                continue;
            }

            if (!flags.Contains('K') || pos < 0)
            {
                continue;
            }

            rows.Add(new SegmentKeyframe(timeSec, pos));
        }

        rows.Sort(static (a, b) => a.TimeSec.CompareTo(b.TimeSec));

        var result = new List<SegmentKeyframe>(rows.Count);
        foreach (var row in rows)
        {
            if (result.Count == 0 || result[^1].TimeSec != row.TimeSec)
            {
                result.Add(row);
            }
        }

        return result;
    }

    /// <summary>
    /// 從一行封包 CSV 的後兩欄取出（位元組位移、旗標）。
    /// </summary>
    /// <remarks>
    /// 欄序不能寫死：ffprobe 8.x 即使要求 <c>pts_time,flags,pos</c> 也固定輸出
    /// <c>pts_time,pos,flags</c>，而舊版是最後一欄才是位移。以「哪一欄能解析成整數」判別
    /// 版本，兩欄都能或都不能時回 <c>false</c>。
    /// <para>
    /// 這個判別只有一份：<see cref="SegmentPacketTimes"/> 用同一道 ffprobe 輸出同時取
    /// 影格時刻與關鍵影格，若那裡另寫一份口徑，兩份表對「哪一列是關鍵影格」遲早會分歧。
    /// </para>
    /// </remarks>
    public static bool TryReadPacketColumns(string second, string third, out long pos, out string flags)
    {
        var secondIsPos = long.TryParse(second, NumberStyles.Integer, CultureInfo.InvariantCulture, out var secondPos);
        var thirdIsPos = long.TryParse(third, NumberStyles.Integer, CultureInfo.InvariantCulture, out var thirdPos);
        if (secondIsPos && !thirdIsPos)
        {
            // ffprobe 8.x：pts_time,pos,flags。
            pos = secondPos;
            flags = third;
            return true;
        }

        if (thirdIsPos && !secondIsPos)
        {
            // 舊版 ffprobe：pts_time,flags,pos。
            pos = thirdPos;
            flags = second;
            return true;
        }

        pos = 0;
        flags = string.Empty;
        return false;
    }

    private static void TryKill(IMediaProcess proc)
    {
        try
        {
            if (!proc.HasExited)
            {
                proc.Kill();
            }
        }
        catch (Exception)
        {
            // 進程已結束或無權限；逾時仍視為探不到。
        }
    }
}
