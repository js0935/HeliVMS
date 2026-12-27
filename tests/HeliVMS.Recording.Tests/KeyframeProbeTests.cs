using HeliVMS.Recording;
namespace HeliVMS.Recording.Tests;
/// <summary>
/// KeyframeProbe.Parse 的契約：ffprobe 的 packet CSV 轉成 (時間, 位元組位移) 列。
/// </summary>
/// <remarks>
    /// 解析與行程分開的理由：這裡不需要 ffprobe 也能跑，CI 沒裝 ffmpeg 時守衛仍然有效。
    /// 真正的端到端探測另有 <see cref="真實探測取得關鍵影格與位元組位移"/>。
    /// </remarks>
[Collection(RecordingIoCollection.Name)]
public sealed class KeyframeProbeTests
{
    [Fact]
    public void 只取含K旗標的封包並依時間排序()
    {
        var stdout = "0.000000,K__,512\n1.000000,__D,1024\n2.000000,K__,8192\n3.000000,____,9000\n";
        var rows = KeyframeProbe.Parse(stdout);
        Assert.Equal([0.0, 2.0], rows.Select(r => r.TimeSec).ToArray());
        Assert.Equal([512, 8192], rows.Select(r => r.MoofOffset).ToArray());
    }
    [Fact]
    public void 輸入順序打亂時仍依時間排序()
    {
        var stdout = "4.0,K,4096\n0.0,K,512\n2.0,K,2048\n";
        var rows = KeyframeProbe.Parse(stdout);
        Assert.Equal([0.0, 2.0, 4.0], rows.Select(r => r.TimeSec).ToArray());
    }
    /// <summary>
    /// 同一時刻出現兩列（重複資料）必須去重：segment_keyframes 對 (segment_id, time_sec)
    /// 有 UNIQUE 約束，重複列會讓 Replace 的整批插入交易失敗，整段索引都建不起來。
    /// </summary>
    [Fact]
    public void 同一時刻的重複列只保留第一筆()
    {
        var stdout = "1.0,K,1024\n1.0,K,2048\n2.0,K,4096\n";
        var rows = KeyframeProbe.Parse(stdout);
        Assert.Equal(2, rows.Count);
        Assert.Equal(1024, rows[0].MoofOffset);
        Assert.Equal(2.0, rows[1].TimeSec);
    }
    [Fact]
    public void 無法解析的列靜默跳過而不是讓整段失敗()
    {
        var stdout = "N/A,K,N/A\n0.5,K,256\nBROKEN_LINE\n\n2.5,__,3000\n1.5,K,1536\n";
        var rows = KeyframeProbe.Parse(stdout);
        Assert.Equal([0.5, 1.5], rows.Select(r => r.TimeSec).ToArray());
    }
    [Fact]
    public void 空輸出回空清單()
    {
        Assert.Empty(KeyframeProbe.Parse(string.Empty));
        Assert.Empty(KeyframeProbe.Parse("\n\n"));
    }

    [Fact]
    public void 零位移的怪值也會收進來()
    {
        var stdout = "0.000000,K,0\n";
        var rows = KeyframeProbe.Parse(stdout);
        Assert.Single(rows);
        Assert.Equal(0.0, rows[0].TimeSec);
        Assert.Equal(0, rows[0].MoofOffset);
    }

    /// <summary>
    /// 本機 ffprobe 8.0.1 的真實輸出順序：即使要求 <c>pts_time,flags,pos</c> 也照
    /// <c>pts_time,pos,flags</c> 列。舊解析器把整數位移當成 flags、把 <c>K__</c> 當成位移，
    /// 關鍵影格表因此永遠是空的——QCC 遠端回放跳轉後第一格等於跳轉目標，預捲閘不啟動，
    /// QCC 收到 FRAM 仍黑畫面且兩邊日誌乾淨。
    /// </summary>
    [Fact]
    public void ffprobe八的輸出順序是時間位移旗標()
    {
        var stdout = "0.000000,6334,K__\n0.609000,110628,___\n2.000000,8192,K__\n";
        var rows = KeyframeProbe.Parse(stdout);

        Assert.Equal([0.0, 2.0], rows.Select(r => r.TimeSec).ToArray());
        Assert.Equal([6334, 8192], rows.Select(r => r.MoofOffset).ToArray());
    }

    /// <summary>
    /// 唯一能抓到「解析器欄序與這台機器的 ffprobe 不一致」的守門：跑真的 ffprobe 探測
    /// 與 <see cref="SegmentRecorder"/> 同容器格式的 fMP4 片段。純字串測試可以各自正確，
    /// 但只有端到端才會發現 ffprobe 忽略 <c>-show_entries</c> 的欄序。
    /// </summary>
    [SkippableFact]
    public void 真實探測取得關鍵影格與位元組位移()
    {
        Skip.IfNot(
            RecordingVideoProbe.FfmpegAvailable && RecordingVideoProbe.Libx264Available,
            "ffmpeg/libx264 不在 PATH 上，略過真實探測。");

        var rows = KeyframeProbe.Probe(PlaybackClipFixture.Path);

        Assert.NotEmpty(rows);
        Assert.True(rows[0].TimeSec < 0.5, $"第一個關鍵影格在 {rows[0].TimeSec:0.###}s，不是段首。");
        Assert.Contains(rows, r => r.TimeSec is >= 1.0 and <= 2.0 && r.MoofOffset > 0);
        Assert.Equal(rows.Select(r => r.TimeSec).OrderBy(t => t), rows.Select(r => r.TimeSec));
    }

    /// <summary>
    /// 探測失敗一律回空清單而不是丟例外：關鍵影格只是時間軸的一層刻度，
    /// 探不到不該讓整個回放日載入失敗（§228）。
    /// </summary>
    [Fact]
    public void 檔案不存在時回空清單()
    {
        var missing = Path.Combine(Path.GetTempPath(), $"helivms-kf-missing-{Guid.NewGuid():N}.mp4");

        Assert.Empty(KeyframeProbe.Probe(missing, ffprobePath: "helivms-no-such-ffprobe.exe"));
    }

    [Fact]
    public void ffprobe不存在時回空清單而不是丟例外()
    {
        var path = Path.Combine(Path.GetTempPath(), $"helivms-kf-{Guid.NewGuid():N}.mp4");
        File.WriteAllBytes(path, [0, 1, 2, 3]);
        try
        {
            Assert.Empty(KeyframeProbe.Probe(path, ffprobePath: "helivms-no-such-ffprobe.exe"));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void ffprobe以非零結束時回空清單()
    {
        var system = Environment.SystemDirectory;
        var program = Path.Combine(system, "cmd.exe");
        if (!File.Exists(program))
        {
            return;
        }

        var path = Path.Combine(Path.GetTempPath(), $"helivms-kf-{Guid.NewGuid():N}.mp4");
        File.WriteAllBytes(path, [0, 1, 2, 3]);
        try
        {
            // cmd.exe 不認得 ffprobe 的參數 → 非零結束，探測結果必須是空清單。
            Assert.Empty(KeyframeProbe.Probe(path, ffprobePath: program));
        }
        finally
        {
            File.Delete(path);
        }
    }

}