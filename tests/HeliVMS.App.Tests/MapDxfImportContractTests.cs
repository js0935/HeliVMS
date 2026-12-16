using HeliVMS.Storage;

namespace HeliVMS.App.Tests;

/// <summary>
/// 地圖編輯器匯入 DXF 的桌面契約。
///
/// <para>
/// 解析與點陣化在 <c>HeliVMS.Shared</c>，有逐像素的行為測試；這裡守的是「桌面端真的把它接起來」——
/// 少了接線，DXF 會被當成一般圖片複製進地圖資料夾，<c>LoadBitmap</c> 讀不懂，
/// 操作員看到的是一句「無法讀取圖檔」，而功能其實已經寫好了。
/// </para>
/// </summary>
public sealed class MapDxfImportContractTests
{
    private const string EditorCode = "src/HeliVMS.App/MapEditorWindow.xaml.cs";

    /// <summary>圖檔對話框要看得到 DXF，否則操作員只能手動打路徑（而多數人不知道可以）。</summary>
    [Theory]
    [InlineData("zh-Hant")]
    [InlineData("zh-Hans")]
    [InlineData("en")]
    public void 選擇平面圖的對話框接受DXF(string lang)
    {
        Assert.Contains("*.dxf", I18n.Get(lang, "Settings.MapFileFilter"));
    }

    /// <summary>選到 .dxf 要走點陣化路徑，不能掉進「複製圖檔」那條。</summary>
    [Fact]
    public void 選到DXF時走點陣化路徑()
    {
        var body = SourceContract.BodyOf(SourceContract.Read(EditorCode), "OnMapAddClicked");

        Assert.Contains(".dxf", body);
        Assert.Contains("AddDxfMap(", body);
    }

    /// <summary>
    /// 匯入流程必須是「解析 → 投影 → 點陣化 → 存 PNG → 建地圖列」。
    /// 任何一步漏掉都不會有例外：漏投影會得到一張全白的圖，漏存檔會留下指不到檔案的資料列。
    /// </summary>
    [Fact]
    public void 匯入DXF會解析點陣化存檔並建立地圖()
    {
        var body = SourceContract.BodyOf(SourceContract.Read(EditorCode), "AddDxfMap");

        Assert.Contains("MapDxfParser.ParseFile(source)", body);
        Assert.Contains("MapDxfProjection.Create(document.Bounds)", body);
        Assert.Contains("MapDxfRasterizer.Render(document, projection", body);
        Assert.Contains("SavePng(image, target)", body);
        Assert.Contains("_maps.AddMap(name, target, image.Width, image.Height", body);
    }

    /// <summary>
    /// 非 ASCII（中文）文字要接上桌面端的 GDI+ 字型引擎：Shared 內建的 5×7 點陣字型只有 ASCII，
    /// 沒接的話平面圖上的中文標註整段消失（匯入後的圖只有牆、沒有字）。
    /// </summary>
    [Fact]
    public void 非ASCII文字會接上桌面端字型引擎()
    {
        var body = SourceContract.BodyOf(SourceContract.Read(EditorCode), "AddDxfMap");
        Assert.Contains("textRenderer: Services.DxfTextRenderer.Render", body);

        var renderer = SourceContract.Read("src/HeliVMS.App/Services/DxfTextRenderer.cs");
        Assert.Contains("System.Drawing", renderer);
        Assert.Contains("Microsoft JhengHei", renderer);
        Assert.Contains("FontFamily", renderer);
        // 沒有可用字型或 GDI+ 失敗時回 null（退回 5×7 字型），不能讓整張圖匯不進來。
        Assert.Contains("return null;", renderer);
        Assert.Contains("catch (Exception", renderer);
        // 字型框上下有空白：先裁到墨跡再對齊，置中／頂部對齊才會對到字。
        Assert.Contains("CropToInk()", renderer);
    }

    /// <summary>
    /// DXF 有宣告單位時才自動設定比例尺；換算必須除以投影的「每單位像素」。
    /// 忘了除會讓比例尺差兩千倍（2048 像素的圖），扇形半徑看起來只是「有點大」。
    /// </summary>
    [Fact]
    public void 有宣告單位時依投影換算比例尺()
    {
        var body = SourceContract.BodyOf(SourceContract.Read(EditorCode), "AddDxfMap");

        Assert.Contains("document.MetersPerUnit", body);
        Assert.Contains("/ projection.PixelsPerUnit", body);
        Assert.Contains("SetMapScale(id, scale)", body);
    }

    /// <summary>沒有宣告單位時要明說「未標定」，而不是偷偷用 1 公尺。</summary>
    [Fact]
    public void 沒有宣告單位時保持未標定並說明()
    {
        var body = SourceContract.BodyOf(SourceContract.Read(EditorCode), "AddDxfMap");

        Assert.Contains("Settings.MapDxfUncalibrated", body);
        Assert.DoesNotContain("SetMapScale(id, 1", body);
    }

    /// <summary>
    /// 解析失敗要給出解析器準備好的原因（二進位、截斷、找不到圖形…），
    /// 而不是讓例外冒到 WPF 的未處理例外視窗——那對操作員等於「匯入功能當掉」。
    /// </summary>
    [Fact]
    public void DXF解析失敗會顯示原因而不是讓例外冒出去()
    {
        var body = SourceContract.BodyOf(SourceContract.Read(EditorCode), "AddDxfMap");

        Assert.Contains("catch (Exception ex) when (ex is MapDxfException or IOException or UnauthorizedAccessException)", body);
        Assert.Contains("Settings.MapDxfFailed", body);
    }

    /// <summary>
    /// 寫檔成功但建列失敗時要刪掉剛產生的 PNG，否則地圖資料夾會慢慢累積沒有索引指到的檔案
    /// （而清理程式只認索引，永遠不會碰它們）。
    /// </summary>
    [Fact]
    public void 建列失敗時會刪掉剛寫出的圖檔()
    {
        var body = SourceContract.BodyOf(SourceContract.Read(EditorCode), "AddDxfMap");

        Assert.Contains("File.Delete(target)", body);
    }
}
