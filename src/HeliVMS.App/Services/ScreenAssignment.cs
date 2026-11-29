using System.Globalization;
using System.Windows;
using System.Windows.Media;
using HeliVMS.Storage;

namespace HeliVMS.App.Services;

/// <summary>
/// 螢幕指派的設定鍵與解析（QC_UsageHabit Center/Playback/EMap monitor index 對齊）。
/// </summary>
/// <remarks>
/// <para>
/// 值以 <c>primary</c> 表示主螢幕（建議）；其餘以螢幕裝置名稱（<c>\\.\DISPLAYn</c>）
/// 儲存。裝置名稱在同一台機器的拔插週期內通常穩定，且比「第幾個螢幕」更不會因列舉順序
/// 改變而指到錯的螢幕。找不到目標螢幕時一律退回主螢幕——指到不存在螢幕的症狀是視窗開在
/// 可見範圍外，看起來像「按了沒反應」。
/// </para>
/// <para>
/// 放在 App.Services（不是 Shared）：它依賴 <see cref="System.Windows.Forms.Screen"/> 與 WPF
/// 視窗放置；決策本身保持小且可由契約測試釘住。
/// </para>
/// </remarks>
public static class ScreenAssignment
{
    public const string PrimaryValue = "primary";

    public const string CenterKey = "ui.screen.center";
    public const string PlaybackKey = "ui.screen.playback";
    public const string EMapKey = "ui.screen.emap";

    /// <summary>UI 顯示用選項。</summary>
    public sealed record Option(string Value, string Label);

    /// <summary>列出可選螢幕：主螢幕（Recommended）固定第一個，其餘依裝置名稱排序。</summary>
    public static IReadOnlyList<Option> ListOptions()
    {
        var screens = System.Windows.Forms.Screen.AllScreens
            .OrderBy(s => s.DeviceName, StringComparer.OrdinalIgnoreCase)
            .ToList();
        var options = new List<Option>(Math.Max(1, screens.Count));
        var primary = screens.FirstOrDefault(s => s.Primary) ?? screens.FirstOrDefault();
        if (primary is not null)
        {
            options.Add(new Option(PrimaryValue, Localizer.T("Settings.ScreenPrimaryRecommended")));
        }

        var index = 2;
        foreach (var screen in screens)
        {
            if (ReferenceEquals(screen, primary) || screen.Primary)
            {
                continue;
            }

            options.Add(new Option(screen.DeviceName,
                string.Format(CultureInfo.CurrentCulture, Localizer.T("Settings.ScreenNumber"), index)));
            index++;
        }

        if (options.Count == 0)
        {
            options.Add(new Option(PrimaryValue, Localizer.T("Settings.ScreenPrimaryRecommended")));
        }

        return options;
    }

    /// <summary>解析儲存值對應的螢幕；找不到時退回主螢幕。</summary>
    public static System.Windows.Forms.Screen Resolve(string? stored)
    {
        var screens = System.Windows.Forms.Screen.AllScreens;
        var primary = screens.FirstOrDefault(s => s.Primary) ?? screens.FirstOrDefault();
        if (string.IsNullOrWhiteSpace(stored)
            || string.Equals(stored, PrimaryValue, StringComparison.OrdinalIgnoreCase))
        {
            return primary ?? System.Windows.Forms.Screen.PrimaryScreen!;
        }

        return screens.FirstOrDefault(s => string.Equals(s.DeviceName, stored, StringComparison.OrdinalIgnoreCase))
            ?? primary
            ?? System.Windows.Forms.Screen.PrimaryScreen!;
    }

    /// <summary>將視窗放到指定螢幕。最大化的無邊框視窗要先 Normal 再設定工作區再 Maximized。</summary>
    public static void Place(Window window, System.Windows.Forms.Screen screen)
    {
        ArgumentNullException.ThrowIfNull(window);
        ArgumentNullException.ThrowIfNull(screen);

        if (IsOnScreen(window, screen))
        {
            return;
        }

        var area = ToDip(window, screen.WorkingArea);
        var wasMaximized = window.WindowState == WindowState.Maximized;
        if (wasMaximized)
        {
            window.WindowState = WindowState.Normal;
        }

        // WPF 在 Maximized 前需要知道目標位置；Manual 避免 StartupLocation 干擾。
        window.WindowStartupLocation = WindowStartupLocation.Manual;
        window.Left = area.X;
        window.Top = area.Y;
        if (window.ResizeMode != ResizeMode.NoResize || window.WindowStyle != WindowStyle.None)
        {
            window.Width = Math.Max(320, Math.Min(window.Width > 0 ? window.Width : area.Width, area.Width));
            window.Height = Math.Max(240, Math.Min(window.Height > 0 ? window.Height : area.Height, area.Height));
        }
        else
        {
            // 無邊框視窗：先給工作區尺寸，Maximized 會再貼合；避免跨螢幕時沿用舊螢幕尺寸。
            window.Width = area.Width;
            window.Height = area.Height;
        }

        if (wasMaximized)
        {
            window.WindowState = WindowState.Maximized;
        }
    }

    private static Rect ToDip(Visual visual, System.Drawing.Rectangle px)
    {
        try
        {
            var source = PresentationSource.FromVisual(visual);
            if (source?.CompositionTarget is { } target)
            {
                var m = target.TransformFromDevice;
                var topLeft = m.Transform(new Point(px.Left, px.Top));
                var bottomRight = m.Transform(new Point(px.Right, px.Bottom));
                return new Rect(topLeft, bottomRight);
            }

            var dpi = VisualTreeHelper.GetDpi(visual);
            if (dpi.DpiScaleX > 0 && dpi.DpiScaleY > 0)
            {
                return new Rect(
                    px.Left / dpi.DpiScaleX,
                    px.Top / dpi.DpiScaleY,
                    px.Width / dpi.DpiScaleX,
                    px.Height / dpi.DpiScaleY);
            }
        }
        catch
        {
            // DPI 轉換失敗時退回原值；比丟例外讓視窗消失好。
        }

        return new Rect(px.Left, px.Top, px.Width, px.Height);
    }

    private static bool IsOnScreen(Window window, System.Windows.Forms.Screen screen)
    {
        try
        {
            var handle = new System.Windows.Interop.WindowInteropHelper(window).Handle;
            if (handle == IntPtr.Zero)
            {
                return false;
            }

            var current = System.Windows.Forms.Screen.FromHandle(handle);
            return string.Equals(current.DeviceName, screen.DeviceName, StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    /// <summary>依設定鍵讀取並套用到視窗。</summary>
    public static void Apply(Window window, SettingsRepository settings, string key)
    {
        ArgumentNullException.ThrowIfNull(window);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(key);
        Place(window, Resolve(settings.Get(key)));
    }


}
