using System.Text;

namespace HeliVMS.Devices.Pongee;

/// <summary>
/// Pongee 門禁控制器協定封包（ProjPotocol.dll 還原，見 <c>ACCESS_CONTROL.md</c> §3／§3.1／§8）。
///
/// <para>
/// 共同結構：<b>控制字元</b>＋命令 token＋欄位＋結尾 <c>G</c>＋<c>CR LF</c>；
/// 只有 <c>&lt;05&gt;DOaa</c>（讀取）與 <c>&lt;06&gt;DOaa</c>（開門）不加 CR LF（與手冊一致）。
/// 位址一律兩位、補零（<c>00</c>–<c>99</c>，對應卡機 <c>F4=88aa</c>）；封包沒有 checksum／BCC。
/// </para>
/// <para>
/// <b>只建構與解析、不下發</b>：§3.1 的字面順序（token、欄位寬度、結尾 G、控制字元）已由
/// <c>tools/proto_frames_asm.txt</c> 逐指令確認，但欄位語意與實機接受度待實機封包驗證，
/// 所以這些建構器目前沒有被任何傳輸路徑呼叫。
/// </para>
/// </summary>
public static class PongeeFrame
{
    /// <summary>讀取命令的控制字元（ENQ）：<c>&lt;05&gt;DOaa</c>。</summary>
    public const byte ReadControl = 0x05;

    /// <summary>開門命令的控制字元（ACK）：<c>&lt;06&gt;DOaa</c>。</summary>
    public const byte OpenDoorControl = 0x06;

    /// <summary>SetHoliday／clock／BroadCast／DateAdjust／BufferCounter 的控制字元。</summary>
    public const byte Control07 = 0x07;

    /// <summary>PmCommand 的控制字元。</summary>
    public const byte PmCommandControl = 0x08;

    /// <summary>DutyCode／FunctionCode／Inquiry／InquiryTimeZone 的控制字元。</summary>
    public const byte Control09 = 0x09;

    /// <summary>PmCommandOver／TimeZone 的控制字元。</summary>
    public const byte Control12 = 0x12;

    /// <summary>Floor（VM）的控制字元。</summary>
    public const byte FloorControl = 0x13;

    private const byte Cr = 0x0D;
    private const byte Lf = 0x0A;
    private const byte G = (byte)'G';

    /// <summary>讀取一筆刷卡資料：<c>&lt;05&gt;DOaa</c>，aa 為兩位卡機位址，不加 CR LF。</summary>
    public static byte[] ReadRequest(byte address) => BuildDo(ReadControl, address);

    /// <summary>開門：<c>&lt;06&gt;DOaa</c>，aa 為兩位卡機位址，不加 CR LF。</summary>
    public static byte[] OpenDoor(byte address) => BuildDo(OpenDoorControl, address);

    /// <summary>
    /// PCP832 多卡機頻道開啟：<c>&lt;06&gt;A0n&lt;CR&gt;</c>，n＝通道號 00–15
    /// （<c>&lt;06&gt;A01&lt;0D&gt;</c> 是手冊範例；只有 CR、沒有 LF）。
    /// </summary>
    public static byte[] Pcp832ChannelOpen(byte channel)
    {
        if (channel > 15)
        {
            throw new ArgumentOutOfRangeException(nameof(channel), channel, "PCP832 通道號必須在 00–15 之間（A00–A15）。");
        }

        return
        [
            OpenDoorControl,
            (byte)'A',
            (byte)'0',
            (byte)('0' + channel / 10),
            (byte)('0' + channel % 10),
            Cr,
        ];
    }

    /// <summary>
    /// SetHoliday（<c>HM</c>）：控制字元 7＋<c>HM</c>＋<c>Mid(p,1,1)</c>＋<c>0</c>＋<c>Mid(p,3,1)</c>＋<c>G</c>＋CR LF。
    /// <paramref name="parameter"/> 的第 1 與第 3 個字元原樣填入（與 <c>Mid(p,1,1)</c>／<c>Mid(p,3,1)</c> 一致），
    /// 第 2 個字元位置固定補 <c>0</c>；參數內容的語意待實機確認。
    /// </summary>
    public static byte[] SetHoliday(string? parameter)
    {
        var p = parameter ?? string.Empty;
        if (p.Length < 3)
        {
            throw new ArgumentException("SetHoliday 的參數至少要有 3 個字元（組字會取第 1 與第 3 個字元）。", nameof(parameter));
        }

        return WithCrlf(Control07, "HM" + p[0] + "0" + p[2] + "G");
    }

    /// <summary>
    /// SetHolidayAll（<c>HM</c>，§261）：與 <see cref="SetHoliday"/> 共用同一個處理器（<c>ACCESS_CONTROL.md</c> §17：
    /// <c>SetHoliday</c>／<c>SetHolidayAll</c> 都呼叫 vtable <c>+0x760</c>），封包格式同為 <c>HM</c>；
    /// 但「全部假日」時 <paramref name="parameter"/> 的組法尚未由反組譯確認，呼叫端需自行給參數、待實機驗證。
    /// </summary>
    public static byte[] SetHolidayAll(string? parameter) => SetHoliday(parameter);

    /// <summary>
    /// PmCommand（<c>PM</c>）：控制字元 8＋<c>PM</c>＋<c>{first:00}</c>＋<c>0000</c>＋<c>{second:00}</c>＋<c>0000</c>＋<c>G</c>＋CR LF。
    /// 兩個 2 位參數（00–99）的語意待實機確認。
    /// </summary>
    public static byte[] PmCommand(byte first, byte second)
    {
        RequireByte2(first, nameof(first));
        RequireByte2(second, nameof(second));
        return WithCrlf(PmCommandControl, $"PM{first:00}0000{second:00}0000G");
    }

    /// <summary>
    /// PmCommandOver（<c>PM Over</c>）：控制字元 0x12＋<c>PM</c>＋<c>{first:00}</c>＋<c>0000</c>＋<c>G</c>＋CR LF。
    /// </summary>
    public static byte[] PmCommandOver(byte first)
    {
        RequireByte2(first, nameof(first));
        return WithCrlf(Control12, $"PM{first:00}0000G");
    }

    /// <summary>clock 校時（<c>WS</c>）：控制字元 7＋<c>WS</c>＋<c>0</c>＋<c>{address:00}</c>＋<c>G</c>＋CR LF。</summary>
    public static byte[] Clock(byte address) => WithCrlf(Control07, $"WS0{FormatAddress(address)}G");

    /// <summary>BroadCast 廣播（<c>WP</c>）：控制字元 7＋<c>WP</c>＋<c>0</c>＋<c>{address:00}</c>＋<c>G</c>＋CR LF。</summary>
    public static byte[] BroadCast(byte address) => WithCrlf(Control07, $"WP0{FormatAddress(address)}G");

    /// <summary>DateAdjust 日期調整（<c>YS</c>）：控制字元 7＋<c>YS</c>＋<c>{address:00}</c>＋<c>G</c>＋CR LF。</summary>
    public static byte[] DateAdjust(byte address) => WithCrlf(Control07, $"YS{FormatAddress(address)}G");

    /// <summary>
    /// DutyCode 勤務代碼（<c>FE … FCn</c>）：控制字元 9＋<c>FE</c>＋<c>{address:00}</c>＋<c>FC</c>＋<c>{dutyCode:0}</c>＋<c>G</c>＋CR LF。
    /// <paramref name="dutyCode"/> 為單一數字 0–9（<c>FC0</c> 為 §3.1 的字面範例）。
    /// </summary>
    public static byte[] DutyCode(byte address, byte dutyCode)
    {
        if (dutyCode > 9)
        {
            throw new ArgumentOutOfRangeException(nameof(dutyCode), dutyCode, "勤務代碼必須是 0–9 的單一數字（FE 00 FCn）。");
        }

        return WithCrlf(Control09, $"FE{FormatAddress(address)}FC{dutyCode}G");
    }

    /// <summary>
    /// FunctionCode 功能碼（<c>FE … F4=xxxx</c>）：控制字元 9＋<c>FE</c>＋<c>{address:00}</c>＋<c>{code}</c>＋<c>G</c>＋CR LF。
    /// <paramref name="code"/> 是 4 個字元（例：<c>3200</c>、<c>3300</c>、<c>3301</c>、<c>3801</c>、<c>3803</c>、<c>88aa</c>、<c>9900</c>–<c>9903</c>（手冊寫 <c>F4=990x</c>））。
    /// </summary>
    public static byte[] FunctionCode(byte address, string? code)
    {
        var normalized = (code ?? string.Empty).Trim();
        if (normalized.Length != 4)
        {
            throw new ArgumentException("功能碼必須剛好 4 個字元（例：3200／3803／88aa／9901）。", nameof(code));
        }

        foreach (var ch in normalized)
        {
            if (!char.IsAsciiHexDigit(ch))
            {
                throw new ArgumentException("功能碼只能是十六進位字元（0–9／a–f／A–F）。", nameof(code));
            }
        }

        return WithCrlf(Control09, $"FE{FormatAddress(address)}{normalized}G");
    }

    /// <summary>
    /// BufferCounter（<c>BC</c>）：控制字元 7＋<c>BC</c>＋<c>{address:00}</c>＋<c>R</c>＋<c>{counter:0000}</c>＋<c>G</c>＋CR LF。
    /// <paramref name="counter"/> 為 0–9999。
    /// </summary>
    public static byte[] BufferCounter(byte address, int counter)
    {
        if (counter is < 0 or > 9999)
        {
            throw new ArgumentOutOfRangeException(nameof(counter), counter, "BufferCounter 的計數值必須在 0–9999 之間（四位）。");
        }

        return WithCrlf(Control07, $"BC{FormatAddress(address)}R{counter:0000}G");
    }

    /// <summary>
    /// Inquiry（<c>PI</c>）：控制字元 9＋<c>PI</c>＋<c>{address:00}</c>＋<c>{inquiryCode:0000}</c>＋<c>G</c>＋CR LF。
    /// <paramref name="inquiryCode"/> 為 0–9999（四位）。
    /// </summary>
    public static byte[] Inquiry(byte address, int inquiryCode)
    {
        if (inquiryCode is < 0 or > 9999)
        {
            throw new ArgumentOutOfRangeException(nameof(inquiryCode), inquiryCode, "Inquiry 的代碼必須在 0–9999 之間（四位）。");
        }

        return WithCrlf(Control09, $"PI{FormatAddress(address)}{inquiryCode:0000}G");
    }

    /// <summary>
    /// TimeZone（<c>ZM</c>）：控制字元 0x12＋<c>ZM</c>＋<c>{address:00}</c>＋<c>{timeZoneNo:0000}</c>＋<c>00</c>＋<c>1100G</c>＋CR LF。
    /// <paramref name="timeZoneNo"/> 為 0–9999（四位）。
    /// </summary>
    public static byte[] TimeZone(byte address, int timeZoneNo)
    {
        if (timeZoneNo is < 0 or > 9999)
        {
            throw new ArgumentOutOfRangeException(nameof(timeZoneNo), timeZoneNo, "時區代號必須在 0–9999 之間（四位）。");
        }

        return WithCrlf(Control12, $"ZM{FormatAddress(address)}{timeZoneNo:0000}001100G");
    }

    /// <summary>
    /// InquiryTimeZone（<c>ZI</c>）：控制字元 9＋<c>ZI</c>＋<c>{address:00}</c>＋<c>G</c>＋CR LF。
    /// </summary>
    public static byte[] InquiryTimeZone(byte address) => WithCrlf(Control09, $"ZI{FormatAddress(address)}G");

    /// <summary>
    /// Floor（<c>VM</c>）：控制字元 0x13＋<c>VM</c>＋<c>{address:00}</c>＋<c>9999</c>＋<c>{floorMask}</c>＋<c>G</c>＋CR LF。
    /// <paramref name="floorMask"/> 是 16 位數字（樓層／電梯遮罩，原組語以 <c>0000000000000000</c> 格式化）。
    /// </summary>
    public static byte[] Floor(byte address, string? floorMask)
    {
        var mask = (floorMask ?? string.Empty).Trim();
        if (mask.Length != 16)
        {
            throw new ArgumentException("Floor 的樓層遮罩必須剛好 16 位數字。", nameof(floorMask));
        }

        foreach (var ch in mask)
        {
            if (!char.IsAsciiDigit(ch))
            {
                throw new ArgumentException("Floor 的樓層遮罩只能是數字。", nameof(floorMask));
            }
        }

        return WithCrlf(FloorControl, $"VM{FormatAddress(address)}9999{mask}G");
    }

    private static byte[] BuildDo(byte control, byte address)
    {
        if (address > 99)
        {
            throw new ArgumentOutOfRangeException(
                nameof(address),
                address,
                "卡機位址必須在 00–99 之間（F4=88aa 只收兩位）。");
        }

        return
        [
            control,
            (byte)'D',
            (byte)'O',
            (byte)('0' + address / 10),
            (byte)('0' + address % 10),
        ];
    }

    private static void RequireByte2(byte value, string name)
    {
        if (value > 99)
        {
            throw new ArgumentOutOfRangeException(name, value, "此欄位是兩位（00–99）。");
        }
    }

    private static string FormatAddress(byte address)
    {
        if (address > 99)
        {
            throw new ArgumentOutOfRangeException(nameof(address), address, "卡機位址必須在 00–99 之間（F4=88aa 只收兩位）。");
        }

        return $"{address:00}";
    }

    private static byte[] WithCrlf(byte control, string body)
    {
        var ascii = Encoding.ASCII.GetBytes(body);
        var frame = new byte[1 + ascii.Length + 2];
        frame[0] = control;
        ascii.CopyTo(frame, 1);
        frame[^2] = Cr;
        frame[^1] = Lf;
        return frame;
    }
}
