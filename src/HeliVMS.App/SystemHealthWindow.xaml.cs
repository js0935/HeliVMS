using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using HeliVMS.Alarms;
using HeliVMS.App.Services;
using HeliVMS.Storage;

namespace HeliVMS.App;

/// <summary>
/// 系統健康視窗（M147，§14.7 #2）：把 <see cref="SystemMetricsService"/> 的本機計數器
/// 拉到桌面顯示。Web 早就有 /api/system-metrics，桌面先前完全看不到這些數字。
/// </summary>
public partial class SystemHealthWindow : Window
{
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(5) };
    private readonly SystemHealthDiagnosticsService? _diagnostics;

    public SystemHealthWindow(SqliteStore? store = null)
    {
        _diagnostics = store is null ? null : new SystemHealthDiagnosticsService(store);
        InitializeComponent();
        ApplyI18n();
        Refresh();
        _timer.Tick += (_, _) => Refresh();
        _timer.Start();
        Closed += (_, _) => _timer.Stop();
    }

    private void OnCloseClicked(object sender, RoutedEventArgs e) => Close();
    private void OnRefreshClicked(object sender, RoutedEventArgs e) => Refresh();

    /// <summary>依現況語言套用標題、欄位與按鈕文字（M57）。</summary>
    private void ApplyI18n()
    {
        Title = Localizer.T("Health.Title");
        HeadingText.Text = Localizer.T("Health.Heading");
        HealthRefreshButton.Content = Localizer.T("Health.Refresh");
        TrendLabel.Text = Localizer.T("Health.Trend");

        if (HealthDiskList.View is GridView grid && grid.Columns.Count >= 5)
        {
            grid.Columns[0].Header = Localizer.T("Health.ColDisk");
            grid.Columns[1].Header = Localizer.T("Health.ColTotal");
            grid.Columns[2].Header = Localizer.T("Health.ColFree");
            grid.Columns[3].Header = Localizer.T("Health.ColFreePercent");
            grid.Columns[4].Header = Localizer.T("Health.ColFormat");
        }
    }

    /// <summary>
    /// 每次 Capture() 也會把量測點推進趨勢佇列，所以定時呼叫本身就是在累積 60 分鐘歷史；
    /// 只按一次「立即更新」不會有趨勢，這是預期行為。
    /// </summary>
    private void Refresh()
    {
        try
        {
            var s = SystemMetricsService.Capture();
            HealthSummaryText.Text = string.Format(
                CultureInfo.InvariantCulture,
                Localizer.T("Health.Summary"),
                s.CapturedAtUtc,
                s.UptimeMinutes,
                s.WorkingSetMb,
                s.ManagedHeapMb,
                s.CpuPercent.ToString("0.#", CultureInfo.InvariantCulture));

            // §13-2 行程治理：彙總所有 ffmpeg 子行程（解碼／錄影／發佈），逾量時加註警語。
            HealthFfmpegText.Text = string.Format(
                CultureInfo.InvariantCulture,
                Localizer.T("Health.Ffmpeg"),
                s.FfmpegRunning,
                s.FfmpegDecode,
                s.FfmpegRecord,
                s.FfmpegPublish,
                s.FfmpegPeakConcurrent,
                s.FfmpegTotalStarted,
                s.FfmpegTotalFailed)
                + (s.FfmpegOverCapacity ? Localizer.T("Health.FfmpegOver") : string.Empty);

            HealthDiskList.ItemsSource = s.Disks
                .Select(d => new
                {
                    Name = d.Name,
                    Total = $"{d.TotalMb / 1024d:0.#} GB",
                    Free = $"{d.FreeMb / 1024d:0.#} GB",
                    FreePercent = d.TotalMb > 0 ? $"{100.0 * d.FreeMb / d.TotalMb:0.#}%" : "-",
                    Format = d.Format,
                })
                .ToList();

            RefreshDiagnostics();
            RenderTrend(SystemMetricsService.CaptureHistory());
            HealthStatusText.Text = string.Format(
                CultureInfo.InvariantCulture,
                Localizer.T("Health.Updated"),
                DateTime.Now.ToString("HH:mm:ss", CultureInfo.InvariantCulture));
        }
        catch (Exception ex)
        {
            HealthStatusText.Text = string.Format(
                CultureInfo.InvariantCulture, Localizer.T("Health.Failed"), ex.Message);
        }
    }

    /// <summary>
    /// 健康診斷（§348）：與 Web /api/health 一致，顯示 DB 大小、磁碟剩餘、錄影保留與最近錯誤事件。
    /// 未注入 SqliteStore 時（例如測試直接 new）顯示未提供連線的提示，不影響既有量測。
    /// </summary>
    /// <summary>§472 優先序代碼（low／normal／high／critical）在地化。</summary>
    private static string PriorityLabel(string priority)
        => AlarmPriority.IsValid(priority) ? Localizer.T("AlarmPriority." + priority) : priority;

    private void RefreshDiagnostics()
    {
        if (_diagnostics is null)
        {
            HealthDiagnosticsText.Text = Localizer.T("Health.DiagnosticsUnavailable");
            return;
        }

        try
        {
            var r = _diagnostics.GetReport();
            var summary = string.Format(
                CultureInfo.InvariantCulture,
                Localizer.T("Health.Diagnostics"),
                (r.DatabaseBytes / (1024d * 1024d)).ToString("0.#", CultureInfo.InvariantCulture),
                (r.Disk.FreeBytes / (1024d * 1024d * 1024d)).ToString("0.##", CultureInfo.InvariantCulture),
                r.Disk.FreePercent.ToString("0.#", CultureInfo.InvariantCulture),
                (r.Recording.RecordingsBytes / (1024d * 1024d * 1024d)).ToString("0.##", CultureInfo.InvariantCulture),
                r.Recording.RecordingsFiles.ToString(CultureInfo.InvariantCulture),
                r.Recording.FinalSegments.ToString(CultureInfo.InvariantCulture),
                r.RecentErrors.Count.ToString(CultureInfo.InvariantCulture));

            if (r.RecentErrors.Count == 0)
            {
                HealthDiagnosticsText.Text = summary + "\n" + Localizer.T("Health.DiagnosticsNone");
                return;
            }

            var lines = r.RecentErrors
                .Take(3)
                .Select(e => string.Format(
                    CultureInfo.InvariantCulture,
                    Localizer.T("Health.DiagnosticsError"),
                    e.OccurredAtUtc.ToLocalTime().ToString("MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
                    EventTypeText.Label(e.EventType),
                    string.IsNullOrWhiteSpace(e.Priority) ? "-" : PriorityLabel(e.Priority),
                    string.IsNullOrEmpty(e.Detail) ? string.Empty : EventDetailText.Format(Localizer.Lang, e.Detail)));
            HealthDiagnosticsText.Text = summary + "\n" + string.Join("\n", lines);
        }
        catch (Exception ex)
        {
            HealthDiagnosticsText.Text = string.Format(
                CultureInfo.InvariantCulture,
                Localizer.T("Health.DiagnosticsFailed"),
                ex.Message);
        }
    }

    /// <summary>把記憶體工作集趨勢畫成折線；點數不足或版面未量測時直接略過。</summary>
    private void RenderTrend(IReadOnlyList<SystemMetricsService.SystemMetricsTrendPoint> points)
    {
        HealthTrendCanvas.Children.Clear();
        var w = HealthTrendCanvas.ActualWidth;
        var h = HealthTrendCanvas.ActualHeight;
        if (points.Count < 2 || w <= 1 || h <= 1)
        {
            return;
        }

        var max = Math.Max(0.001, points.Max(p => p.WorkingSetGb));
        var line = new Polyline { Stroke = Brushes.DeepSkyBlue, StrokeThickness = 1.5 };
        for (var i = 0; i < points.Count; i++)
        {
            var x = w * i / (points.Count - 1);
            var y = h - (h - 8) * (points[i].WorkingSetGb / max) - 4;
            line.Points.Add(new Point(x, y));
        }

        HealthTrendCanvas.Children.Add(line);
    }
}
