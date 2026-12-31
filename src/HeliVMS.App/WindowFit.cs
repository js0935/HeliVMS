using System.Windows;
using HeliVMS.Shared;

namespace HeliVMS.App;

/// <summary>
/// 把視窗夾進目前螢幕的工作區（§404）。
/// </summary>
/// <remarks>
/// 純計算在 <see cref="WindowFitPlanner"/>（可行為測試），這裡只負責讀 WPF 的
/// <see cref="SystemParameters.WorkArea"/> 並把結果套回視窗。高 DPI 小螢幕上，XAML 寫死的
/// Width／Height（例如 AccessWindow 的 1280×820）會大於工作區；搭配 CenterOwner 時標題列
/// 被推到畫面外，視窗反而無法關閉或移回。
/// </remarks>
public static class WindowFit
{
    /// <summary>
    /// 把固定尺寸視窗夾進工作區並置中。非 Normal、非手動尺寸或寬高非有限值的視窗直接略過。
    /// </summary>
    public static void ClampToWorkArea(Window window)
    {
        if (window.WindowState != WindowState.Normal ||
            window.SizeToContent != SizeToContent.Manual ||
            !double.IsFinite(window.Width) ||
            !double.IsFinite(window.Height))
        {
            return;
        }

        var work = SystemParameters.WorkArea;
        var minWidth = double.IsNaN(window.MinWidth) ? 0 : window.MinWidth;
        var minHeight = double.IsNaN(window.MinHeight) ? 0 : window.MinHeight;

        var fitted = WindowFitPlanner.Fit(
            work.Left,
            work.Top,
            work.Width,
            work.Height,
            new WindowFitRequest(
                window.Width,
                window.Height,
                minWidth,
                minHeight,
                window.Left,
                window.Top,
                Center: true));

        // WPF 的 MinWidth／MinHeight 會把 Width／Height 撐回去，所以先寫 Min 再寫尺寸。
        window.MinWidth = fitted.MinWidth;
        window.MinHeight = fitted.MinHeight;
        window.Width = fitted.Width;
        window.Height = fitted.Height;

        // XAML 原本是 CenterOwner：保留了它，Show() 時 WPF 會再用 Owner 的中心重算位置，
        // 可能把視窗推回工作區外；這裡既然已算好工作區內的位置，就必須改成 Manual 才生效。
        window.WindowStartupLocation = WindowStartupLocation.Manual;
        window.Left = fitted.Left;
        window.Top = fitted.Top;
    }
}
