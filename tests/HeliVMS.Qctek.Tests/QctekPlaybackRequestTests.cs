using HeliVMS.Qctek.Live;
using Xunit;

namespace HeliVMS.Qctek.Tests;

/// <summary>
/// 回放查詢的參數解析（QCC 命令的數字序列 → 頻道/年/月/日）。
/// 解析規則是<b>寬鬆的暫定版</b>（QCC 端 sprintf varargs 顯示不全，真機抓包後修正）：
/// 「≥1970 的是年、1–12 可為月、1–31 可為日、第一個非年數為頻道」；
/// 這組測試把現行規則釘住——真機抓包若有出入，改解析器時測試會跟著改，
/// 但「解析不出年月回 null（呼叫端回 FAIL 語意）」與「日缺省為 1」是契約，不該變。
/// </summary>
public sealed class QctekPlaybackRequestTests
{
    [Fact]
    public void 年在前時解析出頻道與日期()
    {
        // CATALOG 的參數順序（文件註記：CATALOG 的年在前）。
        var q = QctekPlaybackRequest.Parse([2026, 11, 10, 5]);

        Assert.NotNull(q);
        Assert.Equal(5, q!.ChannelIndex);
        Assert.Equal(2026, q.Year);
        Assert.Equal(11, q.Month);
        Assert.Equal(10, q.Day);
    }

    [Fact]
    public void 頻道為零代表全部頻道()
    {
        var q = QctekPlaybackRequest.Parse([0, 2026, 11, 10]);

        Assert.NotNull(q);
        Assert.Equal(0, q!.ChannelIndex);
        Assert.Equal(2026, q.Year);
        Assert.Equal(11, q.Month);
        Assert.Equal(10, q.Day);
    }

    [Fact]
    public void 缺年或缺月回null由呼叫端回FAIL語意()
    {
        Assert.Null(QctekPlaybackRequest.Parse([11, 10]));
        Assert.Null(QctekPlaybackRequest.Parse([2026]));
        Assert.Null(QctekPlaybackRequest.Parse([]));
    }

    [Fact]
    public void 只有年與一個一至十二的數字視為月查詢而不是缺月()
    {
        // 10 在 1–12 內：先歸月（月曆查詢），不是歸日——[2026, 10] 是「2026 年 10 月」。
        var q = QctekPlaybackRequest.Parse([2026, 10]);

        Assert.NotNull(q);
        Assert.Equal(2026, q!.Year);
        Assert.Equal(10, q.Month);
        Assert.Equal(1, q.Day);
    }

    [Fact]
    public void 缺日預設為1號()
    {
        // 只問「某月」時（月曆查詢），日沒有意義：補 1 讓 DateTime 建構不炸。
        var q = QctekPlaybackRequest.Parse([2026, 11]);

        Assert.NotNull(q);
        Assert.Equal(1, q!.Day);
        Assert.Equal(2026, q.Year);
        Assert.Equal(11, q.Month);
    }

    [Fact]
    public void 月日同值時各歸各位()
    {
        // 12 月 12 日：第一個 12 歸月、第二個歸日，不會互吞。
        var q = QctekPlaybackRequest.Parse([2026, 12, 12, 3]);

        Assert.NotNull(q);
        Assert.Equal(12, q!.Month);
        Assert.Equal(12, q.Day);
        Assert.Equal(3, q.ChannelIndex);
    }

    [Fact]
    public void 超出範圍的數字不會被誤認成頻道()
    {
        // 65535 之類的雜訊不該被當成頻道（0–1024 之外全忽略）。
        var q = QctekPlaybackRequest.Parse([2026, 11, 10, 65535]);

        Assert.NotNull(q);
        Assert.Equal(0, q!.ChannelIndex);
    }

    [Fact]
    public void CATALOG年月日頻道格式在月等於頻道時仍可解析()
    {
        // 實機 QCC 依序查 CATALOG 2026 11 27 0..11；ch11 在 11 月時，
        // 寬鬆掃描的「月==頻道」去重守衛會把月丟掉，導致整筆回 null。
        // Handler 收到 null 會回空目錄，QCC 該頻道時間軸整片空白、日誌乾淨。
        var q = QctekPlaybackRequest.Parse([2026, 11, 27, 11]);

        Assert.NotNull(q);
        Assert.Equal(11, q!.ChannelIndex);
        Assert.Equal(2026, q.Year);
        Assert.Equal(11, q.Month);
        Assert.Equal(27, q.Day);
    }

    [Fact]
    public void 真機月曆查詢的頻道在年前面而不是被當成月份()
    {
        // 2026-11-22 實機捕獲：QCC 送的是 "GET_MONTH_DATE 1 2026 11"
        // （頻道、年、月），不是寬鬆解析器假設的「年在前」。
        // 原本 1 被當成 1 月、11 被當成 11 日、頻道歸 0，
        // 查成「第 0 路 2026 年 1 月」→ 月曆全空、QCC 沒有日期可選，
        // 回放清單與 OK 按鈕都是死的，兩邊日誌乾淨。
        var q = QctekPlaybackRequest.Parse([1, 2026, 11]);

        Assert.NotNull(q);
        Assert.Equal(1, q!.ChannelIndex);
        Assert.Equal(2026, q.Year);
        Assert.Equal(11, q.Month);
    }

    [Fact]
    public void 新版回放搜尋的六參數月曆查詢取第一個日期而不是被第二個年份覆蓋()
    {
        // 2026-11-22 重新打開回放搜尋對話框實捕：QCC 送
        // "GET_MONTH_DATE 2026 11 1 2027 3 1"。
        // REA 反編譯 QC_IPCAM_Aver.dll::dvrProxy_pb::GetMonthDate 確認六個 %u 是
        // 兩個 __MONTH_DATE_CONDITION（u16 年、u8 月、u8 日）＝日期範圍〔起, 訖〕。
        // 舊的寬鬆掃描讓第二個年份 2027 覆蓋 year → 查到沒有錄影的 2027/11 →
        // 月曆全空、QCC 沒有日期可選，回放清單與 OK 都是死的，兩邊日誌乾淨。
        // 六參數沒有頻道欄：以 -1 表示所有頻道。
        var q = QctekPlaybackRequest.Parse([2026, 11, 1, 2027, 3, 1]);

        Assert.NotNull(q);
        Assert.Equal(-1, q!.ChannelIndex);
        Assert.Equal(2026, q.Year);
        Assert.Equal(11, q.Month);
        Assert.Equal(1, q.Day);
    }

    [Fact]
    public void OPENSECOND的第五個數字是小時()
    {
        // 實機 2026-11-22「立即回放」捕獲：OPENSECOND 0 2026 11 22 23 admin QCV8001_AUTH
        // 數字為 [0,2026,11,22,23]；第 5 個是小時。SEEKFILE 的 ms 值加在這個小時的
        // 00:00:00 上可精確對齊日誌時刻（1257000ms + 23:00:00 = 23:20:57）。
        var q = QctekPlaybackRequest.Parse([0, 2026, 11, 22, 23]);

        Assert.NotNull(q);
        Assert.Equal(0, q!.ChannelIndex);
        Assert.Equal(2026, q.Year);
        Assert.Equal(11, q.Month);
        Assert.Equal(22, q.Day);
        Assert.Equal(23, q.Hour);
    }
}
