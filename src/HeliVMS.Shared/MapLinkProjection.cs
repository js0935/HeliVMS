namespace HeliVMS.Shared;

/// <summary>地圖關聯線的種類（§444，設計見 docs/ACCESS-IO-MAP.md §3.2）。</summary>
public enum MapLinkKind
{
    /// <summary>門 ↔ 攝影機（由 <c>AccessDoor.CameraChannelId</c> 推導）。</summary>
    DoorCamera,

    /// <summary>門 ↔ IO 接點（由 <c>access_door_io_links</c> 推導）。</summary>
    DoorIo,

    /// <summary>DI ↔ DO（由 <c>io_rules</c> 推導）。</summary>
    IoIo,

    /// <summary>門禁事件 → DO（由 <c>access_io_triggers</c> 推導）。</summary>
    Trigger,

    /// <summary>互鎖門組內的門彼此（由 <c>access_interlock_groups</c> 推導）。</summary>
    Interlock,
}

/// <summary>關聯線端點：<c>Kind</c> 為 <c>door</c>／<c>camera</c>／<c>io</c>，<c>Id</c> 為門 id／攝影機頻道／IO 通道。</summary>
public sealed record MapLinkNode(string Kind, long Id)
{
    /// <summary>對應地圖圖釘的 Tag（<c>door:{id}</c>／<c>camera:{id}</c>／<c>io:{id}</c>）。</summary>
    public string PinTag => $"{Kind}:{Id}";
}

/// <summary>投影出的一條關聯線（§444）：含來源／目標節點、種類、標籤與狀態色規則。</summary>
public sealed record MapLinkEdge(
    MapLinkNode Source,
    MapLinkNode Target,
    MapLinkKind Kind,
    string Label,
    string ColorKey,
    string BaseColorHex,
    string StateColorHex)
{
    /// <summary>去重與即時狀態查詢用的鍵（種類＋來源＋目標）。</summary>
    public string Key => $"{Kind}:{Source.Kind}:{Source.Id}:{Target.Kind}:{Target.Id}";
}

/// <summary>投影輸入：門綁定的攝影機頻道。</summary>
public sealed record MapDoorCameraLink(long DoorId, int CameraChannelId);

/// <summary>投影輸入：門 ↔ IO 接點（<paramref name="IoChannelId"/> 已由 <c>io_ports</c> 解析成 Modbus 通道）。</summary>
public sealed record MapDoorIoLink(long DoorId, string Role, int IoChannelId);

/// <summary>投影輸入：IO 規則的 DI → DO（皆為 Modbus 通道）。</summary>
public sealed record MapIoRuleLink(int InputIoChannelId, int OutputIoChannelId);

/// <summary>投影輸入：門禁事件 → DO 觸發器（<paramref name="EventType"/> 為 granted／denied／…）。</summary>
public sealed record MapTriggerLink(long DoorId, int IoChannelId, string EventType);

/// <summary>投影輸入：互鎖門組與成員門。</summary>
public sealed record MapInterlockGroupLink(long GroupId, IReadOnlyList<long> DoorIds);

/// <summary>
/// 地圖關聯線投影（§444）：把門禁／IO／互鎖設定推導成「誰跟誰有線」的唯讀清單。
/// 純函式：不碰資料庫、不碰 UI，MapWindow 只負責把節點座標接上去畫。
/// </summary>
public static class MapLinkProjection
{
    public const string ColorNormal = "normal";
    public const string ColorActive = "active";
    public const string ColorAlarm = "alarm";

    /// <summary>一般狀態線色（與地圖深色底一致）。</summary>
    public const string NormalHex = "#3A5A7A";

    /// <summary>即時活動（事件中／輸出中）線色。</summary>
    public const string ActiveHex = "#F59E0B";

    /// <summary>警報（tamper／emergency／門未關）線色。</summary>
    public const string AlarmHex = "#EF4444";

    /// <summary>各類型的基礎色（圖例用）。</summary>
    public static string BaseHex(MapLinkKind kind) => kind switch
    {
        MapLinkKind.DoorCamera => "#34D399",
        MapLinkKind.DoorIo => "#F472B6",
        MapLinkKind.IoIo => "#60A5FA",
        MapLinkKind.Trigger => "#FBBF24",
        MapLinkKind.Interlock => "#A78BFA",
        _ => NormalHex,
    };

    /// <summary>類型的中文名稱（tooltip／圖例用）。</summary>
    public static string KindLabel(MapLinkKind kind) => kind switch
    {
        MapLinkKind.DoorCamera => "門↔攝影機",
        MapLinkKind.DoorIo => "門↔接點",
        MapLinkKind.IoIo => "DI→DO",
        MapLinkKind.Trigger => "事件→DO",
        MapLinkKind.Interlock => "互鎖",
        _ => "關聯",
    };

    /// <summary>狀態色鍵：警報優先於活動，其餘一般。</summary>
    public static string ColorKeyFor(string key, ISet<string>? activeKeys, ISet<string>? alarmKeys)
    {
        if (alarmKeys is not null && alarmKeys.Contains(key))
        {
            return ColorAlarm;
        }

        if (activeKeys is not null && activeKeys.Contains(key))
        {
            return ColorActive;
        }

        return ColorNormal;
    }

    /// <summary>狀態色鍵對應的十六進位色。</summary>
    public static string StateHex(string colorKey) => colorKey switch
    {
        ColorActive => ActiveHex,
        ColorAlarm => AlarmHex,
        _ => NormalHex,
    };

    /// <summary>
    /// 推導全部關聯線：門↔攝影機、門↔接點、DI→DO、事件→DO、互鎖；同一組（種類＋來源＋目標）只留一條。
    /// <paramref name="activeKeys"/>／<paramref name="alarmKeys"/> 以 <see cref="MapLinkEdge.Key"/> 標記即時狀態。
    /// </summary>
    public static IReadOnlyList<MapLinkEdge> Project(
        IReadOnlyList<MapDoorCameraLink> doorCameras,
        IReadOnlyList<MapDoorIoLink> doorIos,
        IReadOnlyList<MapIoRuleLink> ioRules,
        IReadOnlyList<MapTriggerLink> triggers,
        IReadOnlyList<MapInterlockGroupLink> interlockGroups,
        ISet<string>? activeKeys = null,
        ISet<string>? alarmKeys = null)
    {
        ArgumentNullException.ThrowIfNull(doorCameras);
        ArgumentNullException.ThrowIfNull(doorIos);
        ArgumentNullException.ThrowIfNull(ioRules);
        ArgumentNullException.ThrowIfNull(triggers);
        ArgumentNullException.ThrowIfNull(interlockGroups);

        var edges = new List<MapLinkEdge>();
        var seen = new HashSet<string>(StringComparer.Ordinal);

        void Add(MapLinkNode source, MapLinkNode target, MapLinkKind kind, string label)
        {
            if (source.Id <= 0 || target.Id <= 0 || source.PinTag == target.PinTag)
            {
                return;
            }

            var key = $"{kind}:{source.Kind}:{source.Id}:{target.Kind}:{target.Id}";
            if (!seen.Add(key))
            {
                return;
            }

            var colorKey = ColorKeyFor(key, activeKeys, alarmKeys);
            edges.Add(new MapLinkEdge(source, target, kind, label, colorKey, BaseHex(kind), StateHex(colorKey)));
        }

        foreach (var camera in doorCameras.OrderBy(static l => l.DoorId).ThenBy(static l => l.CameraChannelId))
        {
            Add(
                new MapLinkNode("door", camera.DoorId),
                new MapLinkNode("camera", camera.CameraChannelId),
                MapLinkKind.DoorCamera,
                "門↔攝影機");
        }

        foreach (var link in doorIos
                     .OrderBy(static l => l.DoorId)
                     .ThenBy(static l => l.Role, StringComparer.Ordinal)
                     .ThenBy(static l => l.IoChannelId))
        {
            Add(
                new MapLinkNode("door", link.DoorId),
                new MapLinkNode("io", link.IoChannelId),
                MapLinkKind.DoorIo,
                link.Role);
        }

        foreach (var rule in ioRules.OrderBy(static l => l.InputIoChannelId).ThenBy(static l => l.OutputIoChannelId))
        {
            Add(
                new MapLinkNode("io", rule.InputIoChannelId),
                new MapLinkNode("io", rule.OutputIoChannelId),
                MapLinkKind.IoIo,
                "DI→DO");
        }

        foreach (var trigger in triggers
                     .OrderBy(static l => l.DoorId)
                     .ThenBy(static l => l.EventType, StringComparer.Ordinal)
                     .ThenBy(static l => l.IoChannelId))
        {
            Add(
                new MapLinkNode("door", trigger.DoorId),
                new MapLinkNode("io", trigger.IoChannelId),
                MapLinkKind.Trigger,
                trigger.EventType);
        }

        foreach (var group in interlockGroups.OrderBy(static g => g.GroupId))
        {
            var doors = group.DoorIds.Where(static id => id > 0).Distinct().OrderBy(static id => id).ToList();
            for (var i = 0; i < doors.Count; i++)
            {
                for (var j = i + 1; j < doors.Count; j++)
                {
                    Add(
                        new MapLinkNode("door", doors[i]),
                        new MapLinkNode("door", doors[j]),
                        MapLinkKind.Interlock,
                        $"互鎖群組 #{group.GroupId}");
                }
            }
        }

        return edges;
    }

    /// <summary>
    /// 貝茲控制點：以兩端中點往垂直方向偏移（線長 12%，至少 12px），避免多條線疊成直線。
    /// </summary>
    public static (double X, double Y) ControlPoint(double x1, double y1, double x2, double y2)
    {
        var dx = x2 - x1;
        var dy = y2 - y1;
        var length = Math.Sqrt(dx * dx + dy * dy);
        var offset = Math.Max(12, length * 0.12);
        if (length < 0.001)
        {
            return ((x1 + x2) / 2, (y1 + y2) / 2 - offset);
        }

        var nx = -dy / length;
        var ny = dx / length;
        return ((x1 + x2) / 2 + nx * offset, (y1 + y2) / 2 + ny * offset);
    }

    /// <summary>
    /// 是否與選取的門相關（選取門時高亮相鄰線）：來源或目標是該門即算。
    /// </summary>
    public static bool TouchesDoor(MapLinkEdge edge, long doorId) =>
        (edge.Source.Kind == "door" && edge.Source.Id == doorId)
        || (edge.Target.Kind == "door" && edge.Target.Id == doorId);
}
