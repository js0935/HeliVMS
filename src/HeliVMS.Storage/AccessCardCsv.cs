using System.Globalization;

namespace HeliVMS.Storage;

/// <summary>CSV 匯入的一列卡號（§171）：已解析與驗證通過、可直接送進 <see cref="AccessCardRepository.Add"/>。</summary>
public sealed record AccessCardCsvRow(
    int Line,
    string CardNo,
    string Name,
    DateTime? ValidFromUtc,
    DateTime? ValidToUtc,
    bool Enabled);

/// <summary>CSV 匯入時某一列的錯誤（§171）：行號（1 起算）、卡號（可空）與原因。</summary>
public sealed record AccessCardCsvError(int Line, string CardNo, string Error);

/// <summary>CSV 解析結果（§171）：可匯入的列、錯誤列，以及是否因超過上限而截斷。</summary>
public sealed record AccessCardCsvParseResult(
    IReadOnlyList<AccessCardCsvRow> Rows,
    IReadOnlyList<AccessCardCsvError> Errors,
    bool TooManyRows);

/// <summary>
/// 卡號批次匯入的 CSV 解析（§171，純函式）。格式：<c>卡號,姓名,有效起,有效迄,啟用</c>，
/// 每行一筆；可含表頭（第一欄為 卡號／cardNo／card_no，不分大小寫）、<c>#</c> 開頭註解與空行；
/// 欄位可用雙引號包住（內含逗號以 <c>""</c> 跳脫）。
/// <para>
/// 有效起迄接受 <c>yyyy-MM-dd</c> 或一般日期字串（視為 UTC）；空＝不設限。
/// 啟用：空＝啟用；<c>1/true/yes/y/是/啟用</c> 為啟用、<c>0/false/no/n/否/停用</c> 為停用，其餘算錯誤。
/// 上限 <see cref="MaxRows"/> 列資料與 <see cref="MaxChars"/> 字元（避免超大輸入）。
/// </para>
/// </summary>
public static class AccessCardCsv
{
    /// <summary>一次匯入最多幾列資料（§171）。</summary>
    public const int MaxRows = 1000;

    /// <summary>CSV 文字長度上限（§171）。</summary>
    public const int MaxChars = 200_000;

    private static readonly string[] HeaderFirstFields = ["卡號", "cardno", "card_no"];

    /// <summary>解析 CSV 文字；不丟例外，錯誤逐列收集。</summary>
    public static AccessCardCsvParseResult Parse(string? csv)
    {
        var rows = new List<AccessCardCsvRow>();
        var errors = new List<AccessCardCsvError>();
        var tooMany = false;
        if (string.IsNullOrWhiteSpace(csv))
        {
            return new AccessCardCsvParseResult(rows, errors, false);
        }

        var lines = csv.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        var seenHeader = false;
        var dataCount = 0;
        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i].Trim();
            var lineNo = i + 1;
            if (line.Length == 0 || line.StartsWith('#'))
            {
                continue;
            }

            var fields = SplitFields(line);
            if (!seenHeader)
            {
                seenHeader = true;
                var first = fields.Count > 0 ? fields[0].Trim() : string.Empty;
                if (HeaderFirstFields.Any(h => string.Equals(h, first, StringComparison.OrdinalIgnoreCase)))
                {
                    continue;
                }
            }

            if (dataCount >= MaxRows)
            {
                tooMany = true;
                break;
            }

            dataCount++;
            ParseLine(lineNo, fields, rows, errors);
        }

        return new AccessCardCsvParseResult(rows, errors, tooMany);
    }

    private static void ParseLine(int lineNo, List<string> fields, List<AccessCardCsvRow> rows, List<AccessCardCsvError> errors)
    {
        var cardNo = fields.Count > 0 ? fields[0].Trim() : string.Empty;
        if (cardNo.Length == 0)
        {
            errors.Add(new AccessCardCsvError(lineNo, string.Empty, "卡號不能是空白"));
            return;
        }

        if (fields.Count > 5)
        {
            errors.Add(new AccessCardCsvError(lineNo, cardNo, "欄位數超過 5 欄"));
            return;
        }

        var name = fields.Count > 1 ? fields[1].Trim() : string.Empty;
        if (!TryParseDate(fields.Count > 2 ? fields[2].Trim() : string.Empty, out var from, out var fromError))
        {
            errors.Add(new AccessCardCsvError(lineNo, cardNo, fromError));
            return;
        }

        if (!TryParseDate(fields.Count > 3 ? fields[3].Trim() : string.Empty, out var to, out var toError))
        {
            errors.Add(new AccessCardCsvError(lineNo, cardNo, toError));
            return;
        }

        if (from is { } f && to is { } t && t < f)
        {
            errors.Add(new AccessCardCsvError(lineNo, cardNo, "有效迄日不能早於有效起日"));
            return;
        }

        var enabledText = fields.Count > 4 ? fields[4].Trim() : string.Empty;
        bool enabled;
        if (enabledText.Length == 0)
        {
            enabled = true;
        }
        else
        {
            var normalized = enabledText.ToLowerInvariant();
            if (normalized is "1" or "true" or "yes" or "y" or "是" or "啟用")
            {
                enabled = true;
            }
            else if (normalized is "0" or "false" or "no" or "n" or "否" or "停用")
            {
                enabled = false;
            }
            else
            {
                errors.Add(new AccessCardCsvError(lineNo, cardNo, "啟用欄位須為 1／0（或 true／false）"));
                return;
            }
        }

        rows.Add(new AccessCardCsvRow(lineNo, cardNo, name, from, to, enabled));
    }

    private static bool TryParseDate(string text, out DateTime? value, out string error)
    {
        value = null;
        error = string.Empty;
        if (text.Length == 0)
        {
            return true;
        }

        if (DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var parsed))
        {
            value = parsed;
            return true;
        }

        error = "日期格式不正確（請用 yyyy-MM-dd）";
        return false;
    }

    /// <summary>以逗號切欄（支援雙引號與 <c>""</c> 跳脫）；不做型別轉換。</summary>
    private static List<string> SplitFields(string line)
    {
        var fields = new List<string>();
        var current = new System.Text.StringBuilder();
        var inQuotes = false;
        for (var i = 0; i < line.Length; i++)
        {
            var c = line[i];
            if (inQuotes)
            {
                if (c == '"')
                {
                    if (i + 1 < line.Length && line[i + 1] == '"')
                    {
                        current.Append('"');
                        i++;
                    }
                    else
                    {
                        inQuotes = false;
                    }
                }
                else
                {
                    current.Append(c);
                }
            }
            else if (c == '"')
            {
                inQuotes = true;
            }
            else if (c == ',')
            {
                fields.Add(current.ToString());
                current.Clear();
            }
            else
            {
                current.Append(c);
            }
        }

        fields.Add(current.ToString());
        return fields;
    }
}
