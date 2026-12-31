namespace HeliVMS.Shared;

/// <summary>
/// 一次視窗夾限的輸入（DIP）：目前尺寸、最小尺寸、位置，以及是否強制置中。
/// </summary>
public readonly record struct WindowFitRequest(
    double Width,
    double Height,
    double MinWidth,
    double MinHeight,
    double Left,
    double Top,
    bool Center = false);

/// <summary>夾進工作區後的尺寸與位置（DIP）。</summary>
public readonly record struct WindowFitResult(
    double Width,
    double Height,
    double MinWidth,
    double MinHeight,
    double Left,
    double Top);

/// <summary>
/// 把視窗尺寸與位置夾進目前螢幕的工作區（純計算）。
/// </summary>
/// <remarks>
/// <para>
/// 為什麼要抽成純函式：WPF 的 <c>SystemParameters.WorkArea</c> 在高 DPI 小螢幕上可能只有
/// 1128×704 DIP，而 <c>AccessWindow.xaml</c> 寫死 1280×820＋<c>CenterOwner</c>，結果視窗兩軸都
/// 超出工作區、標題列被推到畫面外，操作員連關閉或拖回都很難。桌面端沒有 WPF 執行期測試，
/// 所以決策放在這裡，讓超出、小工作區、越界與無效值都能用行為測試釘住。
/// </para>
/// <para>
/// 最小尺寸必須一起夾：只夾 Width／Height 時，<c>MinWidth</c>／<c>MinHeight</c> 仍大於工作區，
/// WPF 會把視窗再撐出畫面。工作區無效（寬高 ≤ 0 或非有限值）時維持原值退回，避免在螢幕尚未
/// 就緒或遠端工作階段回報 0 時算出 NaN／負數造成另一個例外。
/// </para>
/// </remarks>
public static class WindowFitPlanner
{
    /// <summary>
    /// 計算夾進工作區後的尺寸與位置。
    /// </summary>
    /// <param name="workLeft">工作區左邊界（DIP；多螢幕時可能不是 0）。</param>
    /// <param name="workTop">工作區上邊界（DIP）。</param>
    /// <param name="workWidth">工作區寬度（DIP）。</param>
    /// <param name="workHeight">工作區高度（DIP）。</param>
    /// <param name="request">原始視窗尺寸、最小尺寸與位置。</param>
    public static WindowFitResult Fit(
        double workLeft,
        double workTop,
        double workWidth,
        double workHeight,
        WindowFitRequest request)
    {
        var original = new WindowFitResult(
            request.Width,
            request.Height,
            request.MinWidth,
            request.MinHeight,
            request.Left,
            request.Top);

        if (!double.IsFinite(workLeft) || !double.IsFinite(workTop) ||
            !double.IsFinite(workWidth) || !double.IsFinite(workHeight) ||
            workWidth <= 0 || workHeight <= 0 ||
            !double.IsFinite(request.Width) || !double.IsFinite(request.Height) ||
            request.Width <= 0 || request.Height <= 0)
        {
            return original;
        }

        var minWidth = ClampMin(request.MinWidth, workWidth);
        var minHeight = ClampMin(request.MinHeight, workHeight);

        // 先縮 Min 再夾尺寸：工作區比最小尺寸還小時，Min 必須同步縮小，否則 Width 會被 Min
        // 撐回工作區外（WPF 的 MinWidth／MinHeight 優先於 Width／Height）。
        var width = Math.Min(Math.Max(request.Width, minWidth), workWidth);
        var height = Math.Min(Math.Max(request.Height, minHeight), workHeight);

        double left;
        double top;
        if (request.Center || !double.IsFinite(request.Left) || !double.IsFinite(request.Top))
        {
            left = workLeft + ((workWidth - width) / 2);
            top = workTop + ((workHeight - height) / 2);
        }
        else
        {
            left = Math.Clamp(request.Left, workLeft, workLeft + workWidth - width);
            top = Math.Clamp(request.Top, workTop, workTop + workHeight - height);
        }

        return new WindowFitResult(width, height, minWidth, minHeight, left, top);
    }

    private static double ClampMin(double value, double workExtent)
    {
        if (!double.IsFinite(value) || value <= 0)
        {
            return 0;
        }

        return Math.Min(value, workExtent);
    }
}
