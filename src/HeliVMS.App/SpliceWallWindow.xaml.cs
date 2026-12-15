using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using HeliVMS.App.Services;
using HeliVMS.Shared;

namespace HeliVMS.App;

/// <summary>
/// 智慧牆拼接輸出的一面螢幕（2-3）：只畫 <see cref="SmartwallScreenOutput"/> 給這一面的方塊。
/// </summary>
/// <remarks>
/// <para>
/// 每個方塊的 <see cref="SmartwallPlacement.Dest"/> 已經是「相對這面螢幕」的像素矩形
/// （<see cref="SmartwallSplice"/> 換算好的），所以這裡只做一件事：把它放到 Canvas 的那個位置、
/// 那個大小。跨兩台螢幕的頻道因此是「左邊畫左半、右邊畫右半」，而不是兩邊各畫一份完整畫面。
/// </para>
/// <para>
/// 畫面的裁切用 <see cref="ImageBrush"/> 的 <see cref="TileBrush.Viewbox"/>：
/// 解碼端給的是整張畫面（解析度是解碼預算決定的，跟版面畫布的像素不一定一樣），所以 Viewbox 走
/// <see cref="BrushMappingMode.RelativeToBoundingBox"/>，比例取自 <c>Source / Tile</c>——
/// 用絕對像素會在高倍縮小的格子上裁錯位置。
/// </para>
/// </remarks>
public partial class SpliceWallWindow : Window
{
    public SpliceWallWindow() => InitializeComponent();

    /// <summary>
    /// 把這一面的方塊畫到 <see cref="Surface"/> 上（先清空，再依輸出順序放）。
    /// 有解碼來源的頻道用影像筆刷（由 <see cref="SpliceWallHost"/> 送第一張影格時填上），
    /// 沒有來源的頻道保留頻道名稱的文字方塊。
    /// </summary>
    internal void Render(
        SmartwallScreenOutput output,
        IReadOnlyDictionary<int, string> channelNames,
        IReadOnlyDictionary<int, SpliceFeed>? feeds = null)
    {
        Surface.Children.Clear();
        foreach (var placement in output.Tiles)
        {
            var name = placement.ChannelId is { } id && channelNames.TryGetValue(id, out var channel)
                ? channel
                : "—";
            var box = new Border
            {
                Width = Math.Max(1, placement.Dest.Width),
                Height = Math.Max(1, placement.Dest.Height),
                BorderBrush = Brushes.DodgerBlue,
                BorderThickness = new Thickness(1),
                Background = Brushes.Black,
                Child = new TextBlock
                {
                    Text = name,
                    Foreground = Brushes.White,
                    FontSize = 14,
                    Margin = new Thickness(6),
                },
            };

            if (placement.ChannelId is { } channelId
                && feeds is not null
                && feeds.TryGetValue(channelId, out var feed)
                && placement.Tile.Width > 0
                && placement.Tile.Height > 0)
            {
                var brush = new ImageBrush
                {
                    Stretch = Stretch.Fill,
                    ViewboxUnits = BrushMappingMode.RelativeToBoundingBox,
                    Viewbox = new Rect(
                        (double)placement.Source.X / placement.Tile.Width,
                        (double)placement.Source.Y / placement.Tile.Height,
                        (double)placement.Source.Width / placement.Tile.Width,
                        (double)placement.Source.Height / placement.Tile.Height),
                };
                if (feed.Bitmap is not null)
                {
                    brush.ImageSource = feed.Bitmap;
                }

                feed.Brushes.Add(brush);
                box.Background = brush;
            }

            Canvas.SetLeft(box, placement.Dest.X);
            Canvas.SetTop(box, placement.Dest.Y);
            Surface.Children.Add(box);
        }
    }

    /// <summary>把視窗放到指定螢幕的矩形（拼接畫布上的像素座標）。</summary>
    public void PlaceOn(SmartwallScreen screen)
    {
        WindowState = WindowState.Normal;
        Left = screen.X;
        Top = screen.Y;
        Width = screen.Width;
        Height = screen.Height;
    }

    private void OnCloseClicked(object sender, RoutedEventArgs e) => Close();

    private void OnWindowKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            Close();
        }
    }
}
