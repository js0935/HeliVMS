namespace HeliVMS.Qctek.Live;

/// <summary>
/// QCC 遠端回放要送多大：把解碼成本留在伺服器，而不是壓在舊 CMS 的十幾格上。
/// </summary>
/// <remarks>
/// <para>
/// <b>為什麼要有這個設定。</b>實測（2026-12-16，本機 127.0.0.1:5171，十格同時回放）：
/// 每一格每 45–50 秒只拉得到約 150 幀（10 秒的內容），其餘時間幾乎靜止——平均 2.8 幀/秒。
/// 同時間 <c>scripts/qcc-playback-probe.py</c> 以相同協定（每格獨立、READFILE→FRAM）
/// 拉同十格是穩定的 15.4 幀/秒、零停頓：<b>伺服器端沒有慢，慢的是 QCC 自己的解碼</b>。
/// 對照本 repo 量過的數字（<c>docs/PLAYBACK-PERFORMANCE.md</c> §2）：1080p 解碼＋色轉
/// 28.7 ms/幀，640×360 只要 3.5 ms/幀——十格 1080p 是 287 ms/輪＝3.5 幀/秒，
/// 與現場看到的 2.8 幀/秒同一個數量級；十格 640×360 是 35 ms/輪＝28 幀/秒，吃得下 15 幀/秒。
/// </para>
/// <para>
/// <b>為什麼是伺服器縮。</b>QCC 是 2024 年編的舊 CMS（<c>1.0.0.0049</c>），沒有地方調每格
/// 解碼尺寸；NEMO 的 <c>OPENSECOND</c> 也只帶頻道與時間，沒有「sub stream」可選。
/// 唯一能改的就是我們送出去的畫面大小。
/// </para>
/// <para>
/// <b>為什麼預設 288 而不是 0。</b>288（512×288）對 4×4 分割的一格（約 498×270）幾乎是原生解析度，
/// 十格同時播放實測 13–14 幀/秒；設 0 等於回到 1080p 直送，多分割回放又回到 2.8 幀/秒、
/// 每 10 秒卡 45 秒。要原畫質的人把值改成 0 即可（單格全螢幕時值得）。
/// </para>
/// </remarks>
public static class QctekPlaybackQuality
{
    /// <summary>設定鍵：QCC 遠端回放的輸出最大高度（像素）。0＝不縮小（原畫質）。</summary>
    public const string MaxHeightKey = "qctek.playback_max_height";

    /// <summary>沒設定時的最大高度：512×288（4×4 分割的一格約 498×270，幾乎原生；十格同時播放 13–14 幀/秒）。</summary>
    public const int DefaultMaxHeight = 288;

    /// <summary>
    /// 把設定字串解析成最大高度。空字串／看不懂的字串一律回預設值（<see cref="DefaultMaxHeight"/>）：
    /// 設定檔寫壞不該讓 QCC 回放突然掉回 1080p 或變成不縮小。
    /// </summary>
    public static int ResolveMaxHeight(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return DefaultMaxHeight;
        }

        return int.TryParse(raw.Trim(), System.Globalization.NumberStyles.Integer,
            System.Globalization.CultureInfo.InvariantCulture, out var value) && value >= 0
            ? value
            : DefaultMaxHeight;
    }
}
