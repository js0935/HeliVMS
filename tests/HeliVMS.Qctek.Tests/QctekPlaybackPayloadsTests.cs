using System.Buffers.Binary;
using System.Text;
using HeliVMS.Qctek.Live;
using Xunit;

namespace HeliVMS.Qctek.Tests;

/// <summary>
/// 回放查詢回應 payload 的版型（QCC 端解析器的逐欄位對映）。
/// 釘的是<b>位移與總長</b>：MONTH_DATE 的月曆在 payload+0x10（12 個 u32 的
/// MONTHDAYSTATE）、CATALOG 的天數在 +0x10、小時矩陣在 +0x14（每個 u32 一天、
/// 從查詢日開始）、OPENFILE 是 raw 且以 NUL 結尾——任何一個位移錯了，QCC 端讀到的
/// 就是別的欄位，症狀是「月曆全空／目錄全空」，日誌乾淨。
/// </summary>
public sealed class QctekPlaybackPayloadsTests
{
    [Fact]
    public void MonthDate的月曆旗標是0x10起的12個DWORD點陣圖()
    {
        var days = new bool[31];
        days[0] = true;   // 1 日 → bit0
        days[1] = true;   // 2 日 → bit1
        days[30] = true;  // 31 日 → bit30

        var payload = QctekPlaybackPayloads.MonthDate(days);

        Assert.Equal(0x40, payload.Length);
        Assert.Equal("OK", Encoding.ASCII.GetString(payload, 0, 2));
        // 真機 QCC 的 callback 是 0x30 bytes，直接交給 CMonthCalCtrl::SetDayState；
        // 一個 byte-per-day 的回應會被讀成 u32，1 日與 2 日變成 0x00000101。
        Assert.Equal(0x4000_0003u, BinaryPrimitives.ReadUInt32LittleEndian(payload.AsSpan(0x10)));
        Assert.Equal(0u, BinaryPrimitives.ReadUInt32LittleEndian(payload.AsSpan(0x14)));
    }

    [Fact]
    public void MonthDate第二個月的天寫在第二個DWORD()
    {
        var days = new bool[40];
        days[31] = true; // 第二個月的 1 日

        var payload = QctekPlaybackPayloads.MonthDate(days);

        Assert.Equal(0u, BinaryPrimitives.ReadUInt32LittleEndian(payload.AsSpan(0x10)));
        Assert.Equal(1u, BinaryPrimitives.ReadUInt32LittleEndian(payload.AsSpan(0x14)));
    }

    [Fact]
    public void MonthDate超過12個月的旗標不寫()
    {
        var days = new bool[12 * 31 + 5];
        Array.Fill(days, true);

        var payload = QctekPlaybackPayloads.MonthDate(days);

        Assert.Equal(0x40, payload.Length);
        Assert.Equal(0x7FFF_FFFFu, BinaryPrimitives.ReadUInt32LittleEndian(payload.AsSpan(0x10)));
        // 0x10 + 12*4 = 0x40 已超出 payload；多出來的月份沒有位置可寫也不可以越界。
        Assert.Equal(0x7FFF_FFFFu, BinaryPrimitives.ReadUInt32LittleEndian(payload.AsSpan(0x3c)));
    }

    [Fact]
    public void Catalog的0x10是記錄數0x20且0x14起每筆24位元組是該頻道的小時遮罩()
    {
        // QCC 的 dvrProxy_pb::SendCatalogRequest 把 payload+0x10 當「記錄數」（<0x21），
        // 第 d 筆讀 payload+0x14+d*0x18 的 24 個 byte，非 0 轉成 u32[d] 的 bit h，
        // 再 callback(u32[records], records*4)。記錄索引是頻道不是日：
        // 參考伺服器（QC_Server.dll 568c0ce2）恆回 0x20＋0x300 bytes＝32 頻道 × 24 小時，
        // 且 QCC 七個實測 session 全部只送 CATALOG 年 月 日 0 一次就填滿 12 列矩陣——
        // 索引若是「日」，一次請求永遠填不滿 12 列頻道（症狀：矩陣全空、日誌乾淨）。
        var matrix = new byte[768];
        matrix[1 * 24 + 13] = 7;    // 頻道 1 的 13 時
        matrix[11 * 24 + 0] = 9;    // 頻道 11 的 0 時

        var payload = QctekPlaybackPayloads.Catalog(matrix);

        Assert.Equal(0x314, payload.Length);
        Assert.Equal("OK", Encoding.ASCII.GetString(payload, 0, 2));
        // 恆 32 筆（=參考伺服器的 0x20）；QCC 用它決定 callback 的 u32 陣列長度。
        Assert.Equal(0x20u, BinaryPrimitives.ReadUInt32LittleEndian(payload.AsSpan(0x10)));
        Assert.Equal(7, payload[0x14 + 1 * 0x18 + 13]);  // 記錄 1 = 頻道 1
        Assert.Equal(9, payload[0x14 + 11 * 0x18 + 0]);  // 記錄 11 = 頻道 11
        // 沒有資料的頻道（含超出裝置頻道數的 12..31）必須是全零。
        Assert.All(payload.AsSpan(0x14 + 12 * 0x18).ToArray(), b => Assert.Equal(0, b));
    }

    [Fact]
    public void Catalog超過768格的資料不寫()
    {
        var matrix = new byte[800];
        Array.Fill(matrix, (byte)9);

        var payload = QctekPlaybackPayloads.Catalog(matrix);

        Assert.Equal(0x314, payload.Length);
        Assert.Equal(0x20u, BinaryPrimitives.ReadUInt32LittleEndian(payload.AsSpan(0x10)));
        Assert.Equal(9, payload[0x14 + 31 * 0x18 + 23]);
    }

    [Fact]
    public void Catalog不足768格的其餘頻道補零()
    {
        var matrix = new byte[24];   // 只有頻道 0 一列的資料
        matrix[5] = 3;

        var payload = QctekPlaybackPayloads.Catalog(matrix);

        Assert.Equal(0x20u, BinaryPrimitives.ReadUInt32LittleEndian(payload.AsSpan(0x10)));
        Assert.Equal(3, payload[0x14 + 5]);
        // 其餘 31 個頻道整列補零，不能把堆積未初始化的記憶體送出去。
        Assert.All(payload.AsSpan(0x14 + 0x18).ToArray(), b => Assert.Equal(0, b));
    }

    [Fact]
    public void OpenFileOk是raw格式且以NUL結尾且四個數字是兩個FILETIME高低字組()
    {
        // REA（QC_Server.dll x64 568c0ce2 的 OPENFILE handler、x86 a14b56f4 組譯）：
        // 回覆四個 %u 是「兩個 Windows FILETIME（100ns，1601 起）」的高低 u32：
        // ft1＝可播範圍起點（該小時第一個有錄影的分鐘）、ft2＝範圍終點（過去小時＝
        // 第 59 分、當前小時＝現在）。QCC 的 parserFileInfo 把 token1→+4、token2→+0
        // 組回 u64，SEEKFILE 的 ms 與播放時間軸都以它為基準——送「頻道/大小/Unix秒」
        // 等別的語意，QCC 的時間軸是垃圾（症狀：幀有送到、進度條會走、畫面全黑）。
        var start = new DateTimeOffset(2026, 11, 28, 11, 0, 0, TimeSpan.Zero).ToFileTime();
        var end = new DateTimeOffset(2026, 11, 28, 11, 41, 17, TimeSpan.Zero).ToFileTime();
        var wire = QctekPlaybackPayloads.OpenFileOk(start, end);

        var text = Encoding.ASCII.GetString(wire);
        Assert.EndsWith("\0", text, StringComparison.Ordinal);
        var numbers = text.TrimEnd('\0').Split(' ', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal("OK", numbers[0]);
        Assert.Equal(4, numbers.Length - 1);
        Assert.Equal((uint)((long)start >> 32), uint.Parse(numbers[1]));
        Assert.Equal((uint)((long)start & 0xffffffff), uint.Parse(numbers[2]));
        Assert.Equal((uint)((long)end >> 32), uint.Parse(numbers[3]));
        Assert.Equal((uint)((long)end & 0xffffffff), uint.Parse(numbers[4]));
    }

    [Fact]
    public void OpenFileOk的FILETIME拆成高低兩個十進位u32()
    {
        // FILETIME 的低字組可能大於 10^9——十進位 %u 逐字組輸出（不是整個 u64）。
        var start = new DateTimeOffset(2026, 11, 28, 11, 0, 0, TimeSpan.Zero).ToFileTime();
        var wire = QctekPlaybackPayloads.OpenFileOk(start, start);

        var numbers = Encoding.ASCII.GetString(wire).TrimEnd('\0').Split(' ', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal((uint)((long)start >> 32), uint.Parse(numbers[1]));
        Assert.Equal((uint)((long)start & 0xffffffff), uint.Parse(numbers[2]));
        Assert.Equal(numbers[1], numbers[3]);
        Assert.Equal(numbers[2], numbers[4]);
    }
}
