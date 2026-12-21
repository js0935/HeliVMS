namespace HeliVMS.Shared;

/// <summary>
/// 監看牆桌布（QCV8001「每螢幕桌布」的最小實作）：設定鍵 <c>wall.wallpaper</c> 指向的圖檔。
/// </summary>
/// <remarks>
/// 純函式：只決定「這個路徑能不能當桌布」，WPF 的載入與鋪圖在桌面端。
/// 路徑空白、檔案不存在、副檔名不是 WPF 解碼器認得的圖檔一律回 null（退回原本的深色底）——
/// 桌布是裝飾，壞掉不該讓監看牆開不起來，也不該留下半套狀態。
/// </remarks>
public static class WallWallpaper
{
    /// <summary>設定鍵。</summary>
    public const string SettingKey = "wall.wallpaper";

    /// <summary>第 <paramref name="index"/> 面鏡像牆的桌布覆寫鍵（<c>wall.wallpaper.&lt;index&gt;</c>）；空白＝跟隨主牆。</summary>
    public static string MirrorKey(int index) => $"{SettingKey}.{index}";

    /// <summary>鏡像牆要用哪一個路徑：有覆寫就用覆寫，空白就沿用主牆的設定。</summary>
    public static string? Choose(string? mirrorPath, string? mainPath)
        => string.IsNullOrWhiteSpace(mirrorPath) ? mainPath : mirrorPath;

    private static readonly string[] AllowedExtensions =
        [".png", ".jpg", ".jpeg", ".bmp", ".gif", ".tif", ".tiff"];

    /// <summary>可用作桌布的圖檔路徑（正規化後的原字串）；不能用回 null。</summary>
    public static string? Resolve(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }

        var trimmed = path.Trim();
        string full;
        try
        {
            if (!File.Exists(trimmed))
            {
                return null;
            }

            full = Path.GetFullPath(trimmed);
        }
        catch (Exception)
        {
            // 非法字元、過長路徑、權限不足：都當成沒有桌布。
            return null;
        }

        var extension = Path.GetExtension(full);
        return AllowedExtensions.Contains(extension, StringComparer.OrdinalIgnoreCase) ? full : null;
    }
}
