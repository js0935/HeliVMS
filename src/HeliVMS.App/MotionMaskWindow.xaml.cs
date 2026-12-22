using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using HeliVMS.Shared;
using HeliVMS.Storage;

namespace HeliVMS.App;

/// <summary>
/// 移動偵測區域遮罩編輯（§41）：16×16 網格，亮格＝納入偵測、暗格＝忽略；
/// 儲存時寫 <c>channels.motion_mask</c>（全亮＝清成 NULL＝全幅，與原本相同）。
/// </summary>
/// <remarks>
/// 點一格切換；按住拖曳可整片塗亮（滑鼠左鍵按著掃過去）。遮罩的格式與解析都在
/// <see cref="MotionMask"/>（Shared），偵測引擎（桌面與 Agent）用同一份。
/// </remarks>
public partial class MotionMaskWindow : Window
{
    private static readonly Brush OnBrush = (Brush)new SolidColorBrush(Color.FromRgb(0x3C, 0x9A, 0xE5)).GetAsFrozen();
    private static readonly Brush OffBrush = (Brush)new SolidColorBrush(Color.FromRgb(0x1A, 0x2C, 0x49)).GetAsFrozen();

    private readonly ChannelRepository _channels;
    private readonly int _channelId;
    private readonly List<Border> _cells = [];

    public MotionMaskWindow(SqliteStore store, int channelId)
    {
        _channels = new ChannelRepository(store);
        _channelId = channelId;
        InitializeComponent();
        ApplyI18n();
        BuildGrid();
    }

    private void ApplyI18n()
    {
        Title = Localizer.T("MotionMask.Title");
        HintText.Text = Localizer.T("MotionMask.Hint");
        AllOnButton.Content = Localizer.T("MotionMask.AllOn");
        AllOffButton.Content = Localizer.T("MotionMask.AllOff");
        SaveButton.Content = Localizer.T("MotionMask.Save");
        CancelButton.Content = Localizer.T("MotionMask.Cancel");
    }

    private void BuildGrid()
    {
        var cells = MotionMask.Parse(_channels.Get(_channelId)?.MotionMask);
        for (var i = 0; i < MotionMask.Cells; i++)
        {
            var index = i;
            var on = cells is null || cells[i];
            var cell = new Border
            {
                Margin = new Thickness(1),
                Background = on ? OnBrush : OffBrush,
                Cursor = Cursors.Hand,
                Tag = on,
            };
            cell.MouseLeftButtonDown += (_, e) =>
            {
                SetCell(cell, cell.Tag is not true);
                e.Handled = true;
            };
            cell.MouseEnter += (_, _) =>
            {
                // 按住拖曳＝整片塗亮（只塗亮不塗暗，避免掃過已設定好的格子把它清掉）。
                if (Mouse.LeftButton == MouseButtonState.Pressed)
                {
                    SetCell(cell, true);
                }
            };
            _cells.Add(cell);
            MaskGrid.Children.Add(cell);
        }
    }

    private static void SetCell(Border cell, bool on)
    {
        cell.Tag = on;
        cell.Background = on ? OnBrush : OffBrush;
    }

    private void OnAllOnClicked(object sender, RoutedEventArgs e)
    {
        foreach (var cell in _cells)
        {
            SetCell(cell, true);
        }
    }

    private void OnAllOffClicked(object sender, RoutedEventArgs e)
    {
        foreach (var cell in _cells)
        {
            SetCell(cell, false);
        }
    }

    private void OnSaveClicked(object sender, RoutedEventArgs e)
    {
        var flags = new bool[MotionMask.Cells];
        for (var i = 0; i < _cells.Count && i < flags.Length; i++)
        {
            flags[i] = _cells[i].Tag is true;
        }

        // 全亮＝沒有遮罩（NULL），與「從未設定」走同一條路（全幅偵測）。
        _channels.SetMotionMask(_channelId, MotionMask.IsAllOn(flags) ? null : MotionMask.Format(flags));
        DialogResult = true;
    }

    private void OnCancelClicked(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
    }
}
