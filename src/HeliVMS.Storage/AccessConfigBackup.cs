using System.Text.Encodings.Web;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace HeliVMS.Storage;

/// <summary>備份匯入時每個資料表的筆數（§267）。</summary>
public sealed record AccessConfigBackupTableReport(string Table, int Rows);

/// <summary>
/// 門禁設定整組匯入的報告（§267）：<see cref="DryRun"/>＝只預檢不寫入；
/// <see cref="ImportedRows"/> 是實際寫入的總筆數（乾跑一律 0）。
/// </summary>
public sealed record AccessConfigBackupImportReport(
    bool DryRun,
    int Version,
    int TotalRows,
    int ImportedRows,
    IReadOnlyList<AccessConfigBackupTableReport> Tables,
    IReadOnlyList<string> Errors,
    string Mode = "overwrite",
    int SkippedRows = 0)
{
    /// <summary>沒有任何驗證錯誤。</summary>
    public bool Ok => Errors.Count == 0;
}

/// <summary>
/// 門禁設定整組匯出／匯入（§267）：把控制器、門、卡號、時段、群組、假日、權限、互鎖、緊急全開、
/// 樓層、樓層名稱、門密碼、切換卡、自動班別、告警時區、個人對應、區段卡號、人員、部門、
/// 讀卡機參數表、門禁×IO×地圖整合（門↔IO 角色、刷卡觸發器、地圖關聯線、分區，§457）
/// 一次打包成 JSON（含版本與驗證、匯入上限與乾跑）。
///
/// <para>
/// 匯出是唯讀；匯入只接受白名單資料表與既有欄位（用 <c>PRAGMA table_info</c> 對帳），
/// 先完整驗證再在單一交易內「先刪子表、再刪父表、先插父表、再插子表」整批取代。
/// 只處理設定資料表，不碰 <c>door_events</c>／<c>audit_log</c> 等事件與稽核。
/// </para>
/// </summary>
public sealed class AccessConfigBackupRepository
{
    /// <summary>備份格式版本。</summary>
    public const int CurrentVersion = 1;

    /// <summary>單一資料表列數上限。</summary>
    public const int MaxRowsPerTable = 10000;

    /// <summary>全部資料表列數上限。</summary>
    public const int MaxTotalRows = 50000;

    /// <summary>JSON 長度上限（字元數）。</summary>
    public const int MaxJsonChars = 8_000_000;

    /// <summary>報告最多帶幾條錯誤訊息。</summary>
    public const int MaxReportedErrors = 20;

    /// <summary>
    /// 匯出／匯入的資料表（父表在前、子表在後）：匯入插入照此順序、刪除反向。
    /// </summary>
    public static readonly string[] Tables =
    [
        "access_departments",
        "access_timezones",
        "access_time_groups",
        "access_timezone_segments",
        "access_time_group_zones",
        "access_holidays",
        "access_devices",
        "access_elevators",
        "access_floor_relays",
        "access_elevator_relays",
        "access_doors",
        "access_employees",
        "access_cards",
        "access_card_doors",
        "access_door_links",
        "access_interlock_groups",
        "access_interlock_members",
        "access_emergency_releases",
        "access_door_params",
        "access_door_pins",
        "access_door_io_links",
        "access_io_triggers",
        "access_switch_cards",
        "access_auto_classes",
        "access_alarm_timezones",
        "access_person_doors",
        "access_duress_codes",
        "access_visitor_cards",
        "access_visitor_reservations",
        "access_card_floors",
        "access_block_cards",
        "access_permission_groups",
        "access_permission_group_members",
        "access_permission_group_matrix",
        "access_device_modes",
        "access_parameter_drafts",
        "access_download_jobs",
        "access_download_job_items",
        "access_login_records",
        "access_record_formats",
        "access_record_schedules",
        "map_links",
        "map_zones",
    ];

    private static readonly HashSet<string> TableSet = new(Tables, StringComparer.Ordinal);

    private readonly SqliteStore _store;

    public AccessConfigBackupRepository(SqliteStore store) => _store = store;

    /// <summary>
    /// 匯出整組門禁設定為 JSON：<c>{ version, exportedAtUtc, tables: { 表名: [ {欄位: 值…} ] } }</c>。
    /// </summary>
    public string Export()
    {
        var tables = new Dictionary<string, List<Dictionary<string, object?>>>(StringComparer.Ordinal);
        foreach (var table in Tables)
        {
            tables[table] = ExportTable(table);
        }

        var payload = new Dictionary<string, object?>
        {
            ["version"] = CurrentVersion,
            ["exportedAtUtc"] = SqliteStore.Iso(DateTime.UtcNow),
            ["tables"] = tables,
        };
        return JsonSerializer.Serialize(payload, new JsonSerializerOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
    }

    /// <summary>
    /// 匯入整組門禁設定；<paramref name="dryRun"/>＝true 時只驗證與回報筆數，不寫入任何資料。
    /// 驗證失敗（JSON 格式、版本、未知資料表／欄位、列數上限）時不寫入並在 <c>Errors</c> 回報。
    /// </summary>
    public AccessConfigBackupImportReport Import(string? json, bool dryRun, AccessConfigImportMode mode = AccessConfigImportMode.Overwrite)
    {
        var modeWire = AccessConfigImportModes.ToWire(mode);
        var errors = new List<string>();
        var tableReports = new List<AccessConfigBackupTableReport>();
        var parsed = new Dictionary<string, List<Dictionary<string, object?>>>(StringComparer.Ordinal);
        var version = 0;
        var totalRows = 0;

        if (string.IsNullOrWhiteSpace(json))
        {
            return new AccessConfigBackupImportReport(dryRun, 0, 0, 0, [], ["備份 JSON 不能是空白。"]);
        }

        if (json.Length > MaxJsonChars)
        {
            return new AccessConfigBackupImportReport(
                dryRun,
                0,
                0,
                0,
                [],
                [$"備份 JSON 超過大小上限（{MaxJsonChars} 字元）。"]);
        }

        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(json);
        }
        catch (JsonException ex)
        {
            return new AccessConfigBackupImportReport(dryRun, 0, 0, 0, [], [$"JSON 格式錯誤：{ex.Message}"]);
        }

        using (doc)
        {
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return new AccessConfigBackupImportReport(dryRun, 0, 0, 0, [], ["備份最外層必須是 JSON 物件。"]);
            }

            if (root.TryGetProperty("version", out var versionElement) && versionElement.ValueKind == JsonValueKind.Number)
            {
                version = versionElement.GetInt32();
            }

            if (version != CurrentVersion)
            {
                return new AccessConfigBackupImportReport(
                    dryRun,
                    version,
                    0,
                    0,
                    [],
                    [$"不支援的備份版本（收到 {version}，需要 {CurrentVersion}）。"]);
            }

            if (!root.TryGetProperty("tables", out var tablesElement) || tablesElement.ValueKind != JsonValueKind.Object)
            {
                return new AccessConfigBackupImportReport(dryRun, version, 0, 0, [], ["備份缺少 tables 物件。"]);
            }

            var columnsByTable = Tables.ToDictionary(t => t, LoadColumns, StringComparer.Ordinal);

            foreach (var tableProperty in tablesElement.EnumerateObject())
            {
                var table = tableProperty.Name;
                if (!TableSet.Contains(table))
                {
                    AddError(errors, $"不支援的資料表：{table}");
                    continue;
                }

                if (tableProperty.Value.ValueKind != JsonValueKind.Array)
                {
                    AddError(errors, $"資料表 {table} 必須是陣列。");
                    continue;
                }

                var rows = new List<Dictionary<string, object?>>();
                foreach (var rowElement in tableProperty.Value.EnumerateArray())
                {
                    if (rowElement.ValueKind != JsonValueKind.Object)
                    {
                        AddError(errors, $"資料表 {table} 的列必須是物件。");
                        continue;
                    }

                    var row = new Dictionary<string, object?>(StringComparer.Ordinal);
                    foreach (var cell in rowElement.EnumerateObject())
                    {
                        if (!columnsByTable[table].Contains(cell.Name))
                        {
                            AddError(errors, $"資料表 {table} 沒有欄位 {cell.Name}。");
                            continue;
                        }

                        if (cell.Value.ValueKind is JsonValueKind.Object or JsonValueKind.Array)
                        {
                            AddError(errors, $"資料表 {table} 欄位 {cell.Name} 的值不能是巢狀物件或陣列。");
                            continue;
                        }

                        row[cell.Name] = ToDbValue(cell.Value);
                    }

                    rows.Add(row);
                    totalRows++;
                }

                if (rows.Count > MaxRowsPerTable)
                {
                    AddError(errors, $"資料表 {table} 超過單表列數上限（{MaxRowsPerTable}）。");
                }

                parsed[table] = rows;
                tableReports.Add(new AccessConfigBackupTableReport(table, rows.Count));
            }

            if (totalRows > MaxTotalRows)
            {
                AddError(errors, $"匯入總列數超過上限（{MaxTotalRows}）。");
            }
        }

        if (errors.Count > 0)
        {
            return new AccessConfigBackupImportReport(dryRun, version, totalRows, 0, tableReports, errors);
        }

        if (dryRun)
        {
            return new AccessConfigBackupImportReport(true, version, totalRows, 0, tableReports, [], modeWire, 0);
        }

        var imported = 0;
        var skipped = 0;
        _store.InTransaction(() =>
        {
            if (mode == AccessConfigImportMode.Overwrite)
            {
                // 先刪子表、再刪父表（反向順序），再照正向順序插入。
                for (var i = Tables.Length - 1; i >= 0; i--)
                {
                    if (parsed.ContainsKey(Tables[i]))
                    {
                        _store.Execute($"DELETE FROM {Tables[i]};");
                    }
                }
            }

            foreach (var table in Tables)
            {
                if (!parsed.TryGetValue(table, out var rows))
                {
                    continue;
                }

                if (mode == AccessConfigImportMode.AddOnly && !TableIsEmpty(table))
                {
                    skipped += rows.Count;
                    continue;
                }

                foreach (var row in rows)
                {
                    if (InsertRow(table, row, ignoreConflicts: mode != AccessConfigImportMode.Overwrite))
                    {
                        imported++;
                    }
                    else
                    {
                        skipped++;
                    }
                }
            }
        });

        return new AccessConfigBackupImportReport(false, version, totalRows, imported, tableReports, [], modeWire, skipped);
    }

    private List<Dictionary<string, object?>> ExportTable(string table)
    {
        return _store.Query(
            $"SELECT * FROM {table};",
            static reader =>
            {
                var rows = new List<Dictionary<string, object?>>();
                while (reader.Read())
                {
                    var row = new Dictionary<string, object?>(StringComparer.Ordinal);
                    for (var i = 0; i < reader.FieldCount; i++)
                    {
                        row[reader.GetName(i)] = reader.IsDBNull(i) ? null : reader.GetValue(i);
                    }

                    rows.Add(row);
                }

                return rows;
            });
    }

    private HashSet<string> LoadColumns(string table)
    {
        return _store.Query(
            $"PRAGMA table_info({table});",
            static reader =>
            {
                var set = new HashSet<string>(StringComparer.Ordinal);
                while (reader.Read())
                {
                    set.Add(reader.GetString(1));
                }

                return set;
            });
    }

    private bool TableIsEmpty(string table)
        => _store.Query($"SELECT COUNT(*) FROM {table};", static r => r.Read() && r.GetInt64(0) == 0);

    private bool InsertRow(string table, Dictionary<string, object?> row, bool ignoreConflicts)
    {
        if (row.Count == 0)
        {
            return false;
        }

        var columns = row.Keys.ToList();
        var verb = ignoreConflicts ? "INSERT OR IGNORE" : "INSERT";
        var sql = $"{verb} INTO {table} ({string.Join(", ", columns.Select(c => "\"" + c + "\""))}) VALUES ({string.Join(", ", columns.Select((_, i) => "$p" + i))});";
        try
        {
            _store.Execute(sql, cmd =>
            {
                for (var i = 0; i < columns.Count; i++)
                {
                    cmd.Parameters.AddWithValue("$p" + i, row[columns[i]] ?? DBNull.Value);
                }
            });
        }
        catch (SqliteException ex) when (ex.SqliteErrorCode == 19
            && ex.Message.Contains("FOREIGN KEY", StringComparison.OrdinalIgnoreCase))
        {
            // §457：白名單不含 io_channels／io_ports／maps 等父表，還原到新庫時父列不存在；
            // 參照它們的列（門↔IO 角色、觸發器、地圖關聯線、分區）略過並計入 SkippedRows，不讓整批匯入失敗。
            return false;
        }

        return _store.Query("SELECT changes();", static r => r.Read() && r.GetInt64(0) > 0);
    }

    private static object ToDbValue(JsonElement element)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Null:
            case JsonValueKind.Undefined:
                return DBNull.Value;
            case JsonValueKind.String:
                return element.GetString() ?? string.Empty;
            case JsonValueKind.True:
                return 1L;
            case JsonValueKind.False:
                return 0L;
            case JsonValueKind.Number:
                if (element.TryGetInt64(out var l))
                {
                    return l;
                }

                return element.GetDouble();
            default:
                return element.ToString();
        }
    }

    private static void AddError(List<string> errors, string message)
    {
        if (errors.Count < MaxReportedErrors)
        {
            errors.Add(message);
        }
    }
}
