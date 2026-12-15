using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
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
/// 這裡不解碼影像：智慧牆的畫面來源（各格解碼）不在這一步的範圍，這一步是幾何與輸出接線——
/// 方塊位置、尺寸與頻道名稱都要正確，接上解碼時只需要把方塊內容換成影像控制項。
/// </para>
/// </remarks>
public partial class SpliceWallWindow : Window
{
    public SpliceWallWindow() => InitializeComponent();

    /// <summary>把這一面的方塊畫到 <see cref="Surface"/> 上（先清空，再依輸出順序放）。</summary>
    public void Render(SmartwallScreenOutput output, IReadOnlyDictionary<int, string> channelNames)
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
