using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using HeliVMS.Shared;
using HeliVMS.Shared.Models;

namespace HeliVMS.App;

/// <summary>
/// 一格要顯示的狀態（由主牆每秒推來一次）。<see cref="DotBrush"/> 直接帶著已凍結的筆刷，
/// 鏡像端不重算色票——色票只有主牆那一份，兩端各轉一次就是兩個會漂移的圖例。
/// </summary>
/// <param name="Text">左下角徽章文字（主牆組好的那一份，含錄影方式與沒錄的原因）。</param>
/// <param name="Tip">錄影方式的 tooltip。</param>
/// <param name="DotBrush">右上角指示燈的筆刷；<see langword="null"/>＝這一格不收燈。</param>
/// <param name="DotOpacity">燈的明暗（全亮＝正在錄）。</param>
public sealed record MirrorBadge(string Text, string? Tip, System.Windows.Media.Brush? DotBrush, double DotOpacity);

/// <summary>鏡像牆的頻道來源選項（「跟隨主牆頁簽」或某個監看群組）。</summary>
/// <param name="GroupId">群組 id；<see langword="null"/>＝跟隨主牆目前頁簽。</param>
/// <param name="Name">顯示名稱。</param>
public sealed record MirrorSource(long? GroupId, string Name);

/// <summary>
/// 第二螢幕鏡像牆（QC_Live 的多螢幕監看對齊）：
/// 主牆解碼的幀<b>轉發</b>到這裡的格位，<b>不另開解碼行程、不重連</b>——影格由
/// <c>MainWindow.OnCellFrame</c> 從解碼執行緒送進來（<see cref="PostFrame"/>）。
/// </summary>
/// <remarks>
/// <para>
/// <b>頻道來源可以跟主牆不一樣</b>（QC_Live 的每個 win 各自有分割與頻道派置）：右上角的來源鈕
/// 可選「跟隨主牆頁簽」或任一監看群組，所以第二螢幕可以固定顯示某個群組（例如大門），
/// 主螢幕照樣翻頁看別的。為了做到這件事，鏡像的影格過濾是<b>比對頻道</b>而不是比對格位
/// ——不在主牆格位上的頻道（<c>Cell = -1</c>）仍在解碼（錄影需要），影格一樣送得進來。
/// </para>
/// <para>
/// 格數由 <see cref="MirrorWallBudget.SplitOptions"/> 決定（1／2／4／9／16，預設 4）：鏡像不花解碼
/// 成本，花的是每格一張 <c>WriteableBitmap</c> 的貼圖成本，所以上限刻意低於主牆的 64 格。
/// 格數與來源都由主視窗記進設定（<c>wall.mirror.split</c>／<c>wall.mirror.group</c>）——不記的話
/// 每次開機都要重設一次，而「昨天明明是 9 格」這種回報永遠查不到原因。
/// </para>
/// <para>
/// <b>執行緒</b>：<see cref="PostFrame"/> 從解碼執行緒呼叫，只碰每個格位自己的欄位與一份
/// 不可變的格位陣列（<c>volatile</c> 換手），真正畫圖（<c>WriteableBitmap.WritePixels</c>）
/// 一律排回 UI 執行緒；每格最多一張待畫（最新一張勝出），否則 UI 執行緒一旦跟不上，
/// 佇列會無限膨脹且畫面愈拖愈舊。
/// </para>
/// <para>
/// 刻意不做的：拖曳、右鍵、PTZ——控制權留在主視窗（操作員在主螢幕控制、第二螢幕純顯示，
/// 正是錄影牆的用法）。每格的時間 OSD 每 500ms 才更新一次（每幀改 TextBlock 會讓 WPF 每秒
/// 重排上百次，同 <c>PaneOsdInterval</c> 的教訓）。
/// </para>
/// <para>
/// 拔插與多螢幕：這扇窗<b>不自己挑螢幕</b>。哪一面牆去哪裡由主視窗的
/// <see cref="MirrorWindowPlanner"/> 統籌（拔插、編號改變、兩面牆記住同一個螢幕都在那裡決定），
/// 因為每個窗各自挑「第一個非主螢幕」時，第二面牆會與第一面疊在同一個螢幕上——其中一面永遠
/// 看不到，而且沒有任何錯誤訊息。<see cref="PlaceOn"/> 只負責「照著指定座標搬過去」；
/// 沒有落點（螢幕被拔掉）就關窗，不縮成主螢幕上的小窗（小窗會蓋在主牆上，操作員看到的是
/// 「主畫面多了一塊奇怪的縮圖」）。
/// </para>
/// </remarks>
public partial class WallMirrorWindow : Window
{
    /// <summary>格位。</summary>
    private sealed class MirrorCell
    {
        public required Image Image { get; init; }
        public required TextBlock Label { get; init; }
        public required System.Windows.Shapes.Ellipse Dot { get; init; }
        public WriteableBitmap? Bitmap { get; set; }
        public int ChannelId { get; set; }
        public string Name { get; set; } = string.Empty;
        public string BadgeText { get; set; } = string.Empty;
        public long LastLabelTicks;

        /// <summary>解碼執行緒放進來、等 UI 執行緒畫的最新一張影格。</summary>
        public VideoFrame? Pending;

        /// <summary>這一格已經排了一個 UI 繪製工作（每格最多一張在途）。</summary>
        public bool RenderScheduled;
    }

    /// <summary>
    /// 目前格位。整份換手（<c>volatile</c>）而不是就地改：<see cref="PostFrame"/> 在解碼執行緒上
    /// 讀它，邊讀邊改一個 <c>List</c> 遲早會撞到「集合已修改」或半新半舊的格位。
    /// </summary>
    private volatile MirrorCell[] _cells = [];

    /// <summary>目前已指派頻道（解碼執行緒的快速過濾；與格位同時換手）。</summary>
    private volatile HashSet<int> _wanted = [];

    private IReadOnlyList<ChannelInfo> _lastChannels = [];
    private IReadOnlyList<MirrorSource> _sources = [];
    private string? _screenDeviceName;
    private bool _closed;

    /// <summary>分割數被操作員改變（要寫回設定）。</summary>
    public event EventHandler<int>? SplitChanged;

    /// <summary>頻道來源被操作員改變（要寫回設定並重送格位）。</summary>
    public event EventHandler? SourceChanged;

    /// <summary>操作員按了「再加一面」：主視窗負責找下一個空螢幕。</summary>
    public event EventHandler? AddRequested;

    /// <summary>
    /// 這是第幾面鏡像牆（0 起算）。設定鍵（<c>wall.mirror.{i}.split</c>）、
    /// Alt-Tab 的標題與「再加一面」的順序都由它決定。
    /// </summary>
    public WallMirrorWindow(int index)
    {
        Index = index;
        InitializeComponent();
        ApplyI18n();
        SetSplit(MirrorWallBudget.DefaultCells);
    }

    /// <summary>這面牆的序號（0 起算，與設定鍵一致）。</summary>
    public int Index { get; }

    /// <summary>目前所在的螢幕裝置名；<see langword="null"/>＝視窗化備用位置（單螢幕時）。</summary>
    public string? ScreenDeviceName => _screenDeviceName;

    /// <summary>目前的格數。</summary>
    public int CurrentSplit => _cells.Length;

    /// <summary>目前的頻道來源：<see langword="null"/>＝跟隨主牆頁簽。</summary>
    public long? SourceGroupId { get; private set; }

    private void ApplyI18n()
    {
        // 多面牆時 Alt-Tab／工作列會並排好幾個同名視窗，序號是唯一能分辨它們的東西。
        Title = $"{Localizer.T("Main.MirrorTitle")} {Index + 1}";
        CloseButton.ToolTip = Localizer.T("Main.MirrorCloseTip");
        SplitButton.ToolTip = Localizer.T("Main.MirrorSplitTip");
        SourceButton.ToolTip = Localizer.T("Main.MirrorSourceTip");
        AddButton.ToolTip = Localizer.T("Main.MirrorAddTip");
    }

    /// <summary>
    /// 這面牆現在能不能再加一面（還有空閒的非主螢幕）。
    /// 不能加時把按鈕收起來：一顆按了沒反應的按鈕比沒有按鈕更讓人困惑。
    /// </summary>
    public void SetCanAdd(bool canAdd)
        => AddButton.Visibility = canAdd ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>
    /// 鏡像牆的桌布（§24／§27）：與主視窗同一份 <see cref="WallWallpaper"/>，鋪在視窗底層。
    /// </summary>
    /// <remarks>
    /// 鏡像牆的格子是 <c>Image</c>（沒有不透明底色），所以桌布會直接透在沒收影格的格子後面
    /// ——這正是「每螢幕桌布」要的效果。路徑空白、檔案不在、載入失敗一律退回原本的深色底
    /// （<c>#06090F</c>），不報錯也不留半套狀態。
    /// </remarks>
    internal void ApplyWallWallpaper(string? path)
    {
        var resolved = WallWallpaper.Resolve(path);
        if (resolved is null)
        {
            Background = new SolidColorBrush(Color.FromRgb(0x06, 0x09, 0x0F));
            return;
        }

        try
        {
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.UriSource = new Uri(resolved, UriKind.Absolute);
            bitmap.EndInit();
            bitmap.Freeze();
            Background = new ImageBrush(bitmap) { Stretch = Stretch.UniformToFill };
        }
        catch (Exception)
        {
            Background = new SolidColorBrush(Color.FromRgb(0x06, 0x09, 0x0F));
        }
    }

    /// <summary>
    /// 改變格數並重建格位；非法值由 <see cref="MirrorWallBudget.Clamp"/> 夾回預設。
    /// 重建後立即以最後一次的頻道清單重新對位——否則切一次分割就要等下次切頁簽才有畫面。
    /// </summary>
    public void SetSplit(int cells)
    {
        if (_closed)
        {
            return;
        }

        var count = MirrorWallBudget.Clamp(cells);
        var (rows, columns) = MirrorWallBudget.GridOf(count);

        MirrorGrid.Rows = rows;
        MirrorGrid.Columns = columns;
        MirrorGrid.Children.Clear();

        var built = new MirrorCell[count];
        for (var i = 0; i < count; i++)
        {
            built[i] = CreateCell();
        }

        _cells = built;
        _wanted = [];
        ApplyChannels(_lastChannels);

        SplitButton.Content = count.ToString(System.Globalization.CultureInfo.InvariantCulture);
        SplitChanged?.Invoke(this, count);
    }

    private MirrorCell CreateCell()
    {
        var image = new Image { Stretch = Stretch.UniformToFill };
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.Linear);
        var label = new TextBlock
        {
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(4),
            Padding = new Thickness(7, 2, 7, 2),
            Background = new SolidColorBrush(Color.FromArgb(0xB0, 0x0D, 0x15, 0x26)),
            Foreground = Brushes.White,
            FontSize = 12,
            Text = string.Empty,
        };
        // 右上角的錄影方式指示燈（顏色＝模式、明暗＝現在有沒有在錄），與主牆同一套色票。
        var dot = new System.Windows.Shapes.Ellipse
        {
            Width = 11,
            Height = 11,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(6),
            Visibility = Visibility.Collapsed,
            IsHitTestVisible = false,
        };
        var inner = new Grid();
        inner.Children.Add(image);
        inner.Children.Add(label);
        inner.Children.Add(dot);
        var border = new Border
        {
            Margin = new Thickness(1),
            Background = new SolidColorBrush(Color.FromRgb(0x06, 0x09, 0x0F)),
            BorderBrush = new SolidColorBrush(Color.FromRgb(0x1F, 0x3A, 0x5F)),
            BorderThickness = new Thickness(1),
            Child = inner,
            ClipToBounds = true,
        };
        MirrorGrid.Children.Add(border);
        return new MirrorCell { Image = image, Label = label, Dot = dot };
    }

    /// <summary>
    /// 設定可用來源（「跟隨主牆頁簽」＋各監看群組）。由主視窗在開窗與群組清單變動時呼叫。
    /// </summary>
    /// <remarks>
    /// 選項存在按鈕的 <c>Tag</c> 上而不是 ComboBox：鏡像窗在第二螢幕上，操作員的滑鼠在那裡，
    /// 一顆「切換來源」的按鈕比拉下一個清單少一次點擊，而且清單長度不會把整條列擠爆。
    /// </remarks>
    public void SetSources(IReadOnlyList<MirrorSource> sources, long? current)
    {
        if (_closed)
        {
            return;
        }

        _sources = sources.Count > 0 ? sources : [new MirrorSource(null, Localizer.T("Main.MirrorSourceFollowTab"))];

        var index = 0;
        for (var i = 0; i < _sources.Count; i++)
        {
            if (_sources[i].GroupId == current)
            {
                index = i;
                break;
            }
        }

        SourceGroupId = _sources[index].GroupId;
        UpdateSourceButton();
    }

    private void UpdateSourceButton()
    {
        var current = _sources.FirstOrDefault(s => s.GroupId == SourceGroupId);
        SourceButton.Content = current?.Name ?? Localizer.T("Main.MirrorSourceFollowTab");
    }

    /// <summary>循環切換頻道來源（跟隨頁簽 → 群組 1 → 群組 2 → …）。</summary>
    private void OnSourceClicked(object sender, RoutedEventArgs e)
    {
        if (_sources.Count == 0)
        {
            return;
        }

        var index = 0;
        for (var i = 0; i < _sources.Count; i++)
        {
            if (_sources[i].GroupId == SourceGroupId)
            {
                index = i;
                break;
            }
        }

        SourceGroupId = _sources[(index + 1) % _sources.Count].GroupId;
        UpdateSourceButton();
        SourceChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// 套用主牆推來的每格狀態（第 i 筆對應第 i 格）。每秒一次，與主牆的
    /// <c>UpdateBadges</c> 同一個節奏。
    /// </summary>
    public void ApplyBadges(IReadOnlyList<MirrorBadge> badges)
    {
        if (_closed)
        {
            return;
        }

        var cells = _cells;
        for (var i = 0; i < cells.Length; i++)
        {
            var cell = cells[i];
            var badge = i < badges.Count ? badges[i] : null;

            cell.BadgeText = badge?.Text ?? string.Empty;
            cell.Label.ToolTip = badge?.Tip;
            cell.Dot.Fill = badge?.DotBrush;
            cell.Dot.Opacity = badge?.DotOpacity ?? 1.0;
            cell.Dot.Visibility = badge?.DotBrush is null ? Visibility.Collapsed : Visibility.Visible;

            // 影格還沒到也要畫（攝影機離線時操作員更需要看到「這格是哪一台、該不該在錄」）。
            cell.Label.Text = WallMirrorLabel.Compose(cell.BadgeText, cell.Name, DateTime.Now);
        }
    }

    /// <summary>
    /// 把這面牆搬到指定的螢幕（工作區最大化）。<paramref name="screen"/> 為
    /// <see langword="null"/> 時：<paramref name="allowWindowedFallback"/> 為真就開在視窗化備用
    /// 位置（操作員自己在單螢幕上按「第二螢幕」的情形），否則關窗——螢幕被拔掉時不縮成
    /// 主螢幕上的小窗，那會蓋住主牆。
    /// </summary>
    /// <remarks>
    /// 座標是 <c>Screen.WorkingArea</c> 的實體像素，直接當 WPF 的裝置獨立單位用：主螢幕與
    /// 鏡像螢幕同 DPI 時完全正確（現場都是同一批 1080p 螢幕），混 DPI 時會有縮放差。
    /// 精確的混 DPI 派置要用 <c>SetWindowPos</c> 的物理座標，那是另一件事——這裡刻意維持
    /// 與先前相同的機制，先讓多面牆彼此不重疊，不順手改掉已經被目視確認過的行為。
    /// </remarks>
    public void PlaceOn(MirrorScreenInfo? screen, bool allowWindowedFallback = false)
    {
        if (_closed)
        {
            return;
        }

        if (screen is null)
        {
            if (allowWindowedFallback)
            {
                WindowState = WindowState.Normal;
                Left = 80;
                Top = 80;
                _screenDeviceName = null;
                return;
            }

            Close();
            return;
        }

        // 同一個螢幕（只換了解析度）就不要再動：Windows 自己會把最大化視窗重排到新的工作區，
        // 這裡再搬一次只會閃一下。
        var moved = !string.Equals(screen.DeviceName, _screenDeviceName, StringComparison.Ordinal);
        _screenDeviceName = screen.DeviceName;
        if (!moved)
        {
            return;
        }

        // 最大化視窗的 Left/Top 會被忽略，要先回到 Normal 才能指定新的工作區。
        WindowState = WindowState.Normal;
        Left = screen.Left;
        Top = screen.Top;
        Width = screen.Width;
        Height = screen.Height;
        WindowState = WindowState.Maximized;
    }

    /// <summary>
    /// 設定格位與頻道對應（依來源的牆序，第 0 台在第 0 格）。主牆在頁簽切換、來源切換、
    /// 群組清單變動時呼叫；<b>必須在 UI 執行緒</b>。
    /// </summary>
    public void SetChannels(IReadOnlyList<ChannelInfo> channels)
    {
        if (_closed)
        {
            return;
        }

        _lastChannels = channels;
        ApplyChannels(channels);
    }

    private void ApplyChannels(IReadOnlyList<ChannelInfo> channels)
    {
        var cells = _cells;
        var wanted = new HashSet<int>();

        for (var i = 0; i < cells.Length; i++)
        {
            var cell = cells[i];
            var channel = i < channels.Count ? channels[i] : null;
            cell.ChannelId = channel?.Id ?? 0;
            cell.Name = channel?.Name ?? string.Empty;
            cell.BadgeText = string.Empty;
            cell.Label.ToolTip = null;
            cell.Label.Text = WallMirrorLabel.Compose(null, cell.Name, DateTime.Now);
            if (cell.ChannelId > 0)
            {
                wanted.Add(cell.ChannelId);
            }

            if (channel is null)
            {
                cell.Pending = null;
                cell.Image.Source = null;
                cell.Bitmap = null;
                cell.Dot.Fill = null;
                cell.Dot.Visibility = Visibility.Collapsed;
            }
        }

        _wanted = wanted;
    }

    /// <summary>
    /// 這個頻道現在有格位嗎？<b>可以在解碼執行緒呼叫</b>（主牆用它決定要不要送影格過來）。
    /// </summary>
    public bool WantsChannel(int channelId) => _wanted.Contains(channelId);

    /// <summary>
    /// 從解碼執行緒收一張影格（<c>MainWindow.OnCellFrame</c>）：每格只留最新一張，
    /// 排在 UI 執行緒以 Render 優先權畫。
    /// </summary>
    public void PostFrame(int channelId, VideoFrame frame)
    {
        if (_closed)
        {
            return;
        }

        var cells = _cells;
        for (var i = 0; i < cells.Length; i++)
        {
            var cell = cells[i];
            if (cell.ChannelId != channelId)
            {
                continue;
            }

            cell.Pending = frame;
            if (cell.RenderScheduled)
            {
                continue;
            }

            cell.RenderScheduled = true;
            var index = i;
            Dispatcher.BeginInvoke(new Action(() => RenderCell(index, cell)), DispatcherPriority.Render);
        }
    }

    /// <summary>
    /// 畫一格的待畫影格（UI 執行緒）。格位可能在排隊期間被重建，所以要驗身分。
    /// </summary>
    private void RenderCell(int index, MirrorCell cell)
    {
        cell.RenderScheduled = false;

        var frame = cell.Pending;
        cell.Pending = null;
        if (_closed || frame is null)
        {
            return;
        }

        var cells = _cells;
        if (index < 0 || index >= cells.Length || !ReferenceEquals(cells[index], cell))
        {
            // 排隊期間切了分割：這一格已經不是現在那一格，畫上去只會出現在錯的位置。
            return;
        }

        if (cell.Bitmap is null || cell.Bitmap.PixelWidth != frame.Width || cell.Bitmap.PixelHeight != frame.Height)
        {
            cell.Bitmap = new WriteableBitmap(frame.Width, frame.Height, 96, 96, System.Windows.Media.PixelFormats.Bgr24, null);
            cell.Image.Source = cell.Bitmap;
        }

        cell.Bitmap.Lock();
        try
        {
            cell.Bitmap.WritePixels(
                new Int32Rect(0, 0, frame.Width, frame.Height),
                frame.Pixels,
                frame.Stride,
                0);
        }
        finally
        {
            cell.Bitmap.Unlock();
        }

        // 時間 OSD 每 500ms 一次：每幀改 TextBlock 會讓 WPF 每秒重排上百次。
        var ticks = Environment.TickCount64;
        if (ticks - cell.LastLabelTicks > 500)
        {
            cell.LastLabelTicks = ticks;
            cell.Label.Text = WallMirrorLabel.Compose(cell.BadgeText, cell.Name, frame.TimestampUtc.ToLocalTime());
        }
    }

    private void OnCloseClicked(object sender, RoutedEventArgs e) => Close();

    /// <summary>「再加一面」：螢幕的選擇留給主視窗（它才知道哪個螢幕還沒被拿走）。</summary>
    private void OnAddClicked(object sender, RoutedEventArgs e) => AddRequested?.Invoke(this, EventArgs.Empty);

    /// <summary>循環切換分割（1→2→4→9→16→1）。</summary>
    private void OnSplitClicked(object sender, RoutedEventArgs e)
    {
        var options = MirrorWallBudget.SplitOptions;
        var current = options.ToList().IndexOf(CurrentSplit);
        SetSplit(options[(current + 1) % options.Count]);
    }

    private void OnWindowKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            Close();
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        Shutdown();
        base.OnClosed(e);
    }

    /// <summary>清格位並停止轉發（主視窗關閉或鏡像窗關閉時呼叫；可重複呼叫）。</summary>
    public void Shutdown()
    {
        _closed = true;
        foreach (var cell in _cells)
        {
            cell.Pending = null;
            cell.Image.Source = null;
            cell.Bitmap = null;
        }

        _wanted = [];
    }
}
