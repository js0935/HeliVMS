using HeliVMS.Shared.Models;
using Microsoft.Data.Sqlite;

namespace HeliVMS.Storage;

/// <summary>
/// 設備管理（§7：專業 IP 攝影機；§4 devices 表，密碼以 DPAPI 加密儲存）。
/// </summary>
public sealed class DeviceRepository
{
    private readonly SqliteStore _store;
    private readonly AuditLogRepository _audit;

    public DeviceRepository(SqliteStore store, AuditLogRepository audit)
    {
        _store = store;
        _audit = audit;
    }

    /// <summary>列出全部設備。</summary>
    public IReadOnlyList<DeviceRecord> List()
    {
        return _store.Query(
            """
            SELECT id, name, ip, port, vendor, enabled, created_at, sd_url, main_rtsp, sub_rtsp, group_id
            FROM devices ORDER BY id;
            """,
            static r =>
            {
                var list = new List<DeviceRecord>();
                while (r.Read())
                {
                    list.Add(new DeviceRecord
                    {
                        Id = r.GetInt32(0),
                        Name = r.GetString(1),
                        Ip = r.GetString(2),
                        Port = r.GetInt32(3),
                        Vendor = r.GetString(4),
                        Enabled = r.GetInt32(5) != 0,
                        CreatedAt = SqliteStore.FromIso(r.GetString(6)),
                        SdUrl = r.IsDBNull(7) ? null : r.GetString(7),
                        MainStreamUrl = r.IsDBNull(8) ? null : r.GetString(8),
                        SubStreamUrl = r.IsDBNull(9) ? null : r.GetString(9),
                        GroupId = r.IsDBNull(10) ? null : r.GetInt64(10),
                    });
                }

                return list;
            });
    }

    /// <summary>依 ID 取得單一設備（含帳密欄位，供 ONVIF 直連）；無此設備回傳 null。</summary>
    public DeviceRecord? Get(int id)
    {
        return _store.Query(
            """
            SELECT id, name, ip, port, username, password_encrypted, vendor, enabled, created_at, sd_url, main_rtsp, sub_rtsp, group_id
            FROM devices WHERE id = $id;
            """,
            static r => r.Read() ? ReadFull(r) : null,
            cmd => cmd.Parameters.AddWithValue("$id", id));
    }

    /// <summary>
    /// 依 IP 取得單一設備（含帳密欄位）。<c>devices.ip</c> 為 UNIQUE，
    /// 故加入頻道時可先以此查找，避免重複加入同一台攝影機而觸發唯一性限制。
    /// </summary>
    public DeviceRecord? FindByIp(string ip)
    {
        ArgumentNullException.ThrowIfNull(ip);

        return _store.Query(
            """
            SELECT id, name, ip, port, username, password_encrypted, vendor, enabled, created_at, sd_url, main_rtsp, sub_rtsp, group_id
            FROM devices WHERE ip = $ip;
            """,
            static r => r.Read() ? ReadFull(r) : null,
            cmd => cmd.Parameters.AddWithValue("$ip", ip));
    }

    /// <summary>取得設備的 RTSP 帳密（密碼已 DPAPI 解密）；未綁定、無帳號或解密失敗時回傳空字串。</summary>
    public (string Username, string Password) GetRtspCredentials(int id)
    {
        var device = Get(id);
        if (device is null || string.IsNullOrWhiteSpace(device.Username))
        {
            return (string.Empty, string.Empty);
        }

        return string.IsNullOrWhiteSpace(device.PasswordEncrypted)
            ? (device.Username, string.Empty)
            : (device.Username, SafeUnprotect(device.PasswordEncrypted));
    }

    /// <summary>
    /// DPAPI 密文的固定開頭（Base64 解碼後是 DPAPI blob 的版本／提供者標頭）。用來分辨
    /// 「解不開的密文」與「舊版明文密碼」：前者不該被當成密碼送出去。
    /// </summary>
    private const string DpapiBlobPrefix = "AQAAANCMnd8BFdERjHoAwE/Cl+sB";

    /// <summary>
    /// DPAPI 解密；失敗（跨機器／舊明文）時原樣回傳，不讓拉流中斷。非 Windows 原樣回傳。
    /// 供需要單獨解密的地方（如 PTZ 視窗）使用，避免直接呼叫 <see cref="Unprotect"/> 因例外而中斷。
    /// </summary>
    /// <remarks>
    /// 若字串本身就是<b>解不開的 DPAPI 密文</b>（換了 Windows 帳號、跨機器搬資料庫），回空字串而不是原密文：
    /// 把 Base64 密文當密碼送給攝影機只會換來 401，畫面與稽核都像「密碼錯了」，真正的原因是「這個行程解不開」
    /// （2026-12-16 現場：LocalSystem 服務解不開 CurrentUser 密文，12 路全 401）。
    /// 舊版明文密碼（不是 DPAPI blob）仍原樣回傳，維持相容。
    /// </remarks>
    public static string SafeUnprotect(string stored)
    {
        if (!OperatingSystem.IsWindows())
        {
            return stored;
        }

        try
        {
            return Unprotect(stored);
        }
        catch (Exception)
        {
            return stored.StartsWith(DpapiBlobPrefix, StringComparison.Ordinal) ? string.Empty : stored;
        }
    }

    private static DeviceRecord ReadFull(Microsoft.Data.Sqlite.SqliteDataReader r) =>
        new()
        {
            Id = r.GetInt32(0),
            Name = r.GetString(1),
            Ip = r.GetString(2),
            Port = r.GetInt32(3),
            Username = r.IsDBNull(4) ? null : r.GetString(4),
            PasswordEncrypted = r.IsDBNull(5) ? null : r.GetString(5),
            Vendor = r.GetString(6),
            Enabled = r.GetInt32(7) != 0,
            CreatedAt = SqliteStore.FromIso(r.GetString(8)),
            SdUrl = r.IsDBNull(9) ? null : r.GetString(9),
            MainStreamUrl = r.IsDBNull(10) ? null : r.GetString(10),
            SubStreamUrl = r.IsDBNull(11) ? null : r.GetString(11),
            GroupId = r.IsDBNull(12) ? null : r.GetInt64(12),
        };

    /// <summary>新增設備（M152 稽核掛載：device.add 寫 audit_log），回傳新 ID。密碼以 DPAPI（目前使用者）加密後儲存。</summary>
    public int Add(
        string name,
        string ip,
        int port,
        string username,
        string password,
        string vendor,
        string? actor = null,
        string? mainRtsp = null,
        string? subRtsp = null)
    {
        var id = _store.Query(
            """
            INSERT INTO devices (name, ip, port, username, password_encrypted, vendor, main_rtsp, sub_rtsp)
            VALUES ($n, $i, $p, $u, $pw, $v, $m, $s);
            SELECT last_insert_rowid();
            """,
            static r =>
            {
                r.Read();
                return (int)r.GetInt64(0);
            },
            cmd =>
            {
                cmd.Parameters.AddWithValue("$n", name);
                cmd.Parameters.AddWithValue("$i", ip);
                cmd.Parameters.AddWithValue("$p", port);
                cmd.Parameters.AddWithValue("$u", (object?)username ?? DBNull.Value);
                cmd.Parameters.AddWithValue(
                    "$pw",
                    string.IsNullOrEmpty(password)
                        ? DBNull.Value
                        : OperatingSystem.IsWindows() ? Protect(password) : password);
                cmd.Parameters.AddWithValue("$v", vendor);
                cmd.Parameters.AddWithValue("$m", (object?)mainRtsp ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$s", (object?)subRtsp ?? DBNull.Value);
            });

        _audit.Record(actor, "device.add", AuditCategories.Config, "device", id, $"{name}@{ip}:{port}");
        return id;
    }

    /// <summary>
    /// 設定設備的主／子碼流 RTSP 位址（ONVIF 加入或重新探索時寫入）；空白視為清除。
    /// 供「頻道管理」離線以設備碼流建立頻道，不必重新連線探測。
    /// </summary>
    public bool SetStreamUrls(int id, string? mainRtsp, string? subRtsp, string? actor = null)
    {
        var affected = _store.Query<int>(
            """
            UPDATE devices SET main_rtsp = $m, sub_rtsp = $s
            WHERE id = $id;
            SELECT changes();
            """,
            r => r.Read() ? r.GetInt32(0) : 0,
            cmd =>
            {
                cmd.Parameters.AddWithValue("$id", id);
                cmd.Parameters.AddWithValue("$m", string.IsNullOrWhiteSpace(mainRtsp) ? DBNull.Value : mainRtsp);
                cmd.Parameters.AddWithValue("$s", string.IsNullOrWhiteSpace(subRtsp) ? DBNull.Value : subRtsp);
            });

        if (affected > 0)
        {
            _audit.Record(actor, "device.streams", AuditCategories.Config, "device", id, "set");
        }

        return affected > 0;
    }

    /// <summary>
    /// 更新設備的 RTSP 憑證。既有記錄可能因手誤或舊版缺漏而存有錯誤／空白密碼，
    /// 重新以精靈加入同一台攝影機時需能就地修正，否則會沿用壞掉的憑證而無法出畫面。
    /// 密碼以 DPAPI（目前使用者）加密後儲存；回傳是否命中。
    /// </summary>
    public bool SetRtspCredentials(int id, string username, string password, string? actor = null)
    {
        var affected = _store.Query<int>(
            """
            UPDATE devices SET username = $u, password_encrypted = $pw
            WHERE id = $id;
            SELECT changes();
            """,
            r => r.Read() ? r.GetInt32(0) : 0,
            cmd =>
            {
                cmd.Parameters.AddWithValue("$id", id);
                cmd.Parameters.AddWithValue("$u", (object?)username ?? DBNull.Value);
                cmd.Parameters.AddWithValue(
                    "$pw",
                    string.IsNullOrEmpty(password)
                        ? DBNull.Value
                        : OperatingSystem.IsWindows() ? Protect(password) : password);
            });

        if (affected > 0)
        {
            // 稽核只記帳號，不記密碼。
            _audit.Record(actor, "device.credentials", AuditCategories.Config, "device", id, $"user={username}");
        }

        return affected > 0;
    }

    /// <summary>刪除設備（其通道連帶刪除，ON DELETE CASCADE；M152 稽核掛載：device.delete 寫 audit_log）。</summary>
    public void Delete(int id, string? actor = null)
    {
        var name = Get(id)?.Name ?? $"id:{id}";
        _store.Execute("DELETE FROM devices WHERE id = $id;", cmd => cmd.Parameters.AddWithValue("$id", id));
        _audit.Record(actor, "device.delete", AuditCategories.Config, "device", id, name);
    }

    /// <summary>更新設備基本欄位（M152：原無 Update）；回傳是否命中。稽核掛載：device.update 寫 audit_log。</summary>
    public bool Update(int id, string name, string ip, int port, string vendor, bool enabled, string? actor = null)
    {
        var affected = _store.Query<int>(
            """
            UPDATE devices SET name = $n, ip = $i, port = $p, vendor = $v, enabled = $en
            WHERE id = $id;
            SELECT changes();
            """,
            r => r.Read() ? r.GetInt32(0) : 0,
            cmd =>
            {
                cmd.Parameters.AddWithValue("$id", id);
                cmd.Parameters.AddWithValue("$n", name);
                cmd.Parameters.AddWithValue("$i", ip);
                cmd.Parameters.AddWithValue("$p", port);
                cmd.Parameters.AddWithValue("$v", vendor);
                cmd.Parameters.AddWithValue("$en", enabled ? 1 : 0);
            });

        if (affected > 0)
        {
            _audit.Record(actor, "device.update", AuditCategories.Config, "device", id, $"{name}@{ip}:{port} enabled={enabled}");
        }

        return affected > 0;
    }

    /// <summary>
    /// 設定設備的 SD 側錄／回放串流位址（M94 邊緣補抓）；空白視為清除。稽核掛載：device.sd_url。
    /// </summary>
    public bool SetSdUrl(int id, string? sdUrl, string? actor = null)
    {
        var cleared = string.IsNullOrWhiteSpace(sdUrl);
        var affected = _store.Query<int>(
            """
            UPDATE devices SET sd_url = $u WHERE id = $id;
            SELECT changes();
            """,
            r => r.Read() ? r.GetInt32(0) : 0,
            cmd =>
            {
                cmd.Parameters.AddWithValue("$id", id);
                cmd.Parameters.AddWithValue("$u", cleared ? DBNull.Value : sdUrl);
            });

        if (affected > 0)
        {
            _audit.Record(actor, "device.sd_url", AuditCategories.Config, "device", id, cleared ? "(cleared)" : "set");
        }

        return affected > 0;
    }

    /// <summary>
    /// 把裝置密碼改以 DPAPI <b>LocalMachine</b> 範圍重新加密，讓以 LocalSystem 執行的背景服務讀得到同一份秘密。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 舊版 <see cref="Protect"/> 用 <c>CurrentUser</c> 範圍：只有當初加密的那個 Windows 使用者解得出，
    /// <c>HeliVMS.Agent</c>（LocalSystem）解不開 → <see cref="SafeUnprotect"/> 退回原密文（Base64）→
    /// 攝影機收到錯的密碼回 401 → 所有頻道錄影停滯（2026-12-16 現場：12 路全 401）。
    /// </para>
    /// <para>
    /// 由「目前登入且能解開舊密文」的行程（桌面 App）呼叫：能解就重新以 LocalMachine 寫回；
    /// 解不開的列（換了使用者、舊明文、壞資料）原樣保留，不讓遷移中斷啟動。
    /// 可重複呼叫（每次都以 LocalMachine 重新封裝一次，成本是每台裝置一次 DPAPI）。
    /// </para>
    /// </remarks>
    /// <returns>實際改寫的列數。</returns>
    public int ReencryptSecretsToLocalMachine()
    {
        if (!OperatingSystem.IsWindows())
        {
            return 0;
        }

        var rows = _store.Query(
            "SELECT id, password_encrypted FROM devices WHERE password_encrypted IS NOT NULL AND password_encrypted <> '';",
            static r =>
            {
                var list = new List<(int Id, string Secret)>();
                while (r.Read())
                {
                    list.Add((r.GetInt32(0), r.GetString(1)));
                }

                return list;
            });

        var updated = 0;
        foreach (var (id, secret) in rows)
        {
            string plain;
            try
            {
                plain = Unprotect(secret);
            }
            catch (Exception)
            {
                // 這個行程解不開（例如換了 Windows 使用者）：留給能解的人下次再試。
                continue;
            }

            if (string.IsNullOrEmpty(plain))
            {
                continue;
            }

            var rewrapped = Protect(plain);
            if (string.Equals(rewrapped, secret, StringComparison.Ordinal))
            {
                continue;
            }

            _store.Execute(
                "UPDATE devices SET password_encrypted = $pw WHERE id = $id;",
                cmd =>
                {
                    cmd.Parameters.AddWithValue("$pw", rewrapped);
                    cmd.Parameters.AddWithValue("$id", id);
                });
            updated++;
        }

        return updated;
    }

    /// <summary>
    /// 以 DPAPI 加密秘密（Windows）。<b>LocalMachine</b> 範圍：背景服務（LocalSystem）要讀得到
    /// 同一份裝置密碼才組得出 RTSP URL；CurrentUser 範圍的舊資料由 <see cref="Unprotect"/> 相容讀取
    /// （服務讀不到 CurrentUser 範圍的舊資料 → 401 → 錄影全數 stalled）。
    /// </summary>
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    public static string Protect(string secret) =>
        Convert.ToBase64String(
            System.Security.Cryptography.ProtectedData.Protect(
                System.Text.Encoding.UTF8.GetBytes(secret),
                null,
                System.Security.Cryptography.DataProtectionScope.LocalMachine));

    /// <summary>解開 DPAPI 加密（僅 Windows）：先試 LocalMachine（新資料），再退回 CurrentUser（舊資料）。</summary>
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    public static string Unprotect(string cipherBase64)
    {
        var bytes = Convert.FromBase64String(cipherBase64);
        try
        {
            return System.Text.Encoding.UTF8.GetString(
                System.Security.Cryptography.ProtectedData.Unprotect(
                    bytes, null, System.Security.Cryptography.DataProtectionScope.LocalMachine));
        }
        catch (System.Security.Cryptography.CryptographicException)
        {
            return System.Text.Encoding.UTF8.GetString(
                System.Security.Cryptography.ProtectedData.Unprotect(
                    bytes, null, System.Security.Cryptography.DataProtectionScope.CurrentUser));
        }
    }
}