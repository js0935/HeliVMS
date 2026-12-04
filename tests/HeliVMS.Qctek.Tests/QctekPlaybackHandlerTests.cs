using System.Buffers.Binary;
using System.Text;
using HeliVMS.Qctek.Live;
using HeliVMS.Qctek.Nemo;
using Xunit;

namespace HeliVMS.Qctek.Tests;

/// <summary>
/// 回放命令（GET_MONTH_DATE／CATALOG／OPENFILE）的派送測試：命令 → 線路位元組。
/// 釘三件事：回應的框型（framed binary）、payload 的位移、找不到段時的 raw "FAIL "。
/// 這三條命令是 QCC 回放頁的整條鏈——月曆空了就選不了日期、目錄空了就選不了時段、
/// OPENFILE FAIL 了就永遠黑屏，而且全部日誌乾淨。
/// </summary>
public sealed class QctekPlaybackHandlerTests
{
    /// <summary>可注入月曆／小時矩陣／錄影段的 stub。</summary>
    private sealed class PlaybackContext : IQctekDeviceContext
    {
        public string ServerVersion => "QCV8001";
        public int ChannelCount => 7;
        public IReadOnlyList<string> ChannelNames
            => Enumerable.Range(1, 7).Select(static i => $"攝影機{i:000}").ToList();
        public int MaxStreams => 2;
        public bool HasVnc { get; init; }
        public bool TryAuthenticate(string user, string password) => user == "admin";
        public bool IsKnownUser(string user) => user == "admin";

        public HeliVMS.Qctek.Live.IQctekLiveSource? CreateLiveSource(int channelIndex, int subStream) => null;

        public IReadOnlyList<bool> GetRecordingMonthDays(int channelIndex, int year, int month)
        {
            MonthDateQuery = (channelIndex, year, month);
            // 只回答資料實際存在的月份：解析錯誤（例如被第二個年份 2027 覆蓋）時
            // 回空月曆，讓「查到沒有錄影的月份」這個真正的缺陷被抓到，
            // 而不是 stub 不論查什麼都回同一份旗標的假綠。
            return year == 2026 && month == 11 ? MonthDays : new bool[31];
        }

        public IReadOnlyList<byte> GetRecordingDayHourMatrix(int year, int month, int day)
        {
            CatalogQuery = (year, month, day);
            return DayHourMatrix;
        }

        // 真實 FindSegmentFrom 會往後找 7 天，回的是索引裡那一段自己的起點；stub 若
        // 改寫 StartUtc 成查詢時刻，「選了沒有錄影的小時卻拿到別小時的段」這個缺陷
        // 會被假綠蓋掉，所以這裡照原樣回 Segment。
        public QctekPlaybackSegment? FindSegmentFrom(int channelIndex, DateTime fromUtc)
            => AllSegments.FirstOrDefault(s =>
                s.ChannelIndex == channelIndex && QctekPlaybackWindow.EndOf(s) > fromUtc);

        public QctekPlaybackSegment? FindSegmentCovering(int channelIndex, DateTime fromUtc)
            => AllSegments.FirstOrDefault(s =>
                s.ChannelIndex == channelIndex &&
                s.StartUtc <= fromUtc &&
                QctekPlaybackWindow.EndOf(s) > fromUtc);

        /// <summary>
        /// 本小時第一個「真的有畫面」的段（與產品端共用 <see cref="QctekPlaybackWindow.FirstInHour"/>）。
        /// <para>
        /// 候選刻意<b>包含起點在整點之前</b>的段：2026-12-04 攝影機10 的 04 時就是
        /// 「上一段的索引段尾越過整點（04:00:00.056）、檔案最後一格卻在 03:59:59.989」，
        /// 只問含蓋整點的那一段就會回 FAIL。少了這個候選，這個缺陷在測試裡重現不出來。
        /// </para>
        /// </summary>
        public QctekPlaybackSegment? FindSegmentInHour(int channelIndex, DateTime hourStartUtc)
            => QctekPlaybackWindow.FirstInHour(
                AllSegments.Where(s =>
                    s.ChannelIndex == channelIndex && s.StartUtc < hourStartUtc.AddHours(1)),
                hourStartUtc);

        /// <summary>測試要「同一小時不只一段」時用 <see cref="Segments"/>；否則用單一 <see cref="Segment"/>。</summary>
        private IReadOnlyList<QctekPlaybackSegment> AllSegments
        {
            get
            {
                if (Segments.Count > 0)
                {
                    return Segments;
                }

                return Segment is null ? Array.Empty<QctekPlaybackSegment>() : [Segment];
            }
        }
        /// <summary>epoch 日期救援（<c>LatestRecordingUtc</c>）要回的時刻；null＝該頻道沒有錄影。</summary>
        public DateTime? Latest { get; set; }
        public DateTime? LatestRecordingUtc(int channelIndex) => Latest;


        public QctekEventPage SearchEvents(QctekEventSearchRequest query, int offset, int limit)
            => QctekEventPage.Empty;

        public HeliVMS.Qctek.Live.IQctekLiveSource? CreatePlaybackSource(string filePath, double seekSeconds) => null;

        public bool[] MonthDays { get; set; } = new bool[31];
        public (int Channel, int Year, int Month)? MonthDateQuery { get; private set; }
        public (int Year, int Month, int Day)? CatalogQuery { get; private set; }
        public byte[] DayHourMatrix { get; set; } = new byte[768];
        public HeliVMS.Qctek.Live.QctekPlaybackSegment? Segment { get; set; }

        /// <summary>同一小時的多段錄影（依時間排序）；非空時優先於 <see cref="Segment"/>。</summary>
        public List<HeliVMS.Qctek.Live.QctekPlaybackSegment> Segments { get; } = [];
    }

    private static byte[]? Handle(string command)
        => QctekCommandHandler.Handle(QctekRequest.Nemo(command), new PlaybackContext());

    private static byte[] PayloadOf(byte[]? wire)
    {
        Assert.NotNull(wire);
        Assert.True(NemoMessage.TryDecode(wire!, out var payload, out _));
        return payload;
    }

    /// <summary>QCC 把 0x30 bytes 當 12 個 MONTHDAYSTATE u32；day 是 1-based。</summary>
    private static bool HasDay(byte[] payload, int day)
        => (BinaryPrimitives.ReadUInt32LittleEndian(payload.AsSpan(0x10)) & (1u << (day - 1))) != 0;

    [Fact]
    public void 月曆查詢回0x40的framed回應且帶天旗標()
    {
        var context = new PlaybackContext { MonthDays = MakeDays(3, 17) };
        var wire = QctekCommandHandler.Handle(
            QctekRequest.Nemo("GET_MONTH_DATE 1 2026 11"), context);

        var payload = PayloadOf(wire);
        Assert.Equal(0x40, payload.Length);
        Assert.Equal("OK", Encoding.ASCII.GetString(payload, 0, 2));
        Assert.True(HasDay(payload, 3));
        Assert.True(HasDay(payload, 17));
        Assert.False(HasDay(payload, 1));
    }

    [Fact]
    public void 月曆查詢問的是QCC指定的頻道與月份而不是一月()
    {
        // 實機 2026-11-22 捕獲的 QCC 命令是 "GET_MONTH_DATE 1 2026 11"。
        // 只釘回應框長會是假綠：stub 不論查詢都回同一份月曆，
        // 真正壞掉的是「拿 1 月去查」——月曆全空就沒有日期可點。
        var context = new PlaybackContext { MonthDays = MakeDays(22) };

        var wire = QctekCommandHandler.Handle(
            QctekRequest.Nemo("GET_MONTH_DATE 1 2026 11"), context);

        Assert.NotNull(context.MonthDateQuery);
        Assert.Equal(1, context.MonthDateQuery!.Value.Channel);
        Assert.Equal(2026, context.MonthDateQuery!.Value.Year);
        Assert.Equal(11, context.MonthDateQuery!.Value.Month);
        Assert.True(HasDay(PayloadOf(wire), 22));
    }

    [Fact]
    public void 六參數月曆查詢問的是第一個日期的月份而不是第二個年份()
    {
        // 新版回放搜尋對話框實捕 "GET_MONTH_DATE 2026 11 1 2027 3 1"：
        // 兩個 packed 日期（起 2026/11/1、訖 2027/3/1）。handler 必須用第一個日期，
        // 否則查到 2027/11 → 空月曆 → QCC 選不了日期 → 回放永遠空白。
        var context = new PlaybackContext { MonthDays = MakeDays(22) };

        var wire = QctekCommandHandler.Handle(
            QctekRequest.Nemo("GET_MONTH_DATE 2026 11 1 2027 3 1"), context);

        Assert.NotNull(context.MonthDateQuery);
        Assert.Equal(2026, context.MonthDateQuery!.Value.Year);
        Assert.Equal(11, context.MonthDateQuery!.Value.Month);
        Assert.True(HasDay(PayloadOf(wire), 22));
    }

    [Fact]
    public void 目錄查詢回0x314的framed回應且記錄索引是頻道()
    {
        // CATALOG 的一次回應就是「當天所有頻道」的小時矩陣：記錄數恆 0x20（32），
        // 記錄 d 的 24 byte 是頻道 d 的小時遮罩（QCC 只送頻道 0＝群組 0，
        // 用一次回應填滿 12 列頻道矩陣；索引若是「日」則 12 列永遠填不滿）。
        var context = new PlaybackContext();
        context.DayHourMatrix[1 * 24 + 13] = 42;  // 頻道 1 在 13 時
        context.DayHourMatrix[11 * 24 + 8] = 7;   // 頻道 11 在 08 時
        var wire = QctekCommandHandler.Handle(
            QctekRequest.Nemo("CATALOG 2026 11 10 0"), context);

        var payload = PayloadOf(wire);
        Assert.Equal(0x314, payload.Length);
        Assert.Equal("OK", Encoding.ASCII.GetString(payload, 0, 2));
        Assert.Equal(0x20u, BinaryPrimitives.ReadUInt32LittleEndian(payload.AsSpan(0x10)));
        Assert.Equal(42, payload[0x14 + 1 * 0x18 + 13]);
        Assert.Equal(7, payload[0x14 + 11 * 0x18 + 8]);
        Assert.Equal((2026, 11, 10), context.CatalogQuery);
    }

    [Fact]
    public void 目錄查詢群組非零時回全零矩陣()
    {
        // 第 4 個參數是 32 頻道群組號（參考伺服器以 channel>>5 選群組）。
        // 目前裝置頻道數 < 32，群組 1 以上不存在任何頻道——回全零，
        // 而不是把群組 0 的資料誤當別的群組送出去。
        var context = new PlaybackContext();
        context.DayHourMatrix[0 * 24 + 5] = 9;
        var wire = QctekCommandHandler.Handle(
            QctekRequest.Nemo("CATALOG 2026 11 10 1"), context);

        var payload = PayloadOf(wire);
        Assert.Equal(0x20u, BinaryPrimitives.ReadUInt32LittleEndian(payload.AsSpan(0x10)));
        Assert.All(payload.AsSpan(0x14).ToArray(), b => Assert.Equal(0, b));
    }

    [Fact]
    public void 目錄查詢在月等於頻道時仍回有效矩陣()
    {
        // 現場回報：QCC 送出 CATALOG 2026 11 27 時，若 Parse 在 month==channel
        //（11==11）時把月丟掉回 null，handler 就回空目錄；這裡鎖定 handler
        // 拿得到有效查詢（年/月/日正確落到 stub）。
        var context = new PlaybackContext();
        context.DayHourMatrix[2 * 24 + 19] = 1;  // 頻道 2 在 19 時
        var wire = QctekCommandHandler.Handle(
            QctekRequest.Nemo("CATALOG 2026 11 27 0"), context);

        var payload = PayloadOf(wire);
        Assert.Equal(0x314, payload.Length);
        Assert.Equal("OK", Encoding.ASCII.GetString(payload, 0, 2));
        Assert.Equal((2026, 11, 27), context.CatalogQuery);
        Assert.Equal(1, payload[0x14 + 2 * 0x18 + 19]);
    }

    [Fact]
    public void 開檔回OK帶可播範圍的兩個FILETIME()
    {
        var context = new PlaybackContext
        {
            Segment = new HeliVMS.Qctek.Live.QctekPlaybackSegment(
                ChannelIndex: 2,
                FilePath: @"C:\recordings\seg-120000.mp4",
                StartUtc: new DateTime(2026, 11, 10, 12, 0, 0, DateTimeKind.Utc),
                SizeBytes: 54321),
        };
        // 參數順序＝寬鬆解析器釘住的「年月日在前、頻道最後」（與 CATALOG 同序）。
        // 第 5 個數字是 QCC 選的小時；用段起點的本地小時，才能在 UTC runner 上也命中
        // 同一段（寫死 20 會讓 CI 的 UTC 時區拿到 20Z＝本地 20 點而落空）。
        var segmentStart = new DateTime(2026, 11, 10, 12, 0, 0, DateTimeKind.Utc);
        var localHour = TimeZoneInfo.ConvertTimeFromUtc(segmentStart, TimeZoneInfo.Local).Hour;
        var wire = QctekCommandHandler.Handle(
            QctekRequest.Nemo($"OPENFILE 2026 11 10 2 {localHour}"), context);

        Assert.NotNull(wire);
        var text = Encoding.ASCII.GetString(wire!);
        Assert.EndsWith("\0", text, StringComparison.Ordinal);

        // raw 回應（非 NEMO 框）：四個十進位 u32＝兩個 Windows FILETIME 的高低字組。
        // REA QC_Server.dll：ft1＝可播範圍起點（整點與段起點取較晚）、ft2＝範圍終點
        //（過去小時＝整點後一小時）。
        var numbers = text.TrimEnd('\0').Split(' ', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal("OK", numbers[0]);
        var ft1 = ((long)uint.Parse(numbers[1]) << 32) | uint.Parse(numbers[2]);
        var ft2 = ((long)uint.Parse(numbers[3]) << 32) | uint.Parse(numbers[4]);
        var hourStart = TimeZoneInfo.ConvertTimeToUtc(
            new DateTime(2026, 11, 10, localHour, 0, 0, DateTimeKind.Unspecified));
        var expectedStart = segmentStart > hourStart ? segmentStart : hourStart;
        Assert.Equal(expectedStart, DateTime.FromFileTimeUtc(ft1));
        Assert.Equal(hourStart.AddHours(1), DateTime.FromFileTimeUtc(ft2));
    }

    [Fact]
    public void 要求小時內沒有錄影時開檔回FAIL而不是別的小時的段()
    {
        // 2026-11-30 現場：CATALOG 的 ch3 在本地 08 時沒有方格，但 FindSegmentFrom
        // 往後找 7 天拿到 02:36Z（本地 10:36）的段，OPENFILE 回 ft1=02:36Z、ft2=01:00Z，
        // 起點反而晚於終點；QCC 收到第一幀就關連線，畫面全黑而兩邊日誌乾淨。
        var hourStart = TimeZoneInfo.ConvertTimeToUtc(
            new DateTime(2026, 11, 29, 8, 0, 0, DateTimeKind.Unspecified));
        var context = new PlaybackContext
        {
            Segment = new QctekPlaybackSegment(
                ChannelIndex: 2,
                FilePath: @"C:\recordings\seg-103600000.mp4",
                StartUtc: hourStart.AddHours(2).AddMinutes(36),
                SizeBytes: 88703,
                DurationSeconds: 60),
        };

        var wire = QctekCommandHandler.Handle(
            QctekRequest.Nemo("OPENFILE 2026 11 29 2 8"), context);

        Assert.NotNull(wire);
        var text = Encoding.ASCII.GetString(wire!);
        Assert.Equal("FAIL \0", text);
        Assert.False(text.StartsWith("OK ", StringComparison.Ordinal));
    }

    [Fact]
    public void 要求小時之前的段沒有延到小時內時回FAIL()
    {
        // 這一段的 minuteStart 早於 hourStart，ft1/ft2 本身是遞增的；只靠
        // 「範圍不能倒過來」擋不住它。必須由 IntersectsHour 明確拒絕「上一小時的段」。
        var hourStart = TimeZoneInfo.ConvertTimeToUtc(
            new DateTime(2026, 11, 29, 8, 0, 0, DateTimeKind.Unspecified));
        var context = new PlaybackContext
        {
            Segment = new QctekPlaybackSegment(
                ChannelIndex: 2,
                FilePath: @"C:\recordings\seg-075000000.mp4",
                StartUtc: hourStart.AddMinutes(-10),
                SizeBytes: 88703,
                DurationSeconds: 60),
        };

        var wire = QctekCommandHandler.Handle(
            QctekRequest.Nemo("OPENFILE 2026 11 29 2 8"), context);

        Assert.NotNull(wire);
        Assert.Equal("FAIL \0", Encoding.ASCII.GetString(wire!));
    }

    [Fact]
    public void 段起點早於要求整點但落在小時內仍可開檔()
    {
        // 不能把「段起點必須 ≥ 整點」當成規則：真機的段可能在整點前幾十秒就開始，
        // SEEKFILE 落點早於 ft1 時 QCC 的 pre-roll 會挑第一個符合的關鍵影格。
        var hourStart = TimeZoneInfo.ConvertTimeToUtc(
            new DateTime(2026, 11, 29, 8, 0, 0, DateTimeKind.Unspecified));
        var context = new PlaybackContext
        {
            Segment = new QctekPlaybackSegment(
                ChannelIndex: 2,
                FilePath: @"C:\recordings\seg-075922275.mp4",
                StartUtc: hourStart.AddSeconds(-38).AddMilliseconds(-725),
                SizeBytes: 88703,
                DurationSeconds: 300),
        };

        var wire = QctekCommandHandler.Handle(
            QctekRequest.Nemo("OPENFILE 2026 11 29 2 8"), context);

        Assert.NotNull(wire);
        var text = Encoding.ASCII.GetString(wire!);
        Assert.StartsWith("OK ", text, StringComparison.Ordinal);
        var numbers = text.TrimEnd('\0').Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var ft1 = ((long)uint.Parse(numbers[1]) << 32) | uint.Parse(numbers[2]);
        var ft2 = ((long)uint.Parse(numbers[3]) << 32) | uint.Parse(numbers[4]);
        Assert.Equal(hourStart, DateTime.FromFileTimeUtc(ft1));
        Assert.Equal(hourStart.AddHours(1), DateTime.FromFileTimeUtc(ft2));
        Assert.True(DateTime.FromFileTimeUtc(ft1) < DateTime.FromFileTimeUtc(ft2));
    }

    [Fact]
    public void 要求未來小時時開檔回FAIL而不是起點晚於終點的範圍()
    {
        // rangeEnd 會被現在時刻截斷；若段被（時鐘矯正/unknown 索引）放進未來小時，
        // 少了這道檢查就會回 ft1 > ft2 的矛盾範圍，QCC 第一幀就關連線。
        var year = DateTime.UtcNow.Year + 10;
        var hourStart = TimeZoneInfo.ConvertTimeToUtc(
            new DateTime(year, 6, 1, 8, 0, 0, DateTimeKind.Unspecified));
        var context = new PlaybackContext
        {
            Segment = new QctekPlaybackSegment(
                ChannelIndex: 2,
                FilePath: @"C:\recordings\seg-081000000.mp4",
                StartUtc: hourStart.AddMinutes(10),
                SizeBytes: 88703,
                DurationSeconds: 300),
        };

        var wire = QctekCommandHandler.Handle(
            QctekRequest.Nemo($"OPENFILE {year} 6 1 2 8"), context);

        Assert.NotNull(wire);
        Assert.Equal("FAIL \0", Encoding.ASCII.GetString(wire!));
    }

    [Fact]
    public void 整點前開錄的上一段在整點前播完時會改用整點後的第一段開檔()
    {
        // 2026-12-04 現場（攝影機10，本地 12 時＝04:00Z）：該小時索引有 14 段 final、
        // 檔案全在磁碟上，QCC 的 OPENSECOND 卻回 "FAIL "——目錄照樣是藍色方格，
        // 點下去永遠黑屏，兩邊日誌乾淨。
        // 根因：最後一段 03:55:26.980 的索引段尾是 04:00:00.056（起點＋探測長度），
        // 但檔案最後一格在 03:59:59.989。只問「含蓋整點的那一段」就拿到它，而
        // IntersectsHour 以內容判定後回 false，整個小時被當成「沒有錄影」。
        //
        // 這一小時必須是「已經走完的過去小時」：HandleOpenFile 會把終點截到現在，
        // 未來小時的 rangeStart 等於 rangeEnd，一律回 FAIL。寫死 2026-12-04 12 時
        // 在 UTC 的 runner 上（CI 於 11:31Z 執行）正好是未來——測試紅、產品碼正確，
        // 本地（UTC+8，12 時＝04:00Z）卻是綠的，正是那種「只有 CI 會紅」的時間依賴。
        var pastLocal = TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, TimeZoneInfo.Local)
            .AddHours(-3);
        var localHour = new DateTime(
            pastLocal.Year, pastLocal.Month, pastLocal.Day, pastLocal.Hour, 0, 0,
            DateTimeKind.Unspecified);
        var hourStart = TimeZoneInfo.ConvertTimeToUtc(localHour);
        var context = new PlaybackContext();
        context.Segments.Add(new QctekPlaybackSegment(
            ChannelIndex: 8,
            FilePath: @"C:\recordings\seg-035526980.mp4",
            StartUtc: hourStart.AddSeconds(-273.075889),
            SizeBytes: 10362833,
            DurationSeconds: 273.075889,
            FrameTimes: [0, 273.009222]));
        context.Segments.Add(new QctekPlaybackSegment(
            ChannelIndex: 8,
            FilePath: @"C:\recordings\seg-040002795.mp4",
            StartUtc: hourStart.AddSeconds(2.795),
            SizeBytes: 11000000,
            DurationSeconds: 300.02195));

        var wire = QctekCommandHandler.Handle(
            QctekRequest.Nemo(
                $"OPENSECOND 8 {localHour.Year} {localHour.Month} {localHour.Day} {localHour.Hour} admin QCV8001_AUTH"),
            context);

        Assert.NotNull(wire);
        var text = Encoding.ASCII.GetString(wire!);
        Assert.StartsWith("OK ", text, StringComparison.Ordinal);
        var numbers = text.TrimEnd('\0').Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var ft1 = ((long)uint.Parse(numbers[1]) << 32) | uint.Parse(numbers[2]);
        var ft2 = ((long)uint.Parse(numbers[3]) << 32) | uint.Parse(numbers[4]);
        // 起點仍是整點（不是上一段的 03:55）。這一小時已經走完，所以終點也不會被
        // 「現在」截斷，就是整點後一小時——兩端都斷言，才看得出「新段被選中」而不是
        // 「上一段被硬留下來」。
        Assert.Equal(hourStart, DateTime.FromFileTimeUtc(ft1));
        Assert.Equal(hourStart.AddHours(1), DateTime.FromFileTimeUtc(ft2));
    }

    [Fact]
    public void 開檔找不到段回raw的FAIL含NUL()
    {
        var wire = QctekCommandHandler.Handle(
            QctekRequest.Nemo("OPENFILE 2026 11 10 3"), new PlaybackContext());

        Assert.NotNull(wire);
        // raw 回應由 QctekReply.Raw 補上結尾 NUL（與 OK 版本同一框法）。
        Assert.Equal("FAIL \0", Encoding.ASCII.GetString(wire!));
    }

    [Fact]
    public void OPENSECOND的起播時刻包含小時且視為本地時間轉成UTC()
    {
        // 實機「立即回放」：OPENSECOND 0 2026 11 22 23 admin QCV8001_AUTH
        // 第 5 個數字是小時；SEEKFILE 的 ms 基準證據指向這個小時。
        // CATALOG/MONTH_DATE 的矩陣以本地時間標記，QCC 選出的日/時也是本地時間，
        // 所以起播基準要轉成 UTC 才能對齊 segments.start_time（UTC）。
        var start = QctekCommandHandler.PlaybackStartUtc(
            QctekRequest.Nemo("OPENSECOND 0 2026 11 22 23 admin QCV8001_AUTH"));

        var expected = TimeZoneInfo.ConvertTimeToUtc(
            new DateTime(2026, 11, 22, 23, 0, 0, DateTimeKind.Unspecified));
        Assert.Equal(expected, start);
        Assert.Equal(DateTimeKind.Utc, start.Kind);
    }

    [Fact]
    public void OPENSECOND以本地小時查詢時可命中UTC錄影段()
    {
        // 現場症狀：QCC 顯示有資料卻 OPENFILE/OPENSECOND FAIL。
        // CATALOG/MONTH_DATE 用 LocalSpan 標記本地小時；QCC 選 2026/11/27 01:00（本地）
        // 時，應轉成 UTC 去查 segment。UTC 17:48:38Z 在 UTC+8 即本地 01:48:38。
        var localStart = new DateTime(2026, 11, 27, 1, 0, 0, DateTimeKind.Unspecified);
        var utcStart = TimeZoneInfo.ConvertTimeToUtc(localStart);
        var segment = new HeliVMS.Qctek.Live.QctekPlaybackSegment(
            ChannelIndex: 0,
            FilePath: @"C:\recordings\cam01\seg-174838725.mp4",
            StartUtc: utcStart.AddMinutes(48).AddSeconds(38).AddMilliseconds(725),
            SizeBytes: 44912,
            DurationSeconds: 2.551);

        var context = new PlaybackContext { Segment = segment };
        var wire = QctekCommandHandler.Handle(
            QctekRequest.Nemo("OPENSECOND 0 2026 11 27 1 admin QCV8001_AUTH"), context);

        Assert.NotNull(wire);
        var text = Encoding.ASCII.GetString(wire!);
        Assert.StartsWith("OK ", text, StringComparison.Ordinal);
        // 可播範圍起點＝段所在分鐘的整分（01:48:00 本地，晚於整點但早於第一格），
        // 終點＝整點後一小時。回段起點的秒/毫秒會讓 QCC 的預捲閘（嚴格 `<`）永遠不啟動。
        var numbers = text.TrimEnd('\0').Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var ft1 = ((long)uint.Parse(numbers[1]) << 32) | uint.Parse(numbers[2]);
        Assert.Equal(segment.StartUtc.AddSeconds(-38).AddMilliseconds(-725), DateTime.FromFileTimeUtc(ft1));
        Assert.True(DateTime.FromFileTimeUtc(ft1) < segment.StartUtc);
    }

    [Fact]
    public void 開檔範圍起點取錄影所在分鐘的整分而不是段開始的秒()
    {
        // 2026-11-29 16:26 實測（UTC+8）：段起點 05:00:25.848Z，OK 回同一個毫秒值時，
        // 第一批 FRAM 第一格也正好是 05:00:25.848Z，QCC 的 FUN_180002800
        // 因為要求 frameTime < ft1（不是 <=）而不預捲，約 6 秒後關連線。
        // OPENSECOND 的 13 是本地小時；用同一把 ConvertTimeToUtc 推算期望值，
        // 才能在 UTC runner 上命中同一段（CI 就是在此處時區相依而紅）。
        var hourStart = TimeZoneInfo.ConvertTimeToUtc(
            new DateTime(2026, 11, 29, 13, 0, 0, DateTimeKind.Unspecified));
        var segment = new HeliVMS.Qctek.Live.QctekPlaybackSegment(
            ChannelIndex: 4,
            FilePath: @"C:\recordings\seg-050025848.mp4",
            StartUtc: hourStart.AddSeconds(25).AddMilliseconds(848),
            SizeBytes: 122120);
        var context = new PlaybackContext { Segment = segment };

        var wire = QctekCommandHandler.Handle(
            QctekRequest.Nemo("OPENSECOND 4 2026 11 29 13 admin QCV8001_AUTH"), context);
        Assert.NotNull(wire);

        var numbers = Encoding.ASCII.GetString(wire!).TrimEnd('\0').Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var ft1 = ((long)uint.Parse(numbers[1]) << 32) | uint.Parse(numbers[2]);
        var rangeStart = DateTime.FromFileTimeUtc(ft1);
        Assert.Equal(hourStart, rangeStart);
        Assert.True(rangeStart < segment.StartUtc);
    }

    [Fact]
    public void 壞請求的月曆回空旗標而不是丟例外()
    {
        // 解析不出年月：回「全沒錄影」的 0x40，讓 QCC 顯示空月曆（而不是斷線）。
        var wire = QctekCommandHandler.Handle(
            QctekRequest.Nemo("GET_MONTH_DATE 1"), new PlaybackContext());

        var payload = PayloadOf(wire);
        Assert.Equal(0x40, payload.Length);
        Assert.All(payload[0x10..], b => Assert.Equal(0, b));
    }

    private static bool[] MakeDays(params int[] oneBasedDays)
    {
        var days = new bool[31];
        foreach (var d in oneBasedDays)
        {
            days[d - 1] = true;
        }

        return days;
    }
    [Fact]
    public void epoch日期改開該頻道最新一段錄影()
    {
        // 2026-12-05 00:23 遠端實測：QCC 沒有選日期時每 3 秒送一輪
        // OPENSECOND <ch> 1970 1 1 9／8，照實回 FAIL 的話操作員看到的是
        // 「這台永遠播不了」，而 QCC 也不會自己換成真的日期。
        var latest = new DateTime(2026, 12, 4, 16, 0, 47, DateTimeKind.Utc);
        var context = new PlaybackContext
        {
            Latest = latest,
            Segment = new HeliVMS.Qctek.Live.QctekPlaybackSegment(
                ChannelIndex: 6,
                FilePath: @"C:\recordings\seg-160047487.mp4",
                StartUtc: latest,
                SizeBytes: 97766),
        };

        var wire = QctekCommandHandler.Handle(
            QctekRequest.Nemo("OPENSECOND 6 1970 1 1 9 admin QCV8001_AUTH"), context);

        Assert.NotNull(wire);
        var text = Encoding.ASCII.GetString(wire!);
        Assert.StartsWith("OK ", text, StringComparison.Ordinal);
        var numbers = text.TrimEnd('\0').Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var ft1 = ((long)uint.Parse(numbers[1]) << 32) | uint.Parse(numbers[2]);
        // 範圍起點＝最新一段所在小時的整點（不是 1970-01-01 09:00）。
        Assert.Equal(new DateTime(2026, 12, 4, 16, 0, 0, DateTimeKind.Utc), DateTime.FromFileTimeUtc(ft1));
    }

    [Fact]
    public void epoch日期但該頻道沒有錄影時照舊回FAIL()
    {
        var context = new PlaybackContext { Latest = null };

        var wire = QctekCommandHandler.Handle(
            QctekRequest.Nemo("OPENSECOND 6 1970 1 1 9 admin QCV8001_AUTH"), context);

        Assert.NotNull(wire);
        Assert.Equal("FAIL \0", Encoding.ASCII.GetString(wire!));
    }

    [Fact]
    public void 真實日期不會被epoch救援改寫()
    {
        // 最新一段是 16 時，但操作員選的是 17 時：必須照 17 時查（查無錄影就 FAIL），
        // 不能把真日期也改成「最新一段」。
        var context = new PlaybackContext
        {
            Latest = new DateTime(2026, 12, 4, 16, 0, 47, DateTimeKind.Utc),
        };

        var wire = QctekCommandHandler.Handle(
            QctekRequest.Nemo("OPENSECOND 6 2026 12 4 17 admin QCV8001_AUTH"), context);

        Assert.NotNull(wire);
        Assert.Equal("FAIL \0", Encoding.ASCII.GetString(wire!));
    }

}
