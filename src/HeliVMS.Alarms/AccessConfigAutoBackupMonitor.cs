using System.Globalization;
using HeliVMS.Shared;
using HeliVMS.Shared.Models;
using HeliVMS.Storage;

namespace HeliVMS.Alarms;

/// <summary>
/// 一次自動備份的結果（§269／§270）：是否啟用、有沒有真的跑、產出的檔名、目前快照數、執行時刻；
/// 失敗時 <see cref="Error"/> 帶原因、<see cref="ConsecutiveFailures"/> 帶連續失敗次數。
/// </summary>
public sealed record AccessConfigAutoBackupResult(
    bool Enabled,
    bool Ran,
    string? FileName,
    int SnapshotCount,
    DateTime? LastRunUtc,
    string? Error = null,
    int ConsecutiveFailures = 0);

/// <summary>
/// 門禁設定自動備份監看（§269／§270）：開關、間隔、每日時間、保留份數與連續失敗通知門檻讀設定鍵
/// （<see cref="AccessConfigAutoBackupPolicy"/>）。
/// <para>
/// 每次到期時把 <see cref="AccessConfigBackupRepository.Export"/> 的 JSON 寫成
/// <see cref="AccessConfigSnapshotStore"/> 快照（超過保留份數自動刪最舊），
/// 更新狀態鍵（<c>last_run_utc</c>／<c>last_file</c>，不記設定稽核）並寫一筆
/// <c>access.config.auto_backup</c> 稽核摘要。未啟用時 <see cref="RunIfDue"/> 什麼都不做。
/// </para>
/// <para>
/// 失敗時（§270）：連續失敗次數 +1、寫 <c>access.config.auto_backup_failed</c> 稽核；
/// 連續失敗達門檻（預設 3 次）才寫事件中心事件（<c>access_config_backup_failed</c>）＋外送通知，
/// 同一波連續失敗只報一次；成功一次就把次數與已通知旗標歸零。
/// </para>
/// </summary>
public sealed class AccessConfigAutoBackupMonitor : IDisposable
{
    private readonly AccessConfigBackupRepository _backup;
    private readonly SettingsRepository _settings;
    private readonly AuditLogRepository _audit;
    private readonly AlarmEventRepository _alarmEvents;
    private readonly AccessConfigSnapshotStore _snapshots;
    private readonly Action<AlarmEventRecord>? _notify;
    private readonly Func<string> _export;
    private readonly Func<DateTime> _clock;
    private readonly TimeSpan _tick;
    private readonly object _gate = new();
    private Timer? _timer;
    private bool _disposed;

    /// <summary>日誌輸出（預設 null＝不輸出）。</summary>
    public Action<string>? Log { get; set; }

    public AccessConfigAutoBackupMonitor(
        SqliteStore store,
        string snapshotDirectory,
        Func<DateTime>? clock = null,
        TimeSpan? interval = null,
        Action<string>? log = null,
        Action<AlarmEventRecord>? notify = null,
        Func<string>? export = null)
    {
        ArgumentNullException.ThrowIfNull(store);
        _backup = new AccessConfigBackupRepository(store);
        _settings = new SettingsRepository(store);
        _audit = new AuditLogRepository(store);
        _alarmEvents = new AlarmEventRepository(store);
        _snapshots = new AccessConfigSnapshotStore(snapshotDirectory);
        _notify = notify;
        _export = export ?? _backup.Export;
        _clock = clock ?? (() => DateTime.UtcNow);
        _tick = interval ?? TimeSpan.FromMinutes(15);
        Log = log;
    }

    /// <summary>快照存放目錄。</summary>
    public string SnapshotDirectory => _snapshots.Directory;

    /// <summary>啟動背景計時器：立即檢查一次，之後每 <c>interval</c>（預設 15 分鐘）確認是否到期。</summary>
    public void Start()
    {
        lock (_gate)
        {
            if (_disposed || _timer is not null)
            {
                return;
            }

            _timer = new Timer(_ => Tick(), null, TimeSpan.Zero, _tick);
        }
    }

    /// <summary>停止背景計時器。</summary>
    public void Stop()
    {
        lock (_gate)
        {
            _timer?.Dispose();
            _timer = null;
        }
    }

    private void Tick()
    {
        try
        {
            RunIfDue();
        }
        catch (Exception ex)
        {
            Log?.Invoke($"自動備份門禁設定例外：{ex.Message}");
        }
    }

    /// <summary>到期才跑：未啟用或未到期回 <c>null</c>；到期則跑 <see cref="RunOnce"/>。</summary>
    public AccessConfigAutoBackupResult? RunIfDue()
    {
        var now = _clock();
        var settings = AccessConfigAutoBackupPolicy.ReadSettings(_settings);
        if (!settings.Enabled)
        {
            return null;
        }

        var last = AccessConfigAutoBackupPolicy.ReadLastRunUtc(_settings);
        if (!AccessConfigAutoBackupPolicy.IsDue(settings, now, last))
        {
            return null;
        }

        lock (_gate)
        {
            // 鎖內重讀一次，避免兩個執行緒同時判定到期各跑一份。
            var current = AccessConfigAutoBackupPolicy.ReadSettings(_settings);
            var lastNow = AccessConfigAutoBackupPolicy.ReadLastRunUtc(_settings);
            if (!AccessConfigAutoBackupPolicy.IsDue(current, now, lastNow))
            {
                return null;
            }

            return RunOnce(now, current, manual: false);
        }
    }

    /// <summary>立即備份一次（手動觸發，不受啟用開關與到期判斷限制）。</summary>
    public AccessConfigAutoBackupResult RunNow()
        => RunOnce(_clock(), AccessConfigAutoBackupPolicy.ReadSettings(_settings), manual: true);

    /// <summary>匯出目前門禁設定、寫成快照、更新狀態鍵並寫稽核；失敗時計數並在達門檻時寫事件＋通知。</summary>
    public AccessConfigAutoBackupResult RunOnce(DateTime nowUtc, AccessConfigAutoBackupSettings settings, bool manual)
    {
        ArgumentNullException.ThrowIfNull(settings);
        try
        {
            var json = _export();
            var fileName = _snapshots.Save(json, settings.KeepCount, settings.KeepDays, nowUtc);
            _settings.SetWithoutAudit(AccessConfigAutoBackupPolicy.LastRunSettingKey, SqliteStore.Iso(nowUtc));
            _settings.SetWithoutAudit(AccessConfigAutoBackupPolicy.LastFileSettingKey, fileName);
            ResetFailures();
            var count = _snapshots.List().Count;
            _audit.Record(
                "system",
                "access.config.auto_backup",
                AuditCategories.Access,
                "access_config",
                null,
                $"file={fileName};manual={(manual ? 1 : 0)};snapshots={count};keep={settings.KeepCount};keepDays={settings.KeepDays}");
            return new AccessConfigAutoBackupResult(settings.Enabled, true, fileName, count, nowUtc);
        }
        catch (Exception ex)
        {
            var consecutive = RecordFailure(nowUtc, settings, ex, manual);
            Log?.Invoke($"自動備份門禁設定失敗（連續 {consecutive} 次）：{ex.Message}");
            return new AccessConfigAutoBackupResult(
                settings.Enabled,
                false,
                null,
                _snapshots.List().Count,
                AccessConfigAutoBackupPolicy.ReadLastRunUtc(_settings),
                ex.Message,
                consecutive);
        }
    }

    private int RecordFailure(DateTime nowUtc, AccessConfigAutoBackupSettings settings, Exception ex, bool manual)
    {
        var count = AccessConfigAutoBackupPolicy.ReadFailCount(_settings) + 1;
        _settings.SetWithoutAudit(
            AccessConfigAutoBackupPolicy.FailCountSettingKey,
            count.ToString(CultureInfo.InvariantCulture));
        var alreadyNotified = AccessConfigAutoBackupPolicy.ReadFailNotified(_settings);
        var shouldNotify = count >= settings.NotifyAfterFailures && !alreadyNotified;
        _audit.Record(
            "system",
            "access.config.auto_backup_failed",
            AuditCategories.Access,
            "access_config",
            null,
            $"consecutive={count};threshold={settings.NotifyAfterFailures};manual={(manual ? 1 : 0)};notified={(shouldNotify ? 1 : 0)};error={ex.Message}");
        if (!shouldNotify)
        {
            return count;
        }

        try
        {
            var detail = $"kind=config_backup;consecutive={count};threshold={settings.NotifyAfterFailures};error={ex.Message}";
            var id = _alarmEvents.Insert(null, EventTaxonomy.AccessConfigBackupFailed, nowUtc, null, detail);
            _settings.SetWithoutAudit(AccessConfigAutoBackupPolicy.FailNotifiedSettingKey, "1");
            _notify?.Invoke(new AlarmEventRecord
            {
                Id = id,
                ChannelId = 0,
                EventType = EventTaxonomy.AccessConfigBackupFailed,
                StartUtc = nowUtc,
                Detail = detail,
            });
        }
        catch (Exception notifyEx)
        {
            Log?.Invoke($"自動備份失敗事件寫入失敗：{notifyEx.Message}");
        }

        return count;
    }

    private void ResetFailures()
    {
        if (AccessConfigAutoBackupPolicy.ReadFailCount(_settings) > 0)
        {
            _settings.SetWithoutAudit(AccessConfigAutoBackupPolicy.FailCountSettingKey, "0");
        }

        if (AccessConfigAutoBackupPolicy.ReadFailNotified(_settings))
        {
            _settings.SetWithoutAudit(AccessConfigAutoBackupPolicy.FailNotifiedSettingKey, "0");
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _timer?.Dispose();
            _timer = null;
        }
    }
}
