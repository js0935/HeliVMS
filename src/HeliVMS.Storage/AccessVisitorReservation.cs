using System.Globalization;
using Microsoft.Data.Sqlite;

namespace HeliVMS.Storage;

/// <summary>
/// 訪客預約（§286）：事前登記（訪客姓名／公司／被訪人／證件號／備註／預定起迄／狀態），
/// 到場可用 <see cref="AccessVisitorReservationRepository.Convert"/> 一鍵轉成正式簽發（建臨時卡＋訪客記錄）。
/// </summary>
public sealed record AccessVisitorReservation(
    long Id,
    string VisitorName,
    string Company,
    string HostName,
    string IdNumber,
    string Note,
    DateTime ScheduledFromUtc,
    DateTime ScheduledToUtc,
    string Status,
    long? ConvertedVisitorId,
    DateTime CreatedUtc,
    DateTime? UpdatedUtc);

/// <summary>訪客預約的欄位規則與狀態（§286）。</summary>
public static class AccessVisitorReservationRules
{
    public const int MaxNoteLength = 500;

    public const string StatusReserved = "reserved";
    public const string StatusConverted = "converted";
    public const string StatusCancelled = "cancelled";

    public static readonly string[] Statuses = [StatusReserved, StatusConverted, StatusCancelled];

    /// <summary>正規化狀態字串（空白＝reserved）；不認識回 <c>null</c>。</summary>
    public static string? TryNormalizeStatus(string? status)
    {
        var value = (status ?? string.Empty).Trim().ToLowerInvariant();
        if (value.Length == 0)
        {
            return StatusReserved;
        }

        return Statuses.Contains(value, StringComparer.Ordinal) ? value : null;
    }

    /// <summary>驗證預約欄位與預定起迄；不合法丟 <see cref="ArgumentException"/>。</summary>
    public static void Validate(
        string? visitorName,
        string? company,
        string? hostName,
        string? idNumber,
        string? note,
        DateTime scheduledFromUtc,
        DateTime scheduledToUtc)
    {
        var name = AccessLimits.CheckLength(visitorName, AccessVisitorCardRules.MaxNameLength, "訪客姓名");
        if (name.Length == 0)
        {
            throw new ArgumentException("訪客姓名不能是空白。", nameof(visitorName));
        }

        AccessLimits.CheckLength(company, AccessVisitorCardRules.MaxTextLength, "公司");
        AccessLimits.CheckLength(hostName, AccessVisitorCardRules.MaxTextLength, "被訪人");
        AccessLimits.CheckLength(idNumber, AccessVisitorCardRules.MaxTextLength, "證件號");
        AccessLimits.CheckLength(note, MaxNoteLength, "備註");

        if (scheduledToUtc <= scheduledFromUtc)
        {
            throw new ArgumentException("預定迄必須晚於預定起。", nameof(scheduledToUtc));
        }

        if ((scheduledToUtc - scheduledFromUtc).TotalDays > AccessVisitorCardRules.MaxStayDays)
        {
            throw new ArgumentException($"預定區間不可超過 {AccessVisitorCardRules.MaxStayDays} 天。", nameof(scheduledToUtc));
        }
    }
}

/// <summary>訪客預約倉儲（§286，SqliteStore v88）：<c>access_visitor_reservations</c> 的 CRUD、取消與轉簽發。</summary>
public sealed class AccessVisitorReservationRepository
{
    private readonly SqliteStore _store;
    private readonly AccessVisitorCardRepository _visitors;

    public AccessVisitorReservationRepository(SqliteStore store)
    {
        _store = store;
        _visitors = new AccessVisitorCardRepository(store);
    }

    /// <summary>全部預約，依預定起、再依 id 排序。</summary>
    public IReadOnlyList<AccessVisitorReservation> List() => _store.Query(
        """
        SELECT id, visitor_name, company, host_name, id_number, note,
               scheduled_from_utc, scheduled_to_utc, status, converted_visitor_id, created_utc, updated_utc
        FROM access_visitor_reservations
        ORDER BY scheduled_from_utc, id;
        """,
        static r =>
        {
            var list = new List<AccessVisitorReservation>();
            while (r.Read())
            {
                list.Add(Read(r));
            }

            return list;
        });

    /// <summary>讀一筆預約；不存在回 <c>null</c>。</summary>
    public AccessVisitorReservation? Get(long id) => _store.Query(
        """
        SELECT id, visitor_name, company, host_name, id_number, note,
               scheduled_from_utc, scheduled_to_utc, status, converted_visitor_id, created_utc, updated_utc
        FROM access_visitor_reservations WHERE id = $id;
        """,
        static r => r.Read() ? Read(r) : null,
        cmd => cmd.Parameters.AddWithValue("$id", id));

    /// <summary>新增一筆預約（狀態 reserved）；不合法丟 <see cref="ArgumentException"/>，回傳列 id。</summary>
    public long Add(
        string? visitorName,
        string? company = null,
        string? hostName = null,
        string? idNumber = null,
        string? note = null,
        DateTime scheduledFromUtc = default,
        DateTime scheduledToUtc = default,
        DateTime? nowUtc = null)
    {
        AccessVisitorReservationRules.Validate(visitorName, company, hostName, idNumber, note, scheduledFromUtc, scheduledToUtc);
        var now = SqliteStore.Iso(nowUtc ?? DateTime.UtcNow);
        _store.Execute(
            """
            INSERT INTO access_visitor_reservations
                (visitor_name, company, host_name, id_number, note, scheduled_from_utc, scheduled_to_utc, status, created_utc, updated_utc)
            VALUES ($n, $co, $h, $id, $note, $f, $t, 'reserved', $now, $now);
            """,
            cmd =>
            {
                cmd.Parameters.AddWithValue("$n", (visitorName ?? string.Empty).Trim());
                cmd.Parameters.AddWithValue("$co", (company ?? string.Empty).Trim());
                cmd.Parameters.AddWithValue("$h", (hostName ?? string.Empty).Trim());
                cmd.Parameters.AddWithValue("$id", (idNumber ?? string.Empty).Trim());
                cmd.Parameters.AddWithValue("$note", (note ?? string.Empty).Trim());
                cmd.Parameters.AddWithValue("$f", SqliteStore.Iso(scheduledFromUtc));
                cmd.Parameters.AddWithValue("$t", SqliteStore.Iso(scheduledToUtc));
                cmd.Parameters.AddWithValue("$now", now);
            });
        return _store.Query("SELECT last_insert_rowid();", static r => r.Read() ? r.GetInt64(0) : 0);
    }

    /// <summary>
    /// 轉簽發（§286）：把 reserved 的預約轉成正式訪客簽發——以預定起迄建立訪客記錄與臨時卡
    /// （<paramref name="createCard"/>＝是否建卡、<paramref name="doorIds"/>＝可通行門），
    /// 並把預約標成 converted、記下 <c>converted_visitor_id</c>。
    /// 預約不存在回 <c>null</c>；狀態不是 reserved 丟 <see cref="InvalidOperationException"/>；
    /// 簽發欄位不合法丟 <see cref="ArgumentException"/>。
    /// </summary>
    public (long VisitorId, string CardNo)? Convert(
        long id,
        string? cardNo = null,
        bool createCard = true,
        IReadOnlyList<long>? doorIds = null,
        DateTime? nowUtc = null)
    {
        var reservation = Get(id);
        if (reservation is null)
        {
            return null;
        }

        if (reservation.Status != AccessVisitorReservationRules.StatusReserved)
        {
            throw new InvalidOperationException("只有尚未轉簽發的預約可以轉簽發。");
        }

        var (visitorId, issuedCardNo) = _visitors.Issue(
            reservation.VisitorName,
            reservation.Company,
            reservation.HostName,
            reservation.IdNumber,
            escort: string.Empty,
            reservation.Note,
            cardNo,
            reservation.ScheduledFromUtc,
            reservation.ScheduledToUtc,
            createCard,
            doorIds,
            nowUtc);
        _store.Execute(
            """
            UPDATE access_visitor_reservations
            SET status = 'converted', converted_visitor_id = $vid, updated_utc = $now
            WHERE id = $id;
            """,
            cmd =>
            {
                cmd.Parameters.AddWithValue("$vid", visitorId);
                cmd.Parameters.AddWithValue("$now", SqliteStore.Iso(nowUtc ?? DateTime.UtcNow));
                cmd.Parameters.AddWithValue("$id", id);
            });
        return (visitorId, issuedCardNo);
    }

    /// <summary>取消預約：只有 reserved 可以取消，成功回 <c>true</c>。</summary>
    public bool Cancel(long id, DateTime? nowUtc = null)
    {
        var reservation = Get(id);
        if (reservation is null || reservation.Status != AccessVisitorReservationRules.StatusReserved)
        {
            return false;
        }

        _store.Execute(
            "UPDATE access_visitor_reservations SET status = 'cancelled', updated_utc = $now WHERE id = $id;",
            cmd =>
            {
                cmd.Parameters.AddWithValue("$now", SqliteStore.Iso(nowUtc ?? DateTime.UtcNow));
                cmd.Parameters.AddWithValue("$id", id);
            });
        return true;
    }

    /// <summary>已過預定迄但仍未轉簽發（狀態 reserved）的預約（§287 逾時自動取消前先取出來寫事件）。</summary>
    public IReadOnlyList<AccessVisitorReservation> ListOverdueReservations(DateTime nowUtc)
    {
        var now = SqliteStore.Iso(nowUtc);
        return _store.Query(
            """
            SELECT id, visitor_name, company, host_name, id_number, note,
                   scheduled_from_utc, scheduled_to_utc, status, converted_visitor_id, created_utc, updated_utc
            FROM access_visitor_reservations
            WHERE status = 'reserved' AND scheduled_to_utc < $now
            ORDER BY scheduled_to_utc, id;
            """,
            static r =>
            {
                var list = new List<AccessVisitorReservation>();
                while (r.Read())
                {
                    list.Add(Read(r));
                }

                return list;
            },
            cmd => cmd.Parameters.AddWithValue("$now", now));
    }

    /// <summary>
    /// 逾時自動取消（§287）：把狀態 reserved 且預定迄早於 <paramref name="nowUtc"/> 的預約標成 cancelled，
    /// 回傳更新筆數。
    /// </summary>
    public int CancelOverdue(DateTime nowUtc)
    {
        var now = SqliteStore.Iso(nowUtc);
        var before = _store.Query(
            "SELECT COUNT(*) FROM access_visitor_reservations WHERE status = 'reserved' AND scheduled_to_utc < $now;",
            static r => r.Read() ? r.GetInt64(0) : 0,
            cmd => cmd.Parameters.AddWithValue("$now", now));
        if (before == 0)
        {
            return 0;
        }

        _store.Execute(
            """
            UPDATE access_visitor_reservations
            SET status = 'cancelled', updated_utc = $now
            WHERE status = 'reserved' AND scheduled_to_utc < $now;
            """,
            cmd => cmd.Parameters.AddWithValue("$now", now));
        return (int)before;
    }

    /// <summary>
    /// 清理舊預約（§287）：狀態 converted／cancelled 且預定迄早於 <paramref name="nowUtc"/> 減
    /// <paramref name="retainDays"/> 天者刪除，回傳刪除筆數（保留天數 &lt; 1 不做）。
    /// </summary>
    public int PurgeOld(DateTime nowUtc, int retainDays)
    {
        if (retainDays < AccessVisitorSchedulePolicy.MinRetainDays)
        {
            return 0;
        }

        var cutoff = SqliteStore.Iso(nowUtc.AddDays(-Math.Min(retainDays, AccessVisitorSchedulePolicy.MaxRetainDays)));
        var before = _store.Query(
            """
            SELECT COUNT(*) FROM access_visitor_reservations
            WHERE status IN ('converted','cancelled') AND scheduled_to_utc < $cutoff;
            """,
            static r => r.Read() ? r.GetInt64(0) : 0,
            cmd => cmd.Parameters.AddWithValue("$cutoff", cutoff));
        if (before == 0)
        {
            return 0;
        }

        _store.Execute(
            """
            DELETE FROM access_visitor_reservations
            WHERE status IN ('converted','cancelled') AND scheduled_to_utc < $cutoff;
            """,
            cmd => cmd.Parameters.AddWithValue("$cutoff", cutoff));
        return (int)before;
    }

    /// <summary>刪除一筆預約；不存在回 <c>false</c>。</summary>
    public bool Delete(long id)
    {
        if (Get(id) is null)
        {
            return false;
        }

        _store.Execute(
            "DELETE FROM access_visitor_reservations WHERE id = $id;",
            cmd => cmd.Parameters.AddWithValue("$id", id));
        return true;
    }

    private static AccessVisitorReservation Read(SqliteDataReader r) => new(
        r.GetInt64(0),
        r.GetString(1),
        r.GetString(2),
        r.GetString(3),
        r.GetString(4),
        r.GetString(5),
        SqliteStore.FromIso(r.GetString(6)),
        SqliteStore.FromIso(r.GetString(7)),
        r.GetString(8),
        r.IsDBNull(9) ? null : r.GetInt64(9),
        SqliteStore.FromIso(r.GetString(10)),
        r.IsDBNull(11) ? null : SqliteStore.FromIso(r.GetString(11)));
}
