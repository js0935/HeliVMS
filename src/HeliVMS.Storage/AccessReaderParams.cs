using Microsoft.Data.Sqlite;

namespace HeliVMS.Storage;

/// <summary>
/// 讀卡機／控制器參數（§238）：對應 Pongee <c>Door</c> 表裡「控制器屬性」（<c>frmCtrProperty</c>）
/// 那一組欄位，一扇門一列。
///
/// <para>
/// <b>本表目前只存與顯示</b>：實機封包（<c>UploadReaderParameter</c> 的欄位順序）尚未逐位確認，
/// 所以這些值還不下發到卡機，也不參與門禁判定（判定仍用 <c>access_doors</c> 的
/// <c>open_seconds</c>／<c>repeat_card_seconds</c> 等既有欄位）。等封包到位再接上下發。
/// </para>
/// <para>
/// <c>OpenSecCode</c> 沿用 Pongee 的語意：<b>0＝關閉、1–98＝半秒為單位、99＝持續開門</b>，
/// 與 HeliVMS 自己的 <c>open_seconds</c>（1–600 秒）不是同一個刻度，所以另外存一份原值，
/// 顯示時換算成秒（見 <see cref="OpenSecondsFromCode"/>）。
/// </para>
/// </summary>
public sealed record AccessReaderParams
{
    /// <summary>開門秒數碼（Pongee <c>DoorOpenSec</c>）：0＝關閉、1–98＝半秒、99＝持續。</summary>
    public int OpenSecCode { get; init; } = 10;

    /// <summary>開門監視（<c>Watch</c>）。</summary>
    public int Watch { get; init; }

    /// <summary>開門監視時間（秒）。</summary>
    public int WatchSeconds { get; init; }

    /// <summary>啟動防盜（<c>Safety</c>）。</summary>
    public int Safety { get; init; }

    /// <summary>嘗試錯誤次數（<c>TrialError</c>，00–99）。</summary>
    public int TrialError { get; init; }

    /// <summary>重複卡號比對秒數（<c>RepeatCardTime</c>，00–99，預設 5）。</summary>
    public int RepeatCardTime { get; init; } = 5;

    /// <summary>比對模式（<c>Polling</c>）：0＝電腦比對（direct）、1＝卡機比對（polling）。</summary>
    public int Polling { get; init; }

    /// <summary>開啟 2.4G 接收模組（<c>Support24G</c>）。</summary>
    public int Support24G { get; init; }

    /// <summary>防碰撞卡片數量（0–80）。</summary>
    public int AntiCollision { get; init; }

    /// <summary>讀卡開門方式（<c>OpCard</c>）：card_only／card_password／card_or_pin／pin_only。</summary>
    public string OpCard { get; init; } = "card_only";

    /// <summary>啟動個人模式（<c>Password</c>）。</summary>
    public int PersonMode { get; init; }

    /// <summary>防脅迫（個人密碼）。</summary>
    public int DuressPerson { get; init; }

    /// <summary>防脅迫（門密碼）。</summary>
    public int DuressDoor { get; init; }

    /// <summary>讀卡滿筆數不自動清除（<c>8700</c>）。</summary>
    public int NoAutoClear8700 { get; init; }

    /// <summary>錯誤記錄儲存（<c>ErrorSave</c>）。</summary>
    public int ErrorSave { get; init; }

    /// <summary>自動切換讀卡模式的時區代號（<c>cardtZ</c>）；空白＝停用。</summary>
    public string? CardSwitchTimezone { get; init; }

    /// <summary>啟動自動報時。</summary>
    public int AutoTimeSignal { get; init; }

    /// <summary>開門按鈕記錄儲存（<c>chkSavePushButton</c>）。</summary>
    public int SavePushButton { get; init; }

    /// <summary>啟動人員姓名顯示（<c>ShowName</c>）。</summary>
    public int ShowName { get; init; }

    /// <summary>RS-422 多卡機連接模式（<c>MultiController</c>）。</summary>
    public int MultiController { get; init; }

    /// <summary>連線模式（<c>ConnectMode</c>）：online＝即時、offline＝離線。</summary>
    public string ConnectMode { get; init; } = "online";

    /// <summary>傳輸時間（毫秒，<c>UploadTimeOut</c>）。</summary>
    public int UploadTimeoutMs { get; init; }

    /// <summary>接收傳輸時間（毫秒，<c>RevTimeOut</c>）。</summary>
    public int RevTimeoutMs { get; init; }

    /// <summary>卡號位碼（<c>CardDigits</c>）。</summary>
    public int CardDigits { get; init; } = 10;

    /// <summary>卡機機型（<c>ReaderType</c>）；空白＝未選。</summary>
    public string? ReaderType { get; init; }

    /// <summary>頻道（<c>Channel</c>）。</summary>
    public int Channel { get; init; }

    /// <summary>IP 話機（<c>IPphone</c>）。</summary>
    public string? IpPhone { get; init; }

    /// <summary>IP 位址（<c>IPAddress</c>）。</summary>
    public string? IpAddress { get; init; }

    /// <summary>卡號格式（<c>frmAdvanced</c> 的卡號格式）。</summary>
    public string? CardFormat { get; init; }

    /// <summary>鍵盤鎖定（<c>frmAdvanced</c>：設定／解除鍵盤鎖）。</summary>
    public int KeypadLock { get; init; }

    /// <summary>自訂訊息（<c>frmAdvanced</c>：自訂／固定訊息）。</summary>
    public int CustomMessage { get; init; }

    /// <summary>反折返清除（<c>frmAdvanced</c>）。</summary>
    public int AntiPassbackClear { get; init; }

    /// <summary>自動清除於 N 小時後（<c>frmAdvanced</c>）。</summary>
    public int AutoClearHours { get; init; }

    /// <summary>LCD 顯示員工代號（<c>frmAdvanced</c>）。</summary>
    public int LcdShowEmpId { get; init; }

    /// <summary>啟動報時（<c>frmAdvanced</c>）。</summary>
    public int AdvancedTimeSignal { get; init; }

    /// <summary>最後儲存時間（UTC）。</summary>
    public DateTime? UpdatedUtc { get; init; }

    /// <summary>讀卡開門方式的合法值。</summary>
    public static readonly string[] OpenModes = ["card_only", "card_password", "card_or_pin", "pin_only"];

    /// <summary>連線模式的合法值。</summary>
    public static readonly string[] ConnectModes = ["online", "offline"];

    /// <summary>SDK 文件列出的機型（§11.2）。</summary>
    public static readonly string[] ReaderTypes =
    [
        "3750", "3760", "6730", "6750", "2750", "PG2750", "PR3762", "6750V",
        "1074", "370/377", "3790", "PP6750VX", "PP56", "3760v",
    ];

    /// <summary>把 <see cref="OpenSecCode"/> 換算成秒；0＝關閉回 0、99＝持續回 <c>null</c>（持續，沒有秒數）。</summary>
    public static double? OpenSecondsFromCode(int code)
        => code switch
        {
            <= 0 => 0,
            >= 99 => null,
            _ => code / 2.0,
        };

    /// <summary>驗證所有欄位；不合法時丟 <see cref="ArgumentException"/>（訊息直接給使用者看）。</summary>
    public void Validate()
    {
        RequireRange(OpenSecCode, 0, 99, "開門秒數碼必須在 0–99 之間（0＝關閉、1–98＝半秒、99＝持續）");
        RequireRange(WatchSeconds, 0, 9999, "開門監視時間必須在 0–9999 秒之間");
        RequireRange(TrialError, 0, 99, "嘗試錯誤次數必須在 0–99 之間");
        RequireRange(RepeatCardTime, 0, 99, "重複卡號比對秒數必須在 0–99 之間");
        RequireRange(AntiCollision, 0, 80, "防碰撞卡片數量必須在 0–80 之間");
        RequireRange(UploadTimeoutMs, 0, 60000, "傳輸時間必須在 0–60000 毫秒之間");
        RequireRange(RevTimeoutMs, 0, 60000, "接收傳輸時間必須在 0–60000 毫秒之間");
        RequireRange(CardDigits, 1, 16, "卡號位碼必須在 1–16 之間");
        RequireRange(Channel, 0, 255, "頻道必須在 0–255 之間");
        RequireRange(AutoClearHours, 0, 999, "自動清除小時數必須在 0–999 之間");

        if (!OpenModes.Contains(OpCard, StringComparer.Ordinal))
        {
            throw new ArgumentException("讀卡開門方式必須是 card_only／card_password／card_or_pin／pin_only。", nameof(OpCard));
        }

        if (!ConnectModes.Contains(ConnectMode, StringComparer.Ordinal))
        {
            throw new ArgumentException("連線模式必須是 online 或 offline。", nameof(ConnectMode));
        }

        if (!string.IsNullOrWhiteSpace(ReaderType) && !ReaderTypes.Contains(ReaderType, StringComparer.Ordinal))
        {
            throw new ArgumentException("卡機機型不在已知清單內。", nameof(ReaderType));
        }
    }

    private static void RequireRange(int value, int min, int max, string message)
    {
        if (value < min || value > max)
        {
            throw new ArgumentException(message);
        }
    }
}

/// <summary>
/// 讀卡機參數倉儲（§238，SqliteStore v74）：一扇門一列（<c>access_door_params</c>），
/// 沒存過時回預設值（不寫入）。
/// </summary>
public sealed class AccessReaderParamsRepository
{
    private readonly SqliteStore _store;

    public AccessReaderParamsRepository(SqliteStore store) => _store = store;

    /// <summary>讀某扇門的參數；沒存過回預設值，門不存在回 <c>null</c>。</summary>
    public AccessReaderParams? Get(long doorId)
    {
        if (!DoorExists(doorId))
        {
            return null;
        }

        var rows = _store.Query(
            """
            SELECT open_sec_code, watch, watch_seconds, safety, trial_error, repeat_card_time,
                   polling, support24g, anti_collision, op_card, person_mode, duress_person,
                   duress_door, no_auto_clear_8700, error_save, card_switch_tz, auto_time_signal,
                   save_push_button, show_name, multi_controller, connect_mode, upload_timeout_ms,
                   rev_timeout_ms, card_digits, reader_type, channel, ip_phone, ip_address,
                   card_format, keypad_lock, custom_message, anti_passback_clear, auto_clear_hours,
                   lcd_show_emp_id, advanced_time_signal, updated_utc
            FROM access_door_params
            WHERE door_id = $d;
            """,
            static r =>
            {
                var list = new List<AccessReaderParams>();
                while (r.Read())
                {
                    list.Add(Read(r));
                }

                return list;
            },
            cmd => cmd.Parameters.AddWithValue("$d", doorId));

        return rows.Count > 0 ? rows[0] : new AccessReaderParams();
    }

    /// <summary>儲存某扇門的參數（整列取代；先驗證）。門不存在回 <c>false</c>。</summary>
    public bool Save(long doorId, AccessReaderParams p)
    {
        ArgumentNullException.ThrowIfNull(p);
        p.Validate();

        if (!DoorExists(doorId))
        {
            return false;
        }

        var now = DateTime.UtcNow;
        _store.Execute(
            """
            INSERT INTO access_door_params (
                door_id, open_sec_code, watch, watch_seconds, safety, trial_error, repeat_card_time,
                polling, support24g, anti_collision, op_card, person_mode, duress_person, duress_door,
                no_auto_clear_8700, error_save, card_switch_tz, auto_time_signal, save_push_button,
                show_name, multi_controller, connect_mode, upload_timeout_ms, rev_timeout_ms,
                card_digits, reader_type, channel, ip_phone, ip_address, card_format, keypad_lock,
                custom_message, anti_passback_clear, auto_clear_hours, lcd_show_emp_id,
                advanced_time_signal, updated_utc)
            VALUES (
                $d, $osc, $w, $ws, $sf, $te, $rc,
                $po, $g24, $ac, $oc, $pm, $dp, $dd,
                $na, $es, $ctz, $ats, $spb,
                $sn, $mc, $cm, $ut, $rt,
                $cd, $rtp, $ch, $ip, $ipa, $cf, $kl,
                $cmsg, $apb, $ach, $lcd,
                $adv, $now)
            ON CONFLICT(door_id) DO UPDATE SET
                open_sec_code = excluded.open_sec_code,
                watch = excluded.watch,
                watch_seconds = excluded.watch_seconds,
                safety = excluded.safety,
                trial_error = excluded.trial_error,
                repeat_card_time = excluded.repeat_card_time,
                polling = excluded.polling,
                support24g = excluded.support24g,
                anti_collision = excluded.anti_collision,
                op_card = excluded.op_card,
                person_mode = excluded.person_mode,
                duress_person = excluded.duress_person,
                duress_door = excluded.duress_door,
                no_auto_clear_8700 = excluded.no_auto_clear_8700,
                error_save = excluded.error_save,
                card_switch_tz = excluded.card_switch_tz,
                auto_time_signal = excluded.auto_time_signal,
                save_push_button = excluded.save_push_button,
                show_name = excluded.show_name,
                multi_controller = excluded.multi_controller,
                connect_mode = excluded.connect_mode,
                upload_timeout_ms = excluded.upload_timeout_ms,
                rev_timeout_ms = excluded.rev_timeout_ms,
                card_digits = excluded.card_digits,
                reader_type = excluded.reader_type,
                channel = excluded.channel,
                ip_phone = excluded.ip_phone,
                ip_address = excluded.ip_address,
                card_format = excluded.card_format,
                keypad_lock = excluded.keypad_lock,
                custom_message = excluded.custom_message,
                anti_passback_clear = excluded.anti_passback_clear,
                auto_clear_hours = excluded.auto_clear_hours,
                lcd_show_emp_id = excluded.lcd_show_emp_id,
                advanced_time_signal = excluded.advanced_time_signal,
                updated_utc = excluded.updated_utc;
            """,
            cmd =>
            {
                cmd.Parameters.AddWithValue("$d", doorId);
                cmd.Parameters.AddWithValue("$osc", p.OpenSecCode);
                cmd.Parameters.AddWithValue("$w", p.Watch);
                cmd.Parameters.AddWithValue("$ws", p.WatchSeconds);
                cmd.Parameters.AddWithValue("$sf", p.Safety);
                cmd.Parameters.AddWithValue("$te", p.TrialError);
                cmd.Parameters.AddWithValue("$rc", p.RepeatCardTime);
                cmd.Parameters.AddWithValue("$po", p.Polling);
                cmd.Parameters.AddWithValue("$g24", p.Support24G);
                cmd.Parameters.AddWithValue("$ac", p.AntiCollision);
                cmd.Parameters.AddWithValue("$oc", p.OpCard);
                cmd.Parameters.AddWithValue("$pm", p.PersonMode);
                cmd.Parameters.AddWithValue("$dp", p.DuressPerson);
                cmd.Parameters.AddWithValue("$dd", p.DuressDoor);
                cmd.Parameters.AddWithValue("$na", p.NoAutoClear8700);
                cmd.Parameters.AddWithValue("$es", p.ErrorSave);
                cmd.Parameters.AddWithValue("$ctz", (object?)p.CardSwitchTimezone ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$ats", p.AutoTimeSignal);
                cmd.Parameters.AddWithValue("$spb", p.SavePushButton);
                cmd.Parameters.AddWithValue("$sn", p.ShowName);
                cmd.Parameters.AddWithValue("$mc", p.MultiController);
                cmd.Parameters.AddWithValue("$cm", p.ConnectMode);
                cmd.Parameters.AddWithValue("$ut", p.UploadTimeoutMs);
                cmd.Parameters.AddWithValue("$rt", p.RevTimeoutMs);
                cmd.Parameters.AddWithValue("$cd", p.CardDigits);
                cmd.Parameters.AddWithValue("$rtp", (object?)p.ReaderType ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$ch", p.Channel);
                cmd.Parameters.AddWithValue("$ip", (object?)p.IpPhone ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$ipa", (object?)p.IpAddress ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$cf", (object?)p.CardFormat ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$kl", p.KeypadLock);
                cmd.Parameters.AddWithValue("$cmsg", p.CustomMessage);
                cmd.Parameters.AddWithValue("$apb", p.AntiPassbackClear);
                cmd.Parameters.AddWithValue("$ach", p.AutoClearHours);
                cmd.Parameters.AddWithValue("$lcd", p.LcdShowEmpId);
                cmd.Parameters.AddWithValue("$adv", p.AdvancedTimeSignal);
                cmd.Parameters.AddWithValue("$now", now.ToString("O"));
            });

        return true;
    }

    private bool DoorExists(long doorId)
        => _store.Query(
            "SELECT 1 FROM access_doors WHERE id = $d;",
            static r => r.Read(),
            cmd => cmd.Parameters.AddWithValue("$d", doorId));

    private static AccessReaderParams Read(SqliteDataReader r) => new()
    {
        OpenSecCode = r.GetInt32(0),
        Watch = r.GetInt32(1),
        WatchSeconds = r.GetInt32(2),
        Safety = r.GetInt32(3),
        TrialError = r.GetInt32(4),
        RepeatCardTime = r.GetInt32(5),
        Polling = r.GetInt32(6),
        Support24G = r.GetInt32(7),
        AntiCollision = r.GetInt32(8),
        OpCard = r.GetString(9),
        PersonMode = r.GetInt32(10),
        DuressPerson = r.GetInt32(11),
        DuressDoor = r.GetInt32(12),
        NoAutoClear8700 = r.GetInt32(13),
        ErrorSave = r.GetInt32(14),
        CardSwitchTimezone = r.IsDBNull(15) ? null : r.GetString(15),
        AutoTimeSignal = r.GetInt32(16),
        SavePushButton = r.GetInt32(17),
        ShowName = r.GetInt32(18),
        MultiController = r.GetInt32(19),
        ConnectMode = r.GetString(20),
        UploadTimeoutMs = r.GetInt32(21),
        RevTimeoutMs = r.GetInt32(22),
        CardDigits = r.GetInt32(23),
        ReaderType = r.IsDBNull(24) ? null : r.GetString(24),
        Channel = r.GetInt32(25),
        IpPhone = r.IsDBNull(26) ? null : r.GetString(26),
        IpAddress = r.IsDBNull(27) ? null : r.GetString(27),
        CardFormat = r.IsDBNull(28) ? null : r.GetString(28),
        KeypadLock = r.GetInt32(29),
        CustomMessage = r.GetInt32(30),
        AntiPassbackClear = r.GetInt32(31),
        AutoClearHours = r.GetInt32(32),
        LcdShowEmpId = r.GetInt32(33),
        AdvancedTimeSignal = r.GetInt32(34),
        UpdatedUtc = r.IsDBNull(35) ? null : DateTime.Parse(r.GetString(35), System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.RoundtripKind),
    };
}
