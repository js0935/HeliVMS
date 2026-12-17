using System;

namespace HeliVMS.Shared;

/// <summary>
/// QCC 遠端回放是否能把一筆 <c>tmp</c>（正在錄／尚未收尾）段當成可播來源。
/// </summary>
public static class QctekPlaybackSegmentVisibility
{
    /// <summary>
    /// <c>BeginSegment</c> 會在 ffmpeg 開檔前先寫索引列，崩潰或磁碟問題則可能留下永遠
    /// 沒有檔案的 <c>tmp</c> 列。只因為索引有列就對 <c>OPENFILE</c> 回 OK，QCC 會在
    /// Engineering 端記 <c>access_remote.cpp(L:536) program fail!</c>，畫面仍是黑的。
    /// 檔案還沒出現時回 FAIL 是誠實也比「開檔成功再回 NO DATA」好。
    /// </summary>
    /// <param name="startUtc">段的起播時刻。</param>
    /// <param name="nowUtc">目前時刻，用來擋掉時鐘校正造成的未來段。</param>
    /// <param name="fileExists">呼叫端檢查過的檔案存在與否。</param>
    public static bool CanExposeTemporary(DateTime startUtc, DateTime nowUtc, bool fileExists)
        => fileExists && startUtc <= nowUtc;

    /// <summary>
    /// 從索引裡記的正式檔路徑找出 <c>tmp</c> 列真正能讀的檔案。
    /// </summary>
    /// <remarks>
    /// <para>
    /// <c>SegmentRecorder.BeginSegment</c> 把正式檔路徑寫進索引，但 ffmpeg 先寫
    /// <c>formalPath + ".tmp"</c>，成功收尾才改名。只看正式檔路徑會把每一個正在錄的段
    /// 誤判成缺檔，QCC 點「當下小時」就永遠沒有 FRAM——與「索引有列但檔案從未出現」
    /// 的症狀在畫面上完全一樣，所以兩者必須分開。
    /// </para>
    /// <para>
    /// 暫存檔優先：它才是這個 <c>tmp</c> 列的來源；若只剩正式檔，代表改名已完成、
    /// 索引更新還沒跟上，這時讀正式檔是對的。兩者都沒有才回 <see langword="null"/>。
    /// </para>
    /// </remarks>
    public static string? ResolveTemporaryPath(string formalPath, bool temporaryExists, bool formalExists)
        => temporaryExists ? formalPath + ".tmp" : formalExists ? formalPath : null;

    /// <summary>
    /// tmp 檔最後寫入時刻離「現在」最多可落後多久，仍視為這段涵蓋至今。
    /// </summary>
    /// <remarks>
    /// ffmpeg 要等關鍵影格才落一個 fragment，現場量到內容落後牆鐘 10–21 秒，停滯段被
    /// 牆鐘上限硬砍是 330 秒；寬限蓋得過兩者，才不會讓「還活著但正在停滯」的段在當下
    /// 查詢時消失。同時 6 分鐘遠小於到後續段的小時級距離，停止成長的舊 tmp 不可能在
    /// 幾小時後還宣稱覆蓋現在。
    /// </remarks>
    public const int TemporaryWriteGraceSeconds = 360;

    /// <summary>
    /// 計算 tmp 段實際覆蓋的結束時刻：以檔案的 <c>LastWriteTimeUtc</c> 加寬限為準，
    /// 不是無條件用 <c>nowUtc</c>。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 舊寫法把每一筆 tmp 的段尾都合成現在時刻。行程中途死亡留下的舊 tmp 列（現場
    /// 2026-12-17：ch02/ch03 的 <c>.tmp</c> mtime 停在 06:15 數小時）於是宣稱覆蓋到
    /// 10:00，而 <c>FindSegmentCovering</c> 對由舊至新的清單取 <c>FirstOrDefault</c>，
    /// 會命中這筆舊檔而不是當下正在錄的新 tmp——QCC 回放當下時段播到幾小時前的畫面。
    /// </para>
    /// <para>
    /// 讀不到 mtime（<paramref name="fileLastWriteUtc"/> 為 <see langword="null"/>）時
    /// 退回舊行為（段尾＝<paramref name="nowUtc"/>）：live 可播優先於清理，而且沒有
    /// mtime 就無從判斷新舊。剛起步的暫存段（start 等於或晚於現在）仍保留一秒，讓
    /// 「covering」判定成立。
    /// </para>
    /// </remarks>
    public static DateTime ResolveTemporaryEnd(
        DateTime startUtc, DateTime? fileLastWriteUtc, DateTime nowUtc)
    {
        var start = DateTime.SpecifyKind(startUtc, DateTimeKind.Utc);
        var now = DateTime.SpecifyKind(nowUtc, DateTimeKind.Utc);
        var floor = start.AddSeconds(1);
        if (fileLastWriteUtc is not { } lastWrite)
        {
            return now > floor ? now : floor;
        }

        var written = DateTime.SpecifyKind(lastWrite, DateTimeKind.Utc);
        var end = written.AddSeconds(TemporaryWriteGraceSeconds);
        if (end > now)
        {
            end = now;
        }

        return end > floor ? end : floor;
    }
}
