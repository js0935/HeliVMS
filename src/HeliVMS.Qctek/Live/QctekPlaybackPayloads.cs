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
    /// CATALOG 的回應 payload（0x314）：`"OK"`＋位移 0x10 起的<b>記錄數</b>（u32）＋
    /// 位移 0x14 起 32 筆、每筆 24 byte。QCC 的 <c>dvrProxy_pb::SendCatalogRequest</c>
    /// 讀 +0x10 當筆數（&lt;0x21），第 d 筆從 +0x14+d*0x18 取 24 byte，非 0 轉成
    /// callback 的 <c>u32[d]</c> bit h。
    /// <para>
    /// <b>記錄索引是頻道，不是「日」。</b>證據（REA QC_Server.dll 568c0ce2 的 CATALOG
    /// handler、QC_IPCAM_Aver.dll 13aaaaf5 的解析端）：伺服器端以「第 4 個參數/32」
    /// 取出 32 頻道群組物件後<b>恆回 0x20（32）</b>＋0x300 bytes；QCC 回放視窗在
    /// 7 個實測 session 全部只送 <c>CATALOG 年 月 日 0</c>（0=第一群）就用一次回應
    /// 填滿 12 列頻道 × 24 小時矩陣——若索引是「日」，一次請求永遠填不滿 12 列。
    /// 0x300 = 32×24 的唯一自洽讀法是「32 個頻道、各 24 小時」。
    /// </para>
    /// <para>
    /// <paramref name="channelHourMatrix"/> 的索引是 channel×24 + hour（32 頻道）；
    /// 超過 768 的部分忽略，不足的補 0。
    /// </para>
    /// </summary>
    public static byte[] Catalog(IReadOnlyList<byte> channelHourMatrix)
    {
        var payload = new byte[0x314];
        payload[0] = (byte)'O';
        payload[1] = (byte)'K';

        // 恆回 32 筆（=參考伺服器 0x20）：QCC 以筆數決定 callback 的 u32 陣列長度，
        // 記錄索引 d 對應頻道 d。必須用 AsSpan：payload 是陣列，`payload[0x10..]`
        // 的 Range 切片會產生副本——寫進副本、原陣列不動，是靜默 no-op
        // （AGENTS 的 byte[] Range 教訓）。
        BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(0x10), 0x20);
        for (var c = 0; c < 32; c++)
        {
            var source = c * 24;
            for (var h = 0; h < 24; h++)
            {
                var index = source + h;
                if (index < channelHourMatrix.Count)
                {
                    payload[0x14 + c * 0x18 + h] = channelHourMatrix[index];
                }
            }
        }

        return payload;
    }

    /// <summary>
    /// OPENFILE／OPENSECOND 的成功回應（raw）：`"OK n1 n2 n3 n4 \0"`（含 NUL 一起寫出）。
    /// <para>
    /// <b>四個數字是兩個 Windows FILETIME（100ns，1601 起）的高低 u32，十進位</b>
    /// （REA QC_Server.dll x64 568c0ce2 的 OPENFILE handler：x86 版組譯 FUN_10009ee0
    /// 的 sprintf 推入順序為 %u#1=ft1_hi、#2=ft1_lo、#3=ft2_hi、#4=ft2_lo；ft =
    /// (要求的整點 UTC 秒 ＋ 分鐘偏移 × 60 ＋ 0x2b6109100) × 10^7）。QCC 的
    /// parserFileInfo 把 token1→+4、token2→+0 組回 u64——ft1＝可播範圍起點（該小時
    /// 第一個有錄影的**整分鐘**，沒有秒/毫秒）、ft2＝範圍終點（過去小時＝第 59 分、
    /// 當前小時＝現在），用戶端的 SEEKFILE ms 與播放時間軸都以這對值為基準。
    /// **ft1 不能回填段的精確起點**：QC_RM_Player.dll `FUN_180002800` 的預捲閘是
    /// `frameTime &lt; ft1`（嚴格小於），相等時不啟動，第一格關鍵影格送出去也黑畫面，
    /// 客戶端約 6 秒後關連線（`access_remote.cpp(L:75)`）。
    /// </para>
    /// </summary>
    public static byte[] OpenFileOk(long rangeStartFileTime, long rangeEndFileTime)
    {
        static uint High(long fileTime) => (uint)(fileTime >> 32);
        static uint Low(long fileTime) => (uint)(fileTime & 0xffffffff);
        return Encoding.ASCII.GetBytes(
            $"OK {High(rangeStartFileTime)} {Low(rangeStartFileTime)} {High(rangeEndFileTime)} {Low(rangeEndFileTime)} \0");
    }
}
