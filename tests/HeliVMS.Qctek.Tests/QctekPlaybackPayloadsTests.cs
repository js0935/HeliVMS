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
    public void Catalog的0x10是天數且0x14起是從查詢日開始的24位元組小時遮罩()
    {
        // QCC 的 dvrProxy_pb::SendCatalogRequest 把 payload+0x10 當「天數」（<0x21），
        // 第 d 天讀 payload+0x14+d*0x18 的 24 個 byte，非 0 轉成 u32[d] 的 bit h，
        // 再 callback(u32[dayCount], dayCount*4)。callback 的索引 d 對應「查詢日+d」，
        // 所以矩陣必須從查詢日那一格開始——寫成 day=5 或從 1 日開始都會讓 5 日的小時
        // 落到 26 日，QCC 的時段清單永遠是空的（日誌乾淨）。
        var matrix = new byte[768];
        matrix[(5 - 1) * 24 + 13] = 7;   // 5 日 13 時
        matrix[(6 - 1) * 24 + 0] = 9;    // 6 日 0 時

        var payload = QctekPlaybackPayloads.Catalog(matrix, day: 5, daysInMonth: 30);

        Assert.Equal(0x314, payload.Length);
        Assert.Equal("OK", Encoding.ASCII.GetString(payload, 0, 2));
        // 5 日到月底共 26 天；QCC 用它決定 callback 的 u32 陣列長度。
        Assert.Equal(26u, BinaryPrimitives.ReadUInt32LittleEndian(payload.AsSpan(0x10)));
        Assert.Equal(7, payload[0x14 + 0 * 0x18 + 13]); // 索引 0 = 5 日
        Assert.Equal(9, payload[0x14 + 1 * 0x18 + 0]);  // 索引 1 = 6 日
        // 超過天數的範圍不能帶到別的月份的資料。
        Assert.All(payload.AsSpan(0x14 + 26 * 0x18).ToArray(), b => Assert.Equal(0, b));
    }

    [Fact]
    public void Catalog查月底最後一天時只回一天()
    {
        var matrix = new byte[768];
        matrix[(31 - 1) * 24 + 5] = 3;

        var payload = QctekPlaybackPayloads.Catalog(matrix, day: 31, daysInMonth: 31);

        Assert.Equal(1u, BinaryPrimitives.ReadUInt32LittleEndian(payload.AsSpan(0x10)));
        Assert.Equal(3, payload[0x14 + 5]);
    }

    [Fact]
    public void Catalog查詢日超出月份時回零天而不是負數()
    {
        var payload = QctekPlaybackPayloads.Catalog(new byte[768], day: 32, daysInMonth: 31);

        Assert.Equal(0u, BinaryPrimitives.ReadUInt32LittleEndian(payload.AsSpan(0x10)));
    }

    [Fact]
    public void Catalog超過768格的資料不寫()
    {
        var matrix = new byte[800];
        Array.Fill(matrix, (byte)9);

        var payload = QctekPlaybackPayloads.Catalog(matrix, day: 1, daysInMonth: 32);

        Assert.Equal(0x314, payload.Length);
        Assert.Equal(32u, BinaryPrimitives.ReadUInt32LittleEndian(payload.AsSpan(0x10)));
        Assert.Equal(9, payload[0x14 + 31 * 0x18 + 23]);
    }

    [Fact]
    public void OpenFileOk是raw格式且以NUL結尾()
    {
        var wire = QctekPlaybackPayloads.OpenFileOk(channelIndex: 0, fileSizeBytes: 12345, startUnixSeconds: 1794274281);

        // parserFileInfo 把四個數字填進 __PB_FILE_INFO；頻道是 1-based。
        Assert.Equal("OK 1 12345 1794274281 0 \0", Encoding.ASCII.GetString(wire));
        Assert.EndsWith("\0", Encoding.ASCII.GetString(wire), StringComparison.Ordinal);
    }

    [Fact]
    public void OpenFileOk的頻道從1起算()
    {
        var wire = QctekPlaybackPayloads.OpenFileOk(channelIndex: 6, fileSizeBytes: 1, startUnixSeconds: 0);

        Assert.StartsWith("OK 7 ", Encoding.ASCII.GetString(wire), StringComparison.Ordinal);
    }
}
