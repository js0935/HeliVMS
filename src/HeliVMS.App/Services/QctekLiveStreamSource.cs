using System.Diagnostics;
using System.IO;
using HeliVMS.Qctek.Live;
using HeliVMS.Shared;

namespace HeliVMS.App.Services;

/// <summary>
/// 一路影像的 ffmpeg 來源：RTSP 拉流或錄影檔 → <c>-f h264</c> stdout（Annex-B 基本流）。
/// </summary>
/// <remarks>
/// <para>
/// 即時影像與 QCC 遠端回放共用這一個包裝（引數由 <see cref="QctekSourceArguments"/> 組出）：
/// 兩者只差來源是網路串流還是磁碟上的 mp4，輸出、stderr 處理、收尾完全相同。
/// </para>
/// <para>
/// 每頻道一個短生命週期的 ffmpeg 行程：CMS（keepalive 位圖）要哪幾路才開哪幾路，
/// 斷線即收——與排程截圖（<see cref="HeliVMS.Media.SnapshotGrabber"/>）同一個理由：便宜攝影機的
/// RTSP 工作階段有限，寧可每次重連，也不要長期占著。輸出是 <c>-c:v copy</c> 的純
/// remux：CMS 端自己解碼，伺服器不再花一分 CPU 解碼。
/// </para>
/// <para>
/// <c>-bsf:v dump_extra</c> 把 extradata（SPS/PPS）插在每個關鍵影格之前：部分攝影機
/// 只在 SDP 帶 sprop-parameter-sets、流內不再重複；而 QCC 以「block1 size > 0」當
/// 關鍵影格判準，SPS 缺席的關鍵影格會被它當非關鍵丟棄——那一路的畫面就永遠起不來
/// （黑屏，且沒有任何錯誤）。
/// </para>
/// </remarks>
internal sealed class QctekLiveStreamSource : IQctekLiveSource
{
    private readonly Process _process;
    private readonly string _source;
    private Task _stderrDrain = Task.CompletedTask;
    private readonly QctekUdpAudio? _audio;
    private readonly object _diagLock = new();
    private readonly List<string> _stderrLines = new(4);
    private volatile string? _terminalDetail;

    private QctekLiveStreamSource(Process process, string source, QctekUdpAudio? audio)
    {
        _process = process;
        _source = source;
        _audio = audio;
        Output = process.StandardOutput.BaseStream;
    }

    private void AttachDrain(Task drain) => _stderrDrain = drain;

    public Stream Output { get; }

    /// <summary>音訊來源；沒有麥克風或操作員沒打開收音時是 <c>null</c>。</summary>
    public IQctekLiveAudio? Audio => _audio;

    /// <inheritdoc />
    public string? DiagnosticDetail => BuildDiagnosticDetail();

    private string? BuildDiagnosticDetail()
    {
        var terminal = _terminalDetail;
        if (!string.IsNullOrWhiteSpace(terminal))
        {
            return terminal;
        }

        string[] lines;
        lock (_diagLock)
        {
            lines = _stderrLines.Count == 0 ? Array.Empty<string>() : _stderrLines.ToArray();
        }

        if (lines.Length == 0)
        {
            return _process.HasExited ? $"exit={_process.ExitCode}" : null;
        }

        var detail = string.Join(" | ", lines);
        return _process.HasExited ? $"exit={_process.ExitCode} stderr={detail}" : $"stderr={detail}";
    }

    private void RecordStderr(string line)
    {
        var redacted = RtspUri.RedactText(line).Replace('\r', ' ').Replace('\n', ' ').Trim();
        if (redacted.Length == 0)
        {
            return;
        }

        lock (_diagLock)
        {
            if (_stderrLines.Count < 4)
            {
                _stderrLines.Add(redacted);
            }
        }
    }

    private void RecordTerminal(string detail)
    {
        var redacted = RtspUri.RedactText(detail).Replace('\r', ' ').Replace('\n', ' ').Trim();
        if (redacted.Length == 0)
        {
            return;
        }

        _terminalDetail = redacted;
    }

    /// <summary>
    /// 啟動 ffmpeg；啟動失敗（ffmpeg 不在、行程起不來）回 <c>null</c>——呼叫端會對
    /// 該頻道每秒回狀態幀，而不是讓 live 迴圈卡住。攝影機層的失敗（連不上、無授權）
    /// 要到 ffmpeg 跑起來之後才會發生，那時 stdout 沒有資料、狀態幀會說「尚無影格」。
    /// </summary>
    /// <param name="url">RTSP 位址或錄影檔路徑（會先遮蔽帳密再寫日誌）。</param>
    /// <param name="log">診斷輸出（<c>%TEMP%\helivms-qctek.log</c>）；<c>null</c>＝不記錄。</param>
    /// <param name="withAudio">
    /// true＝同一個行程多掛一個 µ-law 輸出到本機 UDP（<see cref="QctekUdpAudio"/>）。
    /// <b>只能</b>在已探測到可轉碼音軌時傳 true：沒有音軌的來源掛 <c>-map 0:a:0</c>
    /// 會讓 ffmpeg 直接結束，連畫面都沒有（見 <see cref="QctekAudioArguments"/>）。
    /// </param>
    /// <param name="videoCodec">
    /// ffprobe 的 <c>codec_name</c>；非 H.264 時 <see cref="QctekSourceArguments.Build"/>
    /// 會改為即時轉碼，否則 <c>-f h264</c> muxer 直接結束、畫面永遠是黑的。
    /// </param>
    /// <param name="seekSeconds">
    /// 錄影檔來源的段內起始偏移（<c>-ss</c>，輸入端索引快轉）。僅回放跳轉使用；
    /// 即時來源保持 0。
    /// </param>
    /// <param name="maxHeight">
    /// 輸出影像最大高度（像素）；0＝不縮小。回放用（<see cref="QctekPlaybackQuality"/>）：
    /// 縮小轉碼把 QCC 每格的解碼成本壓到 1/8，十格同時回放才跑得動 15 幀/秒。
    /// </param>
    public static QctekLiveStreamSource? TryOpen(
        string url,
        Action<string>? log,
        bool withAudio = false,
        string? videoCodec = null,
        double seekSeconds = 0,
        int maxHeight = 0)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(url);
        var safe = RtspUri.Redact(url);

        var transcode = maxHeight > 0 || !QctekSourceArguments.CanRemux(videoCodec);
        if (transcode)
        {
            // 這一行是「為什麼這一格在吃 CPU」的唯一證據：非 H.264 來源轉碼是必要的，
            // 但如果是探測誤判把 H.264 也轉了，沒有它就只能看工作管理員猜。
            log?.Invoke(maxHeight > 0
                ? $"QCTEK live：來源縮小轉碼到高度 <= {maxHeight}px（QCC 多分割解碼預算；{safe}）"
                : $"QCTEK live：來源影像編碼 {videoCodec} 無法直接 remux，改為即時轉成 H.264（{safe}）");
        }

        // 埠必須在行程啟動前就綁好：埠號是 ffmpeg 的引數，而「先綁著沒人讀」不會
        // 反壓來源（UDP）。
        QctekUdpAudio? audio = null;
        if (withAudio)
        {
            try
            {
                audio = new QctekUdpAudio();
            }
            catch (Exception ex)
            {
                // 綁不到埠只是沒有聲音：影像照常，不要讓整個頻道黑屏。
                log?.Invoke($"QCTEK live：音訊埠綁定失敗，改為只有影像：{ex.GetType().Name} {ex.Message}");
            }
        }

        var psi = new ProcessStartInfo
        {
            FileName = FfmpegLocator.Ffmpeg,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };

        // 引數由 Qctek 專案的純函式組出（即時影像與遠端回放共用；檔案來源會加 -re，
        // 且 -re 必須在 -i 之前——見 QctekSourceArguments）。回放跳轉的 -ss 也在 -i 之前。
        foreach (var argument in QctekSourceArguments.Build(url, audio?.Port ?? 0, videoCodec, seekSeconds, maxHeight))
        {
            psi.ArgumentList.Add(argument);
        }

        try
        {
            var process = Process.Start(psi)
                ?? throw new InvalidOperationException("Process.Start 回傳 null");

            // stdin 立即送 EOF：不讓 ffmpeg 等互動輸入（App 是 GUI、也沒有人會去按「q」）。
            // 不用 -nostdin 選項——它是合法選項但不出現在 `ffmpeg -h full`，契約測試
            // （FfmpegOptionLiteralsFfmpegTests）以 help 為準。
            process.StandardInput.Close();

            // stderr 的 pipe 必須持續讀掉：塞滿（64 KB）會讓 ffmpeg 卡在寫入，
            // 症狀是「行程在跑但永遠沒有輸出」。loglevel error 讓流量很小。
            // 前幾行一定要寫進診斷日誌：攝影機層的失敗（401、連不上、找不到串流）
            // 只出現在 stderr；不記的話症狀是「來源已啟動、狀態幀一直 0x8004、
            // 日誌乾淨」——CMS 回報「有連線、沒畫面」時最難查的就是這一種。
            // 日誌只記前兩行，避免每 5 秒重試洗掉 512 KB 日誌；完整摘要保留在 DiagnosticDetail。
            // 錯誤訊息會回顯輸入網址，一律經 RedactText 遮掉帳密。
            var source = new QctekLiveStreamSource(process, safe, audio);
            var drain = Task.Run(async () =>
            {
                var logged = 0;
                try
                {
                    while (await process.StandardError.ReadLineAsync().ConfigureAwait(false) is { } line)
                    {
                        if (line.Length == 0)
                        {
                            continue;
                        }

                        source.RecordStderr(line);
                        if (logged >= 2)
                        {
                            continue;
                        }

                        logged++;
                        log?.Invoke($"QCTEK live：ffmpeg：{RtspUri.RedactText(line)}");
                    }
                }
                catch (Exception)
                {
                    // 行程被砍、pipe 關閉：drain 的正常結束方式。
                }
                finally
                {
                    try
                    {
                        await process.WaitForExitAsync().ConfigureAwait(false);
                        source.RecordTerminal($"exit={process.ExitCode}");
                    }
                    catch (Exception)
                    {
                        // 等不到退出碼就留空：DiagnosticDetail 仍可回報已收集的 stderr。
                    }
                }
            });

            source.AttachDrain(drain);
            log?.Invoke($"QCTEK live：來源已啟動（{safe}，pid {process.Id}{(audio is null ? string.Empty : $"，音訊埠 {audio.Port}")}）");
            return source;
        }
        catch (Exception ex)
        {
            audio?.Dispose();
            log?.Invoke($"QCTEK live：來源啟動失敗（{safe}）：{ex.GetType().Name} {ex.Message}");
            return null;
        }
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            if (!_process.HasExited)
            {
                _process.Kill(entireProcessTree: true);
            }
        }
        catch (Exception)
        {
            // 行程已自己結束：不必處理。
        }

        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            await _process.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
        }
        catch (Exception)
        {
            // 逾時也放棄：行程已被 Kill，OS 會收尾；不讓來源清理卡住通道關閉。
        }

        Output.Dispose();
        _process.Dispose();
        _audio?.Dispose();

        try
        {
            await _stderrDrain.ConfigureAwait(false);
        }
        catch (Exception)
        {
        }
    }
}
