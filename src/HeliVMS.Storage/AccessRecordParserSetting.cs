namespace HeliVMS.Storage;

/// <summary>
/// 刷卡記錄解析器設定（§108）：<c>access.record_parser</c>＝<c>raw</c>（預設，只保留原始字串）
/// 或 <c>structured</c>（使用 §106 的 <c>PongeeRecordParser</c> 骨架）。
/// 值不認得時一律退回 <c>raw</c>，避免打錯字就讓行為變了。
/// </summary>
public static class AccessRecordParserSetting
{
    public const string Key = "access.record_parser";
    public const string Raw = "raw";
    public const string Structured = "structured";

    /// <summary>正規化設定值：只認 <c>structured</c>（大小寫不拘），其餘一律 <c>raw</c>。</summary>
    public static string Normalize(string? value)
        => string.Equals(value?.Trim(), Structured, StringComparison.OrdinalIgnoreCase) ? Structured : Raw;

    /// <summary>是否使用結構化解析器。</summary>
    public static bool IsStructured(string? value) => Normalize(value) == Structured;
}
