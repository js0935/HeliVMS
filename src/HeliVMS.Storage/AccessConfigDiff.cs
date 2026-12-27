using System.Text.Json;

namespace HeliVMS.Storage;

/// <summary>一份備份差異中被修改的列（§270）：主鍵值與被改動的欄位名。</summary>
public sealed record AccessConfigDiffRow(string Key, IReadOnlyList<string> ChangedColumns);

/// <summary>單一資料表的差異（§270）：新增列的主鍵、被修改的列、被刪除列的主鍵。</summary>
public sealed record AccessConfigDiffTable(
    string Table,
    IReadOnlyList<string> Added,
    IReadOnlyList<AccessConfigDiffRow> Modified,
    IReadOnlyList<string> Removed)
{
    /// <summary>這張表有沒有差異。</summary>
    public bool HasChanges => Added.Count > 0 || Modified.Count > 0 || Removed.Count > 0;
}

/// <summary>兩份門禁設定備份的差異報告（§270）：只列出有差異的資料表。</summary>
public sealed record AccessConfigDiffReport(
    string From,
    string To,
    IReadOnlyList<AccessConfigDiffTable> Tables)
{
    public int TotalAdded => Tables.Sum(static t => t.Added.Count);
    public int TotalModified => Tables.Sum(static t => t.Modified.Count);
    public int TotalRemoved => Tables.Sum(static t => t.Removed.Count);
    public bool HasChanges => Tables.Count > 0;
}

/// <summary>
/// 兩份門禁設定備份 JSON 的差異比對（§270）：供回滾前確認會有哪些表／列被新增、修改、刪除。
/// <para>
/// 只比對 <see cref="AccessConfigBackupRepository.Tables"/> 白名單內的資料表；列的識別用
/// <c>PRAGMA table_info</c> 的主鍵欄位（複合主鍵照順序串接，例如 <c>group_id=1,door_id=2</c>）；
/// 沒有主鍵的表退回用整列內容當識別（只會出現新增／刪除）。
/// 值一律以字串形式比較（字串取原文、數字取原始文字、布林取 true／false、null 取空字串並另記旗標）。
/// </para>
/// </summary>
public sealed class AccessConfigBackupDiff
{
    private readonly SqliteStore _store;

    public AccessConfigBackupDiff(SqliteStore store) => _store = store;

    /// <summary>
    /// 比對兩份備份 JSON；<paramref name="fromLabel"/>／<paramref name="toLabel"/> 只是報告上的名稱。
    /// JSON 格式錯誤或版本不支援時丟 <see cref="FormatException"/>。
    /// </summary>
    public AccessConfigDiffReport Compare(string? fromJson, string? toJson, string fromLabel, string toLabel)
    {
        var from = Parse(fromJson, "來源");
        var to = Parse(toJson, "目標");
        var tables = new List<AccessConfigDiffTable>();

        foreach (var table in AccessConfigBackupRepository.Tables)
        {
            from.TryGetValue(table, out var left);
            to.TryGetValue(table, out var right);
            if ((left is null || left.Count == 0) && (right is null || right.Count == 0))
            {
                continue;
            }

            var pk = LoadPrimaryKeys(table);
            var diff = CompareTable(table, pk, left ?? [], right ?? []);
            if (diff.HasChanges)
            {
                tables.Add(diff);
            }
        }

        return new AccessConfigDiffReport(fromLabel, toLabel, tables);
    }

    private AccessConfigDiffTable CompareTable(
        string table,
        IReadOnlyList<string> pk,
        List<Dictionary<string, string?>> left,
        List<Dictionary<string, string?>> right)
    {
        var fromMap = Index(left, pk);
        var toMap = Index(right, pk);
        var added = new List<string>();
        var removed = new List<string>();
        var modified = new List<AccessConfigDiffRow>();

        foreach (var key in toMap.Keys)
        {
            if (!fromMap.ContainsKey(key))
            {
                added.Add(key);
            }
        }

        foreach (var (key, fromRow) in fromMap)
        {
            if (!toMap.TryGetValue(key, out var toRow))
            {
                removed.Add(key);
                continue;
            }

            var changed = new List<string>();
            foreach (var column in fromRow.Keys.Concat(toRow.Keys).Distinct(StringComparer.Ordinal).OrderBy(static c => c, StringComparer.Ordinal))
            {
                fromRow.TryGetValue(column, out var a);
                toRow.TryGetValue(column, out var b);
                if (!string.Equals(a, b, StringComparison.Ordinal))
                {
                    changed.Add(column);
                }
            }

            if (changed.Count > 0)
            {
                modified.Add(new AccessConfigDiffRow(key, changed));
            }
        }

        added.Sort(StringComparer.Ordinal);
        removed.Sort(StringComparer.Ordinal);
        modified.Sort(static (a, b) => string.CompareOrdinal(a.Key, b.Key));
        return new AccessConfigDiffTable(
            table,
            added,
            modified,
            removed);
    }

    private static Dictionary<string, Dictionary<string, string?>> Index(
        List<Dictionary<string, string?>> rows,
        IReadOnlyList<string> pk)
    {
        var map = new Dictionary<string, Dictionary<string, string?>>(StringComparer.Ordinal);
        foreach (var row in rows)
        {
            var key = KeyOf(row, pk);
            var suffix = 1;
            var unique = key;
            while (map.ContainsKey(unique))
            {
                unique = $"{key}#{suffix}";
                suffix++;
            }

            map[unique] = row;
        }

        return map;
    }

    private static string KeyOf(Dictionary<string, string?> row, IReadOnlyList<string> pk)
    {
        if (pk.Count == 0)
        {
            // 沒有主鍵：用整列內容當識別。
            return string.Join("|", row.OrderBy(static kv => kv.Key, StringComparer.Ordinal)
                .Select(static kv => $"{kv.Key}={kv.Value ?? "\u0000"}"));
        }

        return string.Join(",", pk.Select(c => $"{c}={row.GetValueOrDefault(c) ?? "null"}"));
    }

    private List<string> LoadPrimaryKeys(string table)
    {
        return _store.Query(
            $"PRAGMA table_info({table});",
            static reader =>
            {
                var list = new List<(int Order, string Name)>();
                while (reader.Read())
                {
                    var pkOrder = reader.GetInt32(5);
                    if (pkOrder > 0)
                    {
                        list.Add((pkOrder, reader.GetString(1)));
                    }
                }

                return list.OrderBy(static p => p.Order).Select(static p => p.Name).ToList();
            });
    }

    private Dictionary<string, List<Dictionary<string, string?>>> Parse(string? json, string label)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            throw new FormatException($"{label}備份 JSON 不能是空白。");
        }

        if (json.Length > AccessConfigBackupRepository.MaxJsonChars)
        {
            throw new FormatException($"{label}備份 JSON 超過大小上限（{AccessConfigBackupRepository.MaxJsonChars} 字元）。");
        }

        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(json);
        }
        catch (JsonException ex)
        {
            throw new FormatException($"{label}備份 JSON 格式錯誤：{ex.Message}");
        }

        using (doc)
        {
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                throw new FormatException($"{label}備份最外層必須是 JSON 物件。");
            }

            if (root.TryGetProperty("version", out var versionElement)
                && versionElement.ValueKind == JsonValueKind.Number
                && versionElement.GetInt32() != AccessConfigBackupRepository.CurrentVersion)
            {
                throw new FormatException($"{label}備份版本不支援（收到 {versionElement.GetInt32()}，需要 {AccessConfigBackupRepository.CurrentVersion}）。");
            }

            if (!root.TryGetProperty("tables", out var tablesElement) || tablesElement.ValueKind != JsonValueKind.Object)
            {
                throw new FormatException($"{label}備份缺少 tables 物件。");
            }

            var result = new Dictionary<string, List<Dictionary<string, string?>>>(StringComparer.Ordinal);
            var allowed = new HashSet<string>(AccessConfigBackupRepository.Tables, StringComparer.Ordinal);
            foreach (var tableProperty in tablesElement.EnumerateObject())
            {
                if (!allowed.Contains(tableProperty.Name) || tableProperty.Value.ValueKind != JsonValueKind.Array)
                {
                    continue;
                }

                var rows = new List<Dictionary<string, string?>>();
                foreach (var rowElement in tableProperty.Value.EnumerateArray())
                {
                    if (rowElement.ValueKind != JsonValueKind.Object)
                    {
                        continue;
                    }

                    var row = new Dictionary<string, string?>(StringComparer.Ordinal);
                    foreach (var property in rowElement.EnumerateObject())
                    {
                        row[property.Name] = ValueText(property.Value);
                    }

                    rows.Add(row);
                }

                result[tableProperty.Name] = rows;
            }

            return result;
        }
    }

    private static string? ValueText(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.Null or JsonValueKind.Undefined => null,
        JsonValueKind.String => value.GetString(),
        _ => value.GetRawText(),
    };
}
