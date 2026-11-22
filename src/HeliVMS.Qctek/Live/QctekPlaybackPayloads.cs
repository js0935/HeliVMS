using System.Buffers.Binary;
using System.Text;

namespace HeliVMS.Qctek.Live;

/// <summary>
/// 回放查詢的 NEMO 回應 payload 組裝（QCC 端解析器的逐欄位對映）。
/// </summary>
public static class QctekPlaybackPayloads
{
    /// <summary>
    /// GET_MONTH_DATE 的回應 payload（0x40）：`"OK"`＋位移 0x10 起 12 個 u32 的
    /// MONTHDAYSTATE 點陣圖（第 n 個 DWORD＝第 n+1 個月，bit (day−1)＝該日有錄影）。
    /// QCC 的 dvrProxy_pb callback 把這 0x30 bytes 原樣交給 CMonthCalCtrl::SetDayState；
    /// 寫成 byte-per-day 會被當成 u32（1 日＋2 日 → 0x101），月曆永遠不亮。
    /// </summary>
    public static byte[] MonthDate(IReadOnlyList<bool> days)
    {
        var payload = new byte[0x40];
        payload[0] = (byte)'O';
        payload[1] = (byte)'K';
        // 一個月最多 31 天：flat 索引 d → 第 d/31 個月的第 d%31 天（bit）。
        for (var d = 0; d < days.Count && d < 12 * 31; d++)
        {
            if (!days[d])
            {
                continue;
            }

            var offset = 0x10 + d / 31 * 4;
            var word = BinaryPrimitives.ReadUInt32LittleEndian(payload.AsSpan(offset));
            BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(offset), word | (1u << (d % 31)));
        }

        return payload;
    }

    /// <summary>
    /// CATALOG 的回應 payload（0x314）：`"OK"`＋位移 0x10 起的<b>天數</b>（u32）＋
    /// 位移 0x14 起每天 24 byte 的小時矩陣。QCC 的 <c>dvrProxy_pb::SendCatalogRequest</c>
    /// 讀 +0x10 當天數（&lt;0x21），第 d 天從 +0x14+d*0x18 取 24 byte，非 0 轉成
    /// callback 的 <c>u32[d]</c> bit h；callback 索引 d 對應「查詢日+d」，所以矩陣必須從
    /// 查詢日那一格開始。把日別寫在 +0x10、或從 1 日開始抄矩陣，會讓查詢日的小時被
    /// QCC 當成別的天，症狀是時段清單全空、沒有任何錯誤訊息。
    /// <paramref name="hourMatrix"/> 的索引是 (day−1)×24 + hour（整月 32 天）。
    /// </summary>
    public static byte[] Catalog(IReadOnlyList<byte> hourMatrix, int day, int daysInMonth)
    {
        var payload = new byte[0x314];
        payload[0] = (byte)'O';
        payload[1] = (byte)'K';

        // 從查詢日到月底；QCC 的 callback 索引 0 就是查詢日。必須用 AsSpan：
        // payload 是陣列，`payload[0x10..]` 的 Range 切片會產生副本——寫進副本、
        // 原陣列不動，是靜默 no-op（AGENTS 的 byte[] Range 教訓）。
        var dayCount = Math.Clamp(daysInMonth - day + 1, 0, 32);
        BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(0x10), (uint)dayCount);
        for (var d = 0; d < dayCount; d++)
        {
            var source = (day - 1 + d) * 24;
            for (var h = 0; h < 24; h++)
            {
                var index = source + h;
                if (index < hourMatrix.Count)
                {
                    payload[0x14 + d * 0x18 + h] = hourMatrix[index];
                }
            }
        }

        return payload;
    }

    /// <summary>
    /// OPENFILE 的成功回應（raw）：`"OK d1 d2 d3 d4 \0"`——四個數字由 QCC 的
    /// parserFileInfo 填入 __PB_FILE_INFO（+4/+0/+0xc/+8）。參數語意待真機抓包
    /// 驗證；目前依回放進度需要給「頻道(1-based)、大小、起始秒、0」。
    /// </summary>
    public static byte[] OpenFileOk(int channelIndex, long fileSizeBytes, long startUnixSeconds)
        => Encoding.ASCII.GetBytes(
            $"OK {channelIndex + 1} {fileSizeBytes} {startUnixSeconds} 0 \0");
}
