using System.Data;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using HeliVMS.Storage;

namespace HeliVMS.App;

/// <summary>
/// 門禁管理視窗（§362）：把 Web 門禁左側欄的 26 個頁面搬到桌面，左側 3 個分組導覽、
/// 右側 DataGrid 顯示 <see cref="AccessPageCatalog"/> 從 Storage 服務讀到的資料，並可把目前表格匯出 CSV。
/// </summary>
public partial class AccessWindow : Window
{
    private static readonly Brush NavIdle = new SolidColorBrush(Color.FromRgb(0x14, 0x28, 0x3C));
    private static readonly Brush NavActive = new SolidColorBrush(Color.FromRgb(0x2A, 0x5C, 0x8A));

    private readonly SqliteStore? _store;
    private readonly List<Button> _navButtons = [];
    private string _currentPage = AccessPageCatalog.Pages[0].Id;

    public AccessWindow(SqliteStore? store = null)
    {
        _store = store;
        InitializeComponent();
        ApplyI18n();
        BuildNav();
        ShowPage(_currentPage);
    }

    /// <summary>目前選取的頁面識別碼（測試與除錯用）。</summary>
    public string CurrentPage => _currentPage;

    private void ApplyI18n()
    {
        Title = Localizer.T("Access.Title");
        AccessRefreshButton.Content = Localizer.T("Access.Refresh");
        AccessExportButton.Content = Localizer.T("Access.Export");
        CloseButton.ToolTip = Localizer.T("Access.Close");
    }

    private void BuildNav()
    {
        NavHost.Children.Clear();
        _navButtons.Clear();
        foreach (var groupKey in new[]
                 {
                     AccessPageCatalog.GroupOverviewPeople,
                     AccessPageCatalog.GroupReadersRules,
                     AccessPageCatalog.GroupEventsMaintenance,
                 })
        {
            NavHost.Children.Add(new TextBlock
            {
                Text = Localizer.T(groupKey),
                Foreground = new SolidColorBrush(Color.FromRgb(0x9F, 0xB8, 0xD8)),
                FontSize = 11,
                Margin = new Thickness(2, 10, 2, 4),
                TextWrapping = TextWrapping.Wrap,
            });

            foreach (var page in AccessPageCatalog.Pages.Where(p => p.GroupKey == groupKey))
            {
                var button = new Button
                {
                    Content = Localizer.T(page.TitleKey),
                    Tag = page.Id,
                    Margin = new Thickness(0, 0, 0, 3),
                    Padding = new Thickness(8, 5, 8, 5),
                    HorizontalContentAlignment = HorizontalAlignment.Left,
                    Foreground = Brushes.White,
                    Background = NavIdle,
                    BorderThickness = new Thickness(0),
                };
                button.Click += OnNavClicked;
                _navButtons.Add(button);
                NavHost.Children.Add(button);
            }
        }
    }

    private void OnNavClicked(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string id })
        {
            ShowPage(id);
        }
    }

    private void OnRefreshClicked(object sender, RoutedEventArgs e) => ShowPage(_currentPage);

    private void OnCloseClicked(object sender, RoutedEventArgs e) => Close();

    private void ShowPage(string id)
    {
        _currentPage = id;
        var page = AccessPageCatalog.Pages.FirstOrDefault(p => p.Id == id);
        HeadingText.Text = page is null ? Localizer.T("Access.Title") : Localizer.T(page.TitleKey);
        foreach (var button in _navButtons)
        {
            button.Background = string.Equals(button.Tag as string, id, StringComparison.Ordinal) ? NavActive : NavIdle;
        }

        if (_store is null)
        {
            PageGrid.ItemsSource = null;
            StatusText.Text = Localizer.T("Access.NoStore");
            return;
        }

        try
        {
            var table = AccessPageCatalog.Load(_store, id);
            PageGrid.ItemsSource = table.DefaultView;
            StatusText.Text = table.Rows.Count == 0
                ? Localizer.T("Access.Empty")
                : string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.Status"), table.Rows.Count);
        }
        catch (Exception ex)
        {
            PageGrid.ItemsSource = null;
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.LoadFailed"), ex.Message);
        }
    }

    /// <summary>把目前頁面的表格匯出成 UTF-8 BOM 的 CSV（欄位含表頭，值一律加引號）。</summary>
    private void OnExportClicked(object sender, RoutedEventArgs e)
    {
        if (PageGrid.ItemsSource is not DataView view || view.Table is null)
        {
            return;
        }

        var table = view.Table;
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            FileName = $"access-{_currentPage}.csv",
            Filter = "CSV (*.csv)|*.csv",
        };
        if (dialog.ShowDialog(this) != true)
        {
            return;
        }

        var builder = new StringBuilder();
        builder.AppendLine(string.Join(',', table.Columns.Cast<DataColumn>().Select(c => Csv(c.ColumnName))));
        foreach (DataRow row in table.Rows)
        {
            builder.AppendLine(string.Join(',', row.ItemArray.Select(v => Csv(v?.ToString() ?? string.Empty))));
        }
        File.WriteAllText(dialog.FileName, builder.ToString(), new UTF8Encoding(true));
        StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.Exported"), table.Rows.Count);
    }

    private static string Csv(string text) => $"\"{text.Replace("\"", "\"\"")}\"";
}
