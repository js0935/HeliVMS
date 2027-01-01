namespace HeliVMS.App.Tests;

/// <summary>
/// §427 門禁人員基本資料密碼欄位預設 1111：桌面人員頁與 Web 人員表單都預設 1111，
/// 編輯既有員工若沒有密碼也帶入 1111，新增後重設回 1111。
/// </summary>
public sealed class AccessEmployeePasswordDefaultContractTests
{
    [Fact]
    public void 門禁人員密碼欄位預設為1111()
    {
        var xaml = SourceContract.Read("src/HeliVMS.App/AccessWindow.xaml");
        Assert.Matches(new System.Text.RegularExpressions.Regex("<TextBox\\b[^>]*x:Name=\"EmpPasswordBox\"[^>]*Text=\"1111\""), xaml);

        var code = SourceContract.Read("src/HeliVMS.App/AccessWindow.xaml.cs");
        Assert.Contains("EmpPasswordBox.Text = string.IsNullOrEmpty(employee.Password) ? \"1111\" : employee.Password;", code);
        Assert.Contains("EmpPasswordBox.Text = \"1111\";", code);

        var webHtml = SourceContract.Read("src/HeliVMS.Web/index.html");
        Assert.Contains("id=\"employee-password\" value=\"1111\"", webHtml);
        Assert.Contains("id=\"employee-edit-password\" value=\"1111\"", webHtml);

        var webJs = SourceContract.Read("src/HeliVMS.Web/app.js");
        Assert.Contains("const EMPLOYEE_DEFAULT_PASSWORD = '1111';", webJs);
        Assert.Contains("emp.password || EMPLOYEE_DEFAULT_PASSWORD", webJs);
        Assert.Contains("$('employee-password').value = EMPLOYEE_DEFAULT_PASSWORD;", webJs);

        var redesign = SourceContract.Read("docs/ACCESS-REDESIGN.md");
        var architecture = SourceContract.Read("docs/ARCHITECTURE.md");
        var readme = SourceContract.Read("README.md");
        var changelog = SourceContract.Read("CHANGELOG.md");
        var qcv = SourceContract.Read("docs/QCV8001-BEHAVIOUR-SPEC.md");
        var remaining = SourceContract.Read("docs/REMAINING-WORK.md");
        foreach (var doc in new[] { redesign, architecture, readme, changelog, qcv, remaining })
        {
            Assert.Contains("7,816", doc);
            Assert.Contains("App 1,407", doc);
            Assert.Contains("§427", doc);
        }
        Assert.Contains("### 12.28 門禁人員密碼欄位預設 1111（§427）", redesign);
        Assert.Contains("| 測試 | .NET **7,903**（App 1,423）＋ vitest **114 檔 779** | §450 |", redesign);
        Assert.Contains("§427 門禁人員密碼欄位預設 1111", architecture);
        Assert.Contains("## 427. 門禁人員密碼欄位預設 1111（schema 維持 v92，2027-01-01）", qcv);
        Assert.Contains("門禁人員密碼欄位預設 1111（§427）", readme);
        Assert.Contains("門禁人員密碼欄位預設 1111（§427）", changelog);
        Assert.Contains("門禁人員密碼欄位預設 1111（§427）", remaining);
    }
}
