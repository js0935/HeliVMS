namespace HeliVMS.Qctek.Live;

/// <summary>
/// 一段可供 QCC 遠端回放的錄影段（由裝置端實作從段索引查詢）。
/// </summary>
/// <param name="ChannelIndex">QCV8001 的 0-based 頻道號。</param>
/// <param name="StartUtc">段開始（UTC）——回放 FRAM 時戳的基準（錄影時刻）。</param>
/// <param name="FilePath">錄影檔路徑（MP4，H.264）。</param>
/// <param name="SizeBytes">檔案大小（OPENFILE 的檔案資訊用；未知回 0）。</param>
/// <param name="DurationSeconds">
/// 段的<b>實際</b>長度（秒）。段播完後下一段從這裡接，而不是從固定的 5 分鐘；
/// 0＝未知（退回舊的 300 秒假設）。分段長度可設 5–600 秒，硬寫 5 分鐘會在設定為
/// 60 秒時跳過四分鐘的錄影。
/// </param>
/// <param name="FrameTimes">
/// 檔案自己的封包時間戳（秒，從檔案起點算），由裝置端以 ffprobe 讀出並快取。
/// 空清單或 null＝讀不到（ffprobe 不在、檔案壞掉），FRAM 時戳退回「影格序號 × 33ms」。
/// </param>
/// <param name="KeyframeTimes">
/// 檔案關鍵影格的封包時間戳（秒，升冪），同樣由裝置端探測並快取。SEEKFILE 之後
/// ffmpeg 的 <c>-ss</c> 從「落點前最後一個關鍵影格」開始輸出，FRAM 時戳因此要用
/// 那一格的檔案時間起算（見 <see cref="QctekFrameAnchor"/>）。null／空＝沒有這份資訊，
/// 跳轉後退回「以落點為基準」的舊口徑。
/// </param>
public sealed record QctekPlaybackSegment(
    int ChannelIndex,
    DateTime StartUtc,
    string FilePath,
    long SizeBytes = 0,
    double DurationSeconds = 0,
    IReadOnlyList<double>? FrameTimes = null,
    IReadOnlyList<double>? KeyframeTimes = null)
{
    /// <summary>
    /// 這一段還在寫入（錄影端先寫 <c>正式檔名 + ".tmp"</c>，收尾成功才改名）。
    /// </summary>
    /// <remarks>
    /// 讀到這種檔案的「目前尾巴」不代表播完了——它只是「現在寫到這裡」。
    /// <see cref="QctekPlaybackSession"/> 靠這個屬性決定段讀完時要不要等檔案長大再續讀，
    /// 而不是回 <c>NO DATA</c>（QCC 的讀檔器把 <c>NO DATA</c> 當成讀檔失敗，
    /// <c>access_remote.cpp(L:536) program fail!</c>，畫面就停住）。
    /// </remarks>
    public bool IsTemporary => FilePath.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase);
}
