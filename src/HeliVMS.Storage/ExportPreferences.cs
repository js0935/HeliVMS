using System.Globalization;

namespace HeliVMS.Storage;

/// <summary>
/// 匯出偏好（§316）：Web 與桌面共用的兩個開關，存在 <c>app_settings</c>。
/// <c>export.comment_header</c>＝CSV 首行註解（連結與匯出時間）；<c>export.filename_timestamp</c>＝匯出檔名加時間戳。
/// 未設定時兩者預設開啟（與 Web 端 localStorage 預設一致）。
/// </summary>
public static class ExportPreferences
{
    public const string CommentHeaderKey = "export.comment_header";
    public const string FilenameTimestampKey = "export.filename_timestamp";

    /// <summary>是否輸出 CSV 首行註解（未設定或非 "0" 即開啟）。</summary>
    public static bool CommentHeaderEnabled(SettingsRepository settings)
        => settings.Get(CommentHeaderKey) != "0";

    /// <summary>是否在匯出檔名加上時間戳（未設定或非 "0" 即開啟）。</summary>
    public static bool FilenameTimestampEnabled(SettingsRepository settings)
        => settings.Get(FilenameTimestampKey) != "0";

    /// <summary>寫入兩個開關（true→"1"、false→"0"；null 表示不改）。</summary>
    public static void Save(SettingsRepository settings, bool? commentHeader, bool? filenameTimestamp)
    {
        if (commentHeader is bool comment)
        {
            settings.Set(CommentHeaderKey, comment ? "1" : "0");
        }

        if (filenameTimestamp is bool timestamp)
        {
            settings.Set(FilenameTimestampKey, timestamp ? "1" : "0");
        }
    }

    /// <summary>
    /// CSV 首行註解（§316）：<c># 條件：… · 連結：… · 匯出時間：…</c>（條件與連結可省略），
    /// 整行依 RFC 4180 跳脫（<see cref="AuditLogCsv.Escape"/>），與 Web 端格式一致。
    /// </summary>
    public static string CommentLine(DateTime exportedAtLocal, string? summary = null, string? link = null)
    {
        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(summary))
        {
            parts.Add($"條件：{summary}");
        }

        if (!string.IsNullOrWhiteSpace(link))
        {
            parts.Add($"連結：{link}");
        }

        parts.Add("匯出時間：" + exportedAtLocal.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture));
        return AuditLogCsv.Escape("# " + string.Join(" · ", parts));
    }

    /// <summary>依開關決定是否在 CSV 內容前加首行註解（§316）。</summary>
    public static string WithCommentHeader(
        SettingsRepository settings,
        string csv,
        DateTime? exportedAtLocal = null,
        string? summary = null,
        string? link = null)
    {
        if (!CommentHeaderEnabled(settings))
        {
            return csv;
        }

        var at = exportedAtLocal ?? DateTime.Now;
        return CommentLine(at, summary, link) + "\n" + csv;
    }

    /// <summary>
    /// 依開關決定匯出檔名（§316）：開啟時在基底名後接 <c>yyyyMMddHHmmss</c> 再加副檔名，
    /// 關閉時只留基底名與副檔名。
    /// </summary>
    public static string StampedName(
        SettingsRepository settings,
        string baseName,
        DateTime utcNow,
        string extension = ".csv")
        => FilenameTimestampEnabled(settings)
            ? baseName + "-" + utcNow.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture) + extension
            : baseName + extension;
}
