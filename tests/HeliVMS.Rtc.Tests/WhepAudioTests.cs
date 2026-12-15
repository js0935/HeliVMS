using System.Diagnostics;
using System.Globalization;
using HeliVMS.Rtc;
using SIPSorcery.Net;
using SIPSorceryMedia.Abstractions;

namespace HeliVMS.Rtc.Tests;

/// <summary>
/// WHEP 即時監看的音軌（Opus）。
///
/// <para>
/// 守的失效是「有畫面沒有聲音」——這是所有 WHEP 音訊 bug 的共同症狀，而且日誌乾淨：
/// 沒有音訊 m-line（瀏覽器根本不收）、協商到錯的 payload type（封包被丟）、
/// ffmpeg 沒有第二個輸出（沒有封包可送）、或沒有麥克風的頻道因為第二個輸出而整個 publisher
/// 起不來（連畫面都沒有）。四種情況在畫面上看起來都不一樣，但只有第一種是「預期行為」。
/// </para>
/// <para>
/// 這裡分四層驗：純函式的 ffmpeg 參數、SDP payload type 解析、真的 SIPSorcery 協商、
/// 以及真的 ffmpeg 送 Opus 進 <see cref="RtpIngest"/>（沒有 ffmpeg／libopus 時略過）。
/// </para>
/// </summary>
[Collection(RtcIoCollection.Name)]
public sealed class WhepAudioTests
{
    private static readonly TimeSpan NegotiationTimeout = TimeSpan.FromSeconds(30);

    // ── ffmpeg 參數 ────────────────────────────────────────────────────────────

    /// <summary>沒有音訊目標（沒有麥克風的頻道）時不能有第二個輸出：多帶一個會讓 ffmpeg 整個結束。</summary>
    [Fact]
    public void 沒有音訊目標時不會產生第二個輸出()
    {
        var args = LiveEncodeOptions.Default.BuildArguments("rtsp://127.0.0.1/live", "rtp://127.0.0.1:5004");

        Assert.DoesNotContain("0:a:0", args);
        Assert.DoesNotContain(LiveEncodeOptions.AudioEncoder, args);
        Assert.DoesNotContain(LiveEncodeOptions.AudioPayloadType.ToString(CultureInfo.InvariantCulture), args);
    }

    /// <summary>
    /// 有音訊目標時第二個輸出必須是 Opus over RTP（48 kHz／立體聲／PT 97），
    /// 而且順序要對：選項必須在它自己的輸出檔之前，否則會套到視訊輸出上。
    /// </summary>
    [Fact]
    public void 有音訊目標時會多一個OpusRtp輸出()
    {
        const string audioTarget = "rtp://127.0.0.1:5006";
        var args = LiveEncodeOptions.Default.BuildArguments("rtsp://127.0.0.1/live", "rtp://127.0.0.1:5004", audioTarget).ToList();

        // 視訊輸出保持原樣（仍然是 96）。
        var videoPayload = args.IndexOf("-payload_type");
        Assert.Equal(LiveEncodeOptions.PayloadType.ToString(CultureInfo.InvariantCulture), args[videoPayload + 1]);
        Assert.Contains("rtp://127.0.0.1:5004", args);

        // 音訊輸出的選項都在它的輸出檔之前。
        var audioStart = args.IndexOf("-map");
        Assert.True(audioStart > videoPayload, "音訊輸出必須排在視訊輸出之後。");
        Assert.Equal("0:a:0", args[audioStart + 1]);
        Assert.Equal(audioTarget, args[^1]);

        var tail = args.Skip(audioStart).ToList();
        Assert.Contains("-vn", tail);
        Assert.Equal(LiveEncodeOptions.AudioEncoder, ValueAfter(tail, "-c:a"));
        Assert.Equal("48000", ValueAfter(tail, "-ar"));
        Assert.Equal("2", ValueAfter(tail, "-ac"));
        Assert.Equal("lowdelay", ValueAfter(tail, "-application"));
        Assert.Equal("20", ValueAfter(tail, "-frame_duration"));
        Assert.Equal("rtp", ValueAfter(tail, "-f"));
        Assert.Equal(
            LiveEncodeOptions.AudioPayloadType.ToString(CultureInfo.InvariantCulture),
            ValueAfter(tail, "-payload_type"));

        // 第一個輸出的 -an 不能被音訊輸出改掉（否則視訊輸出會多一條音軌）。
        Assert.Contains("-an", args.Take(audioStart));
    }

    private static string ValueAfter(IReadOnlyList<string> args, string option)
    {
        var index = -1;
        for (var i = 0; i < args.Count; i++)
        {
            if (args[i] == option)
            {
                index = i;
                break;
            }
        }

        Assert.True(index >= 0, $"參數裡找不到 {option}");
        Assert.True(index + 1 < args.Count, $"{option} 後面沒有值");
        return args[index + 1];
    }

    // ── SDP payload type ──────────────────────────────────────────────────────

    /// <summary>
    /// 從 answer 取出 Opus 的編號：Chrome 常見是 111，但那是對端決定的，不能寫死。
    /// </summary>
    [Fact]
    public void 從answer取出Opus的payloadType()
    {
        const string sdp = "v=0\r\n"
            + "m=video 9 UDP/TLS/RTP/SAVPF 102\r\n"
            + "a=rtpmap:102 H264/90000\r\n"
            + "m=audio 9 UDP/TLS/RTP/SAVPF 111\r\n"
            + "a=rtpmap:111 opus/48000/2\r\n";

        Assert.Equal(111, WhepPayloadType.FromAnswerSdp(sdp, "audio", WhepCodec.OpusName));
        Assert.Equal(102, WhepPayloadType.FromAnswerSdp(sdp, "video", "H264"));
    }

    /// <summary>m=audio 的埠為 0 代表對端拒絕音訊：要回 null（不送），不能退回某個預設編號。</summary>
    [Fact]
    public void 被拒絕的音訊mline回null()
    {
        const string sdp = "v=0\r\n"
            + "m=video 9 UDP/TLS/RTP/SAVPF 102\r\n"
            + "a=rtpmap:102 H264/90000\r\n"
            + "m=audio 0 UDP/TLS/RTP/SAVPF 111\r\n"
            + "a=rtpmap:111 opus/48000/2\r\n";

        Assert.Null(WhepPayloadType.FromAnswerSdp(sdp, "audio", WhepCodec.OpusName));
    }

    /// <summary>只有視訊的 answer 沒有音訊 m-line，也必須回 null。</summary>
    [Fact]
    public void 沒有音訊mline時回null()
    {
        const string sdp = "v=0\r\n"
            + "m=video 9 UDP/TLS/RTP/SAVPF 102\r\n"
            + "a=rtpmap:102 H264/90000\r\n";

        Assert.Null(WhepPayloadType.FromAnswerSdp(sdp, "audio", WhepCodec.OpusName));
    }

    // ── 探測 ──────────────────────────────────────────────────────────────────

    /// <summary>ffprobe 優先找 ffmpeg 同目錄（內建那包是放在一起的）。</summary>
    [Fact]
    public void ffprobe優先找ffmpeg同目錄()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"helivms-probe-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        try
        {
            var suffix = OperatingSystem.IsWindows() ? ".exe" : string.Empty;
            var ffmpeg = Path.Combine(directory, "ffmpeg" + suffix);
            var ffprobe = Path.Combine(directory, "ffprobe" + suffix);
            File.WriteAllBytes(ffmpeg, []);
            File.WriteAllBytes(ffprobe, []);

            Assert.Equal(ffprobe, AudioPresenceProbe.FfprobeFor(ffmpeg));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    /// <summary>
    /// 探測失敗（連不上）一律回 false：退化成純視訊是舊行為，猜 true 會讓 publisher 整個起不來。
    /// </summary>
    [Fact]
    public void 探測失敗時視為沒有音軌()
    {
        // 127.0.0.1:1 沒有 RTSP 服務：連線會被拒絕或逾時，兩種都要回 false。
        Assert.False(AudioPresenceProbe.HasAudio(
            "ffmpeg",
            "rtsp://127.0.0.1:1/none",
            TimeSpan.FromSeconds(2)));
    }

    // ── 真的 SIPSorcery 協商 ──────────────────────────────────────────────────

    /// <summary>
    /// 要求音訊的瀏覽器（SPA 的 addTransceiver('audio', recvonly)）要協商出 Opus 音軌，
    /// 而且 answer 能讓對端真的連上（ICE + DTLS）。
    /// </summary>
    [Fact]
    public async Task 有要求音訊的瀏覽器會協商出Opus軌()
    {
        var options = new WhepOptions { StunServers = [], TurnServers = [] };

        using var peer = new WhepPeer(options);
        using var browser = new BrowserViewer(withAudio: true);
        using var cts = new CancellationTokenSource(NegotiationTimeout);

        var offer = await browser.CreateOfferAsync(cts.Token);
        Assert.Contains("m=audio", offer, StringComparison.Ordinal);
        Assert.Contains("opus/48000/2", offer, StringComparison.OrdinalIgnoreCase);

        var answer = await peer.NegotiateAsync(offer, cts.Token);
        var sdp = answer.Answer;

        Assert.Contains("m=audio", sdp, StringComparison.Ordinal);

        // 只看音訊那一段：整份 SDP 的 a=sendonly 可能來自視訊 m-line，抓整份等於沒驗到。
        // 沒有明確 sendonly 時 SIPSorcery 會自己回一個 recvonly 的音訊 m-line——那條不是
        // 我們的軌，送出去的 Opus 封包一個都不會被對端解碼（有畫面沒有聲音）。
        var audioSection = MediaSection(sdp, "audio");
        Assert.Contains("a=sendonly", audioSection, StringComparison.Ordinal);
        Assert.Contains("opus/48000/2", audioSection, StringComparison.OrdinalIgnoreCase);

        var audioLine = audioSection.Split('\n')[0];
        Assert.NotEqual("0", audioLine.Split(' ', StringSplitOptions.RemoveEmptyEntries)[1]);

        var negotiated = WhepPayloadType.FromAnswerSdp(sdp, "audio", WhepCodec.OpusName);
        Assert.NotNull(negotiated);
        Assert.True(peer.AudioPayloadType > 0, "協商後 AudioPayloadType 必須是對端的編號。");
        Assert.Equal(negotiated, peer.AudioPayloadType);

        // answer 必須真的能讓對端連上（音訊 m-line 的方向寫錯時這裡會失敗）。
        Assert.Equal(SetDescriptionResultEnum.OK, await browser.ApplyAnswerAsync(sdp, cts.Token));

        // 連線建立後送一個音訊封包：不該丟例外（送錯 m-line 時 SIPSorcery 會丟）。
        peer.ForwardAudio(
            new RtpHeader(1, 960, false, LiveEncodeOptions.AudioPayloadType, 0x4321, RtpHeader.FixedHeaderSize, 3),
            [0xF8, 0xFF, 0xFE]);
    }

    /// <summary>
    /// 只要求視訊的用戶端（舊版 SPA）不能因為伺服器多了音訊軌而壞掉：
    /// 音訊 m-line 被拒絕，<see cref="WhepPeer.AudioPayloadType"/> 保持 0，視訊照常協商。
    /// </summary>
    [Fact]
    public async Task 沒有要求音訊的瀏覽器仍然只有視訊()
    {
        var options = new WhepOptions { StunServers = [], TurnServers = [] };

        using var peer = new WhepPeer(options);
        using var browser = new BrowserViewer(withAudio: false);
        using var cts = new CancellationTokenSource(NegotiationTimeout);

        var offer = await browser.CreateOfferAsync(cts.Token);
        Assert.DoesNotContain("m=audio", offer, StringComparison.Ordinal);

        var answer = await peer.NegotiateAsync(offer, cts.Token);
        var sdp = answer.Answer;

        Assert.Equal(0, peer.AudioPayloadType);
        Assert.True(peer.VideoPayloadType > 0);

        // 對端沒要音訊：ForwardAudio 必須是 no-op，不能因為沒有音訊 m-line 而丟例外。
        peer.ForwardAudio(
            new RtpHeader(1, 960, false, LiveEncodeOptions.AudioPayloadType, 0x4321, RtpHeader.FixedHeaderSize, 3),
            [0xF8, 0xFF, 0xFE]);

        Assert.Equal(SetDescriptionResultEnum.OK, await browser.ApplyAnswerAsync(sdp, cts.Token));
    }

    /// <summary>取出某個媒體的整段 m-line（從 <c>m=</c> 到下一條 <c>m=</c>）。</summary>
    private static string MediaSection(string sdp, string media)
    {
        var lines = sdp.Split(["\r\n", "\n"], StringSplitOptions.RemoveEmptyEntries);
        var start = Array.FindIndex(lines, line => line.StartsWith("m=" + media + " ", StringComparison.Ordinal));
        if (start < 0)
        {
            return string.Empty;
        }

        var end = start + 1;
        while (end < lines.Length && !lines[end].StartsWith("m=", StringComparison.Ordinal))
        {
            end++;
        }

        return string.Join("\n", lines[start..end]);
    }

    /// <summary>扮演要求音訊的瀏覽器：真的 PeerConnection、真的 offer／answer。</summary>
    private sealed class BrowserViewer : IDisposable
    {
        private readonly RTCPeerConnection _pc;
        private readonly TaskCompletionSource<bool> _connected =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        private bool _disposed;

        public BrowserViewer(bool withAudio)
        {
            _pc = new RTCPeerConnection(new RTCConfiguration
            {
                iceServers = [],
                X_DisableExtendedMasterSecretKey = true,
            });

            _pc.addTrack(new MediaStreamTrack(
                SDPMediaTypesEnum.video,
                false,
                [new SDPAudioVideoMediaFormat(WhepCodec.H264)],
                MediaStreamStatusEnum.RecvOnly));

            if (withAudio)
            {
                _pc.addTrack(new MediaStreamTrack(
                    SDPMediaTypesEnum.audio,
                    false,
                    [new SDPAudioVideoMediaFormat(WhepCodec.Opus)],
                    MediaStreamStatusEnum.RecvOnly));
            }

            _pc.onconnectionstatechange += state =>
            {
                if (state is RTCPeerConnectionState.connected) _connected.TrySetResult(true);
            };
        }

        public async Task<string> CreateOfferAsync(CancellationToken token)
        {
            var offer = _pc.createOffer();
            await _pc.setLocalDescription(offer).WaitAsync(token).ConfigureAwait(false);

            var deadline = DateTime.UtcNow + NegotiationTimeout;
            while (_pc.iceGatheringState != RTCIceGatheringState.complete)
            {
                if (DateTime.UtcNow > deadline)
                {
                    throw new TimeoutException("ICE 收集沒有完成（沒有候選的 offer 對端無路可走）。");
                }

                await Task.Delay(25, token).ConfigureAwait(false);
            }

            return _pc.currentLocalDescription.sdp.ToString();
        }

        public async Task<SetDescriptionResultEnum> ApplyAnswerAsync(string answerSdp, CancellationToken token)
        {
            var result = _pc.setRemoteDescription(new RTCSessionDescriptionInit
            {
                type = RTCSdpType.answer,
                sdp = answerSdp,
            });

            if (result == SetDescriptionResultEnum.OK)
            {
                await _connected.Task.WaitAsync(token).ConfigureAwait(false);
            }

            return result;
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            try
            {
                _pc.Close("test done");
            }
            catch (Exception ex) when (ex is InvalidOperationException or ObjectDisposedException)
            {
            }

            _pc.Dispose();
        }
    }

    // ── 真的 ffmpeg ───────────────────────────────────────────────────────────

    /// <summary>
    /// 真的 ffmpeg 用 <see cref="LiveEncodeOptions.BuildAudioOutputArguments"/> 送 Opus 進
    /// <see cref="RtpIngest"/>：選項清單取自正式碼，測試不自己抄一份。
    /// </summary>
    [SkippableFact]
    public async Task 真的Ffmpeg能把Opus送進音訊Ingest()
    {
        Skip.IfNot(PublishPipelineProbe.FfmpegAvailable, "ffmpeg 不在 PATH 上。");
        Skip.IfNot(PublishPipelineProbe.LibopusAvailable, "這個 ffmpeg 沒有 libopus。");

        var received = 0;
        var first = new TaskCompletionSource<RtpHeader>(TaskCreationOptions.RunContinuationsAsynchronously);

        await using var ingest = new RtpIngest(LiveEncodeOptions.AudioPayloadType);
        ingest.OnPacket = (header, payload) =>
        {
            if (payload.Length == 0) return;
            Interlocked.Increment(ref received);
            first.TrySetResult(header);
        };
        ingest.Start();

        // 輸入 0 是 sine（音訊），所以 BuildAudioOutputArguments 的 -map 0:a:0 指到它。
        var args = new List<string>
        {
            "-hide_banner",
            "-loglevel", "error",
            "-f", "lavfi",
            "-i", "sine=frequency=440:sample_rate=48000",
            "-t", "4",
        };
        args.AddRange(LiveEncodeOptions.Default.BuildAudioOutputArguments($"rtp://127.0.0.1:{ingest.Port}"));

        using var ffmpeg = new Process
        {
            StartInfo =
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardError = true,
                RedirectStandardOutput = true,
            },
        };
        ffmpeg.StartInfo.FileName = "ffmpeg";
        foreach (var arg in args) ffmpeg.StartInfo.ArgumentList.Add(arg);
        ffmpeg.Start();

        var stderrTask = ffmpeg.StandardError.ReadToEndAsync();
        var stdoutTask = ffmpeg.StandardOutput.ReadToEndAsync();

        var gotFirst = await Task.WhenAny(first.Task, Task.Delay(TimeSpan.FromSeconds(30))) == first.Task;
        if (!ffmpeg.WaitForExit(15_000)) ffmpeg.Kill(entireProcessTree: true);

        var stderr = await stderrTask;
        _ = await stdoutTask;

        Assert.True(gotFirst, $"ffmpeg 沒有送出音訊 RTP 封包（exit={ffmpeg.ExitCode}）。stderr：\n{stderr}");
        Assert.Equal(0, ffmpeg.ExitCode);

        var header = await first.Task;
        Assert.Equal(LiveEncodeOptions.AudioPayloadType, header.PayloadType);
        Assert.Equal(RtpHeader.FixedHeaderSize, header.PayloadOffset);
        Assert.True(Volatile.Read(ref received) > 20, $"只收到 {Volatile.Read(ref received)} 個音訊封包（4 秒 × 50 包／秒）。");
    }
}
