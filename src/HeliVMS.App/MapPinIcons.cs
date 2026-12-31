using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace HeliVMS.App;

/// <summary>
/// 地圖圖釘圖示（§408）：沿用 QCV8001 EMap 的圖示（複製到 Assets/Map），
/// 以 ImageBrush 套在既有圖釘形狀上；圖示檔缺失時回 null，由呼叫端退回原本的色塊。
/// </summary>
internal static class MapPinIcons
{
    private static readonly Dictionary<string, Brush?> Cache = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>取得指定圖示的 ImageBrush；找不到檔案或載入失敗時回 null。</summary>
    public static Brush? Brush(string name)
    {
        lock (Cache)
        {
            if (Cache.TryGetValue(name, out var cached))
            {
                return cached;
            }

            var brush = LoadBrush(name);
            Cache[name] = brush;
            return brush;
        }
    }

    private static ImageBrush? LoadBrush(string name)
    {
        try
        {
            var path = Path.Combine(AppContext.BaseDirectory, "Assets", "Map", name + ".png");
            if (!File.Exists(path))
            {
                return null;
            }

            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.UriSource = new Uri(path, UriKind.Absolute);
            bitmap.EndInit();
            bitmap.Freeze();

            var brush = new ImageBrush(bitmap)
            {
                Stretch = Stretch.Uniform,
            };
            brush.Freeze();
            return brush;
        }
        catch (Exception)
        {
            return null;
        }
    }
}
