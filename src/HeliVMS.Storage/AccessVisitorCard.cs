using System.Globalization;
using System.Text;
using HeliVMS.Shared;
using Microsoft.Data.Sqlite;

namespace HeliVMS.Storage;

/// <summary>
/// 訪客／臨時卡（§281）：訪客姓名、公司、被訪人、證件號、陪同人、備註、臨時卡號、有效起迄、
/// 狀態（issued／checked-in／checked-out／revoked／expired）與簽到／簽離時刻。
/// </summary>
public sealed record AccessVisitorCard(
    long Id,
    string VisitorName,
    string Company,
    string HostName,
    string IdNumber,
    string Escort,
    string Note,
    string CardNo,
    DateTime ValidFromUtc,
    DateTime ValidToUtc,
    string Status,
    DateTime? CheckedInUtc,
    DateTime? CheckedOutUtc,
    DateTime CreatedUtc,
    DateTime? UpdatedUtc);

/// <summary>訪客／臨時卡的欄位規則、狀態機與到期判定（§281）。</summary>
public static class AccessVisitorCardRules
{
    public const int MaxNameLength = 100;
    public const int MaxTextLength = 100;
    public const int MaxNoteLength = 500;
    public const int MaxStayDays = 90;

    public const string StatusIssued = "issued";
    public const string StatusCheckedIn = "checked-in";
    public const string StatusCheckedOut = "checked-out";
    public const string StatusRevoked = "revoked";
    public const string StatusExpired = "expired";

    public static readonly string[] Statuses =
        [StatusIssued, StatusCheckedIn, StatusCheckedOut, StatusRevoked, StatusExpired];

    /// <summary>正規化狀態字串（空白＝issued）；不認識回 <c>null</c>。</summary>
    public static string? TryNormalizeStatus(string? status)
    {
        var value = (status ?? string.Empty).Trim().ToLowerInvariant();
        if (value.Length == 0)
        {
            return StatusIssued;
        }

        return Statuses.Contains(value, StringComparer.Ordinal) ? value : null;
    }

    /// <summary>驗證訪客欄位與有效區間；不合法丟 <see cref="ArgumentException"/>。</summary>
    public static void Validate(
        string? visitorName,
        string? company,
        string? hostName,
        string? idNumber,
        string? escort,
        string? note,
        string? cardNo,
        DateTime validFromUtc,
        DateTime validToUtc)
    {
        var name = AccessLimits.CheckLength(visitorName, MaxNameLength, "訪客姓名");
        if (name.Length == 0)
        {
            throw new ArgumentException("訪客姓名不能是空白。", nameof(visitorName));
        }

        AccessLimits.CheckLength(company, MaxTextLength, "公司");
        AccessLimits.CheckLength(hostName, MaxTextLength, "被訪人");
        AccessLimits.CheckLength(idNumber, MaxTextLength, "證件號");
        AccessLimits.CheckLength(escort, MaxTextLength, "陪同人");
        AccessLimits.CheckLength(note, MaxNoteLength, "備註");
        AccessLimits.CheckLength(cardNo, AccessLimits.MaxCardNoLength, "臨時卡號");

        if (validToUtc <= validFromUtc)
        {
            throw new ArgumentException("有效迄必須晚於有效起。", nameof(validToUtc));
        }

        if ((validToUtc - validFromUtc).TotalDays > MaxStayDays)
        {
            throw new ArgumentException($"有效區間不可超過 {MaxStayDays} 天。", nameof(validToUtc));
        }
    }

    /// <summary>到期判定：狀態是 issued／checked-in 且已過有效迄 → expired；其餘原樣。</summary>
    public static string EffectiveStatus(AccessVisitorCard card, DateTime nowUtc)
    {
        ArgumentNullException.ThrowIfNull(card);
        if (card.Status is StatusIssued or StatusCheckedIn && nowUtc > card.ValidToUtc)
        {
            return StatusExpired;
        }

        return card.Status;
    }

    /// <summary>這張訪客卡現在是否仍有效（狀態 issued／checked-in 且在有效區間內）。</summary>
    public static bool IsActive(AccessVisitorCard card, DateTime nowUtc)
    {
        ArgumentNullException.ThrowIfNull(card);
        return EffectiveStatus(card, nowUtc) is StatusIssued or StatusCheckedIn
               && nowUtc >= card.ValidFromUtc
               && nowUtc <= card.ValidToUtc;
    }
}

/// <summary>
/// 訪客到期提醒與自動失效排程設定（§282）：啟用（預設關）、到期前提醒小時（1–24，預設 2）與
/// 過期記錄保留天數（§284，1–3650，預設 30）。
/// </summary>
public sealed record AccessVisitorScheduleSettings(bool Enabled, int WarnHours, int RetainDays = AccessVisitorSchedulePolicy.DefaultRetainDays);

/// <summary>訪客到期排程的設定鍵與到期判斷（§282）。</summary>
public static class AccessVisitorSchedulePolicy
{
    /// <summary>自動巡檢開關（<c>0</c>／<c>1</c>，預設 0＝關）。</summary>
    public const string EnabledSettingKey = "access.visitor.auto_enabled";

    /// <summary>到期前幾小時提醒（1–24，預設 2）。</summary>
    public const string WarnHoursSettingKey = "access.visitor.warn_hours";

    /// <summary>過期訪客記錄保留天數（1–3650，預設 30；§284 清理用）。</summary>
    public const string RetainDaysSettingKey = "access.visitor.retain_days";

    public const int DefaultWarnHours = 2;
    public const int MinWarnHours = 1;
    public const int MaxWarnHours = 24;

    public const int DefaultRetainDays = 30;
    public const int MinRetainDays = 1;
    public const int MaxRetainDays = 3650;

    public static bool IsValidWarnHours(int value) => value >= MinWarnHours && value <= MaxWarnHours;

    public static bool IsValidRetainDays(int value) => value >= MinRetainDays && value <= MaxRetainDays;

    /// <summary>讀設定；缺值或壞值用預設，超出範圍夾回邊界。</summary>
    public static AccessVisitorScheduleSettings ReadSettings(SettingsRepository settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var raw = settings.Get(WarnHoursSettingKey);
        var hours = int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value)
            ? Math.Clamp(value, MinWarnHours, MaxWarnHours)
            : DefaultWarnHours;
        var retainRaw = settings.Get(RetainDaysSettingKey);
        var retainDays = int.TryParse(retainRaw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var retain)
            ? Math.Clamp(retain, MinRetainDays, MaxRetainDays)
            : DefaultRetainDays;
        return new(settings.GetOrDefault(EnabledSettingKey, "0") == "1", hours, retainDays);
    }
}

/// <summary>訪客／臨時卡 CSV 輸出（§281）：含標題列、不含 BOM。</summary>
public static class AccessVisitorCardCsv
{
    /// <summary>欄位標題（繁體中文）。</summary>
    public static readonly string[] Header =
    [
        "訪客姓名", "公司", "被訪人", "證件號", "陪同人", "卡號", "有效起(UTC)", "有效迄(UTC)", "狀態", "簽到(UTC)", "簽離(UTC)", "備註",
    ];

    /// <summary>輸出完整 CSV（含標題列，不含 BOM）。</summary>
    public static string Render(IReadOnlyList<AccessVisitorCard> rows, DateTime? nowUtc = null)
    {
        ArgumentNullException.ThrowIfNull(rows);
        var now = nowUtc ?? DateTime.UtcNow;
        var sb = new StringBuilder();
        sb.Append(string.Join(",", Header.Select(Field))).Append("\r\n");
        foreach (var r in rows)
        {
            sb.Append(string.Join(",", new[]
            {
                r.VisitorName,
                r.Company,
                r.HostName,
                r.IdNumber,
                r.Escort,
                r.CardNo,
                SqliteStore.Iso(r.ValidFromUtc),
                SqliteStore.Iso(r.ValidToUtc),
                AccessVisitorCardRules.EffectiveStatus(r, now),
                r.CheckedInUtc is { } ci ? SqliteStore.Iso(ci) : string.Empty,
                r.CheckedOutUtc is { } co ? SqliteStore.Iso(co) : string.Empty,
                r.Note,
            }.Select(Field))).Append("\r\n");
        }

        return sb.ToString();
    }

    private static string Field(string? value)
    {
        var text = value ?? string.Empty;
        if (text.Contains(',') || text.Contains('"') || text.Contains('\n') || text.Contains('\r'))
        {
            return "\"" + text.Replace("\"", "\"\"") + "\"";
        }

        return text;
    }
}

/// <summary>
/// 訪客／臨時卡倉儲（§281，SqliteStore v87）：<c>access_visitor_cards</c> 的 CRUD、一鍵發臨時卡
/// （可自動建 <c>access_cards</c> 並設有效期）、簽到／簽離／撤銷與到期自動失效（<see cref="ExpireDue"/>）。
/// </summary>
public sealed class AccessVisitorCardRepository
{
    private readonly SqliteStore _store;
    private readonly AccessCardRepository _cards;
    private readonly AlarmEventRepository _events;
    private readonly AccessPermissionRepository _permissions;
    private readonly AccessDoorRepository _doors;

    public AccessVisitorCardRepository(SqliteStore store)
    {
        _store = store;
        _cards = new AccessCardRepository(store);
        _events = new AlarmEventRepository(store);
        _permissions = new AccessPermissionRepository(store);
        _doors = new AccessDoorRepository(store);
    }

    /// <summary>
    /// 整批設定某張卡的「可通行門」權限（§283）：先移除該卡既有的門權限，再對每個門設 allow（去重）；
    /// 空集合＝清空該卡的門權限。卡號不存在回 0（不建卡）；門不存在丟 <see cref="ArgumentException"/>。
    /// 回傳實際設定的門數。
    /// </summary>
    public int SetDoorPermissions(string? cardNo, IEnumerable<long>? doorIds)
    {
        var card = _cards.FindByCardNo((cardNo ?? string.Empty).Trim());
        if (card is null)
        {
            return 0;
        }

        var doors = (doorIds ?? []).Distinct().ToList();
        foreach (var doorId in doors)
        {
            if (_doors.Get(doorId) is null)
            {
                throw new ArgumentException($"找不到門（id={doorId}）。", nameof(doorIds));
            }
        }

        _store.InTransaction(() =>
        {
            foreach (var existing in _permissions.ListByCard(card.Id))
            {
                _permissions.Revoke(card.Id, existing.DoorId);
            }

            foreach (var doorId in doors)
            {
                _permissions.Set(card.Id, doorId, allowed: true);
            }
        });
        return doors.Count;
    }

    /// <summary>
    /// 到期前提醒名單（§282）：狀態 issued／checked-in、有效迄在 <paramref name="nowUtc"/> 之後且
    /// 不超過 <paramref name="warnHours"/> 小時內者。
    /// </summary>
    public IReadOnlyList<AccessVisitorCard> ListExpiringWithin(DateTime nowUtc, int warnHours)
    {
        var until = SqliteStore.Iso(nowUtc.AddHours(Math.Max(1, warnHours)));
        var now = SqliteStore.Iso(nowUtc);
        return _store.Query(
            """
            SELECT id, visitor_name, company, host_name, id_number, escort, note, card_no,
                   valid_from_utc, valid_to_utc, status, checked_in_utc, checked_out_utc, created_utc, updated_utc
            FROM access_visitor_cards
            WHERE status IN ('issued','checked-in') AND valid_to_utc >= $now AND valid_to_utc <= $until
            ORDER BY valid_to_utc, id;
            """,
            static r =>
            {
                var list = new List<AccessVisitorCard>();
                while (r.Read())
                {
                    list.Add(Read(r));
                }

                return list;
            },
            cmd =>
            {
                cmd.Parameters.AddWithValue("$now", now);
                cmd.Parameters.AddWithValue("$until", until);
            });
    }

    /// <summary>
    /// 清理過期訪客記錄（§284）：狀態是 expired／checked-out／revoked 且有效迄早於
    /// <paramref name="nowUtc"/> 減 <paramref name="retainDays"/> 天者刪除，回傳刪除筆數。
    /// </summary>
    public int PurgeExpired(DateTime nowUtc, int retainDays)
    {
        if (retainDays < AccessVisitorSchedulePolicy.MinRetainDays)
        {
            return 0;
        }

        var cutoff = SqliteStore.Iso(nowUtc.AddDays(-Math.Min(retainDays, AccessVisitorSchedulePolicy.MaxRetainDays)));
        var before = _store.Query(
            """
            SELECT COUNT(*) FROM access_visitor_cards
            WHERE status IN ('expired','checked-out','revoked') AND valid_to_utc < $cutoff;
            """,
            static r => r.Read() ? r.GetInt64(0) : 0,
            cmd => cmd.Parameters.AddWithValue("$cutoff", cutoff));
        if (before == 0)
        {
            return 0;
        }

        _store.Execute(
            """
            DELETE FROM access_visitor_cards
            WHERE status IN ('expired','checked-out','revoked') AND valid_to_utc < $cutoff;
            """,
            cmd => cmd.Parameters.AddWithValue("$cutoff", cutoff));
        return (int)before;
    }

    /// <summary>已過有效迄但狀態仍是 issued／checked-in 的訪客卡（§282 自動失效前先取出來寫事件）。</summary>
    public IReadOnlyList<AccessVisitorCard> ListDueForExpiry(DateTime nowUtc)
    {
        var now = SqliteStore.Iso(nowUtc);
        return _store.Query(
            """
            SELECT id, visitor_name, company, host_name, id_number, escort, note, card_no,
                   valid_from_utc, valid_to_utc, status, checked_in_utc, checked_out_utc, created_utc, updated_utc
            FROM access_visitor_cards
            WHERE status IN ('issued','checked-in') AND valid_to_utc < $now
            ORDER BY valid_to_utc, id;
            """,
            static r =>
            {
                var list = new List<AccessVisitorCard>();
                while (r.Read())
                {
                    list.Add(Read(r));
                }

                return list;
            },
            cmd => cmd.Parameters.AddWithValue("$now", now));
    }

    /// <summary>先把到期的 issued／checked-in 訪客卡標成 expired，回傳更新筆數。</summary>
    public int ExpireDue(DateTime? nowUtc = null)
    {
        var now = SqliteStore.Iso(nowUtc ?? DateTime.UtcNow);
        var before = _store.Query(
            """
            SELECT COUNT(*) FROM access_visitor_cards
            WHERE status IN ('issued','checked-in') AND valid_to_utc < $now;
            """,
            static r => r.Read() ? r.GetInt64(0) : 0,
            cmd => cmd.Parameters.AddWithValue("$now", now));
        if (before == 0)
        {
            return 0;
        }

        _store.Execute(
            """
            UPDATE access_visitor_cards
            SET status = 'expired', updated_utc = $now
            WHERE status IN ('issued','checked-in') AND valid_to_utc < $now;
            """,
            cmd => cmd.Parameters.AddWithValue("$now", now));
        return (int)before;
    }

    /// <summary>全部訪客卡（先處理到期），依建立時間新到舊。</summary>
    public IReadOnlyList<AccessVisitorCard> List(DateTime? nowUtc = null)
    {
        ExpireDue(nowUtc);
        return _store.Query(
            """
            SELECT id, visitor_name, company, host_name, id_number, escort, note, card_no,
                   valid_from_utc, valid_to_utc, status, checked_in_utc, checked_out_utc, created_utc, updated_utc
            FROM access_visitor_cards
            ORDER BY created_utc DESC, id DESC;
            """,
            static r =>
            {
                var list = new List<AccessVisitorCard>();
                while (r.Read())
                {
                    list.Add(Read(r));
                }

                return list;
            });
    }

    /// <summary>讀一筆訪客卡（先處理到期）；不存在回 <c>null</c>。</summary>
    public AccessVisitorCard? Get(long id, DateTime? nowUtc = null)
    {
        ExpireDue(nowUtc);
        return _store.Query(
            """
            SELECT id, visitor_name, company, host_name, id_number, escort, note, card_no,
                   valid_from_utc, valid_to_utc, status, checked_in_utc, checked_out_utc, created_utc, updated_utc
            FROM access_visitor_cards WHERE id = $id;
            """,
            static r => r.Read() ? Read(r) : null,
            cmd => cmd.Parameters.AddWithValue("$id", id));
    }

    /// <summary>
    /// 發一張訪客臨時卡：寫入訪客記錄；<paramref name="createCard"/>＝true 時同時在 <c>access_cards</c>
    /// 建立（或更新）同名卡號並套上有效起迄。卡號空白且要建卡時自動產生 <c>V&lt;yyMMddHHmmss&gt;</c>。
    /// 不合法丟 <see cref="ArgumentException"/>，回傳（訪客 id、卡號）。
    /// </summary>
    public (long Id, string CardNo) Issue(
        string? visitorName,
        string? company = null,
        string? hostName = null,
        string? idNumber = null,
        string? escort = null,
        string? note = null,
        string? cardNo = null,
        DateTime validFromUtc = default,
        DateTime validToUtc = default,
        bool createCard = false,
        IReadOnlyList<long>? doorIds = null,
        DateTime? nowUtc = null)
    {
        AccessVisitorCardRules.Validate(visitorName, company, hostName, idNumber, escort, note, cardNo, validFromUtc, validToUtc);
        var now = nowUtc ?? DateTime.UtcNow;
        var card = (cardNo ?? string.Empty).Trim();
        if (doorIds is not null)
        {
            foreach (var doorId in doorIds.Distinct())
            {
                if (_doors.Get(doorId) is null)
                {
                    throw new ArgumentException($"找不到門（id={doorId}）。", nameof(doorIds));
                }
            }
        }

        if (createCard)
        {
            if (card.Length == 0)
            {
                card = GenerateCardNo(now);
            }

            var existing = _cards.FindByCardNo(card);
            if (existing is null)
            {
                _cards.Add(card, (visitorName ?? string.Empty).Trim(), validFromUtc, validToUtc, enabled: true);
            }
            else
            {
                _cards.Update(existing.Id, card, existing.Name, validFromUtc, validToUtc, enabled: true);
            }
        }

        // §283：發卡時可一併把「可通行門」寫進 access_card_doors（門不存在會在寫訪客記錄前先丟例外）。
        if (doorIds is not null && card.Length > 0)
        {
            SetDoorPermissions(card, doorIds);
        }

        _store.Execute(
            """
            INSERT INTO access_visitor_cards
                (visitor_name, company, host_name, id_number, escort, note, card_no,
                 valid_from_utc, valid_to_utc, status, created_utc, updated_utc)
            VALUES ($n, $co, $h, $id, $e, $no, $card, $f, $t, 'issued', $now, $now);
            """,
            cmd =>
            {
                cmd.Parameters.AddWithValue("$n", (visitorName ?? string.Empty).Trim());
                cmd.Parameters.AddWithValue("$co", (company ?? string.Empty).Trim());
                cmd.Parameters.AddWithValue("$h", (hostName ?? string.Empty).Trim());
                cmd.Parameters.AddWithValue("$id", (idNumber ?? string.Empty).Trim());
                cmd.Parameters.AddWithValue("$e", (escort ?? string.Empty).Trim());
                cmd.Parameters.AddWithValue("$no", (note ?? string.Empty).Trim());
                cmd.Parameters.AddWithValue("$card", card);
                cmd.Parameters.AddWithValue("$f", SqliteStore.Iso(validFromUtc));
                cmd.Parameters.AddWithValue("$t", SqliteStore.Iso(validToUtc));
                cmd.Parameters.AddWithValue("$now", SqliteStore.Iso(now));
            });
        var id = _store.Query("SELECT last_insert_rowid();", static r => r.Read() ? r.GetInt64(0) : 0);
        return (id, card);
    }

    /// <summary>更新訪客資料（不含狀態）；不存在回 <c>false</c>，不合法丟 <see cref="ArgumentException"/>。</summary>
    public bool Update(
        long id,
        string? visitorName,
        string? company,
        string? hostName,
        string? idNumber,
        string? escort,
        string? note,
        string? cardNo,
        DateTime validFromUtc,
        DateTime validToUtc,
        DateTime? nowUtc = null)
    {
        AccessVisitorCardRules.Validate(visitorName, company, hostName, idNumber, escort, note, cardNo, validFromUtc, validToUtc);
        if (Get(id, nowUtc) is null)
        {
            return false;
        }

        _store.Execute(
            """
            UPDATE access_visitor_cards
            SET visitor_name = $n, company = $co, host_name = $h, id_number = $idn, escort = $e,
                note = $no, card_no = $card, valid_from_utc = $f, valid_to_utc = $t, updated_utc = $now
            WHERE id = $id;
            """,
            cmd =>
            {
                cmd.Parameters.AddWithValue("$n", (visitorName ?? string.Empty).Trim());
                cmd.Parameters.AddWithValue("$co", (company ?? string.Empty).Trim());
                cmd.Parameters.AddWithValue("$h", (hostName ?? string.Empty).Trim());
                cmd.Parameters.AddWithValue("$idn", (idNumber ?? string.Empty).Trim());
                cmd.Parameters.AddWithValue("$e", (escort ?? string.Empty).Trim());
                cmd.Parameters.AddWithValue("$no", (note ?? string.Empty).Trim());
                cmd.Parameters.AddWithValue("$card", (cardNo ?? string.Empty).Trim());
                cmd.Parameters.AddWithValue("$f", SqliteStore.Iso(validFromUtc));
                cmd.Parameters.AddWithValue("$t", SqliteStore.Iso(validToUtc));
                cmd.Parameters.AddWithValue("$now", SqliteStore.Iso(nowUtc ?? DateTime.UtcNow));
                cmd.Parameters.AddWithValue("$id", id);
            });
        return true;
    }

    /// <summary>簽到：只有 issued 且仍在有效區間內可以簽到；成功回 <c>true</c>。</summary>
    public bool CheckIn(long id, DateTime? nowUtc = null)
    {
        var now = nowUtc ?? DateTime.UtcNow;
        var card = Get(id, now);
        if (card is null || AccessVisitorCardRules.EffectiveStatus(card, now) != AccessVisitorCardRules.StatusIssued)
        {
            return false;
        }

        _store.Execute(
            """
            UPDATE access_visitor_cards
            SET status = 'checked-in', checked_in_utc = $now, updated_utc = $now
            WHERE id = $id AND status = 'issued';
            """,
            cmd =>
            {
                cmd.Parameters.AddWithValue("$now", SqliteStore.Iso(now));
                cmd.Parameters.AddWithValue("$id", id);
            });
        RecordVisitorEvent(EventTaxonomy.AccessVisitorCheckIn, card, "checkin", now);
        return true;
    }

    /// <summary>簽離：只有 checked-in 可以簽離；成功回 <c>true</c>。</summary>
    public bool CheckOut(long id, DateTime? nowUtc = null)
    {
        var now = nowUtc ?? DateTime.UtcNow;
        var card = Get(id, now);
        if (card is null || AccessVisitorCardRules.EffectiveStatus(card, now) != AccessVisitorCardRules.StatusCheckedIn)
        {
            return false;
        }

        _store.Execute(
            """
            UPDATE access_visitor_cards
            SET status = 'checked-out', checked_out_utc = $now, updated_utc = $now
            WHERE id = $id AND status = 'checked-in';
            """,
            cmd =>
            {
                cmd.Parameters.AddWithValue("$now", SqliteStore.Iso(now));
                cmd.Parameters.AddWithValue("$id", id);
            });
        RecordVisitorEvent(EventTaxonomy.AccessVisitorCheckOut, card, "checkout", now);
        return true;
    }

    /// <summary>
    /// 撤銷：狀態改成 revoked，並把對應的臨時卡（若存在）停用；已撤銷或不存在回 <c>false</c>。
    /// </summary>
    public bool Revoke(long id, DateTime? nowUtc = null)
    {
        var now = nowUtc ?? DateTime.UtcNow;
        var card = Get(id, now);
        if (card is null || card.Status == AccessVisitorCardRules.StatusRevoked)
        {
            return false;
        }

        _store.Execute(
            """
            UPDATE access_visitor_cards
            SET status = 'revoked', updated_utc = $now
            WHERE id = $id;
            """,
            cmd =>
            {
                cmd.Parameters.AddWithValue("$now", SqliteStore.Iso(now));
                cmd.Parameters.AddWithValue("$id", id);
            });
        if (card.CardNo.Length > 0 && _cards.FindByCardNo(card.CardNo) is { } accessCard)
        {
            _cards.Update(accessCard.Id, accessCard.CardNo, accessCard.Name, accessCard.ValidFromUtc, accessCard.ValidToUtc, enabled: false);
        }

        return true;
    }

    /// <summary>刪除一筆訪客記錄；不存在回 <c>false</c>。</summary>
    public bool Delete(long id)
    {
        if (Get(id) is null)
        {
            return false;
        }

        _store.Execute(
            "DELETE FROM access_visitor_cards WHERE id = $id;",
            cmd => cmd.Parameters.AddWithValue("$id", id));
        return true;
    }

    /// <summary>寫一筆訪客事件中心事件（§282）：<c>kind=visitor;id=N;name=…;cardNo=…;state=…</c>，channel_id NULL。</summary>
    public long RecordVisitorEvent(string eventType, AccessVisitorCard card, string state, DateTime atUtc)
    {
        ArgumentNullException.ThrowIfNull(card);
        var detail = $"kind=visitor;id={card.Id};name={card.VisitorName};cardNo={card.CardNo};state={state}";
        return _events.Insert(null, eventType, atUtc, null, detail);
    }

    private string GenerateCardNo(DateTime now)
    {
        var stem = "V" + now.ToString("yyMMddHHmmss", CultureInfo.InvariantCulture);
        var candidate = stem;
        var suffix = 1;
        while (_cards.FindByCardNo(candidate) is not null && suffix <= 99)
        {
            candidate = $"{stem}-{suffix}";
            suffix++;
        }

        return candidate;
    }

    private static AccessVisitorCard Read(SqliteDataReader r) => new(
        r.GetInt64(0),
        r.GetString(1),
        r.GetString(2),
        r.GetString(3),
        r.GetString(4),
        r.GetString(5),
        r.GetString(6),
        r.GetString(7),
        SqliteStore.FromIso(r.GetString(8)),
        SqliteStore.FromIso(r.GetString(9)),
        r.GetString(10),
        r.IsDBNull(11) ? null : SqliteStore.FromIso(r.GetString(11)),
        r.IsDBNull(12) ? null : SqliteStore.FromIso(r.GetString(12)),
        SqliteStore.FromIso(r.GetString(13)),
        r.IsDBNull(14) ? null : SqliteStore.FromIso(r.GetString(14)));
}
