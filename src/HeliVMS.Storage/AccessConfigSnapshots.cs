using System.Globalization;
using System.Text.RegularExpressions;

namespace HeliVMS.Storage;

/// <summary>備份匯入的衝突策略（§268）。</summary>
public enum AccessConfigImportMode
{
    /// <summary>覆蓋：備份中有出現的資料表先整表清空再寫入（預設，行為同 §267）。</summary>
    Overwrite,

    /// <summary>略過：保留既有資料，只插入不衝突的列（主鍵／唯一鍵衝突的列略過）。</summary>
    Skip,

    /// <summary>僅新增：資料表已有任何列就整表略過，只有空表才寫入。</summary>
    AddOnly,
}

/// <summary>匯入策略字串解析（不分大小寫：overwrite／skip／addonly；空白＝Overwrite）。</summary>
public static class AccessConfigImportModes
{
    /// <summary>解析策略字串；不認識回 <c>false</c>。</summary>
    public static bool TryParse(string? value, out AccessConfigImportMode mode)
    {
        switch ((value ?? string.Empty).Trim().ToLowerInvariant())
        {
            case "":
            case "overwrite":
                mode = AccessConfigImportMode.Overwrite;
                return true;
            case "skip":
                mode = AccessConfigImportMode.Skip;
                return true;
            case "addonly":
            case "add-only":
                mode = AccessConfigImportMode.AddOnly;
                return true;
            default:
                mode = AccessConfigImportMode.Overwrite;
                return false;
        }
    }

    /// <summary>轉成 API／報告用的字串（overwrite／skip／addonly）。</summary>
    public static string ToWire(AccessConfigImportMode mode)
        => mode switch
        {
            AccessConfigImportMode.Skip => "skip",
            AccessConfigImportMode.AddOnly => "addonly",
            _ => "overwrite",
        };
}

/// <summary>一份自動快照的資訊（§268）。</summary>
public sealed record AccessConfigSnapshotInfo(string Name, DateTime CreatedAtUtc, long SizeBytes);

/// <summary>
/// 匯入前的自動快照存放區（§268）：每次實際匯入前把目前設定匯出成一份 JSON 存檔，
/// 保留最近 <see cref="MaxSnapshots"/> 份，可列出與讀回（回滾用）。
/// 檔名固定 <c>access-config-snapshot-&lt;UTC時間&gt;.json</c>，讀取時嚴格檢查檔名避免路徑穿越。
/// </summary>
public sealed class AccessConfigSnapshotStore
{
    /// <summary>最多保留幾份快照（超過刪最舊）。</summary>
    public const int MaxSnapshots = 20;

    private static readonly Regex NamePattern = new(@"^access-config-snapshot-[0-9]{8}-[0-9]{6}-[0-9]{3}\.json$", RegexOptions.CultureInvariant);

    private readonly string _directory;

    public AccessConfigSnapshotStore(string directory)
    {
        if (string.IsNullOrWhiteSpace(directory))
        {
            throw new ArgumentException("快照目錄不能是空白。", nameof(directory));
        }

        _directory = directory;
    }

    /// <summary>快照目錄。</summary>
    public string Directory => _directory;

    /// <summary>
    /// 把一份匯出 JSON 存成快照並回傳檔名；同時清掉超過保留份數的最舊快照。
    /// <paramref name="keepCount"/> 省略＝<see cref="MaxSnapshots"/>（§269 自動備份可自訂保留份數）；
    /// <paramref name="keepDays"/> &gt; 0 時先清掉超過保留天數的快照（§272）。
    /// </summary>
    public string Save(string json, int? keepCount = null, int keepDays = 0, DateTime? nowUtc = null)
    {
        ArgumentNullException.ThrowIfNull(json);
        System.IO.Directory.CreateDirectory(_directory);
        var now = nowUtc ?? DateTime.UtcNow;
        string name;
        string path;
        var offset = 0;
        while (true)
        {
            // 檔名固定格式；同毫秒時往後挪毫秒避免覆蓋，且維持白名單可讀回的格式。
            var stamp = now.AddMilliseconds(offset).ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture);
            name = $"access-config-snapshot-{stamp}.json";
            path = Path.Combine(_directory, name);
            if (!File.Exists(path) || offset > 999)
            {
                break;
            }

            offset++;
        }

        File.WriteAllText(path, json, new System.Text.UTF8Encoding(false));
        if (keepDays > 0)
        {
            PruneExpired(keepDays, now);
        }

        Prune(keepCount ?? MaxSnapshots);
        return name;
    }

    /// <summary>
    /// 刪除超過保留天數的快照（§272）：以檔案最後寫入時間（UTC）早於
    /// <paramref name="nowUtc"/> 減 <paramref name="keepDays"/> 天者為準；<paramref name="keepDays"/> ≤ 0 不做；
    /// 回傳實際刪除份數。
    /// </summary>
    public int PruneExpired(int keepDays, DateTime? nowUtc = null)
    {
        if (keepDays <= 0)
        {
            return 0;
        }

        var cutoff = (nowUtc ?? DateTime.UtcNow).AddDays(-keepDays);
        var deleted = 0;
        foreach (var snapshot in List())
        {
            if (snapshot.CreatedAtUtc >= cutoff)
            {
                continue;
            }

            try
            {
                File.Delete(Path.Combine(_directory, snapshot.Name));
                deleted++;
            }
            catch (IOException)
            {
            }
        }

        return deleted;
    }

    /// <summary>列出快照（新到舊）。</summary>
    public IReadOnlyList<AccessConfigSnapshotInfo> List()
    {
        if (!System.IO.Directory.Exists(_directory))
        {
            return [];
        }

        var list = new List<AccessConfigSnapshotInfo>();
        foreach (var path in System.IO.Directory.EnumerateFiles(_directory, "access-config-snapshot-*.json"))
        {
            var name = Path.GetFileName(path);
            if (!NamePattern.IsMatch(name))
            {
                continue;
            }

            var info = new FileInfo(path);
            list.Add(new AccessConfigSnapshotInfo(name, info.LastWriteTimeUtc, info.Length));
        }

        return list.OrderByDescending(s => s.Name, StringComparer.Ordinal).ToList();
    }

    /// <summary>讀取指定快照；檔名不合法或不存在回 <c>null</c>。</summary>
    public string? Read(string? name)
    {
        if (string.IsNullOrWhiteSpace(name) || !NamePattern.IsMatch(name))
        {
            return null;
        }

        var path = Path.Combine(_directory, name);
        return File.Exists(path) ? File.ReadAllText(path) : null;
    }

    /// <summary>最新一份快照的檔名；沒有回 <c>null</c>。</summary>
    public string? Latest() => List().FirstOrDefault()?.Name;

    private void Prune(int keepCount)
    {
        var snapshots = List();
        foreach (var old in snapshots.Skip(Math.Max(1, keepCount)))
        {
            try
            {
                File.Delete(Path.Combine(_directory, old.Name));
            }
            catch (IOException)
            {
            }
        }
    }
}
