namespace HeliVMS.Storage;

/// <summary>
/// 門禁文字欄位的長度上限（§138）。API 與桌面共用同一條規則：超過就丟
/// <see cref="ArgumentException"/>（Web 端轉 400），避免把幾 MB 的字串塞進 SQLite 與稽核日誌。
/// </summary>
public static class AccessLimits
{
    /// <summary>名稱類欄位（控制器／門／時段群組／時區／卡號持有人）的上限。</summary>
    public const int MaxNameLength = 200;

    /// <summary>卡號上限（真機卡號是 8–10 位十進位，留餘裕給 Wiegand 26/34 的十六進位寫法）。</summary>
    public const int MaxCardNoLength = 64;

    /// <summary>控制器位址（IP／主機名）上限。</summary>
    public const int MaxHostLength = 255;

    /// <summary>檢查長度並回傳去空白後的字串；超過上限丟 <see cref="ArgumentException"/>。</summary>
    public static string CheckLength(string? value, int maxLength, string fieldName)
    {
        var trimmed = (value ?? string.Empty).Trim();
        if (trimmed.Length > maxLength)
        {
            throw new ArgumentException($"{fieldName}長度不可超過 {maxLength} 個字元。", fieldName);
        }

        return trimmed;
    }
}
