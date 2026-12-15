using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using HeliVMS.Media;
using HeliVMS.Shared;
using HeliVMS.Shared.Models;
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
/// <b>每個頻道只解一次</b>（<see cref="SpliceFeed"/>）：跨兩台螢幕的方塊是兩個視窗引用同一張
/// 點陣圖、各自裁自己那一半。關掉任何一面或再開一次都會把整組解碼收掉（<see cref="CloseAll"/>）。
/// </para>
/// <para>
/// 再次開啟會先把上一份收掉：兩份拼接疊在同一面螢幕上時，看起來像「方塊位置亂了」，
/// 而其實是兩份輸出互相蓋住。
/// </para>
/// </remarks>
internal static class SpliceWallHost
{
    private static readonly List<SpliceWallWindow> Open = [];
    private static readonly Dictionary<int, SpliceFeed> Feeds = [];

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

        var channels = new ChannelRepository(store).List().ToDictionary(channel => channel.Id);
        var names = channels.ToDictionary(pair => pair.Key, pair => pair.Value.Name);
        var hwAccel = ReadHwAccel(store);

        foreach (var channelId in plan
                     .SelectMany(output => output.Tiles)
                     .Select(placement => placement.ChannelId)
                     .OfType<int>()
                     .Distinct())
        {
            if (!channels.TryGetValue(channelId, out var channel))
            {
                continue;
            }

            // 子碼流優先（牆面一格只有幾百像素寬，解主流是白花 CPU）；沒有子碼流才用主流。
            var url = string.IsNullOrWhiteSpace(channel.SubStreamUrl) ? channel.MainStreamUrl : channel.SubStreamUrl;
            if (string.IsNullOrWhiteSpace(url))
            {
                continue;
            }

            var client = new RtspClient(url, hwAccel: hwAccel) { MaxFramesPerSecond = 15 };
            var feed = new SpliceFeed(channelId, client);
            client.FrameDecoded += (_, frame) => OnFrame(feed, frame);
            Feeds[channelId] = feed;
            _ = client.StartAsync();
        }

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
            window.Render(output, names, Feeds);
            // 關掉任何一面（✕／Esc）＝收掉整組拼接：留著另一面會只剩半份畫面。
            window.Closed += (_, _) => CloseAll();
            Open.Add(window);
            window.Show();
            opened++;
        }

        return opened;
    }

    /// <summary>收掉所有拼接視窗與解碼（重新鋪一次或關閉智慧牆時）。</summary>
    public static void CloseAll()
    {
        var windows = Open.ToArray();
        Open.Clear();
        foreach (var window in windows)
        {
            window.Close();
        }

        foreach (var feed in Feeds.Values)
        {
            try
            {
                _ = feed.Client.DisposeAsync().AsTask()
                    .ContinueWith(task => _ = task.Exception, TaskContinuationOptions.OnlyOnFaulted);
            }
            catch (Exception)
            {
                // 解碼端已經自己結束（攝影機離線）：收尾失敗不該擋住關窗。
            }
        }

        Feeds.Clear();
    }

    /// <summary>
    /// 解碼執行緒上收到一格：切回 UI 執行緒寫進共用點陣圖（與主牆的 <c>OnCellFrame</c> 同一個做法）。
    /// </summary>
    private static void OnFrame(SpliceFeed feed, VideoFrame frame)
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null || frame.Width <= 0 || frame.Height <= 0 || frame.Pixels.Length == 0)
        {
            return;
        }

        dispatcher.BeginInvoke(() =>
        {
            if (feed.Bitmap is null
                || feed.Bitmap.PixelWidth != frame.Width
                || feed.Bitmap.PixelHeight != frame.Height)
            {
                feed.Apply(new WriteableBitmap(frame.Width, frame.Height, 96, 96, PixelFormats.Bgr24, null));
            }

            feed.Bitmap!.WritePixels(
                new Int32Rect(0, 0, frame.Width, frame.Height),
                frame.Pixels,
                frame.Stride,
                0);
        });
    }

    /// <summary>硬體解碼設定（<c>decode.hwaccel</c>）；讀不到＝軟解（<c>null</c>）。</summary>
    private static string? ReadHwAccel(SqliteStore store)
    {
        try
        {
            return RtspClient.NormalizeHwAccel(new SettingsRepository(store).Get("decode.hwaccel"));
        }
        catch (Exception)
        {
            return null;
        }
    }
}
