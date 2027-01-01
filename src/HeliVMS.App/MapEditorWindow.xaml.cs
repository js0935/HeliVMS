using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using HeliVMS.Recording;
using HeliVMS.Shared;
using HeliVMS.Storage;

namespace HeliVMS.App;

/// <summary>
/// 地圖編輯器（全螢幕三欄）：左＝圖層（地圖清單與新增／啟停／刪除）與顯示圖層過濾、
/// 中＝大型編輯畫布（點擊放置、拖曳圖釘、滾輪縮放）、右＝圖釘屬性（角度／FOV／深度）與清單。
/// </summary>
/// <remarks>
/// 原本編輯器塞在設定中心的分頁裡：畫布固定 210px 高、其餘控制項垂直疊成一長條，
/// 操作員得先拉捲軸才知道圖釘該放哪。這裡整窗重排，畫布吃到主畫面的其餘全部。
/// 座標仍以 0..1 比例存檔（縮放只換顯示尺寸，不動資料）。
/// </remarks>
public partial class MapEditorWindow : Window
{
    private readonly SqliteStore _store;
    private readonly string _mapsRoot;
    private readonly MapRepository _maps;
    private readonly IoRepository _io;

    private sealed record MapRow(int Id, string Name, string SizeLabel, string EnabledLabel);
    private sealed record MapPinRow(int Id, string DeviceType, string TypeLabel, int ChannelId, string PositionLabel, string EnabledLabel, string Name, string DoorLiveLabel);

    private double _mapPinImageW;
    private double _mapPinImageH;
    private BitmapImage? _mapPinBitmap;
    private FrameworkElement? _dragPin;
    private bool _showCameras = true;
    private bool _showIo = true;
    private double _zoom = 1.0;
    private int? _selectedPinDeviceId;
    private bool _loadingPinDoorLive;

    /// <summary>§449 關聯線下拉的節點選項（種類＋id＋顯示名稱）。</summary>
    private sealed record LinkNodeOption(string Kind, long Id, string Display);

    /// <summary>§449 目前地圖的關聯線清單（與 MapLinkList 索引對應）。</summary>
    private readonly List<MapLink> _editorLinks = new();

    /// <summary>§449 目前地圖的分區清單（與 MapZoneList 索引對應）。</summary>
    private readonly List<MapZone> _editorZones = new();

    /// <summary>§449 分區繪製狀態：是否繪製中、已點頂點（比例座標）、正在編輯的分區 id。</summary>
    private bool _zoneDrawing;
    private readonly List<(double X, double Y)> _zoneVertices = new();
    private int? _editingZoneId;

    public MapEditorWindow(SqliteStore store, string mapsRoot, IoRepository io)
    {
        InitializeComponent();
        _store = store;
        _mapsRoot = mapsRoot;
        _maps = new MapRepository(store);
        _io = io;
        ApplyI18n();
        LoadDoorLiveSettings();
        Loaded += (_, _) => ReloadMaps();

        // 編輯畫布也要「整張看得到」：視窗尺寸改變時重算（視窗剛開時 Viewport 是 0）。
        MapPinScroll.SizeChanged += (_, _) => ApplyMapPinFit();
    }

    /// <summary>依現況語言套用標題、欄位與按鈕文字。</summary>
    private void ApplyI18n()
    {
        Title = Localizer.T("MapEditor.Title");
        MapEditorTitle.Text = Localizer.T("MapEditor.Title");
        MapLayersHeading.Text = Localizer.T("MapEditor.Layers");
        MapAddHeading.Text = Localizer.T("MapEditor.AddMap");
        MapNameLabel.Text = Localizer.T("MapEditor.MapName");
        MapImageLabel.Text = Localizer.T("MapEditor.MapImage");
        MapBrowseButton.Content = Localizer.T("MapEditor.Browse");
        MapAddButton.Content = Localizer.T("MapEditor.Add");
        MapRefreshButton.Content = Localizer.T("MapEditor.Refresh");
        MapToggleButton.Content = Localizer.T("MapEditor.Toggle");
        MapAutoLayoutButton.Content = Localizer.T("MapEditor.AutoLayout");
        MapDeleteButton.Content = Localizer.T("MapEditor.Delete");
        MapScaleLabel.Text = Localizer.T("MapEditor.Scale");
        MapApplyScaleButton.Content = Localizer.T("MapEditor.ApplyScale");
        MapShowHeading.Text = Localizer.T("MapEditor.ShowLayers");
        MapLayerCamerasCheck.Content = Localizer.T("MapEditor.ShowCameras");
        MapLayerIoCheck.Content = Localizer.T("MapEditor.ShowIo");
        MapDoorLiveHeading.Text = Localizer.T("MapEditor.DoorLiveHeading");
        MapDoorLiveCheck.Content = Localizer.T("MapEditor.DoorLiveEnable");
        MapDoorLiveSecondsLabel.Text = Localizer.T("MapEditor.DoorLiveSeconds");
        MapDoorLiveApplyButton.Content = Localizer.T("MapEditor.DoorLiveApply");
        MapPinDoorLiveHeading.Text = Localizer.T("MapEditor.PinDoorLiveHeading");
        MapPinDoorLiveFollowCheck.Content = Localizer.T("MapEditor.PinDoorLiveFollow");
        MapPinDoorLiveCheck.Content = Localizer.T("MapEditor.DoorLiveEnable");
        MapPinDoorLiveSecondsLabel.Text = Localizer.T("MapEditor.DoorLiveSeconds");
        MapPinDoorLiveApplyButton.Content = Localizer.T("MapEditor.DoorLiveApply");
        MapPinHeading.Text = Localizer.T("MapEditor.AddPin");
        MapPinKindLabel.Text = Localizer.T("MapEditor.Kind");
        ApplyPinKindItemTexts();
        MapPinDeviceLabel.Text = Localizer.T("MapEditor.Device");
        MapPlacePinButton.Content = Localizer.T("MapEditor.Place");
        MapPinPropsHeading.Text = Localizer.T("MapEditor.PinProps");
        MapPinAngleLabel.Text = Localizer.T("MapEditor.Angle");
        MapRotatePinButton.ToolTip = Localizer.T("MapEditor.Rotate45");
        MapPinDepthLabel.Text = Localizer.T("MapEditor.Depth");
        MapApplyGeometryButton.Content = Localizer.T("MapEditor.ApplyGeometry");
        MapDeletePinButton.Content = Localizer.T("MapEditor.DeletePin");
        MapPinListHeading.Text = Localizer.T("MapEditor.PinList");
        MapColName.Header = Localizer.T("MapEditor.ColName");
        MapColSize.Header = Localizer.T("MapEditor.ColSize");
        MapColEnabled.Header = Localizer.T("MapEditor.ColEnabled");
        MapPinColType.Header = Localizer.T("MapEditor.ColType");
        MapPinColName.Header = Localizer.T("MapEditor.ColName");
        MapPinColPosition.Header = Localizer.T("MapEditor.ColPosition");
        MapPinColEnabled.Header = Localizer.T("MapEditor.ColEnabled");
        MapPinColDoorLive.Header = Localizer.T("MapEditor.ColDoorLive");
        MapLinkHeading.Text = Localizer.T("MapEditor.LinkHeading");
        MapLinkSourceLabel.Text = Localizer.T("MapEditor.LinkSource");
        MapLinkTargetLabel.Text = Localizer.T("MapEditor.LinkTarget");
        MapLinkTypeLabel.Text = Localizer.T("MapEditor.LinkType");
        MapLinkAddButton.Content = Localizer.T("MapEditor.LinkAdd");
        MapLinkToggleButton.Content = Localizer.T("MapEditor.LinkToggle");
        MapLinkDeleteButton.Content = Localizer.T("MapEditor.LinkDelete");
        MapZoneHeading.Text = Localizer.T("MapEditor.ZoneHeading");
        MapZoneDrawButton.Content = Localizer.T("MapEditor.ZoneDraw");
        MapZoneFinishButton.Content = Localizer.T("MapEditor.ZoneFinish");
        MapZoneCancelButton.Content = Localizer.T("MapEditor.ZoneCancel");
        MapZoneNameLabel.Text = Localizer.T("MapEditor.ZoneName");
        MapZoneColorLabel.Text = Localizer.T("MapEditor.ZoneColor");
        MapZoneDoorIdsLabel.Text = Localizer.T("MapEditor.ZoneDoorIds");
        MapZoneIoPortIdsLabel.Text = Localizer.T("MapEditor.ZoneIoPortIds");
        MapZoneAddButton.Content = Localizer.T("MapEditor.ZoneAdd");
        MapZoneUpdateButton.Content = Localizer.T("MapEditor.ZoneUpdate");
        MapZoneDeleteButton.Content = Localizer.T("MapEditor.ZoneDelete");
        MapEditorHint.Text = Localizer.T("MapEditor.Hint");
        CloseButton.ToolTip = Localizer.T("MapEditor.CloseTip");
        MapLeftSplitter.ToolTip = Localizer.T("MapEditor.SplitterTip");
        MapRightSplitter.ToolTip = Localizer.T("MapEditor.SplitterTip");
    }

    /// <summary>
    /// 釘點種類下拉的三個選項文字。XAML 的 ComboBoxItem 只帶 Tag（camera／di／do），
    /// Content 留給這裡依目前語言填入——否則下拉只看得到空白（§405）。
    /// </summary>
    private void ApplyPinKindItemTexts()
    {
        foreach (var item in MapPinKindCombo.Items.OfType<ComboBoxItem>())
        {
            item.Content = (item.Tag as string) switch
            {
                "camera" => Localizer.T("Settings.MapPinKindCamera"),
                "do" => Localizer.T("Settings.MapPinKindDo"),
                "door" => Localizer.T("Settings.MapPinKindDoor"),
                _ => Localizer.T("Settings.MapPinKindDi"),
            };
        }
    }

    /// <summary>§428 讀取「刷卡時顯示即時畫面」開關與秒數（地圖視窗每次刷卡即時重讀，改完立刻生效）。</summary>
    private void LoadDoorLiveSettings()
    {
        try
        {
            var settings = new SettingsRepository(_store);
            MapDoorLiveCheck.IsChecked = MapDoorSwipe.LiveEnabled(settings.Get(MapDoorSwipe.LiveOnSwipeSettingKey));
            MapDoorLiveSecondsBox.Text = MapDoorSwipe.LiveSeconds(settings.Get(MapDoorSwipe.LiveSecondsSettingKey))
                .ToString(CultureInfo.InvariantCulture);
        }
        catch (Exception ex)
        {
            Report(ex.Message);
        }
    }

    private void OnDoorLiveSettingChanged(object sender, RoutedEventArgs e)
    {
        // InitializeComponent 解析 XAML 時 IsChecked 就會觸發，欄位還沒指定——要擋。
        if (MapDoorLiveCheck is null || MapDoorLiveSecondsBox is null)
        {
            return;
        }

        SaveDoorLiveSettings();
    }

    private void OnDoorLiveApplyClicked(object sender, RoutedEventArgs e) => SaveDoorLiveSettings();

    /// <summary>§428 寫回開關與顯示秒數（秒數夾在 1–60，壞值退回 5）。</summary>
    private void SaveDoorLiveSettings()
    {
        try
        {
            var settings = new SettingsRepository(_store);
            var enabled = MapDoorLiveCheck.IsChecked == true;
            var seconds = MapDoorSwipe.LiveSeconds(MapDoorLiveSecondsBox.Text);
            settings.Set(MapDoorSwipe.LiveOnSwipeSettingKey, enabled ? "1" : "0");
            settings.Set(MapDoorSwipe.LiveSecondsSettingKey, seconds.ToString(CultureInfo.InvariantCulture));
            MapDoorLiveSecondsBox.Text = seconds.ToString(CultureInfo.InvariantCulture);
            Report(string.Format(
                CultureInfo.InvariantCulture,
                Localizer.T("MapEditor.DoorLiveSaved"),
                Localizer.T(enabled ? "MapEditor.DoorLiveOn" : "MapEditor.DoorLiveOff"),
                seconds));
        }
        catch (Exception ex)
        {
            Report(ex.Message);
        }
    }

    private MapRecord? SelectedMap =>
        MapMapsList.SelectedItem is MapRow r ? _maps.GetMap(r.Id) : null;

    private void Report(string text) => MapEditorReport.Text = text;

    private void OnCloseClicked(object sender, RoutedEventArgs e) => Close();

    private void OnWindowKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            Close();
        }
    }

    private void ReloadMaps()
    {
        var previous = MapMapsList.SelectedItem is MapRow r ? r.Id : (int?)null;
        MapMapsList.ItemsSource = _maps.ListMaps()
            .Select(m => new MapRow(
                m.Id,
                m.Name,
                $"{m.Width}×{m.Height}",
                m.Enabled ? Localizer.T("Settings.Enabled") : Localizer.T("Settings.Disabled")))
            .ToList();
        if (previous is int pid && MapMapsList.ItemsSource is IEnumerable<MapRow> rows)
        {
            MapMapsList.SelectedItem = rows.FirstOrDefault(x => x.Id == pid);
        }

        ReloadMapPins();
    }

    private void OnMapSelectionChanged(object sender, SelectionChangedEventArgs e) => ReloadMapPins();

    private void OnMapRefreshClicked(object sender, RoutedEventArgs e) => ReloadMaps();

    private void ReloadMapPins()
    {
        ReloadMapPinChannelCombo();
        ClearEditorDots();

        if (MapPinList != null) MapPinList.ItemsSource = null;
        _selectedPinDeviceId = null;
        ResetPinDoorLiveSettings();
        var map = SelectedMap;
        if (map is null)
        {
            _mapPinBitmap = null;
            _mapPinImageW = 0;
            _mapPinImageH = 0;
            MapPinImage.Source = null;
            MapPinCanvas.Width = 0;
            MapPinCanvas.Height = 0;
            MapPinImage.Stretch = Stretch.None;
            return;
        }

        BitmapImage bitmap;
        try
        {
            bitmap = LoadBitmap(map.ImagePath);
        }
        catch (Exception ex)
        {
            Report(string.Format(Localizer.T("Settings.MapLoadFailed"), ex.Message));
            return;
        }

        if (MapScaleBox != null)
        {
            MapScaleBox.Text = map.ScaleMPerPx.ToString("0.###", CultureInfo.InvariantCulture);
        }

        _mapPinImageW = bitmap.PixelWidth;
        _mapPinImageH = bitmap.PixelHeight;
        _mapPinBitmap = bitmap;

        ApplyMapPinFit();

        var cameras = new ChannelRepository(_store).List().ToDictionary(c => c.Id, c => c.Name);
        var ios = _io.ListChannels().ToDictionary(c => c.Id, c => c.Name);
        var doors = new AccessDoorRepository(_store).List().ToDictionary(d => (int)d.Id, d => d.Name);
        var settings = new SettingsRepository(_store);

        MapPinList!.ItemsSource = _maps.ListDevices(map.Id)
            .Select(p =>
            {
                var dt = p.DeviceType?.ToLowerInvariant() ?? "camera";
                var typeLabel = dt switch
                {
                    "camera" => Localizer.T("Settings.MapPinKindCamera"),
                    "do" => Localizer.T("Settings.MapPinKindDo"),
                    "door" => Localizer.T("Settings.MapPinKindDoor"),
                    _ => Localizer.T("Settings.MapPinKindDi"),
                };
                return new MapPinRow(
                    p.Id,
                    dt,
                    typeLabel,
                    p.ChannelId,
                    $"({p.X:0.00}, {p.Y:0.00})",
                    p.Enabled ? Localizer.T("Settings.Enabled") : Localizer.T("Settings.Disabled"),
                    dt switch
                    {
                        "camera" => cameras.TryGetValue(p.ChannelId, out var cn)
                            ? cn
                            : string.Format(Localizer.T("Settings.MapChannelFallback"), p.ChannelId),
                        "door" => doors.TryGetValue(p.ChannelId, out var doorName)
                            ? doorName
                            : string.Format(Localizer.T("Settings.MapDoorFallback"), p.ChannelId),
                        _ => ios.TryGetValue(p.ChannelId, out var ioName) ? ioName : $"IO #{p.ChannelId}",
                    },
                    // §431：清單直接看得出這顆卡機是跟隨全域還是自己一組（開啟 N 秒／關閉）。
                    dt == "door" ? PinDoorLiveLabel(settings, p.Id) : "—");
            })
            .ToList();

        CreateMapPinDots(map.Id);
        LayoutMapPins();
        // §449：關聯線與分區編輯（右欄清單與下拉都依目前地圖重建）。
        ReloadMapLinks(map.Id);
        ReloadMapZones(map.Id);
    }

    private void ClearEditorDots()
    {
        for (int i = MapPinCanvas.Children.Count - 1; i >= 0; i--)
        {
            var c = MapPinCanvas.Children[i];
            if (c is Ellipse el && el.Tag is string s && s.StartsWith("md:", StringComparison.Ordinal))
            {
                try { MapPinCanvas.Children.RemoveAt(i); } catch { }
            }
        }
    }

    /// <summary>讓整張平面圖剛好塞進編輯畫布（等比、不放大超過 2 倍），並重排圖釘。</summary>
    private void ApplyMapPinFit()
    {
        if (_mapPinBitmap is null || _mapPinImageW <= 0 || _mapPinImageH <= 0)
        {
            return;
        }

        MapPinImage.Source = _mapPinBitmap;
        var vw = MapPinScroll?.ViewportWidth ?? 0;
        var vh = MapPinScroll?.ViewportHeight ?? 0;
        if (vw < 32 && MapPinScroll is { ActualWidth: > 32 })
        {
            vw = MapPinScroll.ActualWidth - 4;
        }
        if (vh < 32 && MapPinScroll is { ActualHeight: > 32 })
        {
            vh = MapPinScroll.ActualHeight - 4;
        }

        var scale = _zoom;
        if (vw >= 32 && vh >= 32)
        {
            // 上限 4.0：畫布比原圖大時允許放大到填滿畫布（操作員要的是「地圖盡量大」），
            // 不再退回 1.0——那會在大螢幕上留下一大片空白，地圖縮在中間。
            var fit = Math.Clamp(Math.Min((vw - 2) / _mapPinImageW, (vh - 2) / _mapPinImageH), 0.02, 4.0);
            // _zoom 是「相對整張可見」的倍率：1＝整張剛好容納，滾輪最大 8 倍（再大只是模糊）。
            scale = Math.Clamp(fit * _zoom, 0.02, 8.0);
        }

        MapPinCanvas.Width = _mapPinImageW * scale;
        MapPinCanvas.Height = _mapPinImageH * scale;
        MapPinImage.Stretch = Stretch.Fill;
        MapPinImage.Width = MapPinCanvas.Width;
        MapPinImage.Height = MapPinCanvas.Height;
        Canvas.SetLeft(MapPinImage, 0);
        Canvas.SetTop(MapPinImage, 0);
        Canvas.SetZIndex(MapPinImage, 0);
        LayoutMapPins();
    }

    private void LayoutMapPins()
    {
        var w = MapPinCanvas.Width;
        var h = MapPinCanvas.Height;
        if (w <= 0 || h <= 0 || SelectedMap is not { } map)
        {
            return;
        }

        var positions = _maps.ListDevices(map.Id).ToDictionary(p => p.Id);
        foreach (var child in MapPinCanvas.Children.OfType<Ellipse>())
        {
            if (!TryParsePinTag(child.Tag as string, out var id, out _)
                || !positions.TryGetValue(id, out var device))
            {
                continue;
            }

            Canvas.SetLeft(child, Math.Clamp(device.X, 0, 1) * w - child.Width / 2);
            Canvas.SetTop(child, Math.Clamp(device.Y, 0, 1) * h - child.Height / 2);
        }
    }

    private void CreateMapPinDots(int mapId)
    {
        foreach (var p in _maps.ListDevices(mapId))
        {
            var dt = p.DeviceType?.ToLowerInvariant() ?? "camera";
            var visible = dt switch
            {
                "camera" => _showCameras,
                "door" => true,
                _ => _showIo,
            };
            var color = dt switch
            {
                "camera" => Color.FromRgb(52, 211, 153),
                "di" => Color.FromRgb(96, 165, 250),
                "door" => Color.FromRgb(236, 72, 153),
                _ => Color.FromRgb(245, 158, 11),
            };
            var icon = MapPinIcons.Brush(dt switch
            {
                "camera" => "camera_normal",
                "door" => "door_normal",
                "do" => "do_normal",
                _ => "di_normal",
            });
            var dot = new Ellipse
            {
                Width = 26,
                Height = 26,
                Fill = icon ?? new SolidColorBrush(color),
                Stroke = new SolidColorBrush(color),
                StrokeThickness = 2,
                Tag = $"md:{p.Id}:{dt}",
                ToolTip = $"{p.DeviceType} #{p.ChannelId} ({p.X:0.00}, {p.Y:0.00})",
                Visibility = visible ? Visibility.Visible : Visibility.Collapsed,
                IsHitTestVisible = visible,
                Opacity = p.Enabled ? 1.0 : 0.7,
                RenderTransformOrigin = new Point(0.5, 0.5),
                RenderTransform = new RotateTransform(p.Angle)
            };
            Canvas.SetZIndex(dot, 50000);
            dot.MouseLeftButtonDown += OnMapPinDragStart;
            dot.MouseMove += OnMapPinDragMove;
            dot.MouseLeftButtonUp += OnMapPinDragEnd;
            MapPinCanvas.Children.Add(dot);
        }
    }

    private void OnLayerFilterChanged(object sender, RoutedEventArgs e)
    {
        // InitializeComponent 還在解析 XAML 時，IsChecked="True" 就會觸發 Checked，
        // 但此時 MapLayerCamerasCheck／MapPinCanvas 的欄位還沒被指定——一定要擋。
        if (MapLayerCamerasCheck is null || MapLayerIoCheck is null || MapPinCanvas is null)
        {
            return;
        }

        _showCameras = MapLayerCamerasCheck.IsChecked == true;
        _showIo = MapLayerIoCheck.IsChecked == true;
        foreach (var child in MapPinCanvas.Children.OfType<Ellipse>())
        {
            if (!TryParsePinTag(child.Tag as string, out _, out var kind))
            {
                continue;
            }

            var visible = kind == "door" || (kind == "camera" ? _showCameras : _showIo);
            child.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
            child.IsHitTestVisible = visible;
        }
    }

    /// <summary>解析編輯器圖釘 Tag（<c>md:{id}:{kind}</c>）；舊格式 <c>md:{id}</c> 仍視為攝影機。</summary>
    private static bool TryParsePinTag(string? tag, out int id, out string kind)
    {
        id = 0;
        kind = "camera";
        if (tag is null || !tag.StartsWith("md:", StringComparison.Ordinal))
        {
            return false;
        }

        var rest = tag.AsSpan("md:".Length);
        var sep = rest.IndexOf(':');
        var idSpan = sep >= 0 ? rest[..sep] : rest;
        if (sep >= 0)
        {
            kind = rest[(sep + 1)..].ToString();
        }
        return int.TryParse(idSpan, out id);
    }

    private string PinKind()
        => (MapPinKindCombo?.SelectedItem as ComboBoxItem)?.Tag as string ?? "camera";

    private void OnMapPinKindChanged(object sender, SelectionChangedEventArgs e)
    {
        // 換圖層等於換一組設備，保留舊選取沒有意義（camera id 與 io id 會撞號）。
        try { ReloadMapPinChannelCombo(keepSelection: false); } catch { }
        MapPinHelpText.Text = Localizer.T("Settings.MapPinEditHint");
    }

    private void ReloadMapPinChannelCombo(bool keepSelection = true)
    {
        var previous = keepSelection && (MapPinChannelCombo.SelectedItem as ComboBoxItem)?.Tag is int prevId
            ? prevId
            : (int?)null;

        var kind = PinKind();
        var placed = new HashSet<(string Type, int Id)>();
        if (SelectedMap is { } map)
        {
            foreach (var p in _maps.ListDevices(map.Id))
            {
                placed.Add((p.DeviceType.ToLowerInvariant(), p.ChannelId));
            }
        }

        var suffix = Localizer.T("Settings.MapAlreadyPlaced");
        MapPinChannelCombo.Items.Clear();
        foreach (var (type, id, name) in PlaceableDevices(kind))
        {
            var isPlaced = placed.Contains((type, id));
            MapPinChannelCombo.Items.Add(new ComboBoxItem
            {
                Content = isPlaced ? $"{name}（#{id}）{suffix}" : $"{name}（#{id}）",
                Tag = id,
                IsEnabled = !isPlaced,
            });
        }

        // 先找回原本選取的那一台，其次退而求其次選第一個還能放的；全都放過就讓清單停在
        // 第一個（停用）項目並關掉放置鈕，避免操作員按了只得到「重複新增」的例外訊息。
        var items = MapPinChannelCombo.Items.OfType<ComboBoxItem>().ToList();
        MapPinChannelCombo.SelectedItem =
            items.FirstOrDefault(i => i.IsEnabled && i.Tag is int id && id == previous)
            ?? items.FirstOrDefault(i => i.IsEnabled)
            ?? items.FirstOrDefault();

        MapPlacePinButton.IsEnabled = MapPinChannelCombo.SelectedItem is ComboBoxItem { IsEnabled: true };
    }

    private void OnMapPlacePinClicked(object sender, RoutedEventArgs e)
    {
        MapPinCanvas.Cursor = System.Windows.Input.Cursors.Cross;
        try { ReloadMapPinChannelCombo(); } catch { }
        MapPinHelpText.Text = Localizer.T("Settings.MapPinReadyHint");
    }

    /// <summary>列出目前圖層可放置的設備（型別、頻道 id、顯示名稱）。</summary>
    private IEnumerable<(string Type, int Id, string Name)> PlaceableDevices(string kind)
    {
        if (kind == "camera")
        {
            foreach (var c in new ChannelRepository(_store).List())
            {
                yield return ("camera", c.Id, $"{Localizer.T("Settings.MapPinKindCamera")} {c.Name}");
            }

            yield break;
        }

        if (kind == "door")
        {
            foreach (var d in new AccessDoorRepository(_store).List())
            {
                yield return ("door", (int)d.Id, $"{Localizer.T("Settings.MapPinKindDoor")} {d.Name}");
            }

            yield break;
        }

        var modules = _io.ListDevices().ToDictionary(d => d.Id, d => d.Name);
        foreach (var c in _io.ListChannels())
        {
            var direction = c.Direction?.ToLowerInvariant() ?? "di";
            if (kind != "io" && direction != kind)
            {
                continue;
            }

            var label = direction == "do"
                ? Localizer.T("Settings.MapPinKindDo")
                : Localizer.T("Settings.MapPinKindDi");

            // 帶模組名：ADAM 的通道名是 DI 1／DO 1，兩顆模組的同號接點會在下拉裡變成
            // 兩個看不出差別的選項，而放到地圖上的圖釘也分不出來。
            var module = modules.GetValueOrDefault(c.DeviceId);
            yield return (direction, c.Id, $"{label} {IoContactLabel.ModuleChannel(c.Name, module, c.DeviceId)}");
        }
    }

    private void OnMapBrowseClicked(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Filter = Localizer.T("Settings.MapFileFilter"),
            Title = Localizer.T("Settings.MapFileDialogTitle"),
        };
        if (dlg.ShowDialog(this) == true)
        {
            MapImageBox.Text = dlg.FileName;
        }
    }

    private void OnMapAddClicked(object sender, RoutedEventArgs e)
    {
        var name = string.IsNullOrWhiteSpace(MapNameBox.Text) ? Localizer.T("Settings.MapDefaultName") : MapNameBox.Text.Trim();
        var source = MapImageBox.Text.Trim();
        if (source.Length == 0)
        {
            var dlg = new Microsoft.Win32.OpenFileDialog
            {
                Filter = Localizer.T("Settings.MapFileFilter"),
                Title = Localizer.T("Settings.MapFileDialogTitle"),
            };
            if (dlg.ShowDialog(this) == true)
            {
                source = dlg.FileName;
                MapImageBox.Text = source;
            }
            else
            {
                Report(Localizer.T("Settings.MapNameImageRequired"));
                return;
            }
        }

        if (!File.Exists(source))
        {
            Report(string.Format(Localizer.T("Settings.MapImageMissing"), source));
            return;
        }

        if (string.Equals(System.IO.Path.GetExtension(source), ".dxf", StringComparison.OrdinalIgnoreCase))
        {
            AddDxfMap(name, source);
            return;
        }

        BitmapImage bitmap;
        try
        {
            bitmap = LoadBitmap(source);
        }
        catch (Exception ex)
        {
            Report(string.Format(Localizer.T("Settings.MapImageUnreadable"), ex.Message));
            return;
        }

        Directory.CreateDirectory(_mapsRoot);
        var ext = System.IO.Path.GetExtension(source);
        if (ext.Length == 0)
        {
            ext = ".png";
        }

        var target = System.IO.Path.Combine(_mapsRoot, $"map-{Guid.NewGuid():N}{ext}");
        File.Copy(source, target, overwrite: true);

        _maps.AddMap(name, target, bitmap.PixelWidth, bitmap.PixelHeight, sortOrder: _maps.ListMaps().Count);
        MapNameBox.Clear();
        MapImageBox.Clear();
        Report(string.Format(Localizer.T("Settings.MapAdded"), name, bitmap.PixelWidth, bitmap.PixelHeight));
        ReloadMaps();
    }

    /// <summary>
    /// 匯入 DXF：解析 → 投影 → 點陣化成 PNG → 建地圖列。
    /// </summary>
    /// <remarks>
    /// DXF 的圖面單位由 <c>$INSUNITS</c> 宣告，換算出來就是「每個像素幾公尺」，
    /// 沒有宣告時刻意保持未標定（比例尺 0）而不是猜公尺：猜錯會讓攝影機扇形半徑
    /// 差一個數量級，而畫面上只是一塊大小不太對的扇形，沒有人會發現是比例尺的問題。
    /// </remarks>
    private void AddDxfMap(string name, string source)
    {
        MapDxfDocument document;
        try
        {
            document = MapDxfParser.ParseFile(source);
        }
        catch (Exception ex) when (ex is MapDxfException or IOException or UnauthorizedAccessException)
        {
            Report(string.Format(Localizer.T("Settings.MapDxfFailed"), ex.Message));
            return;
        }

        var projection = MapDxfProjection.Create(document.Bounds);
        // 非 ASCII（中文）文字交給 GDI+ 字型引擎畫成點陣；沒有可用字型時退回 5×7 ASCII 字型。
        var image = MapDxfRasterizer.Render(document, projection, textRenderer: Services.DxfTextRenderer.Render);

        Directory.CreateDirectory(_mapsRoot);
        var target = System.IO.Path.Combine(_mapsRoot, $"map-{Guid.NewGuid():N}.png");
        int id;
        try
        {
            SavePng(image, target);
            id = _maps.AddMap(name, target, image.Width, image.Height, sortOrder: _maps.ListMaps().Count);
        }
        catch (Exception ex)
        {
            try
            {
                File.Delete(target);
            }
            catch
            {
                // 匯入已經失敗；殘留一個沒被索引指到的 PNG 不影響操作，不要蓋掉真正的原因。
            }

            Report(string.Format(Localizer.T("Settings.MapDxfFailed"), ex.Message));
            return;
        }

        var report = string.Format(Localizer.T("Settings.MapDxfImported"), name, image.Width, image.Height);
        if (document.MetersPerUnit is { } metersPerUnit)
        {
            var scale = metersPerUnit / projection.PixelsPerUnit;
            if (double.IsFinite(scale) && scale > 0)
            {
                _maps.SetMapScale(id, scale);
                report += " " + string.Format(Localizer.T("Settings.MapDxfScaleDetected"), MapGeometry.ScaleLabel(scale));
            }
        }
        else
        {
            report += " " + Localizer.T("Settings.MapDxfUncalibrated");
        }

        MapNameBox.Clear();
        MapImageBox.Clear();
        Report(report);
        ReloadMaps();
    }

    /// <summary>把點陣圖存成 PNG（地圖視窗與編輯器都只吃一般圖檔）。</summary>
    private static void SavePng(MapDxfImage image, string path)
    {
        var bitmap = BitmapSource.Create(
            image.Width,
            image.Height,
            96,
            96,
            PixelFormats.Bgra32,
            palette: null,
            image.Bgra,
            image.Width * 4);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = File.Create(path);
        encoder.Save(stream);
    }

    private void OnMapToggleClicked(object sender, RoutedEventArgs e)
    {
        if (SelectedMap is not { } map)
        {
            Report(Localizer.T("Settings.SelectMapFirst"));
            return;
        }

        _maps.SetMapEnabled(map.Id, !map.Enabled);
        ReloadMaps();
    }

    private void OnMapDeleteClicked(object sender, RoutedEventArgs e)
    {
        if (SelectedMap is not { } map)
        {
            Report(Localizer.T("Settings.SelectMapFirst"));
            return;
        }

        _maps.DeleteMap(map.Id);
        Report(string.Format(Localizer.T("Settings.MapDeleted"), map.Name));
        ReloadMaps();
    }

    private void OnMapApplyScaleClicked(object sender, RoutedEventArgs e)
    {
        if (SelectedMap is not { } map)
        {
            Report(Localizer.T("Settings.SelectMapFirst"));
            return;
        }

        if (!double.TryParse(MapScaleBox.Text?.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var scale) || scale < 0)
        {
            Report(Localizer.T("Settings.MapScaleInvalid"));
            return;
        }

        try
        {
            _maps.SetMapScale(map.Id, scale);
            Report(scale > 0
                ? string.Format(Localizer.T("Settings.MapScaleSet"), map.Name, MapGeometry.ScaleLabel(scale))
                : string.Format(Localizer.T("Settings.MapScaleCleared"), map.Name));
        }
        catch (ArgumentOutOfRangeException ex)
        {
            Report(ex.Message);
        }

        ReloadMaps();
    }

    private void OnMapAutoLayoutClicked(object sender, RoutedEventArgs e)
    {
        if (SelectedMap is not { } map)
        {
            Report(Localizer.T("Settings.SelectMapFirst"));
            return;
        }

        var pins = _maps.ListDevices(map.Id).ToList();
        if (pins.Count == 0)
        {
            Report(Localizer.T("Settings.MapLayoutNone"));
            return;
        }

        var placements = MapLayout.Resolve(
            pins.Select(d => new MapLayout.Pin(d.Id, d.X, d.Y)).ToList());
        var byId = placements.ToDictionary(p => p.Id);
        foreach (var d in pins)
        {
            if (!byId.TryGetValue(d.Id, out var placed)) continue;
            try { _maps.SetDevicePosition(d.Id, placed.X, placed.Y); } catch { }
        }

        ReloadMapPins();
        Report(string.Format(Localizer.T("Settings.MapLayoutDone"), placements.Count));
    }

    private void OnMapPinSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (MapPinList.SelectedItem is not MapPinRow row)
        {
            return;
        }

        var dev = _maps.GetDevice(row.Id);
        if (dev is null)
        {
            return;
        }

        MapPinAngleBox.Text = dev.Angle.ToString("0.###", CultureInfo.InvariantCulture);
        MapPinFovBox.Text = dev.FovDeg.ToString("0.###", CultureInfo.InvariantCulture);
        MapPinDepthBox.Text = dev.FovDepth.ToString("0.###", CultureInfo.InvariantCulture);
        _selectedPinDeviceId = row.Id;
        LoadPinDoorLiveSettings(row);
    }

    /// <summary>§431 圖釘清單的「刷卡畫面」欄：卡機圖釘顯示跟隨全域／開啟 N 秒／關閉。</summary>
    private string PinDoorLiveLabel(SettingsRepository settings, int pinId)
    {
        var pinEnabled = settings.Get(MapDoorSwipe.LiveOnSwipeKey(pinId));
        if (string.IsNullOrWhiteSpace(pinEnabled))
        {
            return Localizer.T("MapEditor.PinDoorLiveFollowLabel");
        }

        return MapDoorSwipe.LiveEnabled(pinEnabled)
            ? string.Format(
                CultureInfo.InvariantCulture,
                Localizer.T("MapEditor.PinDoorLiveOnLabel"),
                MapDoorSwipe.LiveSeconds(settings.Get(MapDoorSwipe.LiveSecondsKey(pinId))))
            : Localizer.T("MapEditor.PinDoorLiveOffLabel");
    }

    /// <summary>§429 沒有選取卡機圖釘時，右欄的卡機專屬設定整區停用並回到跟隨全域。</summary>
    private void ResetPinDoorLiveSettings()
    {
        if (MapPinDoorLiveFollowCheck is null)
        {
            return;
        }

        _loadingPinDoorLive = true;
        try
        {
            MapPinDoorLiveFollowCheck.IsChecked = true;
            MapPinDoorLiveCheck.IsChecked = false;
            MapPinDoorLiveSecondsBox.Text = MapDoorSwipe.DefaultLiveSeconds.ToString(CultureInfo.InvariantCulture);
            MapPinDoorLiveFollowCheck.IsEnabled = false;
            MapPinDoorLiveCheck.IsEnabled = false;
            MapPinDoorLiveSecondsBox.IsEnabled = false;
            MapPinDoorLiveApplyButton.IsEnabled = false;
        }
        finally
        {
            _loadingPinDoorLive = false;
        }
    }

    /// <summary>§429 載入選取卡機圖釘的覆寫設定：沒有覆寫值時勾「跟隨全域設定」。</summary>
    private void LoadPinDoorLiveSettings(MapPinRow row)
    {
        if (MapPinDoorLiveFollowCheck is null)
        {
            return;
        }

        var isDoor = string.Equals(row.DeviceType, "door", StringComparison.OrdinalIgnoreCase);
        _loadingPinDoorLive = true;
        try
        {
            MapPinDoorLiveFollowCheck.IsEnabled = isDoor;
            MapPinDoorLiveCheck.IsEnabled = isDoor;
            MapPinDoorLiveSecondsBox.IsEnabled = isDoor;
            MapPinDoorLiveApplyButton.IsEnabled = isDoor;
            if (!isDoor)
            {
                MapPinDoorLiveFollowCheck.IsChecked = true;
                MapPinDoorLiveCheck.IsChecked = false;
                MapPinDoorLiveSecondsBox.Text = MapDoorSwipe.DefaultLiveSeconds.ToString(CultureInfo.InvariantCulture);
                return;
            }

            var settings = new SettingsRepository(_store);
            var pinEnabled = settings.Get(MapDoorSwipe.LiveOnSwipeKey(row.Id));
            var pinSeconds = settings.Get(MapDoorSwipe.LiveSecondsKey(row.Id));
            var follow = string.IsNullOrWhiteSpace(pinEnabled);
            MapPinDoorLiveFollowCheck.IsChecked = follow;
            MapPinDoorLiveCheck.IsChecked = MapDoorSwipe.LiveEnabled(pinEnabled);
            MapPinDoorLiveSecondsBox.Text = MapDoorSwipe.LiveSeconds(pinSeconds).ToString(CultureInfo.InvariantCulture);
        }
        catch (Exception ex)
        {
            Report(ex.Message);
        }
        finally
        {
            _loadingPinDoorLive = false;
        }
    }

    private void OnPinDoorLiveChanged(object sender, RoutedEventArgs e)
    {
        if (_loadingPinDoorLive || MapPinDoorLiveFollowCheck is null || MapPinDoorLiveCheck is null || MapPinDoorLiveSecondsBox is null)
        {
            return;
        }

        var follow = MapPinDoorLiveFollowCheck.IsChecked == true;
        MapPinDoorLiveCheck.IsEnabled = !follow && MapPinDoorLiveApplyButton.IsEnabled;
        MapPinDoorLiveSecondsBox.IsEnabled = !follow && MapPinDoorLiveApplyButton.IsEnabled;
        SavePinDoorLiveSettings();
    }

    private void OnPinDoorLiveApplyClicked(object sender, RoutedEventArgs e) => SavePinDoorLiveSettings();

    /// <summary>§429 寫回這顆卡機圖釘的覆寫設定；跟隨全域時清空覆寫值（空白＝沒有覆寫）。</summary>
    private void SavePinDoorLiveSettings()
    {
        if (_selectedPinDeviceId is not int pinId)
        {
            Report(Localizer.T("Settings.SelectPinFirst"));
            return;
        }

        try
        {
            var settings = new SettingsRepository(_store);
            if (MapPinDoorLiveFollowCheck.IsChecked == true)
            {
                settings.Set(MapDoorSwipe.LiveOnSwipeKey(pinId), string.Empty);
                settings.Set(MapDoorSwipe.LiveSecondsKey(pinId), string.Empty);
                Report(Localizer.T("MapEditor.PinDoorLiveFollowSaved"));
                RefreshPinListKeepingSelection(pinId);
                return;
            }

            var enabled = MapPinDoorLiveCheck.IsChecked == true;
            var seconds = MapDoorSwipe.LiveSeconds(MapPinDoorLiveSecondsBox.Text);
            settings.Set(MapDoorSwipe.LiveOnSwipeKey(pinId), enabled ? "1" : "0");
            settings.Set(MapDoorSwipe.LiveSecondsKey(pinId), seconds.ToString(CultureInfo.InvariantCulture));
            MapPinDoorLiveSecondsBox.Text = seconds.ToString(CultureInfo.InvariantCulture);
            Report(string.Format(
                CultureInfo.InvariantCulture,
                Localizer.T("MapEditor.PinDoorLiveSaved"),
                Localizer.T(enabled ? "MapEditor.DoorLiveOn" : "MapEditor.DoorLiveOff"),
                seconds));
            RefreshPinListKeepingSelection(pinId);
        }
        catch (Exception ex)
        {
            Report(ex.Message);
        }
    }

    /// <summary>§431 存完卡機專屬設定後重畫清單（更新「刷卡畫面」欄），並把選取還原到同一顆圖釘。</summary>
    private void RefreshPinListKeepingSelection(int pinId)
    {
        try
        {
            ReloadMapPins();
            SelectPinRow(pinId);
        }
        catch
        {
            // 清單重畫失敗不影響已寫入的設定。
        }
    }

    private void OnMapApplyGeometryClicked(object sender, RoutedEventArgs e)
    {
        if (MapPinList.SelectedItem is not MapPinRow row)
        {
            Report(Localizer.T("Settings.SelectPinFirst"));
            return;
        }

        if (!TryReadGeometry(out var angle, out var fovDeg, out var fovDepth))
        {
            return;
        }

        try
        {
            _maps.UpdateDeviceGeometry(row.Id, angle, fovDeg, fovDepth);
            Report(string.Format(Localizer.T("Settings.MapGeometryUpdated"), row.DeviceType, row.ChannelId, angle, fovDeg, fovDepth, MapGeometry.Bearing(angle)));
        }
        catch (ArgumentOutOfRangeException ex)
        {
            Report(ex.Message);
        }

        ReloadMapPins();
    }

    private bool TryReadGeometry(out double angle, out double fovDeg, out double fovDepth)
    {
        angle = 0;
        fovDeg = 90;
        fovDepth = 3;
        if (!TryParseBox(MapPinAngleBox, out angle) ||
            !TryParseBox(MapPinFovBox, out fovDeg) ||
            !TryParseBox(MapPinDepthBox, out fovDepth))
        {
            Report(Localizer.T("Settings.MapGeometryNumeric"));
            return false;
        }

        try
        {
            angle = MapGeometry.ValidateGeometry(angle, fovDeg, fovDepth);
            return true;
        }
        catch (ArgumentOutOfRangeException ex)
        {
            Report(ex.Message);
            return false;
        }
    }

    private static bool TryParseBox(TextBox box, out double value)
        => double.TryParse(box.Text?.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out value)
           || double.TryParse(box.Text?.Trim(), NumberStyles.Float, CultureInfo.CurrentCulture, out value);

    /// <summary>§418 旋轉圖示按鈕：把選取圖釘的角度順時針加 45 度並寫回資料庫。</summary>
    private void OnMapRotatePinClicked(object sender, RoutedEventArgs e)
    {
        if (MapPinList.SelectedItem is not MapPinRow row)
        {
            Report(Localizer.T("Settings.SelectPinFirst"));
            return;
        }

        if (!TryReadGeometry(out var angle, out var fovDeg, out var fovDepth))
        {
            return;
        }

        var rotated = MapGeometry.NormalizeAngle(angle + 45);
        try
        {
            _maps.UpdateDeviceGeometry(row.Id, rotated, fovDeg, fovDepth);
            MapPinAngleBox.Text = rotated.ToString("0.###", CultureInfo.InvariantCulture);
            Report(string.Format(Localizer.T("Settings.MapGeometryUpdated"), row.DeviceType, row.ChannelId, rotated, fovDeg, fovDepth, MapGeometry.Bearing(rotated)));
        }
        catch (ArgumentOutOfRangeException ex)
        {
            Report(ex.Message);
            return;
        }

        ReloadMapPins();
        SelectPinRow(row.Id);
    }

    /// <summary>重載圖釘清單後把選取還原到同一個圖釘（§418：連續按旋轉鈕不必每次重選）。</summary>
    private void SelectPinRow(int id)
    {
        var match = MapPinList.Items.OfType<MapPinRow>().FirstOrDefault(r => r.Id == id);
        if (match is not null)
        {
            MapPinList.SelectedItem = match;
        }
    }

    private void OnMapPinCanvasClick(object sender, MouseButtonEventArgs e)
    {
        var src = e.OriginalSource;
        if (src is Ellipse)
        {
            return;
        }
        if (src is FrameworkElement fe && fe.Tag is string t && t.StartsWith("md:", StringComparison.Ordinal))
        {
            return;
        }
        e.Handled = true;

        // §449 分區繪製中：畫布點擊改成加入多邊形頂點，不放置圖釘。
        if (_zoneDrawing)
        {
            if (MapPinCanvas.Width > 0 && MapPinCanvas.Height > 0)
            {
                var clickPos = e.GetPosition(MapPinCanvas);
                _zoneVertices.Add((
                    Math.Clamp(clickPos.X / MapPinCanvas.Width, 0, 1),
                    Math.Clamp(clickPos.Y / MapPinCanvas.Height, 0, 1)));
                DrawZonePreview();
                Report(string.Format(
                    CultureInfo.InvariantCulture, Localizer.T("MapEditor.ZoneVertexAdded"), _zoneVertices.Count));
            }

            e.Handled = true;
            return;
        }

        var map = SelectedMap;
        if (map is null)
        {
            Report(Localizer.T("Settings.SelectMapFirst"));
            return;
        }

        // 這裡刻意不再重建設備清單。舊版每次點地圖都呼叫 ReloadMapPinChannelCombo()，而它
        // 會把 SelectedIndex 重設成 0——操作員選好的攝影機在點下去的瞬間被換成第一台。
        if (MapPinChannelCombo.SelectedItem is not ComboBoxItem { IsEnabled: true, Tag: int channelId })
        {
            Report(MapPinChannelCombo.Items.OfType<ComboBoxItem>().Any(i => i.IsEnabled)
                ? Localizer.T("Settings.MapNoChannel")
                : Localizer.T("Settings.MapPinDuplicate"));
            return;
        }

        var kind = PinKind();
        double angle = 0, fovDeg = 90, fovDepth = 3;
        try { angle = MapGeometry.ValidateGeometry(0, 90, 3); } catch { angle = 0; }

        if (MapPinCanvas.Width <= 0 || MapPinCanvas.Height <= 0)
        {
            return;
        }

        var pos = e.GetPosition(MapPinCanvas);
        var x = Math.Clamp(pos.X / MapPinCanvas.Width, 0, 1);
        var y = Math.Clamp(pos.Y / MapPinCanvas.Height, 0, 1);

        try
        {
            _maps.AddDevice(map.Id, kind, channelId, x, y, angle, fovDeg, fovDepth);
            Report(string.Format(Localizer.T("Settings.MapPinPlaced"), kind, channelId, x, y));
        }
        catch (Exception ex)
        {
            Report(string.Format(Localizer.T("Settings.MapPinPlaceFailed"), ex.Message));
        }

        try { ReloadMapPins(); } catch { }
    }

    /// <summary>§449 重新載入關聯線：下拉節點（目前地圖圖釘）＋現有 map_links 清單。</summary>
    private void ReloadMapLinks(int mapId)
    {
        var options = new List<LinkNodeOption>();
        foreach (var p in _maps.ListDevices(mapId))
        {
            var dt = p.DeviceType?.ToLowerInvariant() ?? "camera";
            var kind = dt switch
            {
                "camera" => "camera",
                "door" => "door",
                _ => "io",
            };
            options.Add(new LinkNodeOption(kind, p.ChannelId, $"{kind} #{p.ChannelId}（{dt}）"));
        }

        MapLinkSourceCombo.DisplayMemberPath = nameof(LinkNodeOption.Display);
        MapLinkTargetCombo.DisplayMemberPath = nameof(LinkNodeOption.Display);
        MapLinkSourceCombo.ItemsSource = options;
        MapLinkTargetCombo.ItemsSource = options.ToList();
        MapLinkTypeCombo.ItemsSource = MapLinkRepository.LinkTypes;
        if (MapLinkTypeCombo.SelectedIndex < 0 && MapLinkTypeCombo.Items.Count > 0)
        {
            MapLinkTypeCombo.SelectedIndex = 0;
        }

        _editorLinks.Clear();
        _editorLinks.AddRange(new MapLinkRepository(_store).List(mapId));
        MapLinkList.ItemsSource = _editorLinks
            .Select(l => $"{l.SourceKind}:{l.SourceId} → {l.TargetKind}:{l.TargetId}（{l.LinkType}）{(l.Enabled ? "ON" : "OFF")}{(l.Label.Length > 0 ? " " + l.Label : string.Empty)}")
            .ToList();
    }

    /// <summary>§449 新增手動關聯線：來源／目標不可相同、重複（唯一鍵）給明確提示。</summary>
    private void OnMapLinkAddClicked(object sender, RoutedEventArgs e)
    {
        if (SelectedMap is not { } map)
        {
            Report(Localizer.T("Settings.SelectMapFirst"));
            return;
        }

        if (MapLinkSourceCombo.SelectedItem is not LinkNodeOption source
            || MapLinkTargetCombo.SelectedItem is not LinkNodeOption target)
        {
            Report(Localizer.T("MapEditor.LinkPickBoth"));
            return;
        }

        if (MapLinkTypeCombo.SelectedItem is not string linkType || linkType.Length == 0)
        {
            linkType = MapLinkRepository.LinkTypes[0];
        }

        try
        {
            new MapLinkRepository(_store).Add(map.Id, source.Kind, source.Id, target.Kind, target.Id, linkType);
            Report(string.Format(
                CultureInfo.InvariantCulture, Localizer.T("MapEditor.LinkAdded"), source.Display, target.Display, linkType));
        }
        catch (Microsoft.Data.Sqlite.SqliteException)
        {
            Report(Localizer.T("MapEditor.LinkDuplicate"));
            return;
        }
        catch (ArgumentException ex)
        {
            Report(ex.Message);
            return;
        }

        ReloadMapLinks(map.Id);
    }

    /// <summary>§449 停用／啟用選取的關聯線。</summary>
    private void OnMapLinkToggleClicked(object sender, RoutedEventArgs e)
    {
        if (SelectedMap is not { } map || MapLinkList.SelectedIndex < 0
            || MapLinkList.SelectedIndex >= _editorLinks.Count)
        {
            Report(Localizer.T("Settings.SelectPinFirst"));
            return;
        }

        var link = _editorLinks[MapLinkList.SelectedIndex];
        new MapLinkRepository(_store).SetEnabled(link.Id, !link.Enabled);
        Report(string.Format(
            CultureInfo.InvariantCulture,
            Localizer.T("MapEditor.LinkToggled"),
            link.Id,
            link.Enabled ? "OFF" : "ON"));
        ReloadMapLinks(map.Id);
    }

    /// <summary>§449 刪除選取的關聯線。</summary>
    private void OnMapLinkDeleteClicked(object sender, RoutedEventArgs e)
    {
        if (SelectedMap is not { } map || MapLinkList.SelectedIndex < 0
            || MapLinkList.SelectedIndex >= _editorLinks.Count)
        {
            Report(Localizer.T("Settings.SelectPinFirst"));
            return;
        }

        var link = _editorLinks[MapLinkList.SelectedIndex];
        new MapLinkRepository(_store).Delete(link.Id);
        Report(string.Format(CultureInfo.InvariantCulture, Localizer.T("MapEditor.LinkDeleted"), link.Id));
        ReloadMapLinks(map.Id);
    }

    /// <summary>§449 重新載入分區清單（MapZoneList）與選取還原。</summary>
    private void ReloadMapZones(int mapId)
    {
        var previous = _editingZoneId;
        _editorZones.Clear();
        _editorZones.AddRange(new MapZoneRepository(_store).List(mapId));
        MapZoneList.ItemsSource = _editorZones
            .Select(z => $"{z.Name}（{z.Kind}）門 {ParseIdCount(z.DoorIdsJson)}／DO {ParseIdCount(z.IoPortIdsJson)}")
            .ToList();
        if (previous is int id)
        {
            var index = _editorZones.FindIndex(z => z.Id == id);
            if (index >= 0)
            {
                MapZoneList.SelectedIndex = index;
            }
        }
    }

    private static int ParseIdCount(string json)
    {
        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(string.IsNullOrWhiteSpace(json) ? "[]" : json);
            return doc.RootElement.ValueKind == System.Text.Json.JsonValueKind.Array
                ? doc.RootElement.GetArrayLength()
                : 0;
        }
        catch (System.Text.Json.JsonException)
        {
            return 0;
        }
    }

    /// <summary>§449 開始繪製分區多邊形（清空舊頂點與編輯中的分區）。</summary>
    private void OnMapZoneDrawClicked(object sender, RoutedEventArgs e)
    {
        if (SelectedMap is null)
        {
            Report(Localizer.T("Settings.SelectMapFirst"));
            return;
        }

        _zoneDrawing = true;
        _editingZoneId = null;
        _zoneVertices.Clear();
        DrawZonePreview();
        MapPinCanvas.Cursor = System.Windows.Input.Cursors.Cross;
        Report(Localizer.T("MapEditor.ZoneDrawing"));
    }

    /// <summary>§449 取消繪製（清掉頂點與預覽）。</summary>
    private void OnMapZoneCancelClicked(object sender, RoutedEventArgs e)
    {
        _zoneDrawing = false;
        _zoneVertices.Clear();
        DrawZonePreview();
        MapPinCanvas.Cursor = System.Windows.Input.Cursors.Arrow;
        Report(Localizer.T("MapEditor.ZoneCancelled"));
    }

    /// <summary>§449 完成分區：驗證至少 3 點與座標 0–1 後新增或更新 map_zones。</summary>
    private void OnMapZoneFinishClicked(object sender, RoutedEventArgs e)
    {
        if (SelectedMap is not { } map)
        {
            Report(Localizer.T("Settings.SelectMapFirst"));
            return;
        }

        if (_zoneVertices.Count < 3)
        {
            Report(Localizer.T("MapEditor.ZoneNeedThree"));
            return;
        }

        foreach (var (x, y) in _zoneVertices)
        {
            if (x < 0 || x > 1 || y < 0 || y > 1)
            {
                Report(Localizer.T("MapEditor.ZoneInvalid"));
                return;
            }
        }

        var polygon = "[" + string.Join(",", _zoneVertices.Select(v => string.Format(
            CultureInfo.InvariantCulture, "[{0:0.#####},{1:0.#####}]", v.X, v.Y))) + "]";
        var name = string.IsNullOrWhiteSpace(MapZoneNameBox.Text) ? Localizer.T("MapEditor.ZoneDefaultName") : MapZoneNameBox.Text.Trim();
        var color = string.IsNullOrWhiteSpace(MapZoneColorBox.Text) ? "#2A5C8A" : MapZoneColorBox.Text.Trim();
        var repo = new MapZoneRepository(_store);
        try
        {
            if (_editingZoneId is int editing)
            {
                repo.Update(
                    editing,
                    name,
                    polygon,
                    color: color,
                    doorIdsJson: MapZoneDoorIdsBox.Text,
                    ioPortIdsJson: MapZoneIoPortIdsBox.Text);
                Report(string.Format(CultureInfo.InvariantCulture, Localizer.T("MapEditor.ZoneUpdated"), name));
            }
            else
            {
                _editingZoneId = (int)repo.Add(
                    map.Id,
                    name,
                    polygon,
                    color: color,
                    doorIdsJson: MapZoneDoorIdsBox.Text,
                    ioPortIdsJson: MapZoneIoPortIdsBox.Text);
                Report(string.Format(CultureInfo.InvariantCulture, Localizer.T("MapEditor.ZoneAdded"), name, _zoneVertices.Count));
            }
        }
        catch (ArgumentException ex)
        {
            Report(string.Format(CultureInfo.InvariantCulture, Localizer.T("MapEditor.ZoneInvalidDetail"), ex.Message));
            return;
        }

        _zoneDrawing = false;
        MapPinCanvas.Cursor = System.Windows.Input.Cursors.Arrow;
        DrawZonePreview();
        ReloadMapZones(map.Id);
    }

    /// <summary>§449 新增分區（沿用目前已繪頂點；沒有頂點時要求先繪製）。</summary>
    private void OnMapZoneAddClicked(object sender, RoutedEventArgs e)
    {
        if (_zoneVertices.Count < 3)
        {
            _editingZoneId = null;
            OnMapZoneDrawClicked(sender, e);
            Report(Localizer.T("MapEditor.ZoneNeedThree"));
            return;
        }

        _editingZoneId = null;
        OnMapZoneFinishClicked(sender, e);
    }

    /// <summary>§449 更新選取的分區（以欄位與已載入的頂點寫回）。</summary>
    private void OnMapZoneUpdateClicked(object sender, RoutedEventArgs e)
    {
        if (_editingZoneId is null)
        {
            Report(Localizer.T("MapEditor.ZonePick"));
            return;
        }

        OnMapZoneFinishClicked(sender, e);
    }

    /// <summary>§449 刪除選取的分區。</summary>
    private void OnMapZoneDeleteClicked(object sender, RoutedEventArgs e)
    {
        if (SelectedMap is not { } map || _editingZoneId is not int id)
        {
            Report(Localizer.T("MapEditor.ZonePick"));
            return;
        }

        new MapZoneRepository(_store).Delete(id);
        _editingZoneId = null;
        _zoneVertices.Clear();
        DrawZonePreview();
        Report(string.Format(CultureInfo.InvariantCulture, Localizer.T("MapEditor.ZoneDeleted"), id));
        ReloadMapZones(map.Id);
    }

    /// <summary>§449 選取分區：欄位帶入該分區、頂點載入為目前繪製頂點（更新時沿用）。</summary>
    private void OnMapZoneSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (MapZoneList is null || MapZoneList.SelectedIndex < 0
            || MapZoneList.SelectedIndex >= _editorZones.Count)
        {
            return;
        }

        var zone = _editorZones[MapZoneList.SelectedIndex];
        _editingZoneId = (int)zone.Id;
        MapZoneNameBox.Text = zone.Name;
        MapZoneColorBox.Text = zone.Color;
        MapZoneDoorIdsBox.Text = zone.DoorIdsJson;
        MapZoneIoPortIdsBox.Text = zone.IoPortIdsJson;
        _zoneVertices.Clear();
        foreach (var point in MapZonePolygon.Parse(zone.PolygonJson))
        {
            _zoneVertices.Add((point.X, point.Y));
        }

        _zoneDrawing = false;
        DrawZonePreview();
    }

    /// <summary>§449 分區繪製預覽：在編輯畫布畫頂點與（3 點以上）閉合多邊形。</summary>
    private void DrawZonePreview()
    {
        for (var i = MapPinCanvas.Children.Count - 1; i >= 0; i--)
        {
            var child = MapPinCanvas.Children[i];
            if (child is FrameworkElement fe && fe.Tag is string tag
                && (tag.StartsWith("zone-vertex:", StringComparison.Ordinal)
                    || tag.StartsWith("zone-preview", StringComparison.Ordinal)))
            {
                try { MapPinCanvas.Children.RemoveAt(i); } catch { }
            }
        }

        var w = MapPinCanvas.Width;
        var h = MapPinCanvas.Height;
        if (_zoneVertices.Count == 0 || w <= 0 || h <= 0)
        {
            return;
        }

        if (_zoneVertices.Count >= 2)
        {
            var figure = new PathFigure
            {
                StartPoint = new Point(_zoneVertices[0].X * w, _zoneVertices[0].Y * h),
                IsClosed = _zoneVertices.Count >= 3,
                IsFilled = _zoneVertices.Count >= 3,
            };
            for (var i = 1; i < _zoneVertices.Count; i++)
            {
                figure.Segments.Add(new LineSegment(new Point(_zoneVertices[i].X * w, _zoneVertices[i].Y * h), isStroked: true));
            }

            var shape = new System.Windows.Shapes.Path
            {
                Data = new PathGeometry(new[] { figure }),
                Stroke = new SolidColorBrush(Color.FromRgb(0x2A, 0x5C, 0x8A)),
                StrokeThickness = 2,
                Fill = new SolidColorBrush(Color.FromArgb(40, 0x2A, 0x5C, 0x8A)),
                IsHitTestVisible = false,
                Tag = "zone-preview:shape",
            };
            Canvas.SetZIndex(shape, 40000);
            MapPinCanvas.Children.Add(shape);
        }

        for (var i = 0; i < _zoneVertices.Count; i++)
        {
            var dot = new Ellipse
            {
                Width = 10,
                Height = 10,
                Fill = Brushes.White,
                Stroke = new SolidColorBrush(Color.FromRgb(0x2A, 0x5C, 0x8A)),
                StrokeThickness = 2,
                IsHitTestVisible = false,
                Tag = $"zone-vertex:{i}",
            };
            Canvas.SetLeft(dot, _zoneVertices[i].X * w - 5);
            Canvas.SetTop(dot, _zoneVertices[i].Y * h - 5);
            Canvas.SetZIndex(dot, 40001);
            MapPinCanvas.Children.Add(dot);
        }
    }

    private void OnMapPinDragStart(object sender, MouseButtonEventArgs e)
    {
        if (sender is not Ellipse dot || dot.Tag is not string tag || !tag.StartsWith("md:", StringComparison.Ordinal))
        {
            return;
        }

        _dragPin = dot;
        dot.CaptureMouse();
        e.Handled = true;
    }

    private void OnMapPinDragMove(object sender, MouseEventArgs e)
    {
        if (_dragPin is not Ellipse dot || !dot.IsMouseCaptured)
        {
            return;
        }

        var pos = e.GetPosition(MapPinCanvas);
        Canvas.SetLeft(dot, pos.X - dot.Width / 2);
        Canvas.SetTop(dot, pos.Y - dot.Height / 2);
        e.Handled = true;
    }

    private void OnMapPinDragEnd(object sender, MouseButtonEventArgs e)
    {
        if (_dragPin is not Ellipse dot || dot.Tag is not string tag || !tag.StartsWith("md:", StringComparison.Ordinal))
        {
            return;
        }

        if (dot.IsMouseCaptured)
        {
            dot.ReleaseMouseCapture();
        }

        _dragPin = null;
        if (MapPinCanvas.Width <= 0 || MapPinCanvas.Height <= 0)
        {
            return;
        }

        var id = TryParsePinTag(tag, out var parsedId, out _) ? parsedId : 0;
        if (id <= 0)
        {
            return;
        }
        var pos = e.GetPosition(MapPinCanvas);
        _maps.SetDevicePosition(id, Math.Clamp(pos.X / MapPinCanvas.Width, 0, 1), Math.Clamp(pos.Y / MapPinCanvas.Height, 0, 1));
        Report(string.Format(Localizer.T("Settings.MapPinMoved"), pos.X / MapPinCanvas.Width, pos.Y / MapPinCanvas.Height));
        try { ReloadMapPins(); } catch { }
    }

    private void OnMapDeletePinClicked(object sender, RoutedEventArgs e)
    {
        if (MapPinList.SelectedItem is not MapPinRow row)
        {
            Report(Localizer.T("Settings.SelectPinFirst"));
            return;
        }

        _maps.DeleteDevice(row.Id);
        Report(string.Format(Localizer.T("Settings.MapPinDeleted"), row.DeviceType, row.ChannelId));
        ReloadMapPins();
    }

    /// <summary>滾輪縮放：以「整張可見」為 1 倍的相對倍率，放大不超過 8 倍。</summary>
    private void OnEditorScrollWheel(object sender, MouseWheelEventArgs e)
    {
        _zoom = Math.Clamp(_zoom * (e.Delta > 0 ? 1.2 : 1 / 1.2), 1.0, 8.0);
        ApplyMapPinFit();
        e.Handled = true;
    }

    private static BitmapImage LoadBitmap(string path)
    {
        var bi = new BitmapImage();
        bi.BeginInit();
        bi.UriSource = new Uri(path, UriKind.RelativeOrAbsolute);
        bi.CacheOption = BitmapCacheOption.OnLoad;
        bi.EndInit();
        return bi;
    }
}
