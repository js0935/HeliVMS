namespace HeliVMS.App.Tests;

/// <summary>
/// §433 時間欄位寬度：門禁視窗的 7 個可編輯時間下拉原本只有 80px，扣掉內距與下拉鈕後
/// 「08:30」會被裁掉看不到；加寬到 110px 並縮小下拉內文字邊距。
/// </summary>
public sealed class AccessTimeFieldWidthContractTests
{
    [Fact]
    public void 門禁時間下拉欄位加寬到可完整顯示HHmm()
    {
        var xaml = SourceContract.Read("src/HeliVMS.App/AccessWindow.xaml");
        foreach (var name in new[]
                 {
                     "SwitchTimeBox",
                     "CalStartBox",
                     "CalEndBox",
                     "AutoStartBox",
                     "AutoEndBox",
                     "ResFromTimeBox",
                     "ResToTimeBox",
                 })
        {
            Assert.Contains(
                $"x:Name=\"{name}\" AutomationProperties.AutomationId=\"{name}\" Style=\"{{StaticResource Access.Combo}}\" IsEditable=\"True\" Width=\"110\"",
                xaml);
        }

        var theme = SourceContract.Read("src/HeliVMS.App/AccessTheme.xaml");
        Assert.Contains("<ContentPresenter x:Name=\"ContentSite\" Grid.Column=\"0\" Margin=\"4,0,2,0\"", theme);
        Assert.Contains("<TextBox x:Name=\"PART_EditableTextBox\" Grid.Column=\"0\" Margin=\"4,0,2,0\"", theme);
        Assert.DoesNotContain("Margin=\"{TemplateBinding Padding}\"", theme);

        var redesign = SourceContract.Read("docs/ACCESS-REDESIGN.md");
        var architecture = SourceContract.Read("docs/ARCHITECTURE.md");
        var readme = SourceContract.Read("README.md");
        var changelog = SourceContract.Read("CHANGELOG.md");
        var qcv = SourceContract.Read("docs/QCV8001-BEHAVIOUR-SPEC.md");
        var remaining = SourceContract.Read("docs/REMAINING-WORK.md");
        foreach (var doc in new[] { redesign, architecture, readme, changelog, qcv, remaining })
        {
            Assert.Contains("7,822", doc);
            Assert.Contains("App 1,413", doc);
            Assert.Contains("§433", doc);
        }
        Assert.Contains("### 12.34 門禁時間欄位加寬（§433）", redesign);
        Assert.Contains("| 測試 | .NET **7,822**（App 1,413）＋ vitest **111 檔 770** | §433 |", redesign);
        Assert.Contains("§433 門禁時間欄位加寬", architecture);
        Assert.Contains("## 433. 門禁時間欄位加寬（schema 維持 v92，2027-01-02）", qcv);
        Assert.Contains("門禁時間欄位加寬（§433）", readme);
        Assert.Contains("門禁時間欄位加寬（§433）", changelog);
        Assert.Contains("門禁時間欄位加寬（§433）", remaining);
    }
}
