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
}
