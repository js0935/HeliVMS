namespace HeliVMS.App.Tests;

/// <summary>
/// §475 門禁人員清單選列不再因部門欄轉型失敗：表格「部門」欄是名稱字串，而 <c>EmployeeDeptBox</c> 的
/// <c>SelectedValuePath = "Id"</c>（long），直接 <c>SelectedValue = cells[4]</c> 會把空字串轉 long 拋
/// <c>FormatException</c>（選到沒有部門的人員就爆，crash log 會留一筆）。改依名稱找回部門後再選 id。
/// </summary>
public sealed class AccessEmployeeSelectionContractTests
{
    [Fact]
    public void 門禁人員清單選列時部門以名稱找回id再選不直接塞字串()
    {
        var code = SourceContract.Read("src/HeliVMS.App/AccessWindow.xaml.cs");
        var selection = SourceContract.BodyOf(code, "OnGridSelectionChanged");
        Assert.DoesNotContain("EmployeeDeptBox.SelectedValue = cells[4]?.ToString();", selection);
        Assert.Contains("var deptName = cells[4]?.ToString() ?? string.Empty;", selection);
        Assert.Contains("EmployeeDeptBox.Items.OfType<AccessDepartment>()", selection);
        Assert.Contains(".FirstOrDefault(d => string.Equals(d.Name, deptName, StringComparison.OrdinalIgnoreCase));", selection);
        Assert.Contains("EmployeeDeptBox.SelectedValue = selectedDept?.Id;", selection);
    }
}
