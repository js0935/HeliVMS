using System.Windows.Media;
using System.Windows.Media.Imaging;
using HeliVMS.Media;

namespace HeliVMS.App.Services;

/// <summary>
/// 拼接牆上一個頻道的解碼來源（2-3）：一條 <see cref="RtspClient"/>、一張共用的
/// <see cref="WriteableBitmap"/>，以及每一面螢幕上引用那張點陣圖的筆刷。
/// </summary>
/// <remarks>
/// 跨兩台螢幕的頻道<b>只解一次</b>：兩個視窗的 <see cref="ImageBrush"/> 指向同一張點陣圖，
/// 各自用 Viewbox 裁自己那一半（見 <c>SpliceWallWindow.Render</c>）。每面螢幕各解一次會讓 CPU
/// 與攝影機的 RTSP 連線都翻倍，而畫面上完全看不出來——只會「接上第二台之後變頓」。
/// </remarks>
internal sealed class SpliceFeed
{
    public SpliceFeed(int channelId, RtspClient client)
    {
        ChannelId = channelId;
        Client = client;
    }

    public int ChannelId { get; }

    public RtspClient Client { get; }

    public WriteableBitmap? Bitmap { get; private set; }

    /// <summary>引用 <see cref="Bitmap"/> 的筆刷（點陣圖一換就全部一起換）。</summary>
    public List<ImageBrush> Brushes { get; } = [];

    /// <summary>第一張影格（或解析度變了）：換一張新的點陣圖並套到所有筆刷上。</summary>
    public void Apply(WriteableBitmap bitmap)
    {
        Bitmap = bitmap;
        foreach (var brush in Brushes)
        {
            brush.ImageSource = bitmap;
        }
    }
}
