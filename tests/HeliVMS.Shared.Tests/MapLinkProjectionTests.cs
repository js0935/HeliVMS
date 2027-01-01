using HeliVMS.Shared;
using Xunit;

namespace HeliVMS.Shared.Tests;

/// <summary>
/// §444 地圖關聯線投影：五種線（門↔攝影機、門↔接點、DI→DO、事件→DO、互鎖）的推導、
/// 去重、互鎖兩兩成對、狀態色規則（一般／活動／警報，警報優先）、控制點與選取門相鄰判斷。
/// </summary>
public sealed class MapLinkProjectionTests
{
    private static readonly IReadOnlyList<MapDoorCameraLink> NoCameras = Array.Empty<MapDoorCameraLink>();
    private static readonly IReadOnlyList<MapDoorIoLink> NoDoorIos = Array.Empty<MapDoorIoLink>();
    private static readonly IReadOnlyList<MapIoRuleLink> NoRules = Array.Empty<MapIoRuleLink>();
    private static readonly IReadOnlyList<MapTriggerLink> NoTriggers = Array.Empty<MapTriggerLink>();
    private static readonly IReadOnlyList<MapInterlockGroupLink> NoGroups = Array.Empty<MapInterlockGroupLink>();

    [Fact]
    public void 推導五種關聯線並帶正確節點與標籤()
    {
        var edges = MapLinkProjection.Project(
            new[] { new MapDoorCameraLink(1, 116) },
            new[] { new MapDoorIoLink(1, "lock_relay", 5) },
            new[] { new MapIoRuleLink(7, 8) },
            new[] { new MapTriggerLink(1, 5, "granted") },
            new[] { new MapInterlockGroupLink(3, new long[] { 1, 2 }) });

        Assert.Equal(5, edges.Count);

        var camera = Assert.Single(edges, e => e.Kind == MapLinkKind.DoorCamera);
        Assert.Equal("door:1", camera.Source.PinTag);
        Assert.Equal("camera:116", camera.Target.PinTag);
        Assert.Equal("門↔攝影機", camera.Label);

        var doorIo = Assert.Single(edges, e => e.Kind == MapLinkKind.DoorIo);
        Assert.Equal("io:5", doorIo.Target.PinTag);
        Assert.Equal("lock_relay", doorIo.Label);

        var ioIo = Assert.Single(edges, e => e.Kind == MapLinkKind.IoIo);
        Assert.Equal("io:7", ioIo.Source.PinTag);
        Assert.Equal("io:8", ioIo.Target.PinTag);
        Assert.Equal("DI→DO", ioIo.Label);

        var trigger = Assert.Single(edges, e => e.Kind == MapLinkKind.Trigger);
        Assert.Equal("door:1", trigger.Source.PinTag);
        Assert.Equal("io:5", trigger.Target.PinTag);
        Assert.Equal("granted", trigger.Label);

        var interlock = Assert.Single(edges, e => e.Kind == MapLinkKind.Interlock);
        Assert.Equal("door:1", interlock.Source.PinTag);
        Assert.Equal("door:2", interlock.Target.PinTag);
        Assert.Equal("互鎖群組 #3", interlock.Label);
    }

    [Fact]
    public void 重複輸入只留一條線且鍵格式固定()
    {
        var edges = MapLinkProjection.Project(
            new[] { new MapDoorCameraLink(1, 116), new MapDoorCameraLink(1, 116) },
            new[] { new MapDoorIoLink(1, "lock_relay", 5), new MapDoorIoLink(1, "lock_relay", 5) },
            NoRules,
            NoTriggers,
            NoGroups);

        Assert.Equal(2, edges.Count);
        Assert.Equal("DoorCamera:door:1:camera:116", edges[0].Key);
        Assert.Equal("DoorIo:door:1:io:5", edges[1].Key);
    }

    [Fact]
    public void 無效編號與自我關聯會被略過()
    {
        var edges = MapLinkProjection.Project(
            new[] { new MapDoorCameraLink(0, 116), new MapDoorCameraLink(1, 0) },
            new[] { new MapDoorIoLink(1, "lock_relay", 5) },
            new[] { new MapIoRuleLink(7, 7) },
            NoTriggers,
            new[] { new MapInterlockGroupLink(1, new long[] { 2, 2, 0 }) });

        var edge = Assert.Single(edges);
        Assert.Equal(MapLinkKind.DoorIo, edge.Kind);
    }

    [Fact]
    public void 互鎖群組內兩兩成對並依門號排序()
    {
        var edges = MapLinkProjection.Project(
            NoCameras,
            NoDoorIos,
            NoRules,
            NoTriggers,
            new[] { new MapInterlockGroupLink(9, new long[] { 3, 1, 2 }) });

        Assert.Equal(3, edges.Count);
        Assert.All(edges, e => Assert.Equal(MapLinkKind.Interlock, e.Kind));
        Assert.Equal(
            new[] { "door:1>door:2", "door:1>door:3", "door:2>door:3" },
            edges.Select(e => $"{e.Source.PinTag}>{e.Target.PinTag}").ToArray());
    }

    [Fact]
    public void 即時狀態決定狀態色且警報優先於活動()
    {
        var cameraKey = "DoorCamera:door:1:camera:116";
        var doorIoKey = "DoorIo:door:1:io:5";
        var active = new HashSet<string> { cameraKey, doorIoKey };
        var alarm = new HashSet<string> { cameraKey };

        var edges = MapLinkProjection.Project(
            new[] { new MapDoorCameraLink(1, 116) },
            new[] { new MapDoorIoLink(1, "lock_relay", 5) },
            NoRules,
            NoTriggers,
            NoGroups,
            active,
            alarm);

        var camera = Assert.Single(edges, e => e.Kind == MapLinkKind.DoorCamera);
        Assert.Equal(MapLinkProjection.ColorAlarm, camera.ColorKey);
        Assert.Equal(MapLinkProjection.AlarmHex, camera.StateColorHex);

        var doorIo = Assert.Single(edges, e => e.Kind == MapLinkKind.DoorIo);
        Assert.Equal(MapLinkProjection.ColorActive, doorIo.ColorKey);
        Assert.Equal(MapLinkProjection.ActiveHex, doorIo.StateColorHex);

        var normal = MapLinkProjection.Project(
            new[] { new MapDoorCameraLink(2, 117) }, NoDoorIos, NoRules, NoTriggers, NoGroups);
        Assert.Equal(MapLinkProjection.ColorNormal, normal[0].ColorKey);
        Assert.Equal(MapLinkProjection.NormalHex, normal[0].StateColorHex);
    }

    [Fact]
    public void 各類型有不同基礎色與中文標籤()
    {
        var kinds = new[]
        {
            MapLinkKind.DoorCamera, MapLinkKind.DoorIo, MapLinkKind.IoIo,
            MapLinkKind.Trigger, MapLinkKind.Interlock,
        };
        var colors = kinds.Select(MapLinkProjection.BaseHex).ToArray();
        Assert.Equal(5, colors.Distinct(StringComparer.Ordinal).Count());
        Assert.Equal("門↔攝影機", MapLinkProjection.KindLabel(MapLinkKind.DoorCamera));
        Assert.Equal("互鎖", MapLinkProjection.KindLabel(MapLinkKind.Interlock));
    }

    [Fact]
    public void 控制點垂直偏移且有最小偏移量()
    {
        var (cx, cy) = MapLinkProjection.ControlPoint(0, 0, 200, 0);
        Assert.Equal(100, cx);
        Assert.Equal(24, cy, 3);

        var (shortX, shortY) = MapLinkProjection.ControlPoint(0, 0, 20, 0);
        Assert.Equal(10, shortX);
        Assert.Equal(12, shortY, 3);

        var (sameX, sameY) = MapLinkProjection.ControlPoint(50, 50, 50, 50);
        Assert.Equal(50, sameX);
        Assert.Equal(38, sameY, 3);
    }

    [Fact]
    public void 選取門只高亮相鄰的線()
    {
        var edges = MapLinkProjection.Project(
            new[] { new MapDoorCameraLink(1, 116) },
            new[] { new MapDoorIoLink(2, "lock_relay", 5) },
            NoRules,
            NoTriggers,
            NoGroups);

        var camera = Assert.Single(edges, e => e.Kind == MapLinkKind.DoorCamera);
        var doorIo = Assert.Single(edges, e => e.Kind == MapLinkKind.DoorIo);
        Assert.True(MapLinkProjection.TouchesDoor(camera, 1));
        Assert.False(MapLinkProjection.TouchesDoor(camera, 2));
        Assert.True(MapLinkProjection.TouchesDoor(doorIo, 2));
    }

    [Fact]
    public void 空輸入回傳空清單()
    {
        var edges = MapLinkProjection.Project(NoCameras, NoDoorIos, NoRules, NoTriggers, NoGroups);
        Assert.Empty(edges);
    }
}
