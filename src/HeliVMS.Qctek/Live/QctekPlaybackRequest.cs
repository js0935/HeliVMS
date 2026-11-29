using System.Buffers.Binary;

namespace HeliVMS.Qctek.Live;

/// <summary>
/// QCC 遠端回放的查詢回應組裝與參數解析。
/// </summary>
/// <remarks>
/// <para>
/// 回應格式由 QCC 端的解析器（dvrProxy_pb::SendMonthDateRequest／SendCatalogRequest
/// 的 param_2==2 分支）還原：兩者都是 NEMO 框、payload 以 "OK" 開頭；MONTH_DATE 的
/// 月曆資料在 payload+0x10（48 bytes），CATALOG 的矩陣在 payload+0x14（32 天×24 小時，
/// 每 byte 一小時的錄影量）。
/// </para>
/// <para>
/// <b>參數解析</b>：三種已由證據確定的Forms，按順序比對：
/// <list type="number">
/// <item>新版回放搜尋對話框的六參數 <c>GET_MONTH_DATE 年 月 日 年 月 日</c>：
/// REA 反編譯 <c>dvrProxy_pb::GetMonthDate</c> 確認是兩個
/// <c>__MONTH_DATE_CONDITION</c>（u16 年、u8 月、u8 日）＝日期範圍，沒有頻道欄；
/// 月曆只回答起日那一個月（回應只有 31 天旗標）。</item>
/// <item>舊對話框的三參數 <c>GET_MONTH_DATE 頻道 年 月</c>（實機 2026-11-22 捕獲）。</item>
/// <item>其餘（CATALOG／OPENFILE）用寬鬆掃描：「≥1970 的是年、1–12 可為月、
/// 1–31 可為日、第一個非年數為頻道」，CATALOG 的年在前。</item>
/// </list>
/// 解析不出完整年月時回 null（呼叫端回 FAIL 語意的空回應）。順序很重要：寬鬆掃描
/// 放在最後，否則六參數裡的第二個年份會覆蓋第一個（實測查到 2027/11 空月曆）。
/// </para>
/// </remarks>
public static class QctekPlaybackRequest
{
    /// <summary>解析出的回放查詢條件。</summary>
    /// <param name="ChannelIndex">0-based 頻道號。</param>
    /// <param name="Year">西元年。</param>
    /// <param name="Month">月（1-12）。</param>
    /// <param name="Day">日（1-31；缺省 1）。</param>
    /// <param name="Hour">
    /// OPENSECOND 的第 5 個數字（實機 2026-11-22「立即回放」捕獲為 23）。舊的三參數
    /// 月曆查詢沒有這一欄，缺省 0；SEEKFILE 的 ms 基準證據指向這個小時的 00:00:00。
    /// </param>
    public sealed record PlaybackQuery(int ChannelIndex, int Year, int Month, int Day, int Hour = 0);

    /// <summary>從命令的數字參數解析（頻道、年、月、日）。解析不出年月回 null。</summary>
    public static PlaybackQuery? Parse(int[] numbers)
    {
        ArgumentNullException.ThrowIfNull(numbers);

        // 實機 2026-11-22 捕獲：QCC 送 "GET_MONTH_DATE 1 2026 11"，即「頻道 年 月」。
        // 舊的寬鬆掃描把開頭的 1 當成 1 月、11 當成 11 日、頻道歸 0，問到
        // 「第 0 路 2026 年 1 月」→ 月曆全空，QCC 沒有日期可選、清單與 OK 都是死的，
        // 而且兩邊日誌乾淨。年月緊接在第二、三欄時先按這個順序解（0 也是合法頻道）；
        // CATALOG/OPENFILE 的「年 月 日 頻道」不受影響（第二欄不是年）。
        if (numbers.Length >= 3 &&
            numbers[1] is >= 1970 and <= 2200 &&
            numbers[2] is >= 1 and <= 12 &&
            numbers[0] is >= 0 and <= 1024)
        {
            var monthDateDay = numbers.Length >= 4 && numbers[3] is >= 1 and <= 31
                ? numbers[3]
                : 1;
            // OPENSECOND 實捕 "OPENSECOND 0 2026 11 22 23 admin QCV8001_AUTH"：
            // 第 5 個數字是小時。只在 0–23 才認，避免把別的數字誤當小時。
            var hour = numbers.Length >= 5 && numbers[4] is >= 0 and <= 23
                ? numbers[4]
                : 0;
            return new PlaybackQuery(numbers[0], numbers[1], numbers[2], monthDateDay, hour);
        }

        // 新版回放搜尋對話框實捕 "GET_MONTH_DATE 2026 11 1 2027 3 1"。
        // REA 反編譯 QC_IPCAM_Aver.dll::dvrProxy_pb::GetMonthDate 證明六個 %u 是兩個
        // __MONTH_DATE_CONDITION（u16 年、u8 月、u8 日）＝日期範圍〔起, 訖〕，沒有頻道欄。
        // 月曆回應只有 31 天一格（見 QctekPlaybackPayloads.MonthDate），所以查的是
        // 起日那一個月；誤用第二個年份（寬鬆掃描會被 2027 覆蓋）就查到沒有錄影的月份，
        // QCC 沒有日期可選，回放清單與 OK 都是死的，兩邊日誌乾淨。
        // 下方的寬鬆掃描必須排在這個分支之後。
        if (numbers.Length >= 6 &&
            numbers[0] is >= 1970 and <= 2200 &&
            numbers[1] is >= 1 and <= 12 &&
            numbers[2] is >= 1 and <= 31 &&
            numbers[3] is >= 1970 and <= 2200 &&
            numbers[4] is >= 1 and <= 12 &&
            numbers[5] is >= 1 and <= 31)
        {
            // 範圍查詢沒有頻道欄：-1 代表所有頻道（日曆需顯示任一頻道有錄影的日期）。
            return new PlaybackQuery(-1, numbers[0], numbers[1], numbers[2]);
        }

        // CATALOG/OPENFILE 實見「年 月 日 頻道」：第 4 欄是 0-based 頻道。
        // 寬鬆掃描的去重守衛會在「月 == 頻道」（例如 11 月 ch11）時把月丟掉，
        // 導致整筆查詢回 null，QCC 該頻道時間軸整片空白且兩邊日誌乾淨。
        if (numbers.Length >= 4 &&
            numbers[0] is >= 1970 and <= 2200 &&
            numbers[1] is >= 1 and <= 12 &&
            numbers[2] is >= 1 and <= 31 &&
            numbers[3] is >= 0 and <= 1024)
        {
            var hour = numbers.Length >= 5 && numbers[4] is >= 0 and <= 23
                ? numbers[4]
                : 0;
            return new PlaybackQuery(numbers[3], numbers[0], numbers[1], numbers[2], hour);
        }

        var year = 0;
        var month = 0;
        var day = 0;
        var channel = 0;

        foreach (var n in numbers)
        {
            if (n is >= 1970 and <= 2200)
            {
                year = n;
            }
            else if (n is >= 1 and <= 12 && month == 0 && !(n <= 12 && numbers.Any(o => o is >= 13 and <= 31) && numbers.Count(o => o == n) > 1))
            {
                month = n;
            }
            else if (n is >= 1 and <= 31 && day == 0)
            {
                day = n;
            }
            else if (channel == 0 && n is >= 0 and <= 1024)
            {
                channel = n;
            }
        }

        if (year == 0 || month == 0)
        {
            return null;
        }

        return new PlaybackQuery(channel, year, month, day == 0 ? 1 : day);
    }
}
