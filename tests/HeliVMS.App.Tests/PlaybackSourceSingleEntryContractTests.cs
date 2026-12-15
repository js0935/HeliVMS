using Xunit;

namespace HeliVMS.App.Tests;

/// <summary>
/// 回放來源抽象（2-1）的收口契約：<b>可播的段只有 <c>IPlaybackSource</c> 轉接器會去問索引</b>，
/// QCC 的整段命令迴圈只有交棒端（<c>NemoSessionLoop</c>）會啟動。
/// </summary>
/// <remarks>
/// <para>
/// 這條是 2-1 驗收條件的最後一句（「<c>IPlaybackSource</c> 之外沒有任何新程式碼直接呼叫
/// <c>SegmentRepository.ListByRange</c> 或 <c>QctekPlaybackSession</c>」）。它守的失效是
/// 「抽象做好了、新功能又走回舊路」：新增一個回放入口時直接 <c>_segments.ListByRange(</c> 最快，
/// 而那一刻本機與遠端又變回兩套程式——畫面上兩邊都播得出來，只有口徑慢慢漂移。
/// </para>
/// <para>
/// 事件與書籤的 <c>ListByRange</c> 不在這條規則裡（它們不是「可播的段」）：這裡只比對
/// <c>_segments.</c>／<c>segments.</c> 這兩個接頭，以及 <c>QctekPlaybackSession.RunSync(</c>。
/// </para>
/// </remarks>
public sealed class PlaybackSourceSingleEntryContractTests
{
    /// <summary>可播的段只有兩個轉接器會直接問索引（本機與遠端 HLS）。</summary>
    [Fact]
    public void 可播的段只有IPlaybackSource轉接器會問SegmentRepository()
    {
        string[] allowed =
        [
            "src/HeliVMS.Storage/SegmentRepository.cs",
            "src/HeliVMS.Storage/LocalPlaybackSource.cs",
            "src/HeliVMS.WebApi/HlsPlaybackSource.cs",
        ];

        var offenders = ScanSource(
            text => text.Contains("_segments.ListByRange(", StringComparison.Ordinal)
                    || text.Contains("segments.ListByRange(", StringComparison.Ordinal),
            allowed);

        Assert.True(
            offenders.Count == 0,
            "只有 IPlaybackSource 轉接器可以呼叫 SegmentRepository.ListByRange：" + string.Join("、", offenders));
    }

    /// <summary>QCC 回放的 <c>RunSync</c> 只有交棒端（<c>NemoSessionLoop</c>）會啟動；轉接器只搬運。</summary>
    [Fact]
    public void QCC回放迴圈只有交棒端會啟動()
    {
        var offenders = ScanSource(
            text => text.Contains("QctekPlaybackSession.RunSync(", StringComparison.Ordinal),
            ["src/HeliVMS.Qctek/Nemo/NemoSessionLoop.cs"]);

        Assert.True(
            offenders.Count == 0,
            "QctekPlaybackSession.RunSync 只能由 NemoSessionLoop 啟動：" + string.Join("、", offenders));
    }

    /// <summary>
    /// Web 回放的三個端點（區段清單、HLS 播放清單、時間軸）都走 <c>HlsPlaybackSource</c>（2-1e）：
    /// 端點不再自己呼叫 <c>ListPlayableByRange</c>／對帳器——「哪些段能播」只有來源轉接器一份口徑。
    /// </summary>
    [Fact]
    public void Web回放端點只透過HlsPlaybackSource列段()
    {
        var code = SourceContract.Read("src/HeliVMS.WebApi/ApiEndpoints.cs");

        foreach (var handler in new[] { "HandleRecordingSegments", "HandleStreamPlaylist", "HandleRecordingTimeline" })
        {
            var body = SourceContract.BodyOf(code, handler);
            Assert.NotEqual(string.Empty, body);
            Assert.Contains("new HlsPlaybackSource(", body);
            Assert.DoesNotContain("ListPlayableByRange(", body);
            Assert.DoesNotContain("VerifyExisting(", body);
        }
    }

    private static List<string> ScanSource(Func<string, bool> predicate, string[] allowed)
    {
        var root = SourceContract.RepoRoot();
        var src = Path.Combine(root, "src");
        var offenders = new List<string>();
        foreach (var file in Directory.EnumerateFiles(src, "*.cs", SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(root, file).Replace('\\', '/');
            if (relative.Contains("/bin/", StringComparison.Ordinal)
                || relative.Contains("/obj/", StringComparison.Ordinal)
                || allowed.Contains(relative, StringComparer.OrdinalIgnoreCase))
            {
                continue;
            }

            if (predicate(File.ReadAllText(file)))
            {
                offenders.Add(relative);
            }
        }

        return offenders;
    }
}
