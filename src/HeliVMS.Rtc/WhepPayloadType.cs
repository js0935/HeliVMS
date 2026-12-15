using System.Globalization;

namespace HeliVMS.Rtc;

/// <summary>
/// 從 SDP answer 取出某條 m-line 真正協商到的 RTP payload type。
/// </summary>
/// <remarks>
/// <para>
/// 這是「網頁連得上卻永遠黑畫面」的根因之一的修正。我們原本送出的 RTP 固定用
/// <see cref="LiveEncodeOptions.PayloadType"/>（96，我們自己 offer 的編號），但
/// <b>payload type 是對端（瀏覽器）決定的</b>：Chrome 的 offer 用 102／108／116／41 表示各種
/// H.264 profile，SIPSorcery 產生的 answer 就沿用那些編號（本案是 <c>m=video … 102 …</c>）。
/// 於是我們把 H.264 的位元流標成 96 送出去，而 96 在 Chrome 自己的 offer 裡是 <b>VP8</b>：
/// Chrome 把收到的封包交給 VP8 解碼器，一張都解不出來（<c>framesDecoded=0</c>、
/// <c>keyFramesDecoded=0</c>、<c>pliCount</c> 每輪都在要關鍵影格），畫面永遠是黑的，
/// 而日誌與 ICE／DTLS 狀態全部正常——正是最難查的那一種。
/// </para>
/// <para>
/// 音訊（Opus）走同一條規則：Chrome 的 offer 裡 Opus 常見是 111，但那是對端的選擇，
/// 我們不能假設；而 <c>m=audio 0</c>（被拒絕的 m-line）代表對端根本不要音訊，
/// 這時要回 <c>null</c> 讓呼叫端知道「不要送音訊」，不是退回某個預設編號。
/// </para>
/// <para>
/// 抽成純函式是因為它只依賴一段字串，必須能用「真實抓下來的 answer」逐字驗證：
/// 這個 bug 的形狀是「兩個數字不一致」，而兩邊各自看都合理。
/// </para>
/// </remarks>
public static class WhepPayloadType
{
    /// <summary>
    /// 找出 answer 裡視訊 m-line 中屬於 H.264 的 payload type；找不到時回 <c>null</c>
    /// （呼叫端應退回自己的常數，維持舊行為而不是送一個不存在的編號）。
    /// </summary>
    /// <param name="answerSdp">SDP answer（<c>m=video</c> 與 <c>a=rtpmap</c> 都在同一份字串裡）。</param>
    public static int? FromAnswerSdp(string? answerSdp) => FromAnswerSdp(answerSdp, "video", "H264");

    /// <summary>
    /// 這份 SDP（offer 或 answer）有沒有某個媒體的 m-line，且沒有被拒絕（埠不為 0）。
    /// </summary>
    /// <remarks>
    /// 用途：offer 裡沒有 audio m-line 的用戶端不能收到多出 m=audio 的 answer——
    /// RFC 3264 要求 answer 的 m-line 數量與 offer 一致，多出來的那一條會讓瀏覽器
    /// 拒絕整份 answer（症狀是連視訊都連不上）。
    /// </remarks>
    public static bool OffersMedia(string? sdp, string mediaType)
    {
        if (string.IsNullOrWhiteSpace(sdp) || string.IsNullOrWhiteSpace(mediaType))
        {
            return false;
        }

        foreach (var raw in sdp.Split('\n'))
        {
            var line = raw.Trim();
            if (!line.StartsWith("m=" + mediaType + " ", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            return parts.Length >= 2 && parts[1] != "0";
        }

        return false;
    }

    /// <summary>
    /// 找出 answer 裡指定媒體 m-line 中屬於指定編碼的 payload type。
    /// </summary>
    /// <param name="answerSdp">SDP answer。</param>
    /// <param name="mediaType">媒體類型：<c>video</c> 或 <c>audio</c>。</param>
    /// <param name="codecName">編碼名稱（<c>rtpmap</c> 的編碼欄）：<c>H264</c>、<c>opus</c>。</param>
    /// <returns>
    /// 協商到的編號；沒有該 m-line、該 m-line 的埠為 0（對端拒絕）、或完全沒有對應編碼時回 <c>null</c>。
    /// </returns>
    public static int? FromAnswerSdp(string? answerSdp, string mediaType, string codecName)
    {
        if (string.IsNullOrWhiteSpace(answerSdp) || string.IsNullOrWhiteSpace(mediaType) || string.IsNullOrWhiteSpace(codecName))
        {
            return null;
        }

        var lines = answerSdp.Split('\n');
        var payloads = new List<int>();
        var matching = new HashSet<int>();
        var inMedia = false;
        var seenMedia = false;

        foreach (var raw in lines)
        {
            var line = raw.Trim();
            if (line.StartsWith("m=", StringComparison.Ordinal))
            {
                // 只認第一條指定類型的 m-line：本系統每個媒體類型只有一條。
                // 已經看過一次就停在它，避免後面的 m-line 把 rtpmap 混進來。
                inMedia = !seenMedia && line.StartsWith("m=" + mediaType + " ", StringComparison.OrdinalIgnoreCase);
                if (inMedia)
                {
                    seenMedia = true;

                    // m=<media> <port> <proto> <fmt> …：前三個欄位是埠號與協定，不是 payload type
                    // （把埠號 9 當成編號，送出去的就是一個沒協商過的編號——又是一次黑畫面）。
                    var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                    if (parts.Length >= 2 && parts[1] == "0")
                    {
                        // 埠 0＝這一條 m-line 被拒絕（例如舊瀏覽器沒要求音訊）。
                        return null;
                    }

                    for (var i = 3; i < parts.Length; i++)
                    {
                        if (int.TryParse(parts[i], NumberStyles.Integer, CultureInfo.InvariantCulture, out var pt)
                            && pt is > 0 and < 128)
                        {
                            payloads.Add(pt);
                        }
                    }

                    if (payloads.Count == 0)
                    {
                        return null;
                    }
                }

                continue;
            }

            if (!inMedia || !line.StartsWith("a=rtpmap:", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            // a=rtpmap:102 H264/90000 ／ a=rtpmap:111 opus/48000/2
            var rest = line["a=rtpmap:".Length..].Trim();
            var space = rest.IndexOf(' ');
            if (space <= 0)
            {
                continue;
            }

            if (int.TryParse(rest[..space], NumberStyles.Integer, CultureInfo.InvariantCulture, out var mapped)
                && rest[(space + 1)..].StartsWith(codecName, StringComparison.OrdinalIgnoreCase))
            {
                matching.Add(mapped);
            }
        }

        // 依 m-line 的**順序**取第一個屬於指定編碼的編號：那個順序是對端的偏好，
        // 而編號本身的大小沒有意義（Chrome 的 H.264 偏好 102 排在 41 前面，41 才是最小）。
        // answer 的第一個編號不是指定編碼時（對端把別的格式排前面），拿它來送會把位元流
        // 標成那個格式——同一個黑畫面，只是換一個方向錯。
        foreach (var payload in payloads)
        {
            if (matching.Contains(payload))
            {
                return payload;
            }
        }

        // 有 m-line 但沒有對應編碼：對視訊維持舊行為（回第一個編號），對音訊則不能——
        // 沒有 Opus 卻送 Opus 位元流沒有意義，呼叫端會因此不送音訊（見 WhepPeer.ForwardAudio）。
        return payloads.Count > 0 && string.Equals(mediaType, "video", StringComparison.OrdinalIgnoreCase)
            ? payloads[0]
            : null;
    }
}
