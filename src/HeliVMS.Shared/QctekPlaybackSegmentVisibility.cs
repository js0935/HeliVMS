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
}
