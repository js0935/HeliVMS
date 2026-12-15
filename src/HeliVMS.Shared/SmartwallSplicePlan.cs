namespace HeliVMS.Shared;

/// <summary>
/// 拼接輸出的一塊方塊（輸入）：版面網格上的位置與它顯示的頻道。
/// </summary>
/// <param name="Id">方塊編號（診斷與契約用）。</param>
/// <param name="Row">起始列（0 起算）。</param>
/// <param name="Col">起始欄（0 起算）。</param>
/// <param name="RowSpan">跨幾列。</param>
/// <param name="ColSpan">跨幾欄。</param>
/// <param name="ChannelId">顯示的頻道；<c>null</c>＝空方塊。</param>
/// <param name="View">0＝單鏡頭、1＝馬賽克（沿用版面資料模型）。</param>
public sealed record SmartwallTileInput(
    long Id,
    int Row,
    int Col,
    int RowSpan,
    int ColSpan,
    int? ChannelId,
    int View);

/// <summary>
/// 一面螢幕上的一塊輸出：方塊在畫布上的整塊矩形、來源矩形（在方塊內）與目的矩形（在該螢幕內）。
/// </summary>
/// <remarks>
/// <see cref="Tile"/> 是「這個頻道的整張畫面」在畫布上的像素矩形；<see cref="Source"/> 是它在方塊內的
/// 那一塊。解碼端拿到的是整張畫面（解析度可能與 <see cref="Tile"/> 不同），所以裁切要用
/// <c>Source / Tile</c> 的<b>比例</b>，不是像素座標（見 <c>SpliceWallWindow</c> 的 ImageBrush）。
/// </remarks>
public sealed record SmartwallPlacement(
    long TileId,
    int? ChannelId,
    int View,
    SmartwallRect Tile,
    SmartwallRect Source,
    SmartwallRect Dest);

/// <summary>一面螢幕的拼接輸出（依 <see cref="ScreenIndex"/> 排序；沒有方塊的螢幕不會出現）。</summary>
public sealed record SmartwallScreenOutput(int ScreenIndex, IReadOnlyList<SmartwallPlacement> Tiles);

/// <summary>
/// 智慧牆多螢幕拼接的「版面 → 每一面螢幕要畫什麼」（2-3；純函式，不碰 UI／IO）。
/// </summary>
/// <remarks>
/// <para>
/// <see cref="SmartwallSplice"/> 回答「一個方塊在每面螢幕上的矩形」；這裡把它套到整份版面上：
/// 畫布＝所有螢幕的外接矩形（左上角在原點，所以螢幕座標不得為負——<see cref="SmartwallSplice.ValidateScreens"/>
/// 會擋），每個方塊先換成畫布像素矩形再切成每面螢幕的來源／目的矩形。
/// </para>
/// <para>
/// 輸出的順序是穩定的（螢幕序號 → 方塊編號），所以 UI 與測試可以直接逐塊比對，
/// 不會因為 <c>Dictionary</c> 的列舉順序而在不同機器上畫出不同的重疊順序。
/// </para>
/// </remarks>
public static class SmartwallSplicePlan
{
    /// <summary>拼接畫布＝所有螢幕的外接矩形（寬、高；至少 1x1）。</summary>
    /// <exception cref="ArgumentException">螢幕清單為空或幾何不合法。</exception>
    public static (int Width, int Height) CanvasOf(IReadOnlyList<SmartwallScreen> screens)
    {
        ArgumentNullException.ThrowIfNull(screens);
        SmartwallSplice.ValidateScreens(screens);
        if (screens.Count == 0)
        {
            throw new ArgumentException("沒有任何螢幕可以拼接。", nameof(screens));
        }

        var width = 0;
        var height = 0;
        foreach (var screen in screens)
        {
            width = Math.Max(width, screen.X + screen.Width);
            height = Math.Max(height, screen.Y + screen.Height);
        }

        return (width, height);
    }

    /// <summary>
    /// 把整份版面切成每一面螢幕的輸出（只回有方塊的螢幕；空清單＝這個版面沒有任何方塊）。
    /// </summary>
    /// <param name="rows">版面列數。</param>
    /// <param name="cols">版面欄數。</param>
    /// <param name="tiles">版面上的方塊。</param>
    /// <param name="screens">實體螢幕（拼接畫布上的矩形）。</param>
    /// <exception cref="ArgumentException">螢幕幾何不合法或方塊超出版面。</exception>
    public static IReadOnlyList<SmartwallScreenOutput> Plan(
        int rows,
        int cols,
        IReadOnlyList<SmartwallTileInput> tiles,
        IReadOnlyList<SmartwallScreen> screens)
    {
        ArgumentNullException.ThrowIfNull(tiles);
        ArgumentNullException.ThrowIfNull(screens);

        var (canvasWidth, canvasHeight) = CanvasOf(screens);
        var byScreen = new SortedDictionary<int, List<SmartwallPlacement>>();
        foreach (var tile in tiles.OrderBy(static t => t.Row).ThenBy(static t => t.Col).ThenBy(static t => t.Id))
        {
            var rect = SmartwallSplice.CellRect(
                canvasWidth,
                canvasHeight,
                rows,
                cols,
                tile.Row,
                tile.Col,
                tile.RowSpan,
                tile.ColSpan);
            foreach (var slice in SmartwallSplice.Slice(rect, screens))
            {
                if (!byScreen.TryGetValue(slice.ScreenIndex, out var list))
                {
                    list = [];
                    byScreen[slice.ScreenIndex] = list;
                }

                list.Add(new SmartwallPlacement(
                    tile.Id,
                    tile.ChannelId,
                    tile.View,
                    rect,
                    new SmartwallRect(slice.SourceX, slice.SourceY, slice.Width, slice.Height),
                    new SmartwallRect(slice.DestX, slice.DestY, slice.Width, slice.Height)));
            }
        }

        return [.. byScreen.Select(pair => new SmartwallScreenOutput(pair.Key, pair.Value))];
    }
}
