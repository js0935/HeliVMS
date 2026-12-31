namespace HeliVMS.App.Tests;

/// <summary>
/// 地圖上的卡機圖釘（§406）：編輯器可放卡機、地圖檢視依刷卡狀態上色、
/// 右鍵可開門與查最近 10 筆進出紀錄。
/// </summary>
public sealed class MapDoorPinContractTests
{
    private const string EditorCode = "src/HeliVMS.App/MapEditorWindow.xaml.cs";
    private const string EditorXaml = "src/HeliVMS.App/MapEditorWindow.xaml";
    private const string MapCode = "src/HeliVMS.App/MapWindow.xaml.cs";
    private const string I18n = "src/HeliVMS.Storage/I18n.cs";

    [Fact]
    public void 地圖編輯器種類下拉含卡機且可放置門禁卡機()
    {
        var xaml = SourceContract.Read(EditorXaml);
        Assert.Contains("Tag=\"door\"", xaml);

        var source = SourceContract.Read(EditorCode);
        Assert.Contains("AccessDoorRepository", source);
        Assert.Contains("kind == \"door\"", source);

        var kinds = SourceContract.BodyOf(source, "ApplyPinKindItemTexts");
        Assert.Contains("Settings.MapPinKindDoor", kinds);
    }

    [Fact]
    public void 地圖檢視建立卡機圖釘並依刷卡狀態上色()
    {
        var source = SourceContract.Read(MapCode);

        var loadPins = SourceContract.BodyOf(source, "LoadPins");
        Assert.Contains("CreateDoorPin", loadPins);

        var refresh = SourceContract.BodyOf(source, "RefreshDoorPins");
        Assert.Contains("DoorEventQuery", refresh);
        Assert.Contains("Granted", refresh);
        Assert.Contains("ColorDoorGranted", refresh);
        Assert.Contains("ColorDoorDenied", refresh);
        Assert.Contains("ColorDoorIdle", refresh);
    }

    [Fact]
    public void 卡機圖釘右鍵可開門與查最近十筆進出紀錄()
    {
        var source = SourceContract.Read(MapCode);

        var menu = SourceContract.BodyOf(source, "OnDoorPinRightClick");
        Assert.Contains("Map.DoorOpen", menu);
        Assert.Contains("Map.DoorRecentRecords", menu);

        var open = SourceContract.BodyOf(source, "OpenDoorFromMapAsync");
        Assert.Contains("PongeeAccessHost", open);
        Assert.Contains("OpenDoorAsync", open);

        var records = SourceContract.BodyOf(source, "ShowDoorRecords");
        Assert.Contains("Limit: 10", records);
        Assert.Contains("DoorEventQuery", records);
    }

    [Fact]
    public void 卡機相關語系鍵三語齊全()
    {
        var source = SourceContract.Read(I18n);
        foreach (var key in new[]
                 {
                     "Settings.MapPinKindDoor",
                     "Map.DoorTip",
                     "Map.DoorOpen",
                     "Map.DoorRecentRecords",
                     "Map.DoorGranted",
                     "Map.DoorDenied",
                     "Map.DoorNoRecords",
                 })
        {
            Assert.Equal(3, System.Text.RegularExpressions.Regex.Matches(source, "\"" + System.Text.RegularExpressions.Regex.Escape(key) + "\"").Count);
        }
    }
}
