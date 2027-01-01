using System.Globalization;
using Microsoft.Data.Sqlite;

namespace HeliVMS.Storage;

/// <summary>
/// SQLite 儲存層（§4 index.db；§21.2 #3：WAL＋busy_timeout、單一寫入佇列）。
/// 時間一律以 ISO8601 UTC（TEXT）儲存（§3.2：全程 UTC 基準）。
/// </summary>
public sealed class SqliteStore : IDisposable
{
    private const int CurrentSchemaVersion = 94;
    private readonly SqliteConnection _connection;
    private readonly object _gate = new();
    private bool _disposed;

    // 環境交易：InTransaction 期間設定，讓巢狀的 Execute／Query 自動加入同一交易
    // （Microsoft.Data.Sqlite 要求交易中的命令帶 Transaction，否則丟 InvalidOperationException）。
    private SqliteTransaction? _tx;

    public SqliteStore(string databasePath)
    {
        DatabasePath = databasePath;
        var dir = Path.GetDirectoryName(databasePath);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        _connection = new SqliteConnection($"Data Source={databasePath};Mode=ReadWriteCreate;Cache=Shared");
        _connection.Open();
        Execute("PRAGMA journal_mode=WAL;");
        Execute("PRAGMA busy_timeout=5000;");
        Execute("PRAGMA synchronous=NORMAL;");
        Execute("PRAGMA foreign_keys=ON;");
    }

    public string DatabasePath { get; }

    /// <summary>建立/遷移資料表結構（§4；v1 舊庫直接重建）。</summary>
    public void Initialize()
    {
        var version = Query(
            "PRAGMA user_version;",
            static r =>
            {
                r.Read();
                return r.GetInt32(0);
            });

        if (version == 0)
        {
            var hasChannels = Query(
                "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name='channels';",
                static r =>
                {
                    r.Read();
                    return r.GetInt32(0) > 0;
                });

            if (hasChannels)
            {
                RebuildForV2();
            }
            else
            {
                CreateSchemaV2();
            }
        }

        if (version < 3)
        {
            CreateScheduleTableV3();
        }

        if (version < 4)
        {
            CreateDetectionTableV4();
        }

        if (version < 5)
        {
            CreateAppSettingsTableV5();
        }

        if (version < 6)
        {
            CreateNotificationLogTableV6();
        }

        if (version < 7)
        {
            CreateAlertRulesTableV7();
        }

        if (version < 8)
        {
            CreateEventDispositionsTableV8();
        }

        if (version < 9)
        {
            CreateIoTablesV9();
        }

        if (version < 10)
        {
            CreateMapTablesV10();
        }

        if (version < 11)
        {
            CreateUsersTableV11();
        }

        if (version < 12)
        {
            CreateExportJobsTableV12();
        }

        if (version < 13)
        {
            CreateBackupLogTableV13();
        }

        if (version < 14)
        {
            CreateAlarmTriageTableV14();
        }

        if (version < 15)
        {
            AddMapScaleV15();
        }

        if (version < 16)
        {
            CreateAuthProvidersTableV16();
        }

        if (version < 17)
        {
            CreateShareLinksTableV17();
        }

        if (version < 18)
        {
            CreateAnalyticsZonesTableV18();
        }

        if (version < 19)
        {
            CreateEvidenceManifestsTableV19();
        }

        if (version < 20)
        {
            AddSmartAlertColumnsV20();
        }

        if (version < 21)
        {
            CreateOffsiteJobsTableV21();
        }

        if (version < 22)
        {
            ExpandAnalyticsModulesV22();
        }

        if (version < 23)
        {
            ExpandAnalyticsModulesV23();
        }

        if (version < 24)
        {
            CreateAiRulesTableV24();
        }

        if (version < 25)
        {
            CreateLegalHoldsTableV25();
        }

        if (version < 26)
        {
            CreatePatrolsTablesV26();
        }

        if (version < 27)
        {
            CreateSensorIoTablesV27();
        }

        if (version < 28)
        {
            CreateFailoverTablesV28();
        }

        if (version < 29)
        {
            CreateFullTextSearchTablesV29();
        }

        if (version < 30)
        {
            CreateDoorEventTablesV30();
        }

        if (version < 31)
        {
            CreatePosEventTablesV31();
        }

        if (version < 32)
        {
            CreateEdgeBackfillTablesV32();
        }

        if (version < 33)
        {
            CreateEdgeSmartEventTablesV33();
        }

        if (version < 34)
        {
            CreateUnifiedSearchTablesV34();
        }

        if (version < 35)
        {
            CreateFailoverEventTablesV35();
        }

        if (version < 36)
        {
            CreateLoginSessionTablesV36();
        }

        if (version < 37)
        {
            CreateRedactionTablesV37();
        }

        if (version < 38)
        {
            CreateAlarmWorkflowTablesV38();
        }

        if (version < 39)
        {
            CreateSmartwallTablesV39();
        }

        if (version < 40)
        {
            CreateAuditLogTablesV40();
        }

        if (version < 41)
        {
            CreateEmbeddingTablesV41();
        }

        if (version < 42)
        {
            CreateAudioTablesV42();
        }

        if (version < 43)
        {
            CreateLicenseTableV43();
        }

        if (version < 44)
        {
            AddDeviceSdUrlV44();
        }

        if (version < 45)
        {
            AddChannelEnabledV45();
        }

        if (version < 46)
        {
            AddDeviceStreamUrlsV46();
        }

        if (version < 47)
        {
            AddChannelDisplayCellV47();
        }

        if (version < 48)
        {
            CreateCentralNodesTableV48();
        }

        if (version < 49)
        {
            CreateChannelGroupTablesV49();
        }

        if (version < 50)
        {
            CreateDeviceGroupTablesV50();
        }

        if (version < 51)
        {
            CreateDeviceOperationTableV51();
        }

        if (version < 52)
        {
            CreateSettingsVersionTableV52();
        }

        if (version < 53)
        {
            AddSegmentRetentionIndexV53();
        }

        if (version < 54)
        {
            AddSegmentCheckedAtV54();
        }

        if (version < 55)
        {
            CreateRecordingLeaseTableV55();
        }

        if (version < 56)
        {
            CreateBookmarkTableV56();
        }

        if (version < 57)
        {
            CreateScheduledTaskTableV57();
        }

        if (version < 58)
        {
            EnsureAccessControlTables();
        }

        if (version < 59)
        {
            EnsureAccessControlTables();
        }

        if (version < 60)
        {
            EnsureAccessControlTables();
        }

        if (version < 61)
        {
            EnsureAccessControlTables();
        }

        if (version < 62)
        {
            EnsureAccessControlTables();
        }

        if (version < 63)
        {
            EnsureAccessControlTables();
        }

        if (version < 64)
        {
            EnsureQueryIndexes();
        }

        if (version < 65)
        {
            EnsureAccessControlTables();
        }

        if (version < 66)
        {
            EnsureAccessControlTables();
        }

        if (version < 67)
        {
            EnsureAlarmEventsChannelNullableV67();
        }

        if (version < 68)
        {
            EnsureAccessControlTables();
        }

        if (version < 69)
        {
            EnsureAccessControlTables();
        }

        if (version < 70)
        {
            EnsureAccessControlTables();
        }

        if (version < 71)
        {
            EnsureAccessControlTables();
        }

        if (version < 72)
        {
            EnsureAccessControlTables();
        }

        if (version < 73)
        {
            EnsureAccessControlTables();
        }

        // 版號只代表「這支程式跑到第幾版」，不代表檔案裡真的有那些欄位：index.db 會被重建、
        // 從備份還原，或被下一版的元件先建立。現場就有一份 user_version=56、segments 卻沒有
        // tier／origin_path 的庫——版本判定因此整段跳過，而 SegmentRepository 的 SELECT 直接
        // 擲出 "no such column: tier"；它為了容忍磁碟問題把例外吞掉（catch { }），於是回放清單
        // 永遠是空的。操作員看到的是「磁碟裡有錄影、回放裡沒有資料」，日誌一片乾淨。
        // 所以「純加欄」一律無條件補一次（EnsureColumn 是一次 pragma_table_info，成本可忽略）。
        EnsureAdditiveColumns();
        // 地圖圖釘表（§407）：舊庫 CHECK 只允許 camera／io，需重建以容納 di／do／door 卡機圖釘。
        EnsureMapDevicesSchema();
        // IO 連動的多動作子表與 SOP 動作群組也是「純加表」：舊庫的版號已是最新，不能靠
        // version < N 的分支建立（同 EnsureAdditiveColumns 的 SchemaDrift 教訓）。
        EnsureIoAutomationTables();
        // 門禁控制器與門（§83）：與 EnsureIoAutomationTables 同一個理由，純加表一律無條件補。
        EnsureAccessControlTables();
        // 門禁×IO×地圖整合表（§439，schema v94）：門↔接點角色、地圖關聯線、地圖分區、刷卡觸發器。
        EnsureAccessIoMapTables();
        // 熱門查詢的索引（§145）：純加索引同樣無條件補一次（IF NOT EXISTS，成本可忽略），
        // 免得版號已是最新但索引被重建／還原掉的庫一路全表掃描。
        EnsureQueryIndexes();
        // 事件表可容納沒有頻道的系統事件（§155）：已是可空時只是一次 pragma 檢查。
        EnsureAlarmEventsChannelNullableV67();
        // FTS 同步 trigger 可能因資料表重建或還原而遺失：純加 trigger（IF NOT EXISTS）無條件補一次。
        EnsureAlarmEventsFtsTriggers();

        Execute("PRAGMA user_version = CURRENT_SCHEMA_VERSION;".Replace(
            "CURRENT_SCHEMA_VERSION", CurrentSchemaVersion.ToString(CultureInfo.InvariantCulture)));
    }

    private void RebuildForV2()
    {
        Execute(
            """
            DROP TABLE IF EXISTS alarm_events;
            DROP TABLE IF EXISTS segment_keyframes;
            DROP TABLE IF EXISTS segments;
            DROP TABLE IF EXISTS channels;
            DROP TABLE IF EXISTS devices;
            """);
        ClearWal();
        CreateSchemaV2();
    }

    private void ClearWal()
    {
        try
        {
            Execute("PRAGMA wal_checkpoint(TRUNCATE);");
        }
        catch (SqliteException)
        {
            // 無 WAL 檔時可忽略
        }
    }

    private void CreateScheduleTableV3()
    {
        Execute(
            """
            CREATE TABLE IF NOT EXISTS recording_schedule (
                id          INTEGER PRIMARY KEY AUTOINCREMENT,
                channel_id  INTEGER NOT NULL REFERENCES channels(id) ON DELETE CASCADE,
                days_mask   INTEGER NOT NULL DEFAULT 127,
                start_min   INTEGER NOT NULL,
                end_min     INTEGER NOT NULL,
                enabled     INTEGER NOT NULL DEFAULT 1,
                created_at  TEXT    NOT NULL DEFAULT (strftime('%Y-%m-%dT%H:%M:%fZ','now'))
            );
            CREATE INDEX IF NOT EXISTS idx_sched_channel ON recording_schedule(channel_id);
            """);
    }

    private void CreateDetectionTableV4()
    {
        Execute(
            """
            CREATE TABLE IF NOT EXISTS detections (
                id           INTEGER PRIMARY KEY AUTOINCREMENT,
                channel_id   INTEGER NOT NULL REFERENCES channels(id) ON DELETE CASCADE,
                class        TEXT    NOT NULL,
                confidence   REAL    NOT NULL,
                x            REAL    NOT NULL,
                y            REAL    NOT NULL,
                w            REAL    NOT NULL,
                h            REAL    NOT NULL,
                detected_at  TEXT    NOT NULL
            );
            CREATE INDEX IF NOT EXISTS idx_detections_time ON detections(detected_at);
            CREATE INDEX IF NOT EXISTS idx_detections_channel ON detections(channel_id);
            """);
    }

    private void CreateAppSettingsTableV5()
    {
        Execute(
            """
            CREATE TABLE IF NOT EXISTS app_settings (
                key        TEXT PRIMARY KEY,
                value      TEXT NOT NULL,
                updated_at TEXT NOT NULL
            );
            """);
    }

    private void CreateNotificationLogTableV6()
    {
        Execute(
            """
            CREATE TABLE IF NOT EXISTS notification_log (
                id          INTEGER PRIMARY KEY AUTOINCREMENT,
                ts          TEXT    NOT NULL,
                channel_id  INTEGER NOT NULL,
                event_type  TEXT    NOT NULL,
                route       TEXT    NOT NULL,
                ok          INTEGER NOT NULL,
                attempts    INTEGER NOT NULL DEFAULT 1,
                detail      TEXT
            );
            CREATE INDEX IF NOT EXISTS idx_notification_log_ts ON notification_log(ts);
            """);
    }

    private void CreateAlertRulesTableV7()
    {
        Execute(
            """
            CREATE TABLE IF NOT EXISTS alert_rules (
                id          INTEGER PRIMARY KEY AUTOINCREMENT,
                name        TEXT    NOT NULL,
                event_type  TEXT,
                channel_id  INTEGER,
                keyword     TEXT,
                channels    TEXT,
                enabled     INTEGER NOT NULL DEFAULT 1,
                created_at  TEXT    NOT NULL DEFAULT (strftime('%Y-%m-%dT%H:%M:%fZ','now'))
            );
            CREATE INDEX IF NOT EXISTS idx_alert_rules_enabled ON alert_rules(enabled);
            """);
    }

    private void CreateEventDispositionsTableV8()
    {
        Execute(
            """
            CREATE TABLE IF NOT EXISTS event_dispositions (
                event_id    INTEGER PRIMARY KEY REFERENCES alarm_events(id) ON DELETE CASCADE,
                status      TEXT    NOT NULL DEFAULT 'pending',
                assigned_to TEXT,
                note        TEXT,
                updated_at  TEXT    NOT NULL
            );
            CREATE TABLE IF NOT EXISTS event_disposition_trail (
                id          INTEGER PRIMARY KEY AUTOINCREMENT,
                event_id    INTEGER NOT NULL REFERENCES alarm_events(id) ON DELETE CASCADE,
                status      TEXT    NOT NULL,
                assigned_to TEXT,
                note        TEXT,
                changed_at  TEXT    NOT NULL
            );
            CREATE INDEX IF NOT EXISTS idx_disp_trail_event ON event_disposition_trail(event_id);
            """);
    }

    private void CreateIoTablesV9()
    {
        Execute(
            """
            CREATE TABLE IF NOT EXISTS io_devices (
                id          INTEGER PRIMARY KEY AUTOINCREMENT,
                name        TEXT    NOT NULL,
                protocol    TEXT    NOT NULL DEFAULT 'modbus_tcp',
                host        TEXT    NOT NULL,
                port        INTEGER NOT NULL DEFAULT 502,
                unit_id     INTEGER NOT NULL DEFAULT 1,
                enabled     INTEGER NOT NULL DEFAULT 1,
                poll_ms     INTEGER NOT NULL DEFAULT 500,
                username           TEXT NOT NULL DEFAULT '',
                password_encrypted TEXT NOT NULL DEFAULT '',
                model              TEXT NOT NULL DEFAULT '',
                created_at  TEXT    NOT NULL DEFAULT (strftime('%Y-%m-%dT%H:%M:%fZ','now'))
            );

            CREATE TABLE IF NOT EXISTS io_channels (
                id             INTEGER PRIMARY KEY AUTOINCREMENT,
                device_id      INTEGER NOT NULL REFERENCES io_devices(id) ON DELETE CASCADE,
                direction      TEXT    NOT NULL CHECK (direction IN ('DI', 'DO')),
                io_index       INTEGER NOT NULL,
                name           TEXT    NOT NULL,
                comment        TEXT    NOT NULL DEFAULT '',
                enabled        INTEGER NOT NULL DEFAULT 1,
                debounce_ms    INTEGER NOT NULL DEFAULT 200,
                polarity       INTEGER NOT NULL DEFAULT 0,
                camera_id      INTEGER,
                alarm_priority TEXT    NOT NULL DEFAULT 'normal',
                UNIQUE (device_id, direction, io_index)
            );
            CREATE INDEX IF NOT EXISTS idx_io_ch_device ON io_channels(device_id);
            """);
    }

    private void CreateMapTablesV10()
    {
        Execute(
            """
            CREATE TABLE IF NOT EXISTS maps (
                id          INTEGER PRIMARY KEY AUTOINCREMENT,
                name        TEXT    NOT NULL,
                type        TEXT    NOT NULL DEFAULT 'plan',
                image_path  TEXT    NOT NULL,
                width       INTEGER NOT NULL,
                height      INTEGER NOT NULL,
                enabled     INTEGER NOT NULL DEFAULT 1,
                sort_order  INTEGER NOT NULL DEFAULT 0,
                created_at  TEXT    NOT NULL DEFAULT (strftime('%Y-%m-%dT%H:%M:%fZ','now'))
            );

            CREATE TABLE IF NOT EXISTS map_devices (
                id          INTEGER PRIMARY KEY AUTOINCREMENT,
                map_id      INTEGER NOT NULL REFERENCES maps(id) ON DELETE CASCADE,
                device_type TEXT    NOT NULL CHECK (device_type IN ('camera', 'io', 'di', 'do', 'door')),
                channel_id  INTEGER NOT NULL,
                x           REAL    NOT NULL DEFAULT 0.5,
                y           REAL    NOT NULL DEFAULT 0.5,
                angle       REAL    NOT NULL DEFAULT 0,
                fov_deg     REAL    NOT NULL DEFAULT 90,
                fov_depth   REAL    NOT NULL DEFAULT 3,
                enabled     INTEGER NOT NULL DEFAULT 1,
                UNIQUE (map_id, device_type, channel_id)
            );
            CREATE INDEX IF NOT EXISTS idx_map_dev_map ON map_devices(map_id);
            """);
    }

    /// <summary>
    /// 地圖圖釘表檢查約束升級（§407）：舊版 <c>map_devices.device_type</c> 只允許
    /// <c>camera</c>／<c>io</c>（或缺少 <c>door</c>），SQLite 無法 ALTER CHECK，只能重建表；
    /// 既有圖釘原樣搬過去，新表允許 <c>camera</c>／<c>io</c>／<c>di</c>／<c>do</c>／<c>door</c>。
    /// 每次 Initialize 無條件檢查一次（只看 sqlite_master 的字串，成本可忽略）。
    /// </summary>
    private void EnsureMapDevicesSchema()
    {
        var sql = Query(
            "SELECT sql FROM sqlite_master WHERE type='table' AND name='map_devices';",
            static r => r.Read() && !r.IsDBNull(0) ? r.GetString(0) : string.Empty);
        if (string.IsNullOrEmpty(sql))
        {
            CreateMapTablesV10();
            sql = Query(
                "SELECT sql FROM sqlite_master WHERE type='table' AND name='map_devices';",
                static r => r.Read() && !r.IsDBNull(0) ? r.GetString(0) : string.Empty);
        }

        foreach (var token in new[] { "'camera'", "'io'", "'di'", "'do'", "'door'" })
        {
            if (!sql.Contains(token, StringComparison.Ordinal))
            {
                RebuildMapDevices();
                return;
            }
        }
    }

    /// <summary>重建 <c>map_devices</c> 以更新 CHECK 約束（§407），保留既有圖釘與 id。</summary>
    private void RebuildMapDevices()
    {
        InTransaction(() =>
        {
            Execute(
                """
                DROP TABLE IF EXISTS map_devices_v93;
                CREATE TABLE map_devices_v93 (
                    id          INTEGER PRIMARY KEY AUTOINCREMENT,
                    map_id      INTEGER NOT NULL REFERENCES maps(id) ON DELETE CASCADE,
                    device_type TEXT    NOT NULL CHECK (device_type IN ('camera', 'io', 'di', 'do', 'door')),
                    channel_id  INTEGER NOT NULL,
                    x           REAL    NOT NULL DEFAULT 0.5,
                    y           REAL    NOT NULL DEFAULT 0.5,
                    angle       REAL    NOT NULL DEFAULT 0,
                    fov_deg     REAL    NOT NULL DEFAULT 90,
                    fov_depth   REAL    NOT NULL DEFAULT 3,
                    enabled     INTEGER NOT NULL DEFAULT 1,
                    UNIQUE (map_id, device_type, channel_id)
                );
                INSERT INTO map_devices_v93 (id, map_id, device_type, channel_id, x, y, angle, fov_deg, fov_depth, enabled)
                SELECT id, map_id, device_type, channel_id, x, y, angle, fov_deg, fov_depth, enabled FROM map_devices;
                DROP TABLE map_devices;
                ALTER TABLE map_devices_v93 RENAME TO map_devices;
                CREATE INDEX IF NOT EXISTS idx_map_dev_map ON map_devices(map_id);
                """);
        });
    }

    /// <summary>
    /// 門禁×IO×地圖整合表（§439，schema v94；設計見 docs/ACCESS-IO-MAP.md §3）：
    /// <c>access_door_io_links</c>（門↔接點角色）、<c>map_links</c>（地圖節點關聯）、
    /// <c>map_zones</c>（分區多邊形）、<c>access_io_triggers</c>（門禁事件→DO 動作）。
    /// 與 <see cref="EnsureAccessControlTables"/> 同一個理由：純加表一律無條件補一次（IF NOT EXISTS），
    /// 免得版號已是最新但表被重建／還原掉的庫一路缺表。
    /// </summary>
    private void EnsureAccessIoMapTables()
    {
        Execute(
            """
            CREATE TABLE IF NOT EXISTS access_door_io_links (
                id             INTEGER PRIMARY KEY AUTOINCREMENT,
                door_id        INTEGER NOT NULL REFERENCES access_doors(id) ON DELETE CASCADE,
                role           TEXT    NOT NULL CHECK (role IN ('door_sensor','exit_button','lock_relay','alarm_relay','reader_beep')),
                io_port_id     INTEGER REFERENCES io_ports(id) ON DELETE CASCADE,
                io_channel_id  INTEGER REFERENCES io_channels(id) ON DELETE CASCADE,
                active_low     INTEGER NOT NULL DEFAULT 0,
                pulse_seconds  INTEGER NOT NULL DEFAULT 0,
                enabled        INTEGER NOT NULL DEFAULT 1,
                comment        TEXT    NOT NULL DEFAULT '',
                created_at_utc TEXT    NOT NULL,
                updated_at_utc TEXT    NOT NULL,
                UNIQUE (door_id, role)
            );
            CREATE INDEX IF NOT EXISTS ix_access_door_io_links_port ON access_door_io_links (io_port_id);

            CREATE TABLE IF NOT EXISTS map_links (
                id             INTEGER PRIMARY KEY AUTOINCREMENT,
                map_id         INTEGER NOT NULL REFERENCES maps(id) ON DELETE CASCADE,
                source_kind    TEXT    NOT NULL CHECK (source_kind IN ('map_device','door','io_port')),
                source_id      INTEGER NOT NULL,
                target_kind    TEXT    NOT NULL CHECK (target_kind IN ('map_device','door','io_port')),
                target_id      INTEGER NOT NULL,
                link_type      TEXT    NOT NULL CHECK (link_type IN ('door_camera','door_io','io_io','trigger','interlock')),
                label          TEXT    NOT NULL DEFAULT '',
                enabled        INTEGER NOT NULL DEFAULT 1,
                created_at_utc TEXT    NOT NULL,
                updated_at_utc TEXT    NOT NULL,
                UNIQUE (map_id, source_kind, source_id, target_kind, target_id, link_type)
            );
            CREATE INDEX IF NOT EXISTS ix_map_links_source ON map_links (map_id, source_kind, source_id);
            CREATE INDEX IF NOT EXISTS ix_map_links_target ON map_links (map_id, target_kind, target_id);

            CREATE TABLE IF NOT EXISTS map_zones (
                id               INTEGER PRIMARY KEY AUTOINCREMENT,
                map_id           INTEGER NOT NULL REFERENCES maps(id) ON DELETE CASCADE,
                name             TEXT    NOT NULL,
                kind             TEXT    NOT NULL DEFAULT 'area' CHECK (kind IN ('area','floor','restricted','evacuation')),
                polygon_json     TEXT    NOT NULL,
                color            TEXT    NOT NULL DEFAULT '#2A5C8A',
                opacity          REAL    NOT NULL DEFAULT 0.18,
                door_ids_json    TEXT    NOT NULL DEFAULT '[]',
                io_port_ids_json TEXT    NOT NULL DEFAULT '[]',
                enabled          INTEGER NOT NULL DEFAULT 1,
                sort_order       INTEGER NOT NULL DEFAULT 0,
                created_at_utc   TEXT    NOT NULL,
                updated_at_utc   TEXT    NOT NULL
            );
            CREATE INDEX IF NOT EXISTS ix_map_zones_map ON map_zones (map_id, sort_order);

            CREATE TABLE IF NOT EXISTS access_io_triggers (
                id             INTEGER PRIMARY KEY AUTOINCREMENT,
                name           TEXT    NOT NULL,
                door_id        INTEGER REFERENCES access_doors(id) ON DELETE CASCADE,
                event_type     TEXT    NOT NULL CHECK (event_type IN ('granted','denied','door_open','door_closed','door_held','tamper','emergency')),
                direction      TEXT    NOT NULL DEFAULT '' CHECK (direction IN ('','In','Out')),
                card_match     TEXT    NOT NULL DEFAULT '',
                action         TEXT    NOT NULL CHECK (action IN ('pulse','on','off','toggle')),
                io_port_id     INTEGER REFERENCES io_ports(id) ON DELETE CASCADE,
                io_channel_id  INTEGER REFERENCES io_channels(id) ON DELETE CASCADE,
                pulse_seconds  INTEGER NOT NULL DEFAULT 0,
                delay_ms       INTEGER NOT NULL DEFAULT 0,
                cooldown_sec   INTEGER NOT NULL DEFAULT 0,
                enabled        INTEGER NOT NULL DEFAULT 1,
                comment        TEXT    NOT NULL DEFAULT '',
                created_at_utc TEXT    NOT NULL,
                updated_at_utc TEXT    NOT NULL
            );
            CREATE INDEX IF NOT EXISTS ix_access_io_triggers_door ON access_io_triggers (door_id, event_type, enabled);
            CREATE INDEX IF NOT EXISTS ix_access_io_triggers_port ON access_io_triggers (io_port_id);
            """);
    }

    private void CreateUsersTableV11()
    {
        Execute(
            """
            CREATE TABLE IF NOT EXISTS users (
                id            INTEGER PRIMARY KEY AUTOINCREMENT,
                username      TEXT    NOT NULL UNIQUE COLLATE NOCASE,
                password_hash TEXT    NOT NULL,
                role          TEXT    NOT NULL DEFAULT 'viewer' CHECK (role IN ('admin', 'viewer')),
                display_name  TEXT,
                enabled       INTEGER NOT NULL DEFAULT 1,
                failed_logins INTEGER NOT NULL DEFAULT 0,
                locked_until  TEXT,
                last_login    TEXT,
                created_at    TEXT    NOT NULL DEFAULT (strftime('%Y-%m-%dT%H:%M:%fZ','now'))
            );
            CREATE INDEX IF NOT EXISTS idx_users_username ON users(username);
            """);
    }

    private void CreateSchemaV2()
    {
        Execute(
            """
            CREATE TABLE IF NOT EXISTS devices (
                id                  INTEGER PRIMARY KEY AUTOINCREMENT,
                name                TEXT    NOT NULL,
                ip                  TEXT    NOT NULL UNIQUE,
                port                INTEGER NOT NULL DEFAULT 80,
                username            TEXT,
                password_encrypted  TEXT,
                vendor              TEXT    NOT NULL DEFAULT 'generic',
                enabled             INTEGER NOT NULL DEFAULT 1,
                created_at          TEXT    NOT NULL DEFAULT (strftime('%Y-%m-%dT%H:%M:%fZ','now')),
                sd_url              TEXT,
                main_rtsp           TEXT,
                sub_rtsp            TEXT
            );

            CREATE TABLE IF NOT EXISTS channels (
                id                   INTEGER PRIMARY KEY AUTOINCREMENT,
                device_id            INTEGER REFERENCES devices(id) ON DELETE CASCADE,
                name                 TEXT    NOT NULL,
                main_rtsp            TEXT    NOT NULL,
                sub_rtsp             TEXT,
                codec                TEXT    NOT NULL DEFAULT 'h264',
                audio_enabled        INTEGER NOT NULL DEFAULT 1,
                audio_encoder        TEXT    NOT NULL DEFAULT 'copy',
                listen_enabled       INTEGER NOT NULL DEFAULT 0,
                talk_enabled         INTEGER NOT NULL DEFAULT 0,
                recording_mode       INTEGER NOT NULL DEFAULT 0,
                motion_enabled       INTEGER NOT NULL DEFAULT 0,
                motion_sensitivity   REAL    NOT NULL DEFAULT 0.5,
                enabled              INTEGER NOT NULL DEFAULT 1,
                created_at           TEXT    NOT NULL DEFAULT (strftime('%Y-%m-%dT%H:%M:%fZ','now'))
            );

            CREATE TABLE IF NOT EXISTS segments (
                id            INTEGER PRIMARY KEY AUTOINCREMENT,
                channel_id    INTEGER NOT NULL REFERENCES channels(id) ON DELETE CASCADE,
                stream        TEXT    NOT NULL DEFAULT 'main',
                start_time    TEXT    NOT NULL,
                end_time      TEXT,
                file_path     TEXT    NOT NULL,
                size_bytes    INTEGER,
                duration_sec  REAL,
                status        TEXT    NOT NULL DEFAULT 'tmp',
                sha256        TEXT,
                tier          TEXT    NOT NULL DEFAULT 'hot',
                origin_path   TEXT,
                UNIQUE(channel_id, stream, start_time)
            );
            CREATE INDEX IF NOT EXISTS idx_seg_channel_time ON segments(channel_id, start_time);

            CREATE TABLE IF NOT EXISTS segment_keyframes (
                id            INTEGER PRIMARY KEY AUTOINCREMENT,
                segment_id    INTEGER NOT NULL REFERENCES segments(id) ON DELETE CASCADE,
                time_sec      REAL    NOT NULL,
                moof_offset   INTEGER NOT NULL,
                UNIQUE(segment_id, time_sec)
            );
            CREATE INDEX IF NOT EXISTS idx_kf_segment ON segment_keyframes(segment_id);

            CREATE TABLE IF NOT EXISTS alarm_events (
                id            INTEGER PRIMARY KEY AUTOINCREMENT,
                channel_id    INTEGER REFERENCES channels(id) ON DELETE CASCADE,
                event_type    TEXT    NOT NULL,
                start_time    TEXT    NOT NULL,
                end_time      TEXT,
                snapshot_path TEXT,
                detail        TEXT,
                acknowledged  INTEGER NOT NULL DEFAULT 0
            );
            CREATE INDEX IF NOT EXISTS idx_event_time ON alarm_events(start_time);
            """);
    }

    private void CreateExportJobsTableV12()
    {
        Execute(
            """
            CREATE TABLE IF NOT EXISTS export_jobs (
                id             INTEGER PRIMARY KEY AUTOINCREMENT,
                channel_id     INTEGER NOT NULL REFERENCES channels(id) ON DELETE CASCADE,
                stream         TEXT    NOT NULL DEFAULT 'main',
                start_time     TEXT    NOT NULL,
                end_time       TEXT    NOT NULL,
                status         TEXT    NOT NULL DEFAULT 'queued',
                output_path    TEXT,
                file_size_bytes INTEGER,
                sha256         TEXT,
                error          TEXT,
                created_at     TEXT    NOT NULL DEFAULT (strftime('%Y-%m-%dT%H:%M:%fZ','now')),
                started_at     TEXT,
                finished_at    TEXT
            );
            CREATE INDEX IF NOT EXISTS idx_export_jobs_status ON export_jobs(status);
            """);
    }

    private void CreateBackupLogTableV13()
    {
        Execute(
            """
            CREATE TABLE IF NOT EXISTS backup_log (
                id             INTEGER PRIMARY KEY AUTOINCREMENT,
                run_at         TEXT    NOT NULL,
                source_root    TEXT    NOT NULL,
                target_root    TEXT    NOT NULL,
                checkpoint_utc TEXT,
                copied_count   INTEGER NOT NULL DEFAULT 0,
                copied_bytes   INTEGER NOT NULL DEFAULT 0,
                failed_count   INTEGER NOT NULL DEFAULT 0,
                detail         TEXT
            );
            CREATE INDEX IF NOT EXISTS idx_backup_log_target ON backup_log(target_root, run_at);
            """);
    }

    /// <summary>M47 事件分診（§14.7 #3）：優先序／處理時限／負責人（一事件一列）。</summary>
    private void CreateAlarmTriageTableV14()
    {
        Execute(
            """
            CREATE TABLE IF NOT EXISTS alarm_triage (
                event_id   INTEGER PRIMARY KEY REFERENCES alarm_events(id) ON DELETE CASCADE,
                priority   TEXT    NOT NULL DEFAULT 'normal',
                due_utc    TEXT,
                owner      TEXT,
                updated_at TEXT    NOT NULL
            );
            CREATE INDEX IF NOT EXISTS idx_triage_due ON alarm_triage(due_utc);
            """);
    }

    /// <summary>M49 智慧地圖（§14.7 #11）：地圖比例尺（每像素公尺；0＝未標定）。冪等。</summary>
    private void AddMapScaleV15()
    {
        var hasColumn = Query(
            "SELECT COUNT(*) FROM pragma_table_info('maps') WHERE name='scale_m_per_px';",
            static r =>
            {
                r.Read();
                return r.GetInt64(0) > 0;
            });

        if (!hasColumn)
        {
            Execute("ALTER TABLE maps ADD COLUMN scale_m_per_px REAL NOT NULL DEFAULT 0;");
        }
    }

    /// <summary>M50 企業身份整合（§14.7 #1）：OIDC／LDAP 身分提供者。</summary>
    private void CreateAuthProvidersTableV16()
    {
        Execute(
            """
            CREATE TABLE IF NOT EXISTS auth_providers (
                id          INTEGER PRIMARY KEY AUTOINCREMENT,
                name        TEXT    NOT NULL UNIQUE COLLATE NOCASE,
                kind        TEXT    NOT NULL CHECK (kind IN ('oidc', 'ldap')),
                enabled     INTEGER NOT NULL DEFAULT 1,
                config_json TEXT    NOT NULL,
                created_at  TEXT    NOT NULL
            );
            """);
    }

    /// <summary>M51 外部安全共享（§14.7 #4）：具到期／次數／密碼／撤銷的分享連結。</summary>
    private void CreateShareLinksTableV17()
    {
        Execute(
            """
            CREATE TABLE IF NOT EXISTS share_links (
                id            INTEGER PRIMARY KEY AUTOINCREMENT,
                token         TEXT    NOT NULL UNIQUE,
                kind          TEXT    NOT NULL CHECK (kind IN ('segment', 'snapshot', 'evidence')),
                resource_path TEXT    NOT NULL,
                label         TEXT,
                password_hash TEXT,
                created_at    TEXT    NOT NULL,
                created_by    TEXT,
                expires_at    TEXT,
                max_uses      INTEGER NOT NULL DEFAULT 0,
                use_count     INTEGER NOT NULL DEFAULT 0,
                revoked       INTEGER NOT NULL DEFAULT 0,
                last_used_at  TEXT
            );
            CREATE INDEX IF NOT EXISTS idx_share_expires ON share_links(expires_at);
            """);
    }

    /// <summary>M52 模組化分析情境（§14.7 #6）：分析區（多邊形／方向／門檻）。</summary>
    private void CreateAnalyticsZonesTableV18()
    {
        Execute(
            """
            CREATE TABLE IF NOT EXISTS analytics_zones (
                id            INTEGER PRIMARY KEY AUTOINCREMENT,
                name          TEXT    NOT NULL,
                channel_id    INTEGER NOT NULL,
                module        TEXT    NOT NULL CHECK (module IN ('line_cross', 'intrusion', 'crowd', 'loitering', 'stationary')),
                enabled       INTEGER NOT NULL DEFAULT 1,
                polygon       TEXT    NOT NULL,
                direction     TEXT    NOT NULL DEFAULT 'both' CHECK (direction IN ('both', 'a_to_b', 'b_to_a')),
                min_count     INTEGER NOT NULL DEFAULT 0,
                dwell_seconds INTEGER NOT NULL DEFAULT 0,
                created_at    TEXT    NOT NULL
            );
            CREATE INDEX IF NOT EXISTS idx_analytics_channel ON analytics_zones(channel_id);
            """);
    }

    /// <summary>M58 智慧分析模組二（§5.6）：analytics_zones 模組 CHECK 擴充 traffic／heatmap（重建資料表，保留資料）。</summary>
    private void ExpandAnalyticsModulesV22()
    {
        Execute(
            """
            CREATE TABLE analytics_zones_new (
                id            INTEGER PRIMARY KEY AUTOINCREMENT,
                name          TEXT    NOT NULL,
                channel_id    INTEGER NOT NULL,
                module        TEXT    NOT NULL CHECK (module IN ('line_cross', 'intrusion', 'crowd', 'loitering', 'stationary', 'traffic', 'heatmap')),
                enabled       INTEGER NOT NULL DEFAULT 1,
                polygon       TEXT    NOT NULL,
                direction     TEXT    NOT NULL DEFAULT 'both' CHECK (direction IN ('both', 'a_to_b', 'b_to_a')),
                min_count     INTEGER NOT NULL DEFAULT 0,
                dwell_seconds INTEGER NOT NULL DEFAULT 0,
                created_at    TEXT    NOT NULL
            );
            INSERT INTO analytics_zones_new (id, name, channel_id, module, enabled, polygon, direction, min_count, dwell_seconds, created_at)
                SELECT id, name, channel_id, module, enabled, polygon, direction, min_count, dwell_seconds, created_at FROM analytics_zones;
            DROP TABLE analytics_zones;
            ALTER TABLE analytics_zones_new RENAME TO analytics_zones;
            CREATE INDEX IF NOT EXISTS idx_analytics_channel ON analytics_zones(channel_id);
            """);
    }

    /// <summary>M59 尾隨/逆行（§5.6）：analytics_zones 模組 CHECK 再擴充 tailgating（重建資料表，保留資料）。</summary>
    private void ExpandAnalyticsModulesV23()
    {
        Execute(
            """
            CREATE TABLE analytics_zones_new (
                id            INTEGER PRIMARY KEY AUTOINCREMENT,
                name          TEXT    NOT NULL,
                channel_id    INTEGER NOT NULL,
                module        TEXT    NOT NULL CHECK (module IN ('line_cross', 'intrusion', 'crowd', 'loitering', 'stationary', 'traffic', 'heatmap', 'tailgating')),
                enabled       INTEGER NOT NULL DEFAULT 1,
                polygon       TEXT    NOT NULL,
                direction     TEXT    NOT NULL DEFAULT 'both' CHECK (direction IN ('both', 'a_to_b', 'b_to_a')),
                min_count     INTEGER NOT NULL DEFAULT 0,
                dwell_seconds INTEGER NOT NULL DEFAULT 0,
                created_at    TEXT    NOT NULL
            );
            INSERT INTO analytics_zones_new (id, name, channel_id, module, enabled, polygon, direction, min_count, dwell_seconds, created_at)
                SELECT id, name, channel_id, module, enabled, polygon, direction, min_count, dwell_seconds, created_at FROM analytics_zones;
            DROP TABLE analytics_zones;
            ALTER TABLE analytics_zones_new RENAME TO analytics_zones;
            CREATE INDEX IF NOT EXISTS idx_analytics_channel ON analytics_zones(channel_id);
            """);
    }

    /// <summary>M62 複合事件規則（§5.10）：ai_rules 設定層資料表。</summary>
    private void CreateAiRulesTableV24()
    {
        Execute(
            """
            CREATE TABLE IF NOT EXISTS ai_rules (
                id             INTEGER PRIMARY KEY AUTOINCREMENT,
                name           TEXT    NOT NULL,
                expression_json TEXT   NOT NULL,
                actions_json   TEXT    NOT NULL,
                enabled        INTEGER NOT NULL DEFAULT 1,
                created_at     TEXT    NOT NULL
            );
            """);
    }

    /// <summary>M66 保存鎖定（§14.1 #13）：指定通道時段豁免配額汰除；沖銷（軟刪）留稽核欄位。</summary>
    private void CreateLegalHoldsTableV25()
    {
        Execute(
            """
            CREATE TABLE IF NOT EXISTS legal_holds (
                id             INTEGER PRIMARY KEY AUTOINCREMENT,
                channel_id     INTEGER NOT NULL,
                from_utc       TEXT    NOT NULL,
                to_utc         TEXT    NOT NULL,
                reason         TEXT    NOT NULL,
                created_by     TEXT    NOT NULL,
                created_at     TEXT    NOT NULL,
                revoked_at     TEXT,
                revoked_by     TEXT,
                revoked_reason TEXT
            );
            """);
    }

    /// <summary>M72 巡航排程（§47 計畫收尾）：每通道一套巡航 Plan + 依序預設點步驟；UI 管理、引擎取用。</summary>
    private void CreatePatrolsTablesV26()
    {
        Execute(
            """
            CREATE TABLE IF NOT EXISTS patrols (
                id           INTEGER PRIMARY KEY AUTOINCREMENT,
                name         TEXT    NOT NULL,
                channel_id   INTEGER NOT NULL,
                enabled      INTEGER NOT NULL DEFAULT 0,
                window_start TEXT    NOT NULL DEFAULT '00:00',
                window_end   TEXT    NOT NULL DEFAULT '23:59',
                created_at   TEXT    NOT NULL,
                updated_at   TEXT    NOT NULL
            );
            CREATE TABLE IF NOT EXISTS patrol_steps (
                id           INTEGER PRIMARY KEY AUTOINCREMENT,
                patrol_id    INTEGER NOT NULL,
                seq          INTEGER NOT NULL,
                preset_name  TEXT    NOT NULL,
                dwell_seconds INTEGER NOT NULL DEFAULT 10
            );
            CREATE INDEX IF NOT EXISTS idx_patrol_steps_patrol_seq ON patrol_steps (patrol_id, seq);
            """);
    }

    /// <summary>M74 感測器 IO（§14.1 #16）：乾接點 DI/DO 埠設定＋動作鏈規則；狀態由 IoRuleEngine 維護。</summary>
    private void CreateSensorIoTablesV27()
    {
        Execute(
            """
            CREATE TABLE IF NOT EXISTS io_ports (
                id           INTEGER PRIMARY KEY AUTOINCREMENT,
                channel_id   INTEGER NOT NULL,
                kind         TEXT    NOT NULL,
                number       INTEGER NOT NULL,
                name         TEXT    NOT NULL,
                comment      TEXT    NOT NULL DEFAULT '',
                polarity     TEXT    NOT NULL DEFAULT 'normally_open',
                debounce_ms  INTEGER NOT NULL DEFAULT 0,
                enabled      INTEGER NOT NULL DEFAULT 1,
                terminal_token TEXT,
                io_channel_id INTEGER,
                UNIQUE (channel_id, kind, number)
            );
            CREATE TABLE IF NOT EXISTS io_rules (
                id              INTEGER PRIMARY KEY AUTOINCREMENT,
                input_port_id   INTEGER NOT NULL,
                action_kind     TEXT    NOT NULL DEFAULT 'alarm',
                output_port_id  INTEGER,
                event_type      TEXT,
                retrigger_sec   INTEGER NOT NULL DEFAULT 30,
                enabled         INTEGER NOT NULL DEFAULT 1,
                link_channel_id INTEGER,
                link_fullscreen INTEGER NOT NULL DEFAULT 0,
                link_snapshot   INTEGER NOT NULL DEFAULT 0,
                link_sound_path TEXT,
                link_map        INTEGER NOT NULL DEFAULT 0,
                reset_seconds   INTEGER NOT NULL DEFAULT 0,
                output_seconds  INTEGER NOT NULL DEFAULT 0
            );
            """);
    }

    /// <summary>M54 智慧警報（§14.7 #8）：alert_rules 增列聚合窗／類別類別篩選（冪等）。</summary>
    private void AddSmartAlertColumnsV20()
    {
        EnsureColumn("alert_rules", "match_event_types", "TEXT");
        EnsureColumn("alert_rules", "frame_minutes", "INTEGER NOT NULL DEFAULT 0");
        EnsureColumn("alert_rules", "min_events_in_window", "INTEGER NOT NULL DEFAULT 1");
    }

    private void CreateOffsiteJobsTableV21()
    {
        Execute(
            """
            CREATE TABLE IF NOT EXISTS offsite_jobs (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                source_path TEXT NOT NULL,
                destination_path TEXT NOT NULL,
                interval_minutes INTEGER NOT NULL DEFAULT 1440,
                enabled INTEGER NOT NULL DEFAULT 0,
                last_run_utc TEXT,
                last_result TEXT,
                last_error TEXT,
                consecutive_failures INTEGER NOT NULL DEFAULT 0,
                created_at TEXT NOT NULL
            );
            """);
    }

    /// <summary>M94 邊緣補抓（§14.7 #10）：devices 增列 sd_url（設備端 SD 側錄／回放串流位址）。</summary>
    private void AddDeviceSdUrlV44()
    {
        EnsureColumn("devices", "sd_url", "TEXT");
    }

    /// <summary>
    /// channels 增列 enabled。
    ///
    /// 這個欄位之前只存在於 C# 的 <c>ChannelInfo.Enabled</c>，資料庫裡沒有對應欄位，
    /// 所以「停用某台攝影機」在 repository 的 SELECT 與 UPDATE 兩端都沒有接上：
    /// 讀回來永遠是預設值 true，寫回去也不會生效。操作於是無法排除故障或暫停的攝影機，
    /// 而錄影排程照樣往它開錄——現場看到的還是「錄影正常，沒有錯誤」，
    /// 只是多一台壞掉的攝影機在整天寫著壞掉的片段。
    ///
    /// 預設 1（啟用），既有安裝的行為不變。
    /// </summary>
    private void AddChannelEnabledV45()
    {
        EnsureColumn("channels", "enabled", "INTEGER NOT NULL DEFAULT 1");
    }

    /// <summary>
    /// devices 增列 main_rtsp／sub_rtsp。
    ///
    /// 攝影機（device）與頻道（channel）分離管理後，ONVIF 加入攝影機時就取得其主／子碼流位址，
    /// 需先存回設備。之後「頻道管理」才能離線把某台攝影機的碼流分配成頻道，
    /// 不必每次重新連線探測。既有安裝的設備兩欄為 NULL，行為不變。
    /// </summary>
    private void AddDeviceStreamUrlsV46()
    {
        EnsureColumn("devices", "main_rtsp", "TEXT");
        EnsureColumn("devices", "sub_rtsp", "TEXT");
    }

    /// <summary>
    /// channels 增列 display_cell：操作員可指定某台攝影機固定在監看區第幾格。
    ///
    /// 預設 NULL（未指定）＝沿用建立順序自動排，既有安裝行為不變。
    /// 只影響監看格位，不影響錄影、查詢或事件。
    /// </summary>
    private void AddChannelDisplayCellV47()
    {
        EnsureColumn("channels", "display_cell", "INTEGER");
    }

    private void EnsureColumn(string table, string column, string definition)
    {
        var has = Query(
            $"SELECT COUNT(*) FROM pragma_table_info('{table}') WHERE name='{column}';",
            static r =>
            {
                r.Read();
                return r.GetInt64(0) > 0;
            });

        if (has)
        {
            return;
        }

        // 表整個不存在代表這台機器的庫是另一種形狀（重建失敗、半殘還原）。那時硬 ALTER
        // 會讓整個啟動失敗，而真正該做的是由版本遷移或重建流程補表——加欄不是這裡的職責。
        // 無條件補欄（EnsureAdditiveColumns）會碰到這種庫，所以先確認表在。
        var tableExists = Query(
            $"SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name='{table}';",
            static r =>
            {
                r.Read();
                return r.GetInt64(0) > 0;
            });

        if (!tableExists)
        {
            return;
        }

        Execute($"ALTER TABLE {table} ADD COLUMN {column} {definition};");
    }

    /// <summary>
    /// 冪等地補齊所有「純加欄」結構，不看 <c>user_version</c>。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 各版本遷移本來就加過這些欄位，但那只在「版號還沒到」時才會跑。版號與實際欄位不一致的
    /// 資料庫（重建、還原、被較新的元件先建立）會讓那段程式永遠不再執行，缺的欄位就此定形。
    /// 症狀不會是啟動失敗，而是「某一條查詢一直回空」——最惡劣的一種：頁面正常、日誌乾淨、
    /// 資料卻不見了。
    /// </para>
    /// <para>
    /// 刻意只收「加欄」與其相依的索引，不含帶外鍵的欄位（<c>devices.group_id</c>）：那種欄位
    /// 依賴另一張表存在，無條件執行反而可能讓一台舊機器連啟動都失敗。
    /// </para>
    /// </remarks>
    private void EnsureAdditiveColumns()
    {
        EnsureColumn("access_timezones", "zone_type", "TEXT NOT NULL DEFAULT 'access'");
        EnsureColumn("access_holidays", "kind", "TEXT NOT NULL DEFAULT 'holiday'");
        EnsureColumn("alert_rules", "match_event_types", "TEXT");
        EnsureColumn("alert_rules", "frame_minutes", "INTEGER NOT NULL DEFAULT 0");
        EnsureColumn("alert_rules", "min_events_in_window", "INTEGER NOT NULL DEFAULT 1");
        EnsureColumn("devices", "sd_url", "TEXT");
        EnsureColumn("devices", "main_rtsp", "TEXT");
        EnsureColumn("devices", "sub_rtsp", "TEXT");
        EnsureColumn("channels", "enabled", "INTEGER NOT NULL DEFAULT 1");
        EnsureColumn("channels", "display_cell", "INTEGER");
        // 移動偵測區域遮罩（§41）：64 hex 字元的 16×16 網格；NULL＝全幅偵測。
        EnsureColumn("channels", "motion_mask", "TEXT");
        // 現場收音（麥克風）。user_version 已是最新的舊庫也可能沒有這一欄
        // （AGENTS 的 SchemaDrift 教訓：PRAGMA user_version 不證明欄位存在）。
        // IO 連動規則的「觸發後要做什麼」欄位（接點登記在 io_ports，規則在警報中心設定）。
        // 現場要的是一套完整的警報動作：帶畫面、截圖、播音、地圖、繼電器輸出秒數與復歸。
        EnsureColumn("io_rules", "link_channel_id", "INTEGER");
        EnsureColumn("io_rules", "link_fullscreen", "INTEGER NOT NULL DEFAULT 0");
        EnsureColumn("io_rules", "link_snapshot", "INTEGER NOT NULL DEFAULT 0");
        EnsureColumn("io_rules", "link_sound_path", "TEXT");
        EnsureColumn("io_rules", "link_map", "INTEGER NOT NULL DEFAULT 0");
        EnsureColumn("io_rules", "reset_seconds", "INTEGER NOT NULL DEFAULT 0");
        EnsureColumn("io_rules", "output_seconds", "INTEGER NOT NULL DEFAULT 0");
        // 觸發語意：edge＝只在上升沿觸發（舊行為）；level＝邏輯值為真期間依冷卻持續觸發（Follow）。
        EnsureColumn("io_rules", "trigger_mode", "TEXT NOT NULL DEFAULT 'edge'");
        EnsureColumn("channels", "listen_enabled", "INTEGER NOT NULL DEFAULT 0");
        // 每台攝影機的收音音量（QC_Live 的 CameraVolume 對齊；0＝這台靜音）。
        EnsureColumn("channels", "listen_volume", "INTEGER NOT NULL DEFAULT 100");
        // 對講（這台有喇叭，可從主機把聲音送過去）。與收音是兩個方向，開關分開。
        EnsureColumn("channels", "talk_enabled", "INTEGER NOT NULL DEFAULT 0");
        // 視覺搜索（QC_Live 的 PopupVisualSearch 對齊）：事件快照的 64-bit 感知雜湊。
        EnsureColumn("alarm_events", "snapshot_hash", "INTEGER");
        EnsureColumn("segments", "checked_at_utc", "TEXT");
        EnsureColumn("segments", "tier", "TEXT NOT NULL DEFAULT 'hot'");
        EnsureColumn("segments", "origin_path", "TEXT");
        // 損壞段的失敗原因（錄影當下為什麼失敗）。索引裡的 corrupt 列過去只有狀態沒有原因，
        // 現場 ch107 有 118 列 corrupt，時間軸上的洞卻說不出是「攝影機拒絕連線」還是「磁碟寫入失敗」，
        // 操作員只能靠 audit_log 的 recording.stalled 對時間——兩萬多列裡要捞出正確的那幾筆。
        EnsureColumn("segments", "failure_reason", "TEXT");
        EnsureColumn("io_ports", "terminal_token", "TEXT");
        // Modbus 通道對應的接點（接點統一登記在 io_ports，Modbus 與攝影機端子共用規則引擎）。
        EnsureColumn("io_ports", "io_channel_id", "INTEGER");
        // 接點的備註（對齊 QCV8001 Sensor／Relay 清單的 Comment 欄）。舊庫補欄不需重建，
        // 由 IoPortMirror.Sync 從 io_channels.comment 同步到 io_ports.comment。
        EnsureColumn("io_channels", "comment", "TEXT NOT NULL DEFAULT ''");
        EnsureColumn("io_ports", "comment", "TEXT NOT NULL DEFAULT ''");
        // IO 模組的登入帳密（操作員要求；Modbus/TCP 本身沒有原生認證，密碼以 DPAPI 加密儲存，
        // 見 docs/QCV8001-BEHAVIOUR-SPEC.md §10.4）。舊庫補欄不需重建。
        EnsureColumn("io_devices", "username", "TEXT NOT NULL DEFAULT ''");
        EnsureColumn("io_devices", "password_encrypted", "TEXT NOT NULL DEFAULT ''");
        // 模組機型（adam6250／adam6256／modbus…）：ADAM 的 DO 線圈位址從 0x10 起算，
        // 一般 Modbus 從 0 起算，寫出時必須依機型換算。
        EnsureColumn("io_devices", "model", "TEXT NOT NULL DEFAULT ''");
        // 軌跡巡航（§26）：連續移動步驟的速度向量（各軸 -1～1；NULL＝這一列是預設點步驟）。
        // 門禁控制器原始回應（§83）：刷卡記錄欄位切法未經實機確認，原樣保留才能離線重解。
        EnsureColumn("door_events", "raw", "TEXT NOT NULL DEFAULT ''");
        // 門的比對設定（§94）：比對卡號／比對時間區／比對有效日期；預設全部不比對＝沿用舊行為。
        EnsureColumn("access_doors", "compare_card", "INTEGER NOT NULL DEFAULT 0");
        EnsureColumn("access_doors", "compare_timezone", "INTEGER NOT NULL DEFAULT 0");
        EnsureColumn("access_doors", "compare_validity", "INTEGER NOT NULL DEFAULT 0");
        // 門的時段群組（§95）：比對時間區時用它查時段；NULL＝未指定（fail-closed）。
        EnsureColumn("access_doors", "time_group_id", "INTEGER");
        // 門的不管制時段（§102）：這段時間內判定一律放行；NULL＝沒有不管制時段。
        EnsureColumn("access_doors", "free_access_group_id", "INTEGER");
        // 門的開門時間（§146）：開門後電鎖保持（復歸）的秒數，1–600；預設 5 秒。
        EnsureColumn("access_doors", "open_seconds", "INTEGER NOT NULL DEFAULT 5");
        // 門→攝影機頻道綁定（§157）：刷卡事件連動該頻道的事件錄影、截圖與回放書籤；NULL＝不連動。
        EnsureColumn("access_doors", "camera_channel_id", "INTEGER");
        // 刷卡機時鐘偏移與上次對時（§161）：offset 正值＝刷卡機比主機快幾秒；last_time_sync_utc 為上次對時時刻。
        EnsureColumn("access_doors", "clock_offset_seconds", "INTEGER NOT NULL DEFAULT 0");
        EnsureColumn("access_doors", "last_time_sync_utc", "TEXT");
        // 自動開門排程（§166）：時段群組（NULL＝不自動開門）與上次已觸發的時段起點（去重用）。
        EnsureColumn("access_doors", "auto_open_group_id", "INTEGER");
        EnsureColumn("access_doors", "auto_open_last_slot_utc", "TEXT");
        // 一進一出與重複讀卡（§174）：off／single／multi；重複讀卡間隔秒數（0＝關）。
        EnsureColumn("access_doors", "anti_passback_mode", "TEXT NOT NULL DEFAULT 'off'");
        EnsureColumn("access_doors", "repeat_card_seconds", "INTEGER NOT NULL DEFAULT 0");
        // 電梯／樓層群組綁定（§248）：Door.EID（對應 Pongee Door.EID；NULL＝未綁）。
        EnsureColumn("access_doors", "elevator_no", "TEXT");
        // §239：序列埠支援（RS-232／RS-422／RS-485）。既有資料庫一律補欄，預設仍是 TCP。
        EnsureColumn("access_devices", "transport", "TEXT NOT NULL DEFAULT 'tcp'");
        EnsureColumn("access_devices", "serial_port", "TEXT");
        EnsureColumn("access_devices", "baud_rate", "INTEGER NOT NULL DEFAULT 4800");
        EnsureColumn("access_devices", "data_bits", "INTEGER NOT NULL DEFAULT 8");
        EnsureColumn("access_devices", "parity", "TEXT NOT NULL DEFAULT 'N'");
        EnsureColumn("access_devices", "stop_bits", "INTEGER NOT NULL DEFAULT 1");
        EnsureColumn("access_devices", "interface_mode", "TEXT NOT NULL DEFAULT 'rs232'");
        EnsureColumn("access_devices", "station_address", "INTEGER NOT NULL DEFAULT 0");
        EnsureColumn("patrol_steps", "pan", "REAL");
        EnsureColumn("patrol_steps", "tilt", "REAL");
        EnsureColumn("patrol_steps", "zoom", "REAL");

        // 這兩個部分索引以 checked_at_utc 為條件，欄位剛補上時才建得起來；
        // 少了它們，抽驗進度查詢會退回整表掃描（見 AddSegmentCheckedAtV54 的說明）。
        Execute(
            """
            CREATE INDEX IF NOT EXISTS idx_seg_unchecked
                ON segments(start_time) WHERE status = 'final' AND checked_at_utc IS NULL;
            """);
        Execute(
            """
            CREATE INDEX IF NOT EXISTS idx_seg_checked_null
                ON segments(start_time) WHERE status = 'final' AND checked_at_utc IS NULL;
            """);
    }

    /// <summary>
    /// IO 連動的多動作子表與 SOP 動作群組表（純加表，一律以 IF NOT EXISTS 無條件執行）。
    /// </summary>
    /// <remarks>
    /// 與 <see cref="EnsureAdditiveColumns"/> 同一個理由：既有資料庫的 <c>user_version</c>
    /// 已是 57，若把建表放在 <c>version &lt; 58</c> 的分支，重建或還原的舊庫只要版號被寫成
    /// 最新就永遠不會補表——查詢會擲出 no such table，而外層的容忍 catch 會把它變成空清單。
    /// </remarks>
    /// <summary>
    /// 門禁控制器與門（§83）：純加表，一律以 IF NOT EXISTS 無條件執行
    /// （與 <see cref="EnsureIoAutomationTables"/> 同一個 SchemaDrift 理由）。
    /// </summary>
    private void EnsureAccessControlTables()
    {
        Execute(
            """
            CREATE TABLE IF NOT EXISTS access_devices (
                id             INTEGER PRIMARY KEY AUTOINCREMENT,
                name           TEXT    NOT NULL,
                protocol       TEXT    NOT NULL DEFAULT 'pongee_tcp',
                host           TEXT    NOT NULL,
                port           INTEGER NOT NULL DEFAULT 4001,
                poll_ms        INTEGER NOT NULL DEFAULT 500,
                timeout_ms     INTEGER NOT NULL DEFAULT 2000,
                enabled        INTEGER NOT NULL DEFAULT 1,
                created_at     TEXT    NOT NULL DEFAULT (strftime('%Y-%m-%dT%H:%M:%fZ','now')),
                transport      TEXT    NOT NULL DEFAULT 'tcp',
                serial_port    TEXT,
                baud_rate      INTEGER NOT NULL DEFAULT 4800,
                data_bits      INTEGER NOT NULL DEFAULT 8,
                parity         TEXT    NOT NULL DEFAULT 'N',
                stop_bits      INTEGER NOT NULL DEFAULT 1,
                interface_mode TEXT    NOT NULL DEFAULT 'rs232',
                station_address INTEGER NOT NULL DEFAULT 0
            );
            CREATE TABLE IF NOT EXISTS access_doors (
                id                INTEGER PRIMARY KEY AUTOINCREMENT,
                device_id         INTEGER NOT NULL REFERENCES access_devices(id) ON DELETE CASCADE,
                address           INTEGER NOT NULL CHECK (address BETWEEN 0 AND 99),
                name              TEXT    NOT NULL,
                default_direction TEXT    NOT NULL DEFAULT 'In' CHECK (default_direction IN ('In','Out')),
                enabled           INTEGER NOT NULL DEFAULT 1,
                compare_card      INTEGER NOT NULL DEFAULT 0,
                compare_timezone  INTEGER NOT NULL DEFAULT 0,
                compare_validity  INTEGER NOT NULL DEFAULT 0,
                time_group_id     INTEGER,
                free_access_group_id INTEGER,
                open_seconds      INTEGER NOT NULL DEFAULT 5,
                camera_channel_id INTEGER,
                clock_offset_seconds INTEGER NOT NULL DEFAULT 0,
                last_time_sync_utc   TEXT,
                auto_open_group_id   INTEGER,
                auto_open_last_slot_utc TEXT,
                anti_passback_mode   TEXT    NOT NULL DEFAULT 'off',
                repeat_card_seconds  INTEGER NOT NULL DEFAULT 0,
                UNIQUE (device_id, address)
            );
            CREATE INDEX IF NOT EXISTS idx_access_doors_device ON access_doors(device_id);
            CREATE TABLE IF NOT EXISTS access_emergency_releases (
                id            INTEGER PRIMARY KEY AUTOINCREMENT,
                scope         TEXT    NOT NULL CHECK (scope IN ('all','group')),
                group_id      INTEGER,
                active        INTEGER NOT NULL DEFAULT 1,
                triggered_utc TEXT    NOT NULL,
                released_utc  TEXT,
                source        TEXT    NOT NULL DEFAULT '',
                detail        TEXT
            );
            CREATE INDEX IF NOT EXISTS idx_access_emergency_active ON access_emergency_releases(active);
            CREATE TABLE IF NOT EXISTS access_card_trails (
                card_no        TEXT    NOT NULL,
                door_id        INTEGER NOT NULL,
                last_direction TEXT    NOT NULL CHECK (last_direction IN ('In','Out')),
                last_seen_utc  TEXT    NOT NULL,
                PRIMARY KEY (card_no, door_id)
            );
            CREATE INDEX IF NOT EXISTS idx_access_card_trails_card ON access_card_trails(card_no);
            CREATE TABLE IF NOT EXISTS access_cards (
                id         INTEGER PRIMARY KEY AUTOINCREMENT,
                card_no    TEXT    NOT NULL UNIQUE,
                name       TEXT    NOT NULL DEFAULT '',
                valid_from TEXT,
                valid_to   TEXT,
                enabled    INTEGER NOT NULL DEFAULT 1,
                created_at TEXT    NOT NULL DEFAULT (strftime('%Y-%m-%dT%H:%M:%fZ','now'))
            );
            CREATE TABLE IF NOT EXISTS access_timezones (
                id        INTEGER PRIMARY KEY AUTOINCREMENT,
                name      TEXT    NOT NULL,
                zone_type TEXT    NOT NULL DEFAULT 'access'
            );
            CREATE TABLE IF NOT EXISTS access_timezone_segments (
                id           INTEGER PRIMARY KEY AUTOINCREMENT,
                timezone_id  INTEGER NOT NULL REFERENCES access_timezones(id) ON DELETE CASCADE,
                seq          INTEGER NOT NULL CHECK (seq BETWEEN 1 AND 8),
                days_mask    INTEGER NOT NULL DEFAULT 0 CHECK (days_mask BETWEEN 0 AND 127),
                start_minute INTEGER NOT NULL CHECK (start_minute BETWEEN 0 AND 1439),
                end_minute   INTEGER NOT NULL CHECK (end_minute BETWEEN 0 AND 1440),
                UNIQUE (timezone_id, seq)
            );
            CREATE TABLE IF NOT EXISTS access_time_groups (
                id   INTEGER PRIMARY KEY AUTOINCREMENT,
                name TEXT    NOT NULL
            );
            CREATE TABLE IF NOT EXISTS access_time_group_zones (
                id          INTEGER PRIMARY KEY AUTOINCREMENT,
                group_id    INTEGER NOT NULL REFERENCES access_time_groups(id) ON DELETE CASCADE,
                timezone_id INTEGER NOT NULL REFERENCES access_timezones(id) ON DELETE CASCADE,
                UNIQUE (group_id, timezone_id)
            );
            CREATE TABLE IF NOT EXISTS access_holidays (
                id   INTEGER PRIMARY KEY AUTOINCREMENT,
                day  TEXT    NOT NULL UNIQUE,
                kind TEXT    NOT NULL DEFAULT 'holiday'
            );
            -- 控制器模式（§332）：進出模式／讀卡模式／密碼管制／樓層管制／卡號比對模式。
            CREATE TABLE IF NOT EXISTS access_device_modes (
                device_id        INTEGER PRIMARY KEY REFERENCES access_devices(id) ON DELETE CASCADE,
                direction_mode   TEXT    NOT NULL DEFAULT 'card_in_reader_exit',
                card_mode        TEXT    NOT NULL DEFAULT 'card_only',
                password_control INTEGER NOT NULL DEFAULT 0,
                floor_control    INTEGER NOT NULL DEFAULT 0,
                compare_mode     TEXT    NOT NULL DEFAULT 'device',
                updated_at_utc   TEXT
            );
            CREATE TABLE IF NOT EXISTS access_door_links (
                id             INTEGER PRIMARY KEY AUTOINCREMENT,
                source_door_id INTEGER NOT NULL REFERENCES access_doors(id) ON DELETE CASCADE,
                target_door_id INTEGER NOT NULL REFERENCES access_doors(id) ON DELETE CASCADE,
                mode           TEXT    NOT NULL DEFAULT 'unlock' CHECK (mode IN ('lock','unlock')),
                enabled        INTEGER NOT NULL DEFAULT 1,
                UNIQUE (source_door_id, target_door_id, mode)
            );
            CREATE INDEX IF NOT EXISTS idx_access_door_links_source ON access_door_links(source_door_id);
            CREATE TABLE IF NOT EXISTS access_card_doors (
                id      INTEGER PRIMARY KEY AUTOINCREMENT,
                card_id INTEGER NOT NULL REFERENCES access_cards(id) ON DELETE CASCADE,
                door_id INTEGER NOT NULL REFERENCES access_doors(id) ON DELETE CASCADE,
                mode    TEXT    NOT NULL DEFAULT 'allow' CHECK (mode IN ('allow','deny')),
                UNIQUE (card_id, door_id)
            );
            CREATE INDEX IF NOT EXISTS idx_access_card_doors_card ON access_card_doors(card_id);
            CREATE TABLE IF NOT EXISTS access_heartbeats (
                kind             TEXT    NOT NULL CHECK (kind IN ('device','door')),
                target_id        INTEGER NOT NULL,
                online           INTEGER NOT NULL DEFAULT 0,
                last_ok_utc      TEXT,
                last_attempt_utc TEXT,
                missed           INTEGER NOT NULL DEFAULT 0,
                last_error       TEXT,
                changed_utc      TEXT,
                PRIMARY KEY (kind, target_id)
            );
            CREATE TABLE IF NOT EXISTS access_interlock_groups (
                id   INTEGER PRIMARY KEY AUTOINCREMENT,
                name TEXT    NOT NULL UNIQUE
            );
            CREATE TABLE IF NOT EXISTS access_interlock_members (
                group_id INTEGER NOT NULL REFERENCES access_interlock_groups(id) ON DELETE CASCADE,
                door_id  INTEGER NOT NULL REFERENCES access_doors(id) ON DELETE CASCADE,
                PRIMARY KEY (group_id, door_id)
            );
            CREATE INDEX IF NOT EXISTS idx_access_interlock_members_door ON access_interlock_members(door_id);
            CREATE TABLE IF NOT EXISTS access_door_openings (
                door_id      INTEGER PRIMARY KEY REFERENCES access_doors(id) ON DELETE CASCADE,
                opened_utc   TEXT    NOT NULL,
                open_seconds INTEGER NOT NULL
            );
            -- 讀卡機／控制器參數（§238）：對應 Pongee Door 表的控制器屬性，一扇門一列。
            CREATE TABLE IF NOT EXISTS access_door_params (
                door_id               INTEGER PRIMARY KEY REFERENCES access_doors(id) ON DELETE CASCADE,
                open_sec_code         INTEGER NOT NULL DEFAULT 10,
                watch                 INTEGER NOT NULL DEFAULT 0,
                watch_seconds         INTEGER NOT NULL DEFAULT 0,
                safety                INTEGER NOT NULL DEFAULT 0,
                trial_error           INTEGER NOT NULL DEFAULT 0,
                repeat_card_time      INTEGER NOT NULL DEFAULT 5,
                polling               INTEGER NOT NULL DEFAULT 0,
                support24g            INTEGER NOT NULL DEFAULT 0,
                anti_collision        INTEGER NOT NULL DEFAULT 0,
                op_card               TEXT    NOT NULL DEFAULT 'card_only',
                person_mode           INTEGER NOT NULL DEFAULT 0,
                duress_person         INTEGER NOT NULL DEFAULT 0,
                duress_door           INTEGER NOT NULL DEFAULT 0,
                no_auto_clear_8700    INTEGER NOT NULL DEFAULT 0,
                error_save            INTEGER NOT NULL DEFAULT 0,
                card_switch_tz        TEXT,
                auto_time_signal      INTEGER NOT NULL DEFAULT 0,
                save_push_button      INTEGER NOT NULL DEFAULT 0,
                show_name             INTEGER NOT NULL DEFAULT 0,
                multi_controller      INTEGER NOT NULL DEFAULT 0,
                connect_mode          TEXT    NOT NULL DEFAULT 'online',
                upload_timeout_ms     INTEGER NOT NULL DEFAULT 0,
                rev_timeout_ms        INTEGER NOT NULL DEFAULT 0,
                card_digits           INTEGER NOT NULL DEFAULT 10,
                reader_type           TEXT,
                channel               INTEGER NOT NULL DEFAULT 0,
                ip_phone              TEXT,
                ip_address            TEXT,
                card_format           TEXT,
                keypad_lock           INTEGER NOT NULL DEFAULT 0,
                custom_message        INTEGER NOT NULL DEFAULT 0,
                anti_passback_clear   INTEGER NOT NULL DEFAULT 0,
                auto_clear_hours      INTEGER NOT NULL DEFAULT 0,
                lcd_show_emp_id       INTEGER NOT NULL DEFAULT 0,
                advanced_time_signal  INTEGER NOT NULL DEFAULT 0,
                updated_utc           TEXT
            );
            -- 自動班別（§249）：對應 Pongee frmAutoClass（勤務代碼、起迄 HH:mm、星期 1–127、啟用），代碼唯一。
            CREATE TABLE IF NOT EXISTS access_auto_classes (
                id             INTEGER PRIMARY KEY AUTOINCREMENT,
                class_code     TEXT    NOT NULL UNIQUE,
                start_time     TEXT    NOT NULL,
                end_time       TEXT    NOT NULL,
                weekday_mask   INTEGER NOT NULL CHECK (weekday_mask BETWEEN 1 AND 127),
                enabled        INTEGER NOT NULL DEFAULT 1,
                updated_at_utc TEXT
            );
            -- 電梯／樓層（§248）：對應 Pongee Elevator（樓層群組）與 RelayDefine（樓層名稱 1–96）。
            CREATE TABLE IF NOT EXISTS access_elevators (
                id             INTEGER PRIMARY KEY AUTOINCREMENT,
                elevator_no    TEXT    NOT NULL UNIQUE,
                name           TEXT    NOT NULL,
                access         TEXT    NOT NULL DEFAULT '',
                upload_code    TEXT    NOT NULL DEFAULT '',
                updated_at_utc TEXT
            );
            CREATE TABLE IF NOT EXISTS access_floor_relays (
                relay_id       INTEGER PRIMARY KEY CHECK (relay_id BETWEEN 1 AND 96),
                name           TEXT    NOT NULL DEFAULT '',
                updated_at_utc TEXT
            );
            -- 電梯樓層群組 ↔ 樓層繼電器對應（§276）：同群組同樓層唯一，樓層權限矩陣可按群組篩選。
            CREATE TABLE IF NOT EXISTS access_elevator_relays (
                id             INTEGER PRIMARY KEY AUTOINCREMENT,
                elevator_no    TEXT    NOT NULL,
                relay_id       INTEGER NOT NULL CHECK (relay_id BETWEEN 1 AND 96),
                updated_at_utc TEXT,
                UNIQUE (elevator_no, relay_id)
            );
            CREATE INDEX IF NOT EXISTS idx_access_elevator_relays_relay ON access_elevator_relays(relay_id);
            -- 訪客預約（§286）：事前登記（訪客姓名／公司／被訪人／證件號／備註／預定起迄／狀態），到場可一鍵轉簽發。
            CREATE TABLE IF NOT EXISTS access_visitor_reservations (
                id                   INTEGER PRIMARY KEY AUTOINCREMENT,
                visitor_name         TEXT    NOT NULL,
                company              TEXT    NOT NULL DEFAULT '',
                host_name            TEXT    NOT NULL DEFAULT '',
                id_number            TEXT    NOT NULL DEFAULT '',
                note                 TEXT    NOT NULL DEFAULT '',
                scheduled_from_utc   TEXT    NOT NULL,
                scheduled_to_utc     TEXT    NOT NULL,
                status               TEXT    NOT NULL DEFAULT 'reserved' CHECK (status IN ('reserved','converted','cancelled')),
                converted_visitor_id INTEGER,
                created_utc          TEXT    NOT NULL DEFAULT (strftime('%Y-%m-%dT%H:%M:%fZ','now')),
                updated_utc          TEXT
            );
            CREATE INDEX IF NOT EXISTS idx_access_visitor_reservations_status ON access_visitor_reservations(status);
            -- 訪客／臨時卡（§281）：訪客資料、有效起迄、狀態（issued／checked-in／checked-out／revoked／expired）與簽到簽離時刻。
            CREATE TABLE IF NOT EXISTS access_visitor_cards (
                id              INTEGER PRIMARY KEY AUTOINCREMENT,
                visitor_name    TEXT    NOT NULL,
                company         TEXT    NOT NULL DEFAULT '',
                host_name       TEXT    NOT NULL DEFAULT '',
                id_number       TEXT    NOT NULL DEFAULT '',
                escort          TEXT    NOT NULL DEFAULT '',
                note            TEXT    NOT NULL DEFAULT '',
                card_no         TEXT    NOT NULL DEFAULT '',
                valid_from_utc  TEXT    NOT NULL,
                valid_to_utc    TEXT    NOT NULL,
                status          TEXT    NOT NULL DEFAULT 'issued' CHECK (status IN ('issued','checked-in','checked-out','revoked','expired')),
                checked_in_utc  TEXT,
                checked_out_utc TEXT,
                created_utc     TEXT    NOT NULL DEFAULT (strftime('%Y-%m-%dT%H:%M:%fZ','now')),
                updated_utc     TEXT
            );
            CREATE INDEX IF NOT EXISTS idx_access_visitor_cards_status ON access_visitor_cards(status);
            -- 反脅迫（脅迫碼，§280）：每張卡最多一組脅迫碼（4–8 位數字），開門照常但靜默寫 access_coercion 事件。
            CREATE TABLE IF NOT EXISTS access_duress_codes (
                id             INTEGER PRIMARY KEY AUTOINCREMENT,
                card_no        TEXT    NOT NULL UNIQUE,
                duress_code    TEXT    NOT NULL,
                enabled        INTEGER NOT NULL DEFAULT 1,
                updated_at_utc TEXT
            );
            -- 樓層權限矩陣（§274）：卡號 × 樓層繼電器（1–96），同卡同樓層一列一權限。
            CREATE TABLE IF NOT EXISTS access_card_floors (
                id             INTEGER PRIMARY KEY AUTOINCREMENT,
                card_no        TEXT    NOT NULL,
                relay_id       INTEGER NOT NULL CHECK (relay_id BETWEEN 1 AND 96),
                enabled        INTEGER NOT NULL DEFAULT 1,
                updated_at_utc TEXT,
                UNIQUE (card_no, relay_id)
            );
            CREATE INDEX IF NOT EXISTS idx_access_card_floors_relay ON access_card_floors(relay_id);
            -- 區段卡號（§245）：Pongee block mode（起卡號／迄卡號／啟用），起迄組合唯一。
            CREATE TABLE IF NOT EXISTS access_block_cards (
                id             INTEGER PRIMARY KEY AUTOINCREMENT,
                start_card     TEXT    NOT NULL,
                end_card       TEXT    NOT NULL,
                enabled        INTEGER NOT NULL DEFAULT 1,
                updated_at_utc TEXT,
                UNIQUE (start_card, end_card)
            );
            -- 個人門禁對應（§244）：對應 Pongee Person 表（ID／DoorNo／Mode），同卡同門一列。
            CREATE TABLE IF NOT EXISTS access_person_doors (
                id             INTEGER PRIMARY KEY AUTOINCREMENT,
                card_no        TEXT    NOT NULL,
                door_no        TEXT    NOT NULL DEFAULT '',
                mode           TEXT    NOT NULL DEFAULT '00',
                updated_at_utc TEXT,
                UNIQUE (card_no, door_no)
            );
            -- 門禁權限群組 TG1–TG10（§331 門禁重設計）：群組、成員、門×時段矩陣。
            CREATE TABLE IF NOT EXISTS access_permission_groups (
                id              INTEGER PRIMARY KEY AUTOINCREMENT,
                code            TEXT    NOT NULL UNIQUE,
                name            TEXT    NOT NULL,
                floor_group_no  TEXT,
                multi_door_mode INTEGER NOT NULL DEFAULT 0,
                legal           INTEGER NOT NULL DEFAULT 1,
                all_time        INTEGER NOT NULL DEFAULT 0,
                updated_at_utc  TEXT
            );
            CREATE TABLE IF NOT EXISTS access_permission_group_members (
                group_id     INTEGER NOT NULL REFERENCES access_permission_groups(id) ON DELETE CASCADE,
                card_no      TEXT    NOT NULL,
                employee_no  TEXT,
                name         TEXT,
                department   TEXT,
                password     TEXT,
                updated_at_utc TEXT,
                PRIMARY KEY (group_id, card_no)
            );
            CREATE TABLE IF NOT EXISTS access_permission_group_matrix (
                group_id INTEGER NOT NULL REFERENCES access_permission_groups(id) ON DELETE CASCADE,
                door_no  INTEGER NOT NULL CHECK (door_no BETWEEN 1 AND 4),
                slot     INTEGER NOT NULL CHECK (slot BETWEEN 0 AND 8),
                enabled  INTEGER NOT NULL DEFAULT 1,
                PRIMARY KEY (group_id, door_no, slot)
            );
            -- 告警時區（§243）：對應 Pongee AlarmTZ 表（TZno／tzData1／tzdata2／Duration）與 FrmAlarmTimer。
            CREATE TABLE IF NOT EXISTS access_alarm_timezones (
                id             INTEGER PRIMARY KEY AUTOINCREMENT,
                tz_no          INTEGER NOT NULL UNIQUE CHECK (tz_no BETWEEN 0 AND 15),
                tz_data1       TEXT    NOT NULL DEFAULT '',
                tz_data2       TEXT    NOT NULL DEFAULT '',
                duration       INTEGER NOT NULL DEFAULT 0 CHECK (duration BETWEEN 0 AND 65535),
                updated_at_utc TEXT
            );
            -- 人員基本資料與部門（§242）：對應 Pongee Employee／Department 表（frmEmployeeEdit）。
            CREATE TABLE IF NOT EXISTS access_departments (
                id   INTEGER PRIMARY KEY AUTOINCREMENT,
                name TEXT    NOT NULL UNIQUE
            );
            CREATE TABLE IF NOT EXISTS access_employees (
                id            INTEGER PRIMARY KEY AUTOINCREMENT,
                card_no       TEXT    NOT NULL UNIQUE,
                password      TEXT,
                emp_id        TEXT    NOT NULL DEFAULT '',
                name          TEXT    NOT NULL,
                department_id INTEGER REFERENCES access_departments(id) ON DELETE SET NULL,
                issue_date    TEXT,
                enable_date   TEXT,
                disable_date  TEXT,
                time_group_id INTEGER REFERENCES access_time_groups(id) ON DELETE SET NULL,
                photo_path    TEXT,
                esd_mode      TEXT,
                created_at    TEXT    NOT NULL DEFAULT (strftime('%Y-%m-%dT%H:%M:%fZ','now')),
                updated_at    TEXT
            );
            -- 定時切換讀卡模式（§241）：對應 Pongee SwitchCard 表（ttime／CardMode／Weekday）。
            CREATE TABLE IF NOT EXISTS access_switch_cards (
                id             INTEGER PRIMARY KEY AUTOINCREMENT,
                switch_time    TEXT    NOT NULL UNIQUE,
                card_mode      TEXT    NOT NULL,
                weekday_mask   INTEGER NOT NULL CHECK (weekday_mask BETWEEN 1 AND 255),
                enabled        INTEGER NOT NULL DEFAULT 1,
                updated_at_utc TEXT
            );
            -- 門密碼（§240）：對應 Pongee DoorKey 表的 Pincode1..8，一扇門一列（未設定＝NULL）。
            CREATE TABLE IF NOT EXISTS access_door_pins (
                door_id     INTEGER PRIMARY KEY REFERENCES access_doors(id) ON DELETE CASCADE,
                pin1        TEXT,
                pin2        TEXT,
                pin3        TEXT,
                pin4        TEXT,
                pin5        TEXT,
                pin6        TEXT,
                pin7        TEXT,
                pin8        TEXT,
                updated_utc TEXT
            );
            -- 控制器參數草稿（§333 門禁重設計 P4）：每台控制器 × 類別一列，版本遞增。
            CREATE TABLE IF NOT EXISTS access_parameter_drafts (
                id             INTEGER PRIMARY KEY AUTOINCREMENT,
                device_id      INTEGER NOT NULL REFERENCES access_devices(id) ON DELETE CASCADE,
                category       TEXT    NOT NULL,
                payload        TEXT    NOT NULL DEFAULT '{}',
                version        INTEGER NOT NULL DEFAULT 1,
                status         TEXT    NOT NULL DEFAULT 'draft',
                updated_by     TEXT    NOT NULL DEFAULT '',
                updated_at_utc TEXT    NOT NULL DEFAULT (strftime('%Y-%m-%dT%H:%M:%fZ','now')),
                UNIQUE (device_id, category)
            );
            -- 命令下發工作（§333）：一次下發一個 job，逐筆結果在 items。
            CREATE TABLE IF NOT EXISTS access_download_jobs (
                id              INTEGER PRIMARY KEY AUTOINCREMENT,
                device_id       INTEGER NOT NULL REFERENCES access_devices(id) ON DELETE CASCADE,
                command         TEXT    NOT NULL,
                status          TEXT    NOT NULL DEFAULT 'pending-hardware',
                total           INTEGER NOT NULL DEFAULT 0,
                succeeded       INTEGER NOT NULL DEFAULT 0,
                failed          INTEGER NOT NULL DEFAULT 0,
                pending         INTEGER NOT NULL DEFAULT 0,
                created_by      TEXT    NOT NULL DEFAULT '',
                created_at_utc  TEXT    NOT NULL DEFAULT (strftime('%Y-%m-%dT%H:%M:%fZ','now')),
                finished_at_utc TEXT,
                note            TEXT    NOT NULL DEFAULT ''
            );
            CREATE TABLE IF NOT EXISTS access_download_job_items (
                id              INTEGER PRIMARY KEY AUTOINCREMENT,
                job_id          INTEGER NOT NULL REFERENCES access_download_jobs(id) ON DELETE CASCADE,
                seq             INTEGER NOT NULL,
                command         TEXT    NOT NULL,
                target          TEXT    NOT NULL DEFAULT '',
                payload_hex     TEXT    NOT NULL DEFAULT '',
                status          TEXT    NOT NULL DEFAULT 'pending-hardware',
                failure_reason  TEXT,
                created_at_utc  TEXT    NOT NULL DEFAULT (strftime('%Y-%m-%dT%H:%M:%fZ','now')),
                finished_at_utc TEXT
            );
            -- 進出記錄匯入（§333）：fetch_records 讀回的控制器記錄。
            CREATE TABLE IF NOT EXISTS access_login_records (
                id              INTEGER PRIMARY KEY AUTOINCREMENT,
                device_id       INTEGER NOT NULL REFERENCES access_devices(id) ON DELETE CASCADE,
                job_id          INTEGER,
                card_no         TEXT    NOT NULL DEFAULT '',
                occurred_at_utc TEXT    NOT NULL,
                direction       TEXT    NOT NULL DEFAULT '',
                door_no         INTEGER,
                raw_hex         TEXT    NOT NULL DEFAULT '',
                imported_at_utc TEXT    NOT NULL DEFAULT (strftime('%Y-%m-%dT%H:%M:%fZ','now'))
            );
            -- 自訂文字檔格式（§335 門禁重設計 P6）：欄位順序、分隔字元與時間格式。
            CREATE TABLE IF NOT EXISTS access_record_formats (
                id             INTEGER PRIMARY KEY AUTOINCREMENT,
                name           TEXT    NOT NULL UNIQUE,
                delimiter      TEXT    NOT NULL DEFAULT ',',
                field_order    TEXT    NOT NULL DEFAULT 'card,occurred,direction,door,raw',
                date_format    TEXT    NOT NULL DEFAULT 'yyyy-MM-dd HH:mm:ss',
                is_default     INTEGER NOT NULL DEFAULT 0,
                updated_at_utc TEXT    NOT NULL DEFAULT (strftime('%Y-%m-%dT%H:%M:%fZ','now'))
            );
            -- 自動接續接收排程（§335）：定時從控制器讀取並匯入 access_login_records。
            CREATE TABLE IF NOT EXISTS access_record_schedules (
                id               INTEGER PRIMARY KEY AUTOINCREMENT,
                device_id        INTEGER REFERENCES access_devices(id) ON DELETE CASCADE,
                format_id        INTEGER REFERENCES access_record_formats(id) ON DELETE SET NULL,
                interval_minutes INTEGER NOT NULL DEFAULT 60 CHECK (interval_minutes BETWEEN 1 AND 1440),
                enabled          INTEGER NOT NULL DEFAULT 1,
                last_run_utc     TEXT,
                last_status      TEXT    NOT NULL DEFAULT '',
                next_run_utc     TEXT,
                updated_at_utc   TEXT    NOT NULL DEFAULT (strftime('%Y-%m-%dT%H:%M:%fZ','now'))
            );
            """);
    }

    /// <summary>
    /// 熱門查詢的索引（§145）。用 EXPLAIN QUERY PLAN 掃過門禁事件／POS／警報／稽核日誌的查詢，
    /// 這幾個原本是全表掃描（SCAN）：
    /// <list type="bullet">
    /// <item><c>door_events</c> 依時間窗查（無 device／door 條件時）與依時間排序；</item>
    /// <item><c>pos_events</c> 依時間窗與依收銀機查；</item>
    /// <item><c>alarm_events</c> 的未確認計數（<c>WHERE acknowledged = 0</c>，主視窗每 15 秒輪詢）；</item>
    /// <item><c>audit_log</c> 依類別與目標查（稽核視窗與 <c>/api/audit</c>）。</item>
    /// </list>
    /// </summary>
    private void EnsureQueryIndexes()
    {
        Execute(
            """
            CREATE INDEX IF NOT EXISTS idx_door_events_time ON door_events(occurred_at_utc, id);
            CREATE INDEX IF NOT EXISTS idx_pos_events_time ON pos_events(occurred_at_utc, id);
            CREATE INDEX IF NOT EXISTS idx_pos_events_register_time ON pos_events(register_id, occurred_at_utc);
            CREATE INDEX IF NOT EXISTS idx_alarm_events_unack ON alarm_events(acknowledged) WHERE acknowledged = 0;
            CREATE INDEX IF NOT EXISTS idx_audit_log_category_time ON audit_log(category, occurred_at);
            CREATE INDEX IF NOT EXISTS idx_audit_log_target_time ON audit_log(target_id, occurred_at);
            """);
    }

    private void EnsureIoAutomationTables()
    {
        Execute(
            """
            CREATE TABLE IF NOT EXISTS io_rule_actions (
                id                INTEGER PRIMARY KEY AUTOINCREMENT,
                rule_id           INTEGER NOT NULL,
                seq               INTEGER NOT NULL,
                action_kind       TEXT    NOT NULL DEFAULT 'alarm',
                output_port_id    INTEGER,
                event_type        TEXT,
                target_channel_id INTEGER,
                link_fullscreen   INTEGER NOT NULL DEFAULT 0,
                link_snapshot     INTEGER NOT NULL DEFAULT 0,
                link_map          INTEGER NOT NULL DEFAULT 0,
                sound_path        TEXT,
                reset_seconds     INTEGER NOT NULL DEFAULT 0,
                output_seconds    INTEGER NOT NULL DEFAULT 0,
                delay_ms          INTEGER NOT NULL DEFAULT 0,
                param             TEXT,
                sop_group_id      INTEGER
            );
            CREATE INDEX IF NOT EXISTS idx_io_rule_actions_rule_seq
                ON io_rule_actions (rule_id, seq);
            CREATE TABLE IF NOT EXISTS io_sop_groups (
                id      INTEGER PRIMARY KEY AUTOINCREMENT,
                name    TEXT    NOT NULL,
                comment TEXT    NOT NULL DEFAULT ''
            );
            CREATE TABLE IF NOT EXISTS io_sop_steps (
                id                INTEGER PRIMARY KEY AUTOINCREMENT,
                group_id          INTEGER NOT NULL,
                seq               INTEGER NOT NULL,
                action_kind       TEXT    NOT NULL DEFAULT 'alarm',
                output_port_id    INTEGER,
                event_type        TEXT,
                target_channel_id INTEGER,
                link_fullscreen   INTEGER NOT NULL DEFAULT 0,
                link_snapshot     INTEGER NOT NULL DEFAULT 0,
                link_map          INTEGER NOT NULL DEFAULT 0,
                sound_path        TEXT,
                reset_seconds     INTEGER NOT NULL DEFAULT 0,
                output_seconds    INTEGER NOT NULL DEFAULT 0,
                delay_ms          INTEGER NOT NULL DEFAULT 0,
                param             TEXT,
                sop_group_id      INTEGER
            );
            CREATE INDEX IF NOT EXISTS idx_io_sop_steps_group_seq
                ON io_sop_steps (group_id, seq);
            """);
    }

    /// <summary>M53 數位證據完整性（§14.7 #5）：證據集的 manifest 記錄（含數位簽章）。</summary>
    private void CreateEvidenceManifestsTableV19()
    {
        Execute(
            """
            CREATE TABLE IF NOT EXISTS evidence_manifests (
                id              INTEGER PRIMARY KEY AUTOINCREMENT,
                directory_path TEXT    NOT NULL UNIQUE,
                manifest_json   TEXT    NOT NULL,
                status          TEXT    NOT NULL DEFAULT 'created',
                created_at      TEXT    NOT NULL,
                last_verified_at TEXT
            );
            """);
    }

    /// <summary>M87 容錯（§14.7 #9）：failover 單列租約表（id 固定 1，insert-or-replace 覆寫）。</summary>
    private void CreateFailoverTablesV28()
    {
        Execute(
            """
            CREATE TABLE IF NOT EXISTS failover_state (
                id                INTEGER PRIMARY KEY,
                server_id         TEXT NOT NULL,
                lease_expires_utc TEXT NOT NULL
            );
            """);
    }

    /// <summary>
    /// 事件表可容納「沒有頻道」的系統事件（§155）：<c>alarm_events.channel_id</c> 由 NOT NULL 改為可空
    /// （門禁控制器／刷卡機離線不屬於任何攝影機頻道）。SQLite 不能改欄位約束，只能重建資料表；
    /// 重建期間關閉外鍵，避免 <c>DROP TABLE</c> 的 ON DELETE CASCADE 把處置紀錄／分診列一起刪掉。
    /// 已是可空（新庫或已遷移）時直接返回，所以中斷重跑安全。
    /// </summary>
    private void EnsureAlarmEventsChannelNullableV67()
    {
        var notNull = Query(
            "SELECT \"notnull\" FROM pragma_table_info('alarm_events') WHERE name = 'channel_id';",
            static r => r.Read() ? r.GetInt32(0) : -1);
        if (notNull != 1)
        {
            return;
        }

        var hasSnapshotHash = Query(
            "SELECT COUNT(*) FROM pragma_table_info('alarm_events') WHERE name = 'snapshot_hash';",
            static r => r.Read() ? r.GetInt32(0) : 0) > 0;
        var snapshotCols = hasSnapshotHash ? ", snapshot_hash" : string.Empty;

        Execute("PRAGMA foreign_keys=OFF;");
        try
        {
            InTransaction(() =>
            {
                Execute("DROP TABLE IF EXISTS alarm_events_v67;");
                Execute(
                    """
                    CREATE TABLE alarm_events_v67 (
                        id            INTEGER PRIMARY KEY AUTOINCREMENT,
                        channel_id    INTEGER REFERENCES channels(id) ON DELETE CASCADE,
                        event_type    TEXT    NOT NULL,
                        start_time    TEXT    NOT NULL,
                        end_time      TEXT,
                        snapshot_path TEXT,
                        detail        TEXT,
                        acknowledged  INTEGER NOT NULL DEFAULT 0,
                        snapshot_hash INTEGER
                    );
                    """);
                Execute(
                    $"""
                    INSERT INTO alarm_events_v67
                        (id, channel_id, event_type, start_time, end_time, snapshot_path, detail, acknowledged{snapshotCols})
                    SELECT id, channel_id, event_type, start_time, end_time, snapshot_path, detail, acknowledged{snapshotCols}
                    FROM alarm_events;
                    DROP TABLE alarm_events;
                    ALTER TABLE alarm_events_v67 RENAME TO alarm_events;
                    CREATE INDEX IF NOT EXISTS idx_event_time ON alarm_events(start_time);
                    CREATE INDEX IF NOT EXISTS idx_alarm_events_unack ON alarm_events(acknowledged) WHERE acknowledged = 0;
                    """);
                EnsureAlarmEventsFtsTriggers();
            });
        }
        finally
        {
            Execute("PRAGMA foreign_keys=ON;");
        }
    }

    /// <summary>FTS5 外部內容表的同步 trigger（§155：資料表重建後要補回；沒有 FTS 表時不建立）。</summary>
    private void EnsureAlarmEventsFtsTriggers()
    {
        var hasFts = Query(
            "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = 'alarm_events_fts';",
            static r => r.Read() ? r.GetInt32(0) : 0) > 0;
        if (!hasFts)
        {
            return;
        }

        Execute(
            """
            CREATE TRIGGER IF NOT EXISTS alarm_events_fts_ai AFTER INSERT ON alarm_events BEGIN
                INSERT INTO alarm_events_fts(rowid, event_type, detail)
                VALUES (new.id, new.event_type, new.detail);
            END;
            CREATE TRIGGER IF NOT EXISTS alarm_events_fts_ad AFTER DELETE ON alarm_events BEGIN
                INSERT INTO alarm_events_fts(alarm_events_fts, rowid, event_type, detail)
                VALUES ('delete', old.id, old.event_type, old.detail);
            END;
            CREATE TRIGGER IF NOT EXISTS alarm_events_fts_au AFTER UPDATE OF event_type, detail ON alarm_events BEGIN
                INSERT INTO alarm_events_fts(alarm_events_fts, rowid, event_type, detail)
                VALUES ('delete', old.id, old.event_type, old.detail);
                INSERT INTO alarm_events_fts(rowid, event_type, detail)
                VALUES (new.id, new.event_type, new.detail);
            END;
            """);
    }

    /// <summary>M90 法證語意搜尋 L0（§14.7 #7）：alarm_events 全文 FTS5 外部內容表＋同步 trigger
    /// （event_type＋detail 進索引；AI/AD/AU 三向同步；既有列由 EventSearchRepository 建構時回填）。</summary>
    private void CreateFullTextSearchTablesV29()
    {
        Execute(
            """
            CREATE VIRTUAL TABLE IF NOT EXISTS alarm_events_fts USING fts5(
                id UNINDEXED,
                event_type,
                detail,
                content='alarm_events',
                content_rowid='id'
            );

            CREATE TRIGGER IF NOT EXISTS alarm_events_fts_ai AFTER INSERT ON alarm_events BEGIN
                INSERT INTO alarm_events_fts(rowid, event_type, detail)
                VALUES (new.id, new.event_type, new.detail);
            END;

            CREATE TRIGGER IF NOT EXISTS alarm_events_fts_ad AFTER DELETE ON alarm_events BEGIN
                INSERT INTO alarm_events_fts(alarm_events_fts, rowid, event_type, detail)
                VALUES ('delete', old.id, old.event_type, old.detail);
            END;

            CREATE TRIGGER IF NOT EXISTS alarm_events_fts_au AFTER UPDATE OF event_type, detail ON alarm_events BEGIN
                INSERT INTO alarm_events_fts(alarm_events_fts, rowid, event_type, detail)
                VALUES ('delete', old.id, old.event_type, old.detail);
                INSERT INTO alarm_events_fts(rowid, event_type, detail)
                VALUES (new.id, new.event_type, new.detail);
            END;
            """);
    }

    /// <summary>M92 門禁（§14.7 #8）：卡片進出事件表＋時序索引（device・card・door）。</summary>
    private void CreateDoorEventTablesV30()
    {
        Execute(
            """
            CREATE TABLE IF NOT EXISTS door_events (
                id               INTEGER PRIMARY KEY AUTOINCREMENT,
                device_id        INTEGER NOT NULL,
                door_id          INTEGER NOT NULL,
                card_id          TEXT NOT NULL,
                direction        TEXT NOT NULL CHECK (direction IN ('In', 'Out')),
                granted          INTEGER NOT NULL,
                reason           TEXT NOT NULL,
                occurred_at_utc  TEXT NOT NULL
            );

            CREATE INDEX IF NOT EXISTS idx_door_events_device_time  ON door_events(device_id, occurred_at_utc);
            CREATE INDEX IF NOT EXISTS idx_door_events_card_time    ON door_events(card_id, occurred_at_utc);
            CREATE INDEX IF NOT EXISTS idx_door_events_door_time    ON door_events(door_id, occurred_at_utc);
            CREATE INDEX IF NOT EXISTS idx_door_events_dedupe       ON door_events(device_id, door_id, card_id, occurred_at_utc);
            """);
    }

    /// <summary>M93 POS 交易（§14.7 #8）：交易存錄＋設備時序索引＋交易號索引。</summary>
    private void CreatePosEventTablesV31()
    {
        Execute(
            """
            CREATE TABLE IF NOT EXISTS pos_events (
                id               INTEGER PRIMARY KEY AUTOINCREMENT,
                device_id        INTEGER NOT NULL,
                register_id      TEXT NOT NULL DEFAULT '',
                transaction_no   TEXT NOT NULL,
                amount_cents     INTEGER NOT NULL,
                occurred_at_utc  TEXT NOT NULL
            );

            CREATE INDEX IF NOT EXISTS idx_pos_events_device_time ON pos_events(device_id, occurred_at_utc);
            CREATE INDEX IF NOT EXISTS idx_pos_events_transaction ON pos_events(transaction_no);
            """);
    }

    /// <summary>M94 邊緣補抓回灌（§14.7 #10）：job 狀態機＋狀態索引。</summary>
    private void CreateEdgeBackfillTablesV32()
    {
        Execute(
            """
            CREATE TABLE IF NOT EXISTS edge_backfill_jobs (
                id               INTEGER PRIMARY KEY AUTOINCREMENT,
                device_id        INTEGER NOT NULL,
                channel_id       INTEGER NOT NULL,
                start_utc        TEXT NOT NULL,
                end_utc          TEXT NOT NULL,
                status           TEXT NOT NULL DEFAULT 'Pending',
                attempts         INTEGER NOT NULL DEFAULT 0,
                next_attempt_utc TEXT,
                last_error       TEXT,
                completed_utc    TEXT
            );

            CREATE INDEX IF NOT EXISTS idx_edge_backfill_device ON edge_backfill_jobs(device_id, start_utc);
            CREATE INDEX IF NOT EXISTS idx_edge_backfill_status  ON edge_backfill_jobs(status, next_attempt_utc);
            """);
    }

    /// <summary>M95 消費邊緣 AI metadata（§14.7 #13）L1：穩定類別/軌跡/方向事件的持久化＋時序索引。</summary>
    private void CreateEdgeSmartEventTablesV33()
    {
        Execute(
            """
            CREATE TABLE IF NOT EXISTS edge_smart_events (
                id              INTEGER PRIMARY KEY AUTOINCREMENT,
                device_id       INTEGER NOT NULL,
                class_name      TEXT NOT NULL,
                track_id        TEXT NOT NULL DEFAULT '',
                direction       TEXT NOT NULL,
                x1              INTEGER NOT NULL,
                y1              INTEGER NOT NULL,
                x2              INTEGER NOT NULL,
                y2              INTEGER NOT NULL,
                occurred_at_utc TEXT NOT NULL
            );

            CREATE INDEX IF NOT EXISTS idx_edge_smart_device_time  ON edge_smart_events(device_id, occurred_at_utc);
            CREATE INDEX IF NOT EXISTS idx_edge_smart_class_time   ON edge_smart_events(class_name, occurred_at_utc);
            CREATE INDEX IF NOT EXISTS idx_edge_smart_direction    ON edge_smart_events(direction, occurred_at_utc);
            """);
    }

    /// <summary>M97 法證語意搜尋多源化（§14.7 #7）L1：門禁/POS/Edge AI 各建 FTS5 外部內容表＋trigger 同步。</summary>
    private void CreateUnifiedSearchTablesV34()
    {
        Execute(
            """
            CREATE VIRTUAL TABLE IF NOT EXISTS door_events_fts USING fts5(
                id UNINDEXED,
                card_id,
                direction,
                reason,
                content='door_events',
                content_rowid='id'
            );

            CREATE TRIGGER IF NOT EXISTS door_events_fts_ai AFTER INSERT ON door_events BEGIN
                INSERT INTO door_events_fts(rowid, card_id, direction, reason)
                VALUES (new.id, new.card_id, new.direction, new.reason);
            END;

            CREATE TRIGGER IF NOT EXISTS door_events_fts_ad AFTER DELETE ON door_events BEGIN
                INSERT INTO door_events_fts(door_events_fts, rowid, card_id, direction, reason)
                VALUES ('delete', old.id, old.card_id, old.direction, old.reason);
            END;

            CREATE TRIGGER IF NOT EXISTS door_events_fts_au AFTER UPDATE OF card_id, direction, reason ON door_events BEGIN
                INSERT INTO door_events_fts(door_events_fts, rowid, card_id, direction, reason)
                VALUES ('delete', old.id, old.card_id, old.direction, old.reason);
                INSERT INTO door_events_fts(rowid, card_id, direction, reason)
                VALUES (new.id, new.card_id, new.direction, new.reason);
            END;

            CREATE VIRTUAL TABLE IF NOT EXISTS pos_events_fts USING fts5(
                id UNINDEXED,
                register_id,
                transaction_no,
                content='pos_events',
                content_rowid='id'
            );

            CREATE TRIGGER IF NOT EXISTS pos_events_fts_ai AFTER INSERT ON pos_events BEGIN
                INSERT INTO pos_events_fts(rowid, register_id, transaction_no)
                VALUES (new.id, new.register_id, new.transaction_no);
            END;

            CREATE TRIGGER IF NOT EXISTS pos_events_fts_ad AFTER DELETE ON pos_events BEGIN
                INSERT INTO pos_events_fts(pos_events_fts, rowid, register_id, transaction_no)
                VALUES ('delete', old.id, old.register_id, old.transaction_no);
            END;

            CREATE TRIGGER IF NOT EXISTS pos_events_fts_au AFTER UPDATE OF register_id, transaction_no ON pos_events BEGIN
                INSERT INTO pos_events_fts(pos_events_fts, rowid, register_id, transaction_no)
                VALUES ('delete', old.id, old.register_id, old.transaction_no);
                INSERT INTO pos_events_fts(rowid, register_id, transaction_no)
                VALUES (new.id, new.register_id, new.transaction_no);
            END;

            CREATE VIRTUAL TABLE IF NOT EXISTS edge_smart_events_fts USING fts5(
                id UNINDEXED,
                class_name,
                track_id,
                direction,
                content='edge_smart_events',
                content_rowid='id'
            );

            CREATE TRIGGER IF NOT EXISTS edge_smart_events_fts_ai AFTER INSERT ON edge_smart_events BEGIN
                INSERT INTO edge_smart_events_fts(rowid, class_name, track_id, direction)
                VALUES (new.id, new.class_name, new.track_id, new.direction);
            END;

            CREATE TRIGGER IF NOT EXISTS edge_smart_events_fts_ad AFTER DELETE ON edge_smart_events BEGIN
                INSERT INTO edge_smart_events_fts(edge_smart_events_fts, rowid, class_name, track_id, direction)
                VALUES ('delete', old.id, old.class_name, old.track_id, old.direction);
            END;

            CREATE TRIGGER IF NOT EXISTS edge_smart_events_fts_au AFTER UPDATE OF class_name, track_id, direction ON edge_smart_events BEGIN
                INSERT INTO edge_smart_events_fts(edge_smart_events_fts, rowid, class_name, track_id, direction)
                VALUES ('delete', old.id, old.class_name, old.track_id, old.direction);
                INSERT INTO edge_smart_events_fts(rowid, class_name, track_id, direction)
                VALUES (new.id, new.class_name, new.track_id, new.direction);
            END;
            """);
    }

    /// <summary>M98 容錯實體接管（§14.7 #9）L1：failover 接管/交還/當選事件軌跡表＋時序索引。</summary>
    private void CreateFailoverEventTablesV35()
    {
        Execute(
            """
            CREATE TABLE IF NOT EXISTS failover_events (
                id         INTEGER PRIMARY KEY AUTOINCREMENT,
                server_id  TEXT NOT NULL,
                mode       TEXT NOT NULL CHECK (mode IN ('Leader', 'Takeover', 'Relinquish')),
                detail     TEXT NOT NULL,
                at_utc     TEXT NOT NULL
            );

            CREATE INDEX IF NOT EXISTS idx_failover_events_time ON failover_events(at_utc);
            """);
    }

    /// <summary>M99 企業登入落地（§14.7 #1）：登入 session 表（LDAP/OIDC 登入後簽發）＋時效索引。</summary>
    private void CreateLoginSessionTablesV36()
    {
        Execute(
            """
            CREATE TABLE IF NOT EXISTS login_sessions (
                id         INTEGER PRIMARY KEY AUTOINCREMENT,
                session_id TEXT    NOT NULL UNIQUE,
                user_id    INTEGER NOT NULL,
                username   TEXT    NOT NULL,
                role       TEXT    NOT NULL,
                provider   TEXT    NOT NULL DEFAULT 'local',
                issued_at  TEXT    NOT NULL,
                expires_at TEXT    NOT NULL,
                revoked_at TEXT
            );

            CREATE INDEX IF NOT EXISTS idx_login_sessions_session ON login_sessions(session_id);
            CREATE INDEX IF NOT EXISTS idx_login_sessions_expiry  ON login_sessions(expires_at);
            """);
    }

    private void CreateRedactionTablesV37()
    {
        Execute(
            """
            CREATE TABLE IF NOT EXISTS redaction_regions (
                id             INTEGER PRIMARY KEY AUTOINCREMENT,
                source_type    TEXT    NOT NULL,
                ref_id         INTEGER NOT NULL,
                channel_id     INTEGER NOT NULL,
                occurred_at_utc TEXT   NOT NULL,
                x              INTEGER NOT NULL,
                y              INTEGER NOT NULL,
                width          INTEGER NOT NULL,
                height         INTEGER NOT NULL,
                filled         INTEGER NOT NULL DEFAULT 0,
                created_at_utc TEXT   NOT NULL
            );

            CREATE INDEX IF NOT EXISTS idx_redaction_source   ON redaction_regions(source_type, ref_id);
            CREATE INDEX IF NOT EXISTS idx_redaction_channel  ON redaction_regions(channel_id, occurred_at_utc);
            """);
    }

    /// <summary>回放書籤（§8.5 §11.4 側欄書籤列表）：操作員在某通道某時刻標記的重點與筆記。</summary>
    private void CreateBookmarkTableV56()
    {
        Execute(
            """
            CREATE TABLE IF NOT EXISTS bookmarks (
                id             INTEGER PRIMARY KEY AUTOINCREMENT,
                channel_id     INTEGER NOT NULL,
                at_utc         TEXT    NOT NULL,
                note           TEXT    NOT NULL DEFAULT '',
                created_by     TEXT    NOT NULL DEFAULT '',
                created_at_utc TEXT    NOT NULL
            );

            CREATE INDEX IF NOT EXISTS idx_bookmarks_channel ON bookmarks(channel_id, at_utc);
            """);
    }

    /// <summary>
    /// 排程任務（V57，§14）：重開機／定時截圖／重連攝影機的保養排程。
    /// <c>last_run_utc</c> 在建任務時就寫成當下（而不是留空），讓第一次執行落在
    /// 下一個到點時刻——否則「15:00 建一顆每天 03:00 重開機」會立刻把機器重開機。
    /// </summary>
    private void CreateScheduledTaskTableV57()
    {
        Execute(
            """
            CREATE TABLE IF NOT EXISTS scheduled_tasks (
                id             INTEGER PRIMARY KEY AUTOINCREMENT,
                name           TEXT    NOT NULL DEFAULT '',
                kind           TEXT    NOT NULL,
                enabled        INTEGER NOT NULL DEFAULT 1,
                schedule_kind  TEXT    NOT NULL,
                time_of_day    INTEGER NOT NULL DEFAULT 0,
                weekdays       INTEGER NOT NULL DEFAULT 0,
                interval_min   INTEGER NOT NULL DEFAULT 0,
                channel_id     INTEGER,
                last_run_utc   TEXT,
                last_result    TEXT
            );

            CREATE INDEX IF NOT EXISTS idx_scheduled_tasks_enabled ON scheduled_tasks(enabled, id);
            """);
    }

    private void CreateAlarmWorkflowTablesV38()
    {
        Execute(
            """
            CREATE TABLE IF NOT EXISTS alarm_notes (
                id         INTEGER PRIMARY KEY AUTOINCREMENT,
                event_id   INTEGER NOT NULL,
                author     TEXT    NOT NULL,
                note       TEXT    NOT NULL,
                created_at TEXT    NOT NULL
            );

            CREATE INDEX IF NOT EXISTS idx_alarm_notes_event ON alarm_notes(event_id, id);

            CREATE TABLE IF NOT EXISTS alarm_escalations (
                id            INTEGER PRIMARY KEY AUTOINCREMENT,
                event_id      INTEGER NOT NULL,
                level         INTEGER NOT NULL,
                from_priority TEXT    NOT NULL,
                to_priority   TEXT    NOT NULL,
                due_utc       TEXT    NOT NULL,
                created_at    TEXT    NOT NULL
            );

            CREATE INDEX IF NOT EXISTS idx_alarm_escalation_event ON alarm_escalations(event_id, id);
            """);
    }

    private void CreateSmartwallTablesV39()
    {
        Execute(
            """
            CREATE TABLE IF NOT EXISTS smartwall_layouts (
                id           INTEGER PRIMARY KEY AUTOINCREMENT,
                name         TEXT    NOT NULL UNIQUE,
                rows         INTEGER NOT NULL,
                cols         INTEGER NOT NULL,
                created_at   TEXT    NOT NULL,
                updated_at   TEXT    NOT NULL
            );

            CREATE TABLE IF NOT EXISTS smartwall_tiles (
                id          INTEGER PRIMARY KEY AUTOINCREMENT,
                layout_id   INTEGER NOT NULL,
                row         INTEGER NOT NULL,
                col         INTEGER NOT NULL,
                rowspan     INTEGER NOT NULL,
                colspan     INTEGER NOT NULL,
                channel_id  INTEGER NULL,
                view        INTEGER NOT NULL,
                position    INTEGER NOT NULL
            );

            CREATE INDEX IF NOT EXISTS idx_smartwall_tile_layout ON smartwall_tiles(layout_id, position);
            """);
    }

    private void CreateAuditLogTablesV40()
    {
        Execute(
            """
            CREATE TABLE IF NOT EXISTS audit_log (
                id          INTEGER PRIMARY KEY AUTOINCREMENT,
                occurred_at TEXT    NOT NULL,
                actor       TEXT    NOT NULL,
                action      TEXT    NOT NULL,
                category    TEXT    NOT NULL,
                target_type TEXT    NULL,
                target_id   INTEGER NULL,
                detail      TEXT    NULL
            );

            CREATE INDEX IF NOT EXISTS idx_audit_log_time ON audit_log(occurred_at DESC, id DESC);
            """);
    }

    private void CreateEmbeddingTablesV41()
    {
        Execute(
            """
            CREATE TABLE IF NOT EXISTS clip_embeddings (
                id          INTEGER PRIMARY KEY AUTOINCREMENT,
                source_type TEXT    NOT NULL,
                ref_id      INTEGER NOT NULL,
                label       TEXT    NULL,
                vector      BLOB    NOT NULL,
                norm        REAL    NOT NULL
            );

            CREATE INDEX IF NOT EXISTS idx_clip_embeddings_type_id ON clip_embeddings(source_type, ref_id);
            """);
    }

    private void CreateAudioTablesV42()
    {
        Execute(
            """
            CREATE TABLE IF NOT EXISTS event_audio (
                id             INTEGER PRIMARY KEY AUTOINCREMENT,
                event_id       INTEGER NOT NULL UNIQUE,
                channel_id     INTEGER NOT NULL,
                started_at_utc TEXT    NOT NULL,
                duration_ms    INTEGER NOT NULL,
                mime           TEXT    NOT NULL,
                bytes          BLOB    NOT NULL,
                sha256         TEXT    NOT NULL
            );

            CREATE INDEX IF NOT EXISTS idx_event_audio_event ON event_audio(event_id);
            CREATE INDEX IF NOT EXISTS idx_event_audio_time ON event_audio(started_at_utc);
            """);
    }

    /// <summary>
    /// 授權表（§19.7）：product 端保存已匯入的授權與其驗證歷程。
    /// <c>device_code</c> 唯一（同一台機器只認一張授權，換發即覆寫並重新計 first_seen 以外的欄位）。
    /// <c>tier</c>／<c>max_cameras</c>／<c>expired_at</c> 為快取欄，避免 UI 與稽核查詢時還要解簽 payload。
    /// </summary>
    private void CreateLicenseTableV43()
    {
        Execute(
            """
            CREATE TABLE IF NOT EXISTS license (
                id            INTEGER PRIMARY KEY AUTOINCREMENT,
                key_text      TEXT    NOT NULL,
                device_code   TEXT    NOT NULL UNIQUE,
                license_id    TEXT,
                tier          TEXT,
                max_cameras   INTEGER NOT NULL,
                features      TEXT    NOT NULL,
                issuer        TEXT,
                expired_at    TEXT    NULL,
                first_seen    TEXT    NOT NULL,
                last_verified TEXT    NULL,
                status        TEXT    NOT NULL,
                created_by    TEXT
            );

            CREATE INDEX IF NOT EXISTS idx_license_status ON license(status);
            CREATE INDEX IF NOT EXISTS idx_license_verified ON license(last_verified DESC);
            """);
    }

    /// <summary>
    /// 中央節點清單（§14.1 #10 中央/多機集群管理，M295）。
    /// 中央站以此登記要監控的子節點；<c>base_url</c> 唯一，避免同一台被重複探測。
    /// <c>api_key</c> 以明文保存，與同庫的授權 <c>key_text</c> 一致——資料庫本身即安全邊界。
    /// <c>online</c>／<c>version</c>／<c>channels</c>／<c>last_seen</c> 是最近一次探測的快取，
    /// 供 UI 不必逐台連線即可顯示狀態。
    /// </summary>
    private void CreateCentralNodesTableV48()
    {
        Execute(
            """
            CREATE TABLE IF NOT EXISTS central_nodes (
                id          INTEGER PRIMARY KEY AUTOINCREMENT,
                name        TEXT    NOT NULL,
                base_url    TEXT    NOT NULL UNIQUE,
                api_key     TEXT    NOT NULL,
                enabled     INTEGER NOT NULL,
                node_id     TEXT    NULL,
                version     TEXT    NULL,
                channels    INTEGER NULL,
                online      INTEGER NULL,
                last_seen   TEXT    NULL,
                last_error  TEXT    NULL,
                created_at  TEXT    NOT NULL
            );

            CREATE INDEX IF NOT EXISTS idx_central_nodes_enabled ON central_nodes(enabled);
            """);
    }

    /// <summary>
    /// 監看群組（v49）：監控中心可用頁簽切換自選的攝影機子集。
    ///
    /// <para>
    /// <c>channel_groups</c>＝一個頁簽；<c>position</c> 決定頁簽順序（「全部」固定為第一個頁簽，不在此表）。
    /// <c>channel_group_members</c>＝群組成員與其在該群組內的顯示順序；
    /// <c>UNIQUE(channel_id)</c> 就是「一台攝影機最多屬於一個群組」這條規則本身——放在 schema 而不是程式碼裡，
    /// 重複指派在資料層直接被擋下，不依賴每個呼叫端都記得先解除舊歸屬。
    /// </para>
    /// <para>
    /// 兩個外鍵都是 <c>ON DELETE CASCADE</c>：刪群組連帶清成員、刪頻道也連帶清成員。
    /// 少了後者，刪掉頻道後 <c>channel_group_members</c> 會留下指向不存在頻道的孤兒列，
    /// 監看群組頁簽上就會少一格卻找不到原因（孤兒列不會有任何錯誤）。
    /// </para>
    /// </summary>
    private void CreateChannelGroupTablesV49()
    {
        Execute(
            """
            CREATE TABLE IF NOT EXISTS channel_groups (
                id       INTEGER PRIMARY KEY AUTOINCREMENT,
                name     TEXT    NOT NULL UNIQUE,
                position INTEGER NOT NULL
            );

            CREATE TABLE IF NOT EXISTS channel_group_members (
                group_id   INTEGER NOT NULL REFERENCES channel_groups(id) ON DELETE CASCADE,
                channel_id INTEGER NOT NULL REFERENCES channels(id) ON DELETE CASCADE,
                position   INTEGER NOT NULL,
                PRIMARY KEY (group_id, channel_id),
                UNIQUE (channel_id)
            );

            CREATE INDEX IF NOT EXISTS idx_channel_group_members_group
                ON channel_group_members(group_id, position);
            """);
    }

    /// <summary>
    /// 裝置群組（v50，§7.4）：攝影機設備樹的「群組／分區」層。
    ///
    /// <para>
    /// <c>device_groups</c> 自我參照（<c>parent_id</c>）以便分區可再分子區；
    /// 設備以 <c>devices.group_id</c> 掛到群組下，通道再隨設備掛入，形成「群組→設備→通道」三層樹。
    /// </para>
    /// <para>
    /// 兩個刪除路徑都刻意用 <c>SET NULL</c> 而非 CASCADE：刪一個分區不應該連帶刪掉整批攝影機
    /// （那會連錄影索引一起清掉）。刪群組只讓底下設備／子群組回到「未分組」，由操作員自行處置。
    /// </para>
    /// </summary>
    private void CreateDeviceGroupTablesV50()
    {
        Execute(
            """
            CREATE TABLE IF NOT EXISTS device_groups (
                id        INTEGER PRIMARY KEY AUTOINCREMENT,
                name      TEXT    NOT NULL UNIQUE,
                parent_id INTEGER NULL REFERENCES device_groups(id) ON DELETE SET NULL,
                position  INTEGER NOT NULL DEFAULT 0
            );

            CREATE INDEX IF NOT EXISTS idx_device_groups_parent
                ON device_groups(parent_id, position);
            """);

        EnsureColumn("devices", "group_id", "INTEGER REFERENCES device_groups(id) ON DELETE SET NULL");
    }

    /// <summary>
    /// 遠端操作紀錄（v51，§7.4）：每台設備的「重啟／韌體升級／診斷」等命令與結果。
    ///
    /// <para>
    /// 這裡刻意用 <c>CASCADE</c>（不同於群組的 <c>SET NULL</c>）：這張表是「設備的操作歷史」，
    /// 設備一旦刪除，其歷史也失去主體，留著只會指向不存在的設備。真正的稽核軌跡另有
    /// <c>audit_log</c>（不隨設備刪除），所以刪設備不會讓「誰在何時重啟過」這件事消失。
    /// </para>
    /// </summary>
    private void CreateDeviceOperationTableV51()
    {
        Execute(
            """
            CREATE TABLE IF NOT EXISTS device_operations (
                id         INTEGER PRIMARY KEY AUTOINCREMENT,
                device_id  INTEGER NOT NULL REFERENCES devices(id) ON DELETE CASCADE,
                op_type    TEXT    NOT NULL,
                param      TEXT    NULL,
                result     TEXT    NOT NULL,
                detail     TEXT    NULL,
                created_at TEXT    NOT NULL
            );

            CREATE INDEX IF NOT EXISTS idx_device_operations_device
                ON device_operations(device_id, created_at);
            """);
    }

    /// <summary>
    /// 設定版本快照（v52，§9.5）：整份 <c>app_settings</c> 的 JSON 快照，供「一鍵回滾至先前版本」。
    ///
    /// <para>
    /// 快照存的是「當時全部鍵值」的完整複本，而非差異：設定量小（數十鍵），完整複本
    /// 才能在還原時也把「快照之後才新增的鍵」一併移除，得到真正一致的舊狀態。
    /// </para>
    /// </summary>
    private void CreateSettingsVersionTableV52()
    {
        Execute(
            """
            CREATE TABLE IF NOT EXISTS settings_versions (
                id         INTEGER PRIMARY KEY AUTOINCREMENT,
                snapshot   TEXT    NOT NULL,
                key_count  INTEGER NOT NULL,
                reason     TEXT    NULL,
                actor      TEXT    NOT NULL,
                created_at TEXT    NOT NULL
            );

            CREATE INDEX IF NOT EXISTS idx_settings_versions_created
                ON settings_versions(created_at);
            """);
    }

    /// <summary>
    /// 為 <c>segments</c> 補上 <c>(status, start_time)</c> 複合索引。
    ///
    /// <para>
    /// 保留清理（<c>status='final' AND start_time &lt; ?</c> 依 <c>start_time</c> 排序）、
    /// 最舊區段查詢（<c>status='final'</c> 依 <c>start_time</c> 排序，配額與浮水印用）
    /// 與備份全量掃描（<c>status='final'</c>）都以 <c>status</c> 過濾、以全域
    /// <c>start_time</c> 排序，但原本唯一的索引是 <c>(channel_id, start_time)</c>——
    /// 前置欄位是 channel_id，這些查詢一個都用不上，只能整表掃描再排序。
    /// </para>
    /// <para>
    /// 現場症狀：16 路 30 天全時錄影（數十萬至百萬列）時，每次保留清理都變成整表掃描，
    /// 而清理又是「刪一筆、重查一次」的迴圈，磁碟寫入速度遠快於清理，空間只增不減。
    /// </para>
    /// </summary>
    private void AddSegmentRetentionIndexV53()
    {
        Execute(
            """
            CREATE INDEX IF NOT EXISTS idx_seg_status_time ON segments(status, start_time);
            """);
    }

    /// <summary>
    /// 錄影完整性自我檢查（§11.1 寫盤保護、§15.7 定期 ffprobe 抽查）用的「已檢查時刻」欄位。
    ///
    /// <para>
    /// 抽驗是分頁進行的：每輪取少數「尚未檢查」的已封檔區段，檢查後記錄時刻，下一輪才會往前推進。
    /// 若不用欄位記進度，每輪都從最舊的開始重驗，較新的段永遠輪不到。以部分索引
    /// （只涵蓋 <c>status='final' AND checked_at_utc IS NULL</c>）支撐「取 N 筆待檢查」查詢，
    /// 索引會隨檢查進度自我縮小，不會隨千萬列歷史資料膨脹。
    /// </para>
    /// </summary>
    private void AddSegmentCheckedAtV54()
    {
        EnsureColumn("segments", "checked_at_utc", "TEXT");
        EnsureColumn("segments", "tier", "TEXT NOT NULL DEFAULT 'hot'");
        EnsureColumn("segments", "origin_path", "TEXT");
        Execute(
            """
            CREATE INDEX IF NOT EXISTS idx_seg_unchecked
                ON segments(start_time) WHERE status = 'final' AND checked_at_utc IS NULL;
            """);
        Execute(
            """
            CREATE INDEX IF NOT EXISTS idx_seg_checked_null
                ON segments(start_time) WHERE status = 'final' AND checked_at_utc IS NULL;
            """);
    }

    /// <summary>
    /// 錄影單一擁有者租約（M321，§11.1 進程分離）。桌面與 Headless 服務共用同一個資料庫，
    /// 以此單列（<c>id=1</c>）仲裁「誰在錄影」：只有租約持有者開錄影機，避免兩份行程同時
    /// 對同一台攝影機各開一個 ffmpeg、寫出重複區段而 log 乾淨。
    ///
    /// <para>
    /// 語意比照 <see cref="FailoverRepository"/> 的 <c>failover_state</c> 單列租約：空庫即取得、
    /// 同一擁有者續約、他人租約過期可接管；另帶 <c>priority</c>，讓「服務」（較高）能主動搶下
    /// 正在由「桌面」（較低）持有的租約——否則先開的行會永遠佔住租約，做不到「錄影核心＝服務」。
    /// </para>
    /// </summary>
    private void CreateRecordingLeaseTableV55()
    {
        Execute(
            """
            CREATE TABLE IF NOT EXISTS recording_lease (
                id INTEGER PRIMARY KEY CHECK (id = 1),
                owner_id TEXT NOT NULL,
                priority INTEGER NOT NULL,
                lease_expires_utc TEXT NOT NULL
            );
            """);
    }

    /// <summary>
    /// 在單一交易中執行多步驟寫入；任何例外都整批復原（§9.5 設定還原需「全有或全無」，
    /// 否則刪光設定後補回途中失敗會留下半套設定）。交易內可直接呼叫 <see cref="Execute"/>／
    /// <see cref="Query"/>，它們會自動加入同一交易；巢狀呼叫則沿用外層交易。
    /// </summary>
    public void InTransaction(Action action)
    {
        ArgumentNullException.ThrowIfNull(action);
        lock (_gate)
        {
            if (_tx is not null)
            {
                action();
                return;
            }

            using var tx = _connection.BeginTransaction();
            _tx = tx;
            try
            {
                action();
                tx.Commit();
            }
            catch
            {
                tx.Rollback();
                throw;
            }
            finally
            {
                _tx = null;
            }
        }
    }

    /// <summary>執行無回傳 SQL（呼叫端負責參數）。</summary>
    public void Execute(string sql, Action<SqliteCommand>? bind = null)
    {
        lock (_gate)
        {
            using var cmd = _connection.CreateCommand();
            cmd.CommandText = sql;
            cmd.Transaction = _tx;
            bind?.Invoke(cmd);
            cmd.ExecuteNonQuery();
        }
    }

    /// <summary>執行查詢，回傳 reader 結果（呼叫端封閉在同步函式內）。</summary>
    public T Query<T>(string sql, Func<SqliteDataReader, T> read, Action<SqliteCommand>? bind = null)
    {
        lock (_gate)
        {
            using var cmd = _connection.CreateCommand();
            cmd.CommandText = sql;
            cmd.Transaction = _tx;
            bind?.Invoke(cmd);
            using var reader = cmd.ExecuteReader();
            return read(reader);
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        SqliteConnection.ClearPool(_connection);   // 釋放 WAL/共享連線句柄，供測試與熱切換移除檔案
        _connection.Dispose();
        _disposed = true;
        GC.SuppressFinalize(this);
    }

    /// <summary>UTC → ISO8601（可排序、人可讀）。</summary>
    public static string Iso(DateTime utc) =>
        utc.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);

    /// <summary>ISO8601 → UTC。</summary>
    public static DateTime FromIso(string iso) =>
        DateTime.Parse(iso, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal);
}