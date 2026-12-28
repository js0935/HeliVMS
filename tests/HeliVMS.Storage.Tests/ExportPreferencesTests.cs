using HeliVMS.Storage;

namespace HeliVMS.Storage.Tests;

/// <summary>
/// 匯出偏好（§316）：<c>export.comment_header</c> 與 <c>export.filename_timestamp</c> 兩個設定鍵的預設、
/// 開關、CSV 首行註解格式（RFC 4180 跳脫）與檔名時間戳；以及設定備份清單本來就含 <c>app_settings</c>，
/// 新鍵會跟著備份走。
/// </summary>
public sealed class ExportPreferencesTests : IDisposable
{
    private readonly string _dir;
    private readonly string _dbPath;
    private readonly string _backupPath;
    private readonly SqliteStore _store;
    private readonly SettingsRepository _settings;

    public ExportPreferencesTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), $"helivms-exportprefs-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_dir);
        _dbPath = Path.Combine(_dir, "index.db");
        _backupPath = Path.Combine(_dir, "settings-backup.json");
        _store = new SqliteStore(_dbPath);
        _store.Initialize();
        _settings = new SettingsRepository(_store);
    }

    public void Dispose()
    {
        _store.Dispose();
        try
        {
            Directory.Delete(_dir, recursive: true);
        }
        catch
        {
            // 暫存目錄清理失敗不影響測試結果。
        }
    }

    [Fact]
    public void 兩個匯出開關預設都開啟()
    {
        Assert.True(ExportPreferences.CommentHeaderEnabled(_settings));
        Assert.True(ExportPreferences.FilenameTimestampEnabled(_settings));
    }

    [Fact]
    public void 匯出開關可關閉與部分更新並存進app_settings()
    {
        ExportPreferences.Save(_settings, commentHeader: false, filenameTimestamp: false);
        Assert.False(ExportPreferences.CommentHeaderEnabled(_settings));
        Assert.False(ExportPreferences.FilenameTimestampEnabled(_settings));
        Assert.Equal("0", _settings.Get("export.comment_header"));
        Assert.Equal("0", _settings.Get("export.filename_timestamp"));

        // null 表示不改：只開回首行註解，時間戳維持關閉。
        ExportPreferences.Save(_settings, commentHeader: true, filenameTimestamp: null);
        Assert.True(ExportPreferences.CommentHeaderEnabled(_settings));
        Assert.False(ExportPreferences.FilenameTimestampEnabled(_settings));
        Assert.Equal("1", _settings.Get("export.comment_header"));
        Assert.Equal("0", _settings.Get("export.filename_timestamp"));
    }

    [Fact]
    public void 首行註解格式與Web一致且含逗號時依RFC4180跳脫()
    {
        var at = new DateTime(2026, 12, 29, 10, 20, 30);

        Assert.Equal("# 匯出時間：2026-12-29 10:20:30", ExportPreferences.CommentLine(at));

        var withParts = ExportPreferences.CommentLine(at, "src-access", "https://x/?a=1,2");
        Assert.StartsWith("\"# 條件：src-access · 連結：https://x/?a=1,2 · 匯出時間：2026-12-29 10:20:30\"", withParts);

        var quoted = ExportPreferences.CommentLine(at, "say \"hi\"");
        Assert.Contains("\"\"hi\"\"", quoted);
    }

    [Fact]
    public void WithCommentHeader依開關加上或略過首行()
    {
        const string csv = "id,name\n1,a\n";
        var at = new DateTime(2026, 12, 29, 10, 20, 30);

        var on = ExportPreferences.WithCommentHeader(_settings, csv, at);
        Assert.Equal("# 匯出時間：2026-12-29 10:20:30\n" + csv, on);

        ExportPreferences.Save(_settings, commentHeader: false, filenameTimestamp: null);
        Assert.Equal(csv, ExportPreferences.WithCommentHeader(_settings, csv, at));
    }

    [Fact]
    public void StampedName依開關加時間戳()
    {
        var at = new DateTime(2026, 12, 29, 10, 20, 30, DateTimeKind.Utc);

        Assert.Equal("audit-20261229102030.csv", ExportPreferences.StampedName(_settings, "audit", at));

        ExportPreferences.Save(_settings, commentHeader: null, filenameTimestamp: false);
        Assert.Equal("audit.csv", ExportPreferences.StampedName(_settings, "audit", at));
    }

    [Fact]
    public void 設定備份清單含app_settings且兩個新鍵會被匯出()
    {
        ExportPreferences.Save(_settings, commentHeader: false, filenameTimestamp: false);

        new SettingsBackupService(_store, "0.1.0-test").ExportTo(_backupPath);
        var json = File.ReadAllText(_backupPath);

        Assert.Contains("\"app_settings\"", json);
        Assert.Contains("export.comment_header", json);
        Assert.Contains("export.filename_timestamp", json);
    }
}
