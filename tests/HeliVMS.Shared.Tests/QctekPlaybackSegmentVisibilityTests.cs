using System;
using HeliVMS.Shared;
using Xunit;

namespace HeliVMS.Shared.Tests;

/// <summary>
/// QCC 遠端回放是否能把一筆 tmp（正在錄、索引還沒收尾）段交給 <c>OPENFILE</c>。
/// 索引先於檔案建立，所以「索引有列」與「ffmpeg 真的開得出檔案」不是同一件事。
/// </summary>
public class QctekPlaybackSegmentVisibilityTests
{
    private static readonly DateTime Now = new(2026, 11, 29, 1, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void 沒有檔案的暫存段不會被當成可回放來源()
    {
        // 現場證據（2026-11-29）：seg-005554887.mp4 不在磁碟上，索引 id=41228 仍是 tmp；
        // HeliVMS 回 OPENFILE OK 後只能回 NO DATA，QCC 同毫秒記 access_remote.cpp(L:536)。
        Assert.False(QctekPlaybackSegmentVisibility.CanExposeTemporary(
            Now.AddMinutes(-5), Now, fileExists: false));
    }

    [Fact]
    public void 正在錄且檔案已存在的暫存段仍可回放()
    {
        // 這條是 2026-11-28 18:07 的修復本身：QCC 點「當下小時」必須找得到正在寫的段，
        // 不能因為它是 tmp 就全部 FAIL。
        Assert.True(QctekPlaybackSegmentVisibility.CanExposeTemporary(
            Now.AddMinutes(-5), Now, fileExists: true));
    }

    [Fact]
    public void 時鐘校正造成的未來暫存段不會被回放()
    {
        Assert.False(QctekPlaybackSegmentVisibility.CanExposeTemporary(
            Now.AddMinutes(5), Now, fileExists: true));
    }

    [Fact]
    public void 正在錄的段會讀暫存檔而不是還不存在的正式檔()
    {
        // SegmentRecorder 把正式檔路徑寫進索引，ffmpeg 實際寫的是 formal + ".tmp"。
        // 只檢查 File.Exists(formal) 會把每一個當下小時的段都當成缺檔。
        var path = QctekPlaybackSegmentVisibility.ResolveTemporaryPath(
            @"D:\rec\seg-030000223.mp4", temporaryExists: true, formalExists: false);

        Assert.Equal(@"D:\rec\seg-030000223.mp4.tmp", path);
    }

    [Fact]
    public void 暫存檔與正式檔都在時仍以暫存檔為準()
    {
        // 正式檔可能是撞名留下的舊檔；tmp 列正在寫的才是這一列的內容。
        var path = QctekPlaybackSegmentVisibility.ResolveTemporaryPath(
            @"D:\rec\seg-030000223.mp4", temporaryExists: true, formalExists: true);

        Assert.Equal(@"D:\rec\seg-030000223.mp4.tmp", path);
    }

    [Fact]
    public void 改名完成但索引還是tmp時讀正式檔()
    {
        var path = QctekPlaybackSegmentVisibility.ResolveTemporaryPath(
            @"D:\rec\seg-030000223.mp4", temporaryExists: false, formalExists: true);

        Assert.Equal(@"D:\rec\seg-030000223.mp4", path);
    }

    [Fact]
    public void 兩個檔案都不在時沒有可回放的路徑()
    {
        Assert.Null(QctekPlaybackSegmentVisibility.ResolveTemporaryPath(
            @"D:\rec\seg-030000223.mp4", temporaryExists: false, formalExists: false));
    }

    [Fact]
    public void 正在寫的暫存段段尾仍是現在()
    {
        // 還活著的 tmp 檔 mtime 跟著 ffmpeg 寫入前進，段尾必須仍涵蓋到現在，
        // 否則 QCC 查當下時段會找不到正在錄的段（回到 2026-11-28 的「全部 FAIL」）。
        var start = Now.AddMinutes(-10);
        var lastWrite = Now.AddSeconds(-2);

        Assert.Equal(
            Now,
            QctekPlaybackSegmentVisibility.ResolveTemporaryEnd(start, lastWrite, Now));
    }

    [Fact]
    public void 停止成長的舊暫存段只覆蓋到最後寫入時刻加寬限()
    {
        // 現場 2026-12-17：ch02/ch03 的 .tmp mtime 停在 06:15，索引列還是 tmp。
        // 舊寫法段尾＝nowUtc，讓 06:10 的舊檔在 10:00 仍宣稱覆蓋現在，
        // FindSegmentCovering 先命中它而不是當下正在錄的新段。
        var start = new DateTime(2026, 12, 17, 6, 10, 4, DateTimeKind.Utc);
        var stopped = new DateTime(2026, 12, 17, 6, 15, 4, DateTimeKind.Utc);
        var now = new DateTime(2026, 12, 17, 10, 0, 0, DateTimeKind.Utc);

        var end = QctekPlaybackSegmentVisibility.ResolveTemporaryEnd(start, stopped, now);

        Assert.Equal(stopped.AddSeconds(QctekPlaybackSegmentVisibility.TemporaryWriteGraceSeconds), end);
        Assert.True(end <= now);
        // 幾小時後不能再被 FindSegmentCovering 當成涵蓋「現在」。
        Assert.False(end > now.AddHours(-1));
    }

    [Fact]
    public void 讀不到最後寫入時刻時段尾退回現在()
    {
        // 防毒鎖檔／磁碟瞬斷讓 stat 失敗時沒有依據判斷新舊：寧可保留 live 可播。
        Assert.Equal(
            Now,
            QctekPlaybackSegmentVisibility.ResolveTemporaryEnd(Now.AddMinutes(-5), null, Now));
    }

    [Fact]
    public void 剛起步或時間校正的暫存段仍至少保留一秒且不超過現在()
    {
        // 剛起步：start == now，沒有內容可播但仍要成立 covering；給一秒。
        Assert.Equal(
            Now.AddSeconds(1),
            QctekPlaybackSegmentVisibility.ResolveTemporaryEnd(Now, Now, Now));

        // mtime 在未來（時鐘校正）：段尾不得被推到現在之後。
        Assert.Equal(
            Now,
            QctekPlaybackSegmentVisibility.ResolveTemporaryEnd(
                Now.AddMinutes(-5), Now.AddMinutes(10), Now));

        // mtime 早於起點很多：仍以起點後一秒為下限。
        Assert.Equal(
            Now.AddMinutes(-5).AddSeconds(1),
            QctekPlaybackSegmentVisibility.ResolveTemporaryEnd(
                Now.AddMinutes(-5), Now.AddHours(-2), Now));
    }
}
