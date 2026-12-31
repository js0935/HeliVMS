namespace HeliVMS.App.Tests;

/// <summary>
/// 地圖編輯器的「種類」下拉（§405）：XAML 的 ComboBoxItem 只帶 Tag（camera／di／do），
/// Content 一律留空給程式依目前語言填入；若 ApplyI18n 沒有呼叫填字方法，下拉就只剩空白。
/// </summary>
public sealed class MapEditorKindItemTextContractTests
{
    private const string Code = "src/HeliVMS.App/MapEditorWindow.xaml.cs";
    private const string Xaml = "src/HeliVMS.App/MapEditorWindow.xaml";

    [Fact]
    public void 釘點種類下拉的選項文字由程式依語系填入()
    {
        var source = SourceContract.Read(Code);

        var applyI18n = SourceContract.BodyOf(source, "ApplyI18n");
        Assert.Contains("ApplyPinKindItemTexts()", applyI18n);

        var body = SourceContract.BodyOf(source, "ApplyPinKindItemTexts");
        Assert.Contains("Settings.MapPinKindCamera", body);
        Assert.Contains("Settings.MapPinKindDi", body);
        Assert.Contains("Settings.MapPinKindDo", body);
        Assert.Contains("item.Content =", body);
    }

    [Fact]
    public void XAML_三種類選項只帶Tag而不硬寫文字()
    {
        var xaml = SourceContract.Read(Xaml);

        Assert.Contains("Tag=\"camera\"", xaml);
        Assert.Contains("Tag=\"di\"", xaml);
        Assert.Contains("Tag=\"do\"", xaml);
        Assert.Contains("x:Name=\"MapPinKindCombo\"", xaml);
    }
}
