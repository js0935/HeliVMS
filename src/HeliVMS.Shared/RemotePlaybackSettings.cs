namespace HeliVMS.Shared;

/// <summary>
/// 遠端節點回放設定（§30）：桌面要把回放來源指到另一台 HeliVMS 的 WebApi 時用。
/// </summary>
/// <remarks>
/// 三個鍵都在 <c>app_settings</c>：<c>remote.playback.enabled</c>（<c>1</c>＝啟用）、
/// <c>remote.playback.base_url</c>（例：<c>http://192.168.1.20:5080</c>）、
/// <c>remote.playback.api_key</c>（遠端節點的 API 金鑰，空＝遠端沒開金鑰）。
/// 純函式只負責「網址合不合法」與「快取放哪」，讓 PlaybackWindow 與設定中心用同一份。
/// </remarks>
public static class RemotePlaybackSettings
{
    public const string EnabledKey = "remote.playback.enabled";
    public const string BaseUrlKey = "remote.playback.base_url";
    public const string ApiKeyKey = "remote.playback.api_key";

    /// <summary>解析節點根網址：只收 http／https 的絕對網址，其餘回 null（＝當成沒設定）。</summary>
    public static Uri? BaseUriOf(string? baseUrl)
    {
        if (string.IsNullOrWhiteSpace(baseUrl))
        {
            return null;
        }

        if (!Uri.TryCreate(baseUrl.Trim(), UriKind.Absolute, out var uri))
        {
            return null;
        }

        return uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps ? uri : null;
    }

    /// <summary>片段快取資料夾（放在暫存目錄下，與其他暫存檔同一個根）。</summary>
    public static string CacheRoot(string tempRoot) => Path.Combine(tempRoot, "helivms-remote-playback");

    /// <summary>這個設定組合是否要啟用遠端回放（開關＝1 且網址合法）。</summary>
    public static bool IsActive(string? enabled, string? baseUrl)
        => enabled?.Trim() == "1" && BaseUriOf(baseUrl) is not null;
}
