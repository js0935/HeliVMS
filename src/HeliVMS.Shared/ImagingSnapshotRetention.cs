namespace HeliVMS.Shared;

/// <summary>
/// §52 影像調整對照快照的保留規則（純函式）：每次套用影像參數都會在
/// <c>%TEMP%\helivms-imaging</c> 多存兩張 before／after，永久累積沒有上限；
/// 這裡只決定「哪些該刪」——留最近 <see cref="KeepFiles"/> 張，其餘列為待刪。
/// </summary>
public static class ImagingSnapshotRetention
{
    /// <summary>對照快照資料夾名（位於 <c>%TEMP%</c> 之下）。</summary>
    public const string FolderName = "helivms-imaging";

    /// <summary>最多保留幾張（＝10 組 before／after）。</summary>
    public const int KeepFiles = 20;

    /// <summary>
    /// 從既有快照中挑出要刪的：依最後寫入時間新→舊排序（同時間再依路徑降冪），
    /// 前 <paramref name="keepFiles"/> 張保留、其餘回傳。<paramref name="keepFiles"/> 為負視同 0（全刪）。
    /// </summary>
    public static IReadOnlyList<string> SelectObsolete(
        IEnumerable<(string Path, DateTime LastWriteUtc)> files,
        int keepFiles = KeepFiles)
    {
        ArgumentNullException.ThrowIfNull(files);

        var keep = Math.Max(keepFiles, 0);
        return files
            .OrderByDescending(f => f.LastWriteUtc)
            .ThenByDescending(f => f.Path, StringComparer.Ordinal)
            .Skip(keep)
            .Select(f => f.Path)
            .ToList();
    }
}
