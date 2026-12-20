namespace HeliVMS.Shared;

/// <summary>
/// 回放事件清單的類型過濾（QCV8001 對齊：事件清單只看某一種事件）。
/// </summary>
/// <remarks>
/// 純函式：下拉選項與清單過濾都在這裡決定，視窗只負責綁定；行為測試在
/// <c>PlaybackEventFilterTests</c>。刻意不做「23 種事件對映表」——HeliVMS 的
/// <c>alarm_events.event_type</c> 是自由字串，選項由當日實際出現的類型組出來，
/// 不會列出永遠不會有資料的類型。
/// </remarks>
public static class PlaybackEventFilter
{
    /// <summary>是否通過目前的類型過濾（<paramref name="filter"/> 空白＝全部）。</summary>
    public static bool Matches(string? filter, string type)
    {
        if (string.IsNullOrWhiteSpace(filter))
        {
            return true;
        }

        return string.Equals(filter, type, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// 下拉清單要列出的類型：去重、去空白、依字母序（大小寫無關），讓同一天的清單順序穩定。
    /// </summary>
    public static IReadOnlyList<string> TypeChoices(IEnumerable<string?> types)
    {
        ArgumentNullException.ThrowIfNull(types);

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result = new List<string>();
        foreach (var type in types)
        {
            if (string.IsNullOrWhiteSpace(type))
            {
                continue;
            }

            var trimmed = type.Trim();
            if (seen.Add(trimmed))
            {
                result.Add(trimmed);
            }
        }

        result.Sort(StringComparer.OrdinalIgnoreCase);
        return result;
    }

    /// <summary>依類型過濾清單（保持原順序）；<paramref name="filter"/> 空白回原清單。</summary>
    public static IReadOnlyList<T> Apply<T>(
        IEnumerable<T> items,
        string? filter,
        Func<T, string?> typeOf)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(typeOf);

        if (string.IsNullOrWhiteSpace(filter))
        {
            return items.ToList();
        }

        return items.Where(item => Matches(filter, typeOf(item) ?? string.Empty)).ToList();
    }

    /// <summary>
    /// 換日之後原本選的類型還在不在：不在就退回「全部」（下拉停在不存在的一項會變成空白）。
    /// </summary>
    public static string? KeepFilter(string? filter, IEnumerable<string?> dayTypes)
    {
        if (string.IsNullOrWhiteSpace(filter))
        {
            return null;
        }

        return TypeChoices(dayTypes).Contains(filter, StringComparer.OrdinalIgnoreCase) ? filter : null;
    }
}
