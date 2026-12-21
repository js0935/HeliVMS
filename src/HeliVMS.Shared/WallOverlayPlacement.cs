using System.Globalization;

namespace HeliVMS.Shared;

/// <summary>
/// 牆上浮動面板的位置（§28）：拖曳時夾在監看區內，存下來的 "x,y" 讀得回來。
/// </summary>
/// <remarks>
/// 純函式：WPF 的拖曳事件在無頭環境測不到，但「拖出畫面外就再也點不到」這種事
/// 一定要有守門——夾取與解析都在這裡決定，視窗只負責把結果套成 Margin。
/// </remarks>
public static class WallOverlayPlacement
{
    /// <summary>
    /// 把面板左上角夾在 <c>[0, 區域寬 − 面板寬]</c> × <c>[0, 區域高 − 面板高]</c> 內。
    /// </summary>
    /// <remarks>
    /// 區域比面板還小時上限為 0（貼左上角），不是負值——負值會讓面板跑到區域外面。
    /// </remarks>
    public static (double X, double Y) Clamp(
        double x,
        double y,
        double panelWidth,
        double panelHeight,
        double areaWidth,
        double areaHeight)
    {
        var maxX = Math.Max(0, areaWidth - panelWidth);
        var maxY = Math.Max(0, areaHeight - panelHeight);
        return (
            double.IsFinite(x) ? Math.Clamp(x, 0, maxX) : 0,
            double.IsFinite(y) ? Math.Clamp(y, 0, maxY) : 0);
    }

    /// <summary>解析存下來的 <c>"x,y"</c>；空白、格式不對、非有限值一律回 null（＝用預設位置）。</summary>
    public static (double X, double Y)? Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        var parts = text.Split(',', StringSplitOptions.TrimEntries);
        if (parts.Length != 2)
        {
            return null;
        }

        if (!double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var x)
            || !double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var y)
            || !double.IsFinite(x) || !double.IsFinite(y))
        {
            return null;
        }

        return (x, y);
    }

    /// <summary>存檔字串（固定文化，小數點後最多一位——螢幕座標不需要更細）。</summary>
    public static string Format(double x, double y)
        => string.Create(CultureInfo.InvariantCulture, $"{x:0.#},{y:0.#}");
}
