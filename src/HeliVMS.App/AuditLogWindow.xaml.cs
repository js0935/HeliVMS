using System.Globalization;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using HeliVMS.Alarms;
using HeliVMS.App.Services;
using HeliVMS.Storage;

namespace HeliVMS.App;

/// <summary>
/// 稽核日誌瀏覽視窗（M109，§14.1）：依類別／操作者／動作／時間範圍查詢「誰、何時、做了什麼」，可匯出 CSV。
///
/// <para>
/// 稽核日誌是資安治理的證據，桌面端原本完全沒有瀏覽入口（只有寫入面由裝置異動帶入）。
/// 匯出與 WebApi 的 <c>/api/audit/export.csv</c> 共用 <see cref="AuditLogCsv"/>，兩份輸出逐位元相同，
/// 才能互相對帳；匯出時套用目前篩選但不套用畫面的筆數上限，避免只匯出看得到的那一頁。
/// </para>
/// </summary>
public partial class AuditLogWindow : Window
{
    private readonly string _dataRoot;
    private readonly AuditLogRepository _audit;
    private readonly SettingsRepository _settings;
    private IReadOnlyList<AuditLogEntry> _rows = [];

    /// <summary>類別選單：第一項「全部」對應 null，其餘為 <see cref="AuditCategories"/> 的常數值。</summary>
    private static readonly (string LabelKey, string? Value)[] Categories =
    [
        ("Audit.CatAll", null),
        ("Audit.CatAuth", AuditCategories.Auth),
        ("Audit.CatConfig", AuditCategories.Config),
        ("Audit.CatExport", AuditCategories.Export),
        ("Audit.CatEvidence", AuditCategories.Evidence),
        ("Audit.CatShare", AuditCategories.Share),
        ("Audit.CatRetention", AuditCategories.Retention),
        ("Audit.CatLegalHold", AuditCategories.LegalHold),
        ("Audit.CatLicense", AuditCategories.License),
        ("Audit.CatRecording", AuditCategories.Recording),
        ("Audit.CatAccess", AuditCategories.Access),
        ("Audit.CatAlarm", AuditCategories.Alarm),
    ];

    /// <summary>稽核清單顯示列（時間已轉本地時區）。</summary>
    private sealed record AuditRow(string Time, string Category, string Action, string Actor, string Target, string Detail);

    public AuditLogWindow(SqliteStore store, string dataRoot)
    {
        _dataRoot = dataRoot;
        _audit = new AuditLogRepository(store);
        _settings = new SettingsRepository(store);
        InitializeComponent();
        ApplyI18n();

        AuditCategoryCombo.ItemsSource = Categories
            .Select(c => new ComboBoxItem { Content = Localizer.T(c.LabelKey), Tag = c.Value })
            .ToArray();
        AuditCategoryCombo.SelectedIndex = 0;
        AuditLimitCombo.ItemsSource = new[] { 100, 200, 500 };
        AuditLimitCombo.SelectedIndex = 0;

        Query();
    }

    /// <summary>依現況語言套用標題、篩選標籤與欄位文字。</summary>
    private void ApplyI18n()
    {
        Title = Localizer.T("Audit.Title");
        AuditHeadingText.Text = Localizer.T("Audit.Heading");
        AuditCategoryLabel.Text = Localizer.T("Audit.Category");
        AuditActorLabel.Text = Localizer.T("Audit.Actor");
        AuditActorBox.ToolTip = Localizer.T("Audit.ActorTip");
        AuditActionLabel.Text = Localizer.T("Audit.Action");
        AuditActionBox.ToolTip = Localizer.T("Audit.ActionTip");
        AuditFromLabel.Text = Localizer.T("Audit.From");
        AuditToLabel.Text = Localizer.T("Audit.To");
        AuditLimitLabel.Text = Localizer.T("Audit.Limit");
        AuditQueryButton.Content = Localizer.T("Audit.Query");
        AuditQueryButton.ToolTip = Localizer.T("Audit.QueryTip");
        AuditExportButton.Content = Localizer.T("Audit.Export");
        AuditExportButton.ToolTip = Localizer.T("Audit.ExportTip");

        if (AuditList.View is GridView grid && grid.Columns.Count >= 6)
        {
            grid.Columns[0].Header = Localizer.T("Audit.ColTime");
            grid.Columns[1].Header = Localizer.T("Audit.ColCategory");
            grid.Columns[2].Header = Localizer.T("Audit.ColAction");
            grid.Columns[3].Header = Localizer.T("Audit.ColActor");
            grid.Columns[4].Header = Localizer.T("Audit.ColTarget");
            grid.Columns[5].Header = Localizer.T("Audit.ColDetail");
        }
    }

    private void OnQueryClicked(object sender, RoutedEventArgs e) => Query();

    private void Query()
    {
        try
        {
            var from = FromUtc();
            var to = ToUtc();
            if (from is { } f && to is { } t && f >= t)
            {
                AuditStatusText.Text = Localizer.T("Audit.RangeInvalid");
                return;
            }

            var limit = AuditLimitCombo.SelectedItem is int n ? n : 100;
            var q = BuildQuery(limit);

            _rows = _audit.List(q);
            var total = _audit.Count(q);
            AuditList.ItemsSource = _rows.Select(ToRow).ToList();
            AuditStatusText.Text = string.Format(
                CultureInfo.InvariantCulture, Localizer.T("Audit.Shown"), _rows.Count, total);
        }
        catch (Exception ex)
        {
            AuditStatusText.Text = string.Format(
                CultureInfo.InvariantCulture, Localizer.T("Audit.QueryFailed"), ex.Message);
        }
    }

    private void OnExportClicked(object sender, RoutedEventArgs e)
    {
        try
        {
            var from = FromUtc();
            var to = ToUtc();
            if (from is { } f && to is { } t && f >= t)
            {
                AuditStatusText.Text = Localizer.T("Audit.RangeInvalid");
                return;
            }

            // 匯出套用同一組篩選，但不受畫面筆數上限限制（稽核證據不該只截到第一頁）。
            var rows = _audit.List(BuildQuery(limit: 0));
            if (rows.Count == 0)
            {
                AuditStatusText.Text = Localizer.T("Audit.NoData");
                return;
            }

            var dir = Path.Combine(_dataRoot, "audit");
            Directory.CreateDirectory(dir);
            var path = Path.Combine(dir, ExportPreferences.StampedName(_settings, "audit", DateTime.UtcNow));
            var csv = ExportPreferences.WithCommentHeader(_settings, AuditLogCsv.Render(rows));
            File.WriteAllText(path, csv, new UTF8Encoding(true)); // UTF-8 BOM（Excel 相容）

            AuditStatusText.Text = string.Format(
                CultureInfo.InvariantCulture, Localizer.T("Audit.Exported"), rows.Count, path);
        }
        catch (Exception ex)
        {
            AuditStatusText.Text = string.Format(
                CultureInfo.InvariantCulture, Localizer.T("Audit.ExportFailed"), ex.Message);
        }
    }

    private AuditLogQuery BuildQuery(int limit) => new()
    {
        Category = SelectedCategory(),
        Actor = Trimmed(AuditActorBox),
        Action = Trimmed(AuditActionBox),
        FromUtc = FromUtc(),
        ToUtc = ToUtc(),
        Limit = limit,
    };

    private static AuditRow ToRow(AuditLogEntry e) => new(
        e.OccurredAtUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
        CategoryLabel(e.Category),
        ActionLabel(e.Action),
        e.Actor,
        TargetLabel(e.TargetType, e.TargetId),
        DetailLabel(e.Detail));

    /// <summary>§472 稽核類別代碼（auth／config／access…）→ 現況語言標籤；未列者逐段翻譯，再不行原樣。</summary>
    private static string CategoryLabel(string category)
    {
        foreach (var (labelKey, value) in Categories)
        {
            if (value is not null && string.Equals(value, category, StringComparison.OrdinalIgnoreCase))
            {
                return Localizer.T(labelKey);
            }
        }

        return IdentifierText.Label(Localizer.Lang, category);
    }

    /// <summary>§472 稽核動作代碼（recording.start／settings.set…）逐段翻譯，認不出原樣顯示。</summary>
    private static string ActionLabel(string action) => IdentifierText.Label(Localizer.Lang, action);

    /// <summary>§472 目標類型（channel／device／access_card…）逐段翻譯並保留 #id。</summary>
    private static string TargetLabel(string? targetType, long? targetId)
    {
        if (string.IsNullOrEmpty(targetType))
        {
            return string.Empty;
        }

        var label = IdentifierText.Label(Localizer.Lang, targetType);
        return targetId is { } id ? $"{label}#{id}" : label;
    }

    /// <summary>§472 稽核詳情走事件中心的詳情在地化（錄影閘門／設定鍵／key=value…），認不出原樣顯示。</summary>
    private static string DetailLabel(string? detail)
        => string.IsNullOrEmpty(detail) ? string.Empty : EventDetailText.Format(Localizer.Lang, detail);

    private string? SelectedCategory() =>
        AuditCategoryCombo.SelectedItem is ComboBoxItem { Tag: string value } && value.Length > 0 ? value : null;

    private static string? Trimmed(TextBox box) =>
        box.Text.Trim().Length > 0 ? box.Text.Trim() : null;

    private DateTime? FromUtc() =>
        AuditFromDate.SelectedDate is { } d
            ? DateTime.SpecifyKind(d.Date, DateTimeKind.Local).ToUniversalTime()
            : null;

    /// <summary>「迄」含當日：換算為隔日 00:00 的 UTC 右開邊界（查詢為左閉右開）。</summary>
    private DateTime? ToUtc() =>
        AuditToDate.SelectedDate is { } d
            ? DateTime.SpecifyKind(d.Date.AddDays(1), DateTimeKind.Local).ToUniversalTime()
            : null;
}
