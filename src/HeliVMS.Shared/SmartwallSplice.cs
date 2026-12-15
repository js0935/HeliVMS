namespace HeliVMS.Shared;

/// <summary>
/// 一面實體螢幕在「拼接畫布」上的矩形（像素；原點在整面拼接畫布的左上角）。
/// </summary>
/// <param name="Index">螢幕序號（唯一；通常對應 <c>System.Windows.Forms.Screen.AllScreens</c> 的順序）。</param>
/// <param name="DeviceName">裝置名稱（記住的 <c>\\.\DISPLAYn</c>；拔插後序號會換，名字不會）。</param>
/// <param name="X">螢幕左緣在拼接畫布上的 x（像素；不得為負）。</param>
/// <param name="Y">螢幕上緣在拼接畫布上的 y（像素；不得為負）。</param>
/// <param name="Width">螢幕寬（像素；必須大於 0）。</param>
/// <param name="Height">螢幕高（像素；必須大於 0）。</param>
public sealed record SmartwallScreen(int Index, string DeviceName, int X, int Y, int Width, int Height);

/// <summary>拼接畫布上的一個像素矩形。</summary>
public sealed record SmartwallRect(int X, int Y, int Width, int Height)
{
    /// <summary>右緣（不含）與下緣（不含），與網格／半開區間同一個口徑。</summary>
    public int Right => X + Width;

    public int Bottom => Y + Height;
}

/// <summary>
/// 一個頻道方塊在一面螢幕上的那一塊：來源矩形（方塊內）與目的矩形（螢幕內）。
/// </summary>
/// <param name="ScreenIndex">畫在哪一面螢幕上（<see cref="SmartwallScreen.Index"/>）。</param>
/// <param name="SourceX">來源矩形左上角在<b>方塊內</b>的 x（跨螢幕時第二面從方塊中間開始）。</param>
/// <param name="SourceY">來源矩形左上角在方塊內的 y。</param>
/// <param name="Width">這一塊的寬（像素）。</param>
/// <param name="Height">這一塊的高（像素）。</param>
/// <param name="DestX">目的矩形左上角在<b>該螢幕內</b>的 x。</param>
/// <param name="DestY">目的矩形左上角在該螢幕內的 y。</param>
public sealed record SmartwallScreenSlice(
    int ScreenIndex,
    int SourceX,
    int SourceY,
    int Width,
    int Height,
    int DestX,
    int DestY);

/// <summary>
/// 智慧牆多螢幕拼接（2-3）：把「一個頻道方塊」切成每一面實體螢幕上的那一塊（純幾何，無 UI／無 IO）。
/// </summary>
/// <remarks>
/// <para>
/// 一個頻道可以橫跨兩台（或更多）實體螢幕：方塊在拼接畫布上是一個矩形，每一面螢幕只畫它與
/// 自己矩形的交集，並把交集的左上角換算成「方塊內偏移（來源）」與「螢幕內偏移（目的）」。
/// 沒有這一份換算時，跨螢幕的方塊在兩邊會各畫一份完整畫面（重複），或只畫一半（另一半黑）。
/// </para>
/// <para>
/// 幾何校驗刻意擋在建立時：負座標（螢幕左邊界在畫布外）、重疊（兩面螢幕佔同一塊像素——
/// 第二面永遠看不到，而日誌乾淨）、零尺寸與重複序號都會讓拼接輸出悄悄錯位，所以一律丟
/// <see cref="ArgumentException"/>，不猜。
/// </para>
/// </remarks>
public static class SmartwallSplice
{
    /// <summary>
    /// 校驗螢幕幾何：座標不得為負、尺寸必須大於 0、序號不得重複、任兩面不得重疊。
    /// </summary>
    /// <exception cref="ArgumentException">幾何不合法（訊息指出是哪兩面重疊或哪個座標為負）。</exception>
    public static void ValidateScreens(IReadOnlyList<SmartwallScreen> screens)
    {
        ArgumentNullException.ThrowIfNull(screens);

        var seen = new HashSet<int>();
        for (var i = 0; i < screens.Count; i++)
        {
            var screen = screens[i] ?? throw new ArgumentException($"第 {i} 面螢幕是 null。", nameof(screens));
            if (!seen.Add(screen.Index))
            {
                throw new ArgumentException($"螢幕序號重複：{screen.Index}。", nameof(screens));
            }

            if (screen.X < 0 || screen.Y < 0)
            {
                throw new ArgumentException(
                    $"螢幕 {screen.Index} 的座標不可為負：({screen.X},{screen.Y})。", nameof(screens));
            }

            if (screen.Width <= 0 || screen.Height <= 0)
            {
                throw new ArgumentException(
                    $"螢幕 {screen.Index} 的尺寸必須大於 0：{screen.Width}x{screen.Height}。", nameof(screens));
            }

            for (var j = 0; j < i; j++)
            {
                if (Overlaps(screen, screens[j]))
                {
                    throw new ArgumentException(
                        $"螢幕 {screen.Index} 與螢幕 {screens[j].Index} 重疊："
                        + $"({screen.X},{screen.Y}) {screen.Width}x{screen.Height} 對"
                        + $"({screens[j].X},{screens[j].Y}) {screens[j].Width}x{screens[j].Height}。",
                        nameof(screens));
                }
            }
        }
    }

    /// <summary>
    /// 網格方塊在拼接畫布上的像素矩形（<paramref name="canvasWidth"/>×<paramref name="canvasHeight"/>
    /// 平分給 <paramref name="cols"/>×<paramref name="rows"/> 格，span 覆蓋相鄰格）。
    /// </summary>
    /// <exception cref="ArgumentException">畫布尺寸或格數非法、或方塊超出版面。</exception>
    public static SmartwallRect CellRect(
        int canvasWidth,
        int canvasHeight,
        int rows,
        int cols,
        int row,
        int col,
        int rowSpan,
        int colSpan)
    {
        if (canvasWidth <= 0 || canvasHeight <= 0)
        {
            throw new ArgumentException($"拼接畫布尺寸必須大於 0：{canvasWidth}x{canvasHeight}。");
        }

        if (rows < 1 || cols < 1)
        {
            throw new ArgumentException($"版面格數必須大於 0：{rows}x{cols}。");
        }

        if (row < 0 || col < 0 || rowSpan < 1 || colSpan < 1
            || row + rowSpan > rows || col + colSpan > cols)
        {
            throw new ArgumentException(
                $"方塊超出版面：({row},{col})＋{rowSpan}x{colSpan} 不合 {rows}x{cols}。");
        }

        var cellWidth = canvasWidth / cols;
        var cellHeight = canvasHeight / rows;
        return new SmartwallRect(
            col * cellWidth,
            row * cellHeight,
            colSpan * cellWidth,
            rowSpan * cellHeight);
    }

    /// <summary>
    /// 把一個方塊切成每一面螢幕上的那一塊（依 <see cref="SmartwallScreen.Index"/> 排序；
    /// 與方塊沒有交集、或只擦到邊界的螢幕不會出現）。
    /// </summary>
    /// <exception cref="ArgumentException">螢幕幾何不合法（見 <see cref="ValidateScreens"/>）或方塊尺寸非正。</exception>
    public static IReadOnlyList<SmartwallScreenSlice> Slice(
        SmartwallRect tile,
        IReadOnlyList<SmartwallScreen> screens)
    {
        ArgumentNullException.ThrowIfNull(tile);
        ArgumentNullException.ThrowIfNull(screens);
        ValidateScreens(screens);

        if (tile.Width <= 0 || tile.Height <= 0)
        {
            throw new ArgumentException($"方塊尺寸必須大於 0：{tile.Width}x{tile.Height}。", nameof(tile));
        }

        var slices = new List<SmartwallScreenSlice>();
        foreach (var screen in screens.OrderBy(static s => s.Index))
        {
            var left = Math.Max(tile.X, screen.X);
            var top = Math.Max(tile.Y, screen.Y);
            var right = Math.Min(tile.Right, screen.X + screen.Width);
            var bottom = Math.Min(tile.Bottom, screen.Y + screen.Height);
            if (right <= left || bottom <= top)
            {
                continue;
            }

            slices.Add(new SmartwallScreenSlice(
                screen.Index,
                left - tile.X,
                top - tile.Y,
                right - left,
                bottom - top,
                left - screen.X,
                top - screen.Y));
        }

        return slices;
    }

    /// <summary>
    /// 一個頻道方塊（網格座標）在每一面螢幕上的輸出：<see cref="CellRect"/> → <see cref="Slice"/>。
    /// </summary>
    public static IReadOnlyList<SmartwallScreenSlice> SliceTile(
        int canvasWidth,
        int canvasHeight,
        int rows,
        int cols,
        int row,
        int col,
        int rowSpan,
        int colSpan,
        IReadOnlyList<SmartwallScreen> screens)
        => Slice(CellRect(canvasWidth, canvasHeight, rows, cols, row, col, rowSpan, colSpan), screens);

    /// <summary>兩個矩形是否重疊（半開區間；只共用邊界不算重疊）。</summary>
    public static bool Overlaps(SmartwallScreen a, SmartwallScreen b)
        => a.X < b.X + b.Width && b.X < a.X + a.Width
           && a.Y < b.Y + b.Height && b.Y < a.Y + a.Height;
}
