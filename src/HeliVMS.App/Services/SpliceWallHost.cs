using System.Windows;
using HeliVMS.Shared;
using HeliVMS.Storage;

namespace HeliVMS.App.Services;

/// <summary>
/// 智慧牆拼接輸出（2-3）：把一個版面鋪到所有實體螢幕上——每面螢幕一個無邊框視窗，
/// 位置與尺寸就是該螢幕在拼接畫布上的矩形，內容是 <see cref="SmartwallSplicePlan"/> 給這一面的方塊。
/// </summary>
/// <remarks>
/// <para>
/// 螢幕清單取自 <c>System.Windows.Forms.Screen.AllScreens</c> 的 <c>Bounds</c>（整面螢幕，不含工作列
/// 扣除）：拼接牆要蓋滿實體輸出，留一條工作列會讓跨螢幕的方塊在接縫上被切掉一條。
/// </para>
/// <para>
/// 再次開啟會先把上一份收掉（<see cref="CloseAll"/>）：兩份拼接疊在同一面螢幕上時，
/// 看起來像「方塊位置亂了」，而其實是兩份輸出互相蓋住。
/// </para>
/// </remarks>
internal static class SpliceWallHost
{
    private static readonly List<SpliceWallWindow> Open = [];

    /// <summary>目前的螢幕清單（拼接畫布上的矩形；序號＝<c>AllScreens</c> 的順序）。</summary>
    public static IReadOnlyList<SmartwallScreen> ScreensNow()
        => System.Windows.Forms.Screen.AllScreens
            .Select((screen, index) => new SmartwallScreen(
                index,
                screen.DeviceName,
                screen.Bounds.Left,
                screen.Bounds.Top,
                screen.Bounds.Width,
                screen.Bounds.Height))
            .ToArray();

    /// <summary>
    /// 把版面鋪到所有螢幕上；回傳真的畫了方塊的螢幕數（0＝版面不存在、沒有方塊或沒有螢幕）。
    /// </summary>
    public static int OpenLayout(SqliteStore store, long layoutId)
    {
        ArgumentNullException.ThrowIfNull(store);
        CloseAll();

        var layouts = new SmartwallLayoutRepository(store);
        var layout = layouts.ListLayouts().FirstOrDefault(item => item.Id == layoutId);
        if (layout is null)
        {
            return 0;
        }

        var tiles = layouts.GetTiles(layoutId)
            .Select(tile => new SmartwallTileInput(
                tile.Id, tile.Row, tile.Col, tile.RowSpan, tile.ColSpan, tile.ChannelId, tile.View))
            .ToList();
        if (tiles.Count == 0)
        {
            return 0;
        }

        IReadOnlyList<SmartwallScreenOutput> plan;
        var screens = ScreensNow();
        try
        {
            plan = SmartwallSplicePlan.Plan(layout.Rows, layout.Cols, tiles, screens);
        }
        catch (ArgumentException)
        {
            // 幾何不合法（螢幕重疊／負座標）或方塊超出版面：不畫半份輸出，回 0 讓呼叫端說清楚。
            return 0;
        }

        var names = new ChannelRepository(store).List().ToDictionary(channel => channel.Id, channel => channel.Name);
        var opened = 0;
        foreach (var output in plan)
        {
            var screen = screens.FirstOrDefault(item => item.Index == output.ScreenIndex);
            if (screen is null)
            {
                continue;
            }

            var window = new SpliceWallWindow();
            window.PlaceOn(screen);
            window.Render(output, names);
            window.Closed += (_, _) => Open.Remove(window);
            Open.Add(window);
            window.Show();
            opened++;
        }

        return opened;
    }

    /// <summary>收掉所有拼接視窗（重新鋪一次或關閉智慧牆時）。</summary>
    public static void CloseAll()
    {
        foreach (var window in Open.ToArray())
        {
            window.Close();
        }

        Open.Clear();
    }
}
