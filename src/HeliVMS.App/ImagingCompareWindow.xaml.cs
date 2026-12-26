using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using HeliVMS.Storage;

namespace HeliVMS.App;

/// <summary>
/// §50 影像調整前後對照：把 §48 抓下來的 before／after 兩張快照左右並排，
/// 操作員不用自己去 %TEMP% 找檔案、也不用開兩次看圖程式。
/// 唯讀視窗，非模態（<see cref="Window.Show"/>），開著對照時還能繼續操作設備工具列。
/// </summary>
public partial class ImagingCompareWindow : Window
{
    public ImagingCompareWindow(string beforePath, string afterPath)
    {
        InitializeComponent();
        ApplyI18n();

        LoadSnapshot(BeforeImage, BeforeLabel, beforePath, "ImagingCompare.Before");
        LoadSnapshot(AfterImage, AfterLabel, afterPath, "ImagingCompare.After");
    }

    /// <summary>多語系文字（§131）：集中在一處，WpfI18nContractTests 的棘輪才驗得到。</summary>
    private void ApplyI18n()
    {
        Title = Localizer.T("ImagingCompare.Title");
        HeaderText.Text = Localizer.T("ImagingCompare.Title");
        BeforeLabel.Text = Localizer.T("ImagingCompare.Before");
        AfterLabel.Text = Localizer.T("ImagingCompare.After");
        CloseButton.Content = Localizer.T("DeviceTools.Close");
    }

    /// <summary>載入一張快照（<c>OnLoad</c> 立刻讀完再 <c>Freeze</c>，檔案之後被覆寫也不影響畫面）；失敗只改標籤、不丟例外。</summary>
    private static void LoadSnapshot(Image target, TextBlock label, string path, string labelKey)
    {
        try
        {
            if (!File.Exists(path))
            {
                throw new FileNotFoundException(path);
            }

            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.UriSource = new Uri(path, UriKind.Absolute);
            bitmap.EndInit();
            bitmap.Freeze();
            target.Source = bitmap;
        }
        catch (Exception ex)
        {
            label.Text = string.Format(
                Localizer.T("ImagingCompare.LoadFailed"), Localizer.T(labelKey), ex.Message);
        }
    }

    private void OnCloseClicked(object sender, RoutedEventArgs e) => Close();
}
