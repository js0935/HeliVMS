using HeliVMS.Qctek.Live;

namespace HeliVMS.Qctek.Tests;

/// <summary>
/// 遠端回放跳轉的起點換算：ffmpeg 的 <c>-ss</c> 實際從「落點前最後一個關鍵影格」開始，
/// 時戳因此不能以跳轉目標為基準。
/// </summary>
/// <remarks>
/// 這是一條純函式，但錯了在畫面上只表現為「QCC 全黑」——兩邊日誌只有
/// <c>access_remote.cpp(L:75) program fail!</c>。實測（2026-11-29，
/// <c>攝影機07\20261129\02\seg-025023891.mp4</c>，4499 封包／30 個關鍵影格、GOP≈10 秒）：
/// <c>-ss 256.1</c> 的輸出是 749 個封包＝「封包總數 − 落點前最後一個關鍵影格的索引
/// （250.130222）」，而不是從落點裁切的 659 個。時戳以落點為基準時第一格恰好等於
/// SEEKFILE 目標，QCC 的預捲要求「更早的一格」才啟動，於是永遠起不來。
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
    }

    [Fact]
    public void 跳轉落在關鍵影格之間時以落點前那個關鍵影格起算()
    {
        // 落點 12.4 秒：ffmpeg 從 10.0 秒的關鍵影格開始輸出，索引是 10.0 秒那一格
        //（每 0.1 秒一格 → 第 100 格），時戳基準仍是段起點。
        var segment = new QctekPlaybackSegment(
            0, Start, @"C:\rec\a.mp4", FrameTimes: Every(0.1, 201), KeyframeTimes: [0.0, 10.0, 20.0]);

        var anchor = QctekFrameAnchor.Resolve(
            segment, seekSeconds: 12.4, fromUtc: Start.AddSeconds(12.4));

        Assert.Equal(Start, anchor.BaseUtc);
        Assert.Equal(100, anchor.FrameIndex);
    }

    [Fact]
    public void 跳轉正好落在關鍵影格上時從那一格起算()
    {
        // 落點與關鍵影格同一個時刻：-ss 的 BACKWARD 語意落在「≤ 落點」的最後一格，
        // 也就是它自己，不是前一個。
        var segment = new QctekPlaybackSegment(
            0, Start, @"C:\rec\a.mp4", FrameTimes: Every(0.1, 201), KeyframeTimes: [0.0, 10.0, 20.0]);

        var anchor = QctekFrameAnchor.Resolve(
            segment, seekSeconds: 10.0, fromUtc: Start.AddSeconds(10.0));

        Assert.Equal(Start, anchor.BaseUtc);
        Assert.Equal(100, anchor.FrameIndex);
    }

    [Fact]
    public void 跳轉超過最後一個關鍵影格時從最後一個關鍵影格起算()
    {
        var segment = new QctekPlaybackSegment(
            0, Start, @"C:\rec\a.mp4", FrameTimes: Every(0.1, 201), KeyframeTimes: [0.0, 10.0, 20.0]);

        var anchor = QctekFrameAnchor.Resolve(
            segment, seekSeconds: 25.0, fromUtc: Start.AddSeconds(25));

        Assert.Equal(Start, anchor.BaseUtc);
        Assert.Equal(200, anchor.FrameIndex);
    }

    [Fact]
    public void 落點在第一個關鍵影格之前時從段首開始()
    {
        // 有些檔案的關鍵影格不在 0 秒（edit list／音訊領先）。ffmpeg 沒有更早的關鍵影格
        // 可退，就從檔案開頭播；索引 0 與基準＝段起點才是實際輸出。
        var segment = new QctekPlaybackSegment(
            0, Start, @"C:\rec\a.mp4", FrameTimes: Every(0.1, 201), KeyframeTimes: [1.0, 10.0]);

        var anchor = QctekFrameAnchor.Resolve(
            segment, seekSeconds: 0.8, fromUtc: Start.AddSeconds(0.8));

        Assert.Equal(Start, anchor.BaseUtc);
        Assert.Equal(0, anchor.FrameIndex);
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
    }
}
