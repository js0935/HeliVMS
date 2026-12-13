using HeliVMS.Qctek.Live;

namespace HeliVMS.Qctek.Tests;

/// <summary>
/// 遠端回放跳轉的起點換算：<c>-ss</c> 與 FRAM 時戳都取「落點後的第一個關鍵影格」。
/// </summary>
/// <remarks>
/// 這是一條純函式，但錯了在畫面上只表現為「QCC 全黑」——兩邊日誌只有
/// <c>access_remote.cpp(L:75) program fail!</c>。ffmpeg 的 <c>-ss</c> 原本往回找關鍵影格
///（實測 2026-11-29，<c>攝影機07\20261129\02\seg-025023891.mp4</c>，4499 封包／30 個
/// 關鍵影格、GOP≈10 秒：<c>-ss 256.1</c> 從 250.130222 秒開始，共 749 包）；
/// 但 QCC 的 pre-roll（<c>FUN_180002800</c>）只在第一格的 <c>min*60+sec</c><b>嚴格晚於</b>
/// SEEKFILE stored 的同一個值時才呼叫 <c>FUN_180002260</c> 啟動；毫秒不參與比較。
/// 2026-11-30 實測：落點 06:31:56Z、第一格 06:31:51Z → <c>preRollPass=false</c>、只有
/// fallback buffer，QCC 19 秒後關閉連線。因此把起點改到落點之後：<c>-ss</c> 和時戳必須
/// 同時改，分開改會讓畫面與 OSD 差一個 GOP；同一秒內毫秒較晚也不算，要取下一秒的關鍵影格。
/// </remarks>
public sealed class QctekFrameAnchorTests
{
    private static readonly DateTime Start = new(2026, 11, 29, 2, 50, 23, 891, DateTimeKind.Utc);

    /// <summary>每 <paramref name="step"/> 秒一格、共 <paramref name="count"/> 格（模擬 pts 清單）。</summary>
    private static List<double> Every(double step, int count)
    {
        var times = new List<double>(count);
        for (var i = 0; i < count; i++)
        {
            times.Add(i * step);
        }

        return times;
    }

    [Fact]
    public void 沒有跳轉時從段首第零格開始()
    {
        // 從段頭播：ffmpeg 沒有 -ss，輸出的第 0 格就是檔案的第 0 格。
        var segment = new QctekPlaybackSegment(
            0, Start, @"C:\rec\a.mp4", FrameTimes: Every(0.1, 200), KeyframeTimes: [0.0, 10.0]);

        var anchor = QctekFrameAnchor.Resolve(segment, seekSeconds: 0, fromUtc: Start);

        Assert.Equal(Start, anchor.BaseUtc);
        Assert.Equal(0, anchor.FrameIndex);
        Assert.Equal(0, anchor.SeekSeconds);
    }

    [Fact]
    public void 要求從段頭播但stored與段首同秒時仍挑下一個可prime的關鍵影格()
    {
        // 2026-11-30 09:38 現場：OPENFILE 的 ft1（QCC stored）是整點 22:00:00，
        // 段首是 22:00:00.675，requested 被 clamp 成 0。QCC 的 gate 只比 min*60+sec，
        // 第一格 22:00:00.675 與 stored 同秒 → strict `<` 失敗，只進 fallback buffer。
        // 所以「沒跳轉」不能無條件回 frame 0；仍要找下一個 gate 更晚的關鍵影格。
        var sectionStart = new DateTime(Start.Year, Start.Month, Start.Day, Start.Hour, Start.Minute, Start.Second, 0, DateTimeKind.Utc);
        var segment = new QctekPlaybackSegment(
            0, sectionStart.AddMilliseconds(675), @"C:\rec\a.mp4",
            FrameTimes: Every(0.1, 201), KeyframeTimes: [0.7, 1.2, 10.0]);

        var anchor = QctekFrameAnchor.Resolve(segment, seekSeconds: 0, fromUtc: sectionStart);

        Assert.Equal(segment.StartUtc, anchor.BaseUtc);
        Assert.Equal(0.675, segment.StartUtc.Subtract(sectionStart).TotalSeconds, 6);
        Assert.Equal(7, anchor.FrameIndex);
        Assert.Equal(0.7, anchor.SeekSeconds, 6);
        Assert.True(
            Gate(anchor.BaseUtc.AddSeconds(anchor.SeekSeconds)) > Gate(sectionStart),
            "gate 必須比 stored 晚一整秒，毫秒較晚不算。");
    }

    private static int Gate(DateTime utc) => utc.Minute * 60 + utc.Second;

    [Fact]
    public void 跳轉落在關鍵影格之間時以落點後那個關鍵影格起算()
    {
        // 落點 12.4 秒：ffmpeg 要從 20.0 秒的關鍵影格開始，-ss 也必須是 20.0 秒，
        // 索引才是 20.0 秒那一格（每 0.1 秒一格 → 第 200 格）。只改時戳不改 -ss 時，
        // 畫面還是 10 秒那一格而 OSD 寫 20 秒，QCC 又因為第一格早於目標而不 prime。
        var segment = new QctekPlaybackSegment(
            0, Start, @"C:\rec\a.mp4", FrameTimes: Every(0.1, 201), KeyframeTimes: [0.0, 10.0, 20.0]);

        var anchor = QctekFrameAnchor.Resolve(
            segment, seekSeconds: 12.4, fromUtc: Start.AddSeconds(12.4));

        Assert.Equal(Start, anchor.BaseUtc);
        Assert.Equal(200, anchor.FrameIndex);
        Assert.Equal(20.0, anchor.SeekSeconds);
        Assert.True(anchor.SeekSeconds > 12.4, "起點必須嚴格晚於 SEEKFILE 目標，QCC 才會 pre-roll。");
    }

    [Fact]
    public void 跳轉正好落在關鍵影格上時從下一個關鍵影格起算()
    {
        // 同一時刻也不行：QCC 的比較是嚴格小於，等於目標照樣只進 fallback。
        var segment = new QctekPlaybackSegment(
            0, Start, @"C:\rec\a.mp4", FrameTimes: Every(0.1, 201), KeyframeTimes: [0.0, 10.0, 20.0]);

        var anchor = QctekFrameAnchor.Resolve(
            segment, seekSeconds: 10.0, fromUtc: Start.AddSeconds(10.0));

        Assert.Equal(Start, anchor.BaseUtc);
        Assert.Equal(200, anchor.FrameIndex);
        Assert.Equal(20.0, anchor.SeekSeconds);
    }

    [Fact]
    public void 跳轉超過最後一個關鍵影格時標為不可prime讓呼叫端改播下一段()
    {
        // 本段最後一個 GOP 裡沒有更晚的關鍵影格。舊版退回「最後一個關鍵影格」還照送，
        // 那一格的時刻必定早於 SEEKFILE stored，QCC gate 永遠不通過（hook：
        // preRollPass=false → FALLBACK prime → 沒有 start → 其後 block1=0）。
        var segment = new QctekPlaybackSegment(
            0, Start, @"C:\rec\a.mp4", FrameTimes: Every(0.1, 201), KeyframeTimes: [0.0, 10.0, 20.0]);

        var anchor = QctekFrameAnchor.Resolve(
            segment, seekSeconds: 25.0, fromUtc: Start.AddSeconds(25));

        Assert.False(anchor.CanPrime, "本段沒有比落點更晚的關鍵影格，不能把落點前的畫面送給 QCC。");
        Assert.True(Gate(anchor.BaseUtc.AddSeconds(anchor.SeekSeconds)) <= Gate(Start.AddSeconds(25)));
    }

    [Fact]
    public void 落點落在段尾而最後一個關鍵影格早一秒時也標為不可prime()
    {
        // 2026-11-30 11:21 ch11 實測：SEEKFILE 1458000ms＝02:24:18，段
        // seg-021920959.mp4（02:19:20.959 起）最後一個關鍵影格在 296.466 秒＝02:24:17.425，
        // 段尾 299.999 秒。舊版把 17.425 當首幀送出，stored 是第 18 秒 → gate 失敗，
        // 第一格 b1=46 之後全是 b1=0。這種段必須整段略過，改播下一段 02:25:32。
        var start = new DateTime(2026, 11, 30, 2, 19, 20, 959, DateTimeKind.Utc);
        var times = new List<double>();
        for (var t = 0.0; t < 300; t += 0.067)
        {
            times.Add(Math.Round(t, 3));
        }
        times.Add(299.999);
        var segment = new QctekPlaybackSegment(
            0, start, @"D:\rec\seg-021920959.mp4", FrameTimes: times,
            KeyframeTimes: [256.466, 266.466, 276.466, 286.466, 296.466]);
        var from = new DateTime(2026, 11, 30, 2, 24, 18, 0, DateTimeKind.Utc);

        var anchor = QctekFrameAnchor.Resolve(
            segment, (from - start).TotalSeconds, from);

        Assert.False(anchor.CanPrime);
        Assert.True(Gate(start.AddSeconds(anchor.SeekSeconds)) <= Gate(from));
    }

    [Fact]
    public void 同一秒內毫秒較晚的關鍵影格不會被拿來prime()
    {
        // QCC 的 gate 只比較 min*60+sec（FUN_180002800 反編譯第 53 行），FRAM 的微秒
        // 不參與。Start 是 02:50:23.891Z：落點 0.8 秒＝24.691Z、0.9 秒關鍵影格＝
        // 24.791Z 雖然毫秒較晚，但 gate 看到的都是第 24 秒，只會進 fallback buffer。
        var segment = new QctekPlaybackSegment(
            0, Start, @"C:\rec\a.mp4", FrameTimes: Every(0.1, 201), KeyframeTimes: [0.9, 1.2, 10.0]);

        var anchor = QctekFrameAnchor.Resolve(
            segment, seekSeconds: 0.8, fromUtc: Start.AddSeconds(0.8));

        Assert.Equal(Start, anchor.BaseUtc);
        Assert.Equal(12, anchor.FrameIndex);
        Assert.Equal(1.2, anchor.SeekSeconds, 6);
        Assert.True(
            anchor.BaseUtc.AddSeconds(anchor.SeekSeconds).Second > Start.AddSeconds(0.8).Second,
            "gate 看到的整秒必須比 stored 大，毫秒較晚不夠。");
    }

    [Fact]
    public void 落點在第一個關鍵影格之前時從第一個可用的關鍵影格開始()
    {
        // 有些檔案的關鍵影格不在 0 秒（edit list／音訊領先）。ffmpeg 仍能跳到 1.2 秒的
        // 關鍵影格；1.0 秒那一格與 0.8 秒落點同在 02:50:24 這秒，QCC gate 會當相等，
        // 所以第一個可用的是 1.2 秒（下一秒），不是 1.0 秒。
        var segment = new QctekPlaybackSegment(
            0, Start, @"C:\rec\a.mp4", FrameTimes: Every(0.1, 201), KeyframeTimes: [1.0, 1.2, 10.0]);

        var anchor = QctekFrameAnchor.Resolve(
            segment, seekSeconds: 0.8, fromUtc: Start.AddSeconds(0.8));

        Assert.Equal(Start, anchor.BaseUtc);
        Assert.Equal(12, anchor.FrameIndex);
        Assert.Equal(1.2, anchor.SeekSeconds, 6);
    }

    [Fact]
    public void 跨分鐘時仍以分秒比較而不是只比秒()
    {
        // QCC 比的是 min*60+sec：02:50:59 的 3059 小於 02:51:00 的 3060，即使只比較
        // 「秒」會看到 0 < 59。若誤寫成只比 Second，跨分鐘的關鍵影格會被永遠跳過。
        var start = new DateTime(2026, 11, 29, 2, 50, 55, 900, DateTimeKind.Utc);
        var segment = new QctekPlaybackSegment(
            0, start, @"C:\rec\a.mp4", FrameTimes: Every(0.1, 201), KeyframeTimes: [3.3, 4.2]);
        var from = start.AddSeconds(3.2); // 02:50:59.100

        var anchor = QctekFrameAnchor.Resolve(segment, seekSeconds: 3.2, fromUtc: from);

        Assert.Equal(42, anchor.FrameIndex);
        Assert.Equal(4.2, anchor.SeekSeconds, 6);
        var gate = anchor.BaseUtc.AddSeconds(anchor.SeekSeconds);
        Assert.Equal(3060, gate.Minute * 60 + gate.Second);
    }

    [Fact]
    public void 沒有關鍵影格表時退回以落點為基準()
    {
        // 探測失敗（ffprobe 不在、檔案正在寫）：不知道 ffmpeg 從哪一格開始，只能維持
        // 舊口徑（基準＝落點、索引 0）。時刻最多差一個 GOP，但回放要能開起來。
        var segment = new QctekPlaybackSegment(
            0, Start, @"C:\rec\a.mp4", FrameTimes: Every(0.1, 201));

        var anchor = QctekFrameAnchor.Resolve(
            segment, seekSeconds: 12.4, fromUtc: Start.AddSeconds(12.4));

        Assert.Equal(Start.AddSeconds(12.4), anchor.BaseUtc);
        Assert.Equal(0, anchor.FrameIndex);
        Assert.Equal(12.4, anchor.SeekSeconds);
    }

    [Fact]
    public void 跳轉小於ss門檻時不跳轉()
    {
        // QctekSourceArguments 只在落點 ≥ 0.5 秒時才加 -ss；兩邊門檻不一致時
        // 「有跳轉但時戳當成沒跳轉」會讓整段時刻平移。
        var segment = new QctekPlaybackSegment(
            0, Start, @"C:\rec\a.mp4", FrameTimes: Every(0.1, 201), KeyframeTimes: [0.0, 10.0]);

        var anchor = QctekFrameAnchor.Resolve(
            segment, seekSeconds: QctekSourceArguments.SeekThresholdSeconds - 0.1,
            fromUtc: Start.AddSeconds(0.4));

        Assert.Equal(Start, anchor.BaseUtc);
        Assert.Equal(0, anchor.FrameIndex);
        Assert.Equal(QctekSourceArguments.SeekThresholdSeconds - 0.1, anchor.SeekSeconds);
    }

    // ── 續讀（正在錄的 tmp 段） ─────────────────────────────────────────────

    [Fact]
    public void 續讀從已送出時刻之前的最後一個關鍵影格重開而不是前進到下一個()
    {
        // 續讀不是跳轉：QCC 已經在播、解碼器已有參考影格。若沿用 Resolve 的「落點後
        // 第一個關鍵影格」，每寫完一個 GOP 就往前跳到下一個關鍵影格，等於每次續讀都
        // 丟掉 2–10 秒畫面（而檔案明明已經有那些內容）。落點只能是「最後一個 ≤ 目標的
        // 關鍵影格」，重播的舊影格由 FrameReader 依 lastSent 丟掉。
        var segment = new QctekPlaybackSegment(
            0, Start, @"C:\rec\a.mp4.tmp",
            FrameTimes: Every(0.1, 6), KeyframeTimes: [0.0, 0.2]);

        var anchor = QctekFrameAnchor.ResolveContinuation(segment, Start.AddSeconds(0.3));

        Assert.NotNull(anchor);
        Assert.Equal(Start, anchor.Value.BaseUtc);
        Assert.Equal(0.2, anchor.Value.SeekSeconds, 6);
        Assert.Equal(2, anchor.Value.FrameIndex);
        Assert.True(anchor.Value.CanPrime, "續讀不看 QCC 的 prime gate，QCC 已經在播了。");
    }

    [Fact]
    public void 一格都沒送過的tmp從檔頭續讀()
    {
        // tmp 之前只有檔頭、現在長出第一批影格：這條連線還沒送過任何一格，
        // 沒有「已送出的最後時刻」可以比較，直接從段首開始。
        var segment = new QctekPlaybackSegment(
            0, Start, @"C:\rec\a.mp4.tmp", FrameTimes: Every(0.1, 3));

        var anchor = QctekFrameAnchor.ResolveContinuation(segment, lastSentUtc: null);

        Assert.NotNull(anchor);
        Assert.Equal(Start, anchor.Value.BaseUtc);
        Assert.Equal(0, anchor.Value.FrameIndex);
        Assert.Equal(0, anchor.Value.SeekSeconds);
    }

    [Fact]
    public void 探測到的新影格都已經送過時不續讀()
    {
        // 檔案變大不代表新影格已經成形（moov 尾端、半個 fragment、探測快取）：
        // 重開只會輸出同一批影格，FrameReader 全部丟掉後又是 EOF，每一格 READFILE
        // 都白開一個 ffmpeg。——回 null 讓呼叫端沿用既有路徑，比空轉好。
        var segment = new QctekPlaybackSegment(
            0, Start, @"C:\rec\a.mp4.tmp",
            FrameTimes: Every(0.1, 5), KeyframeTimes: [0.0, 0.2]);

        Assert.Null(QctekFrameAnchor.ResolveContinuation(segment, Start.AddSeconds(0.4)));
    }

    [Fact]
    public void 沒有封包時刻表或關鍵影格表時不續讀()
    {
        // 不知道新影格從哪裡開始、也不知道該蓋哪個時刻，重開只會把已播過的畫面
        // 再送一次（內容倒退、時間戳卻往前跳）。比回 NO DATA 更糟，所以不猜。
        var noTimes = new QctekPlaybackSegment(0, Start, @"C:\rec\a.mp4.tmp");
        var noKeyframes = new QctekPlaybackSegment(
            0, Start, @"C:\rec\a.mp4.tmp", FrameTimes: Every(0.1, 5));

        Assert.Null(QctekFrameAnchor.ResolveContinuation(noTimes, Start.AddSeconds(0.2)));
        Assert.Null(QctekFrameAnchor.ResolveContinuation(noKeyframes, Start.AddSeconds(0.2)));
    }
}
