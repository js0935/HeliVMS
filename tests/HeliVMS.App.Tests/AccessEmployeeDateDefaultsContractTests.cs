namespace HeliVMS.App.Tests;

/// <summary>
/// §474 人員基本資料日期預設：發卡日期與啟用日期預設當日、失效日期預設 2199/12/31
/// （桌面 <c>ApplyEmployeeDateDefaults</c> 與 Web <c>applyEmployeeDateDefaults</c>，空值才填）。
/// </summary>
public sealed class AccessEmployeeDateDefaultsContractTests
{
    [Fact]
    public void 門禁人員日期欄位預設當日與二一九九年十二月三十一日()
    {
        var code = SourceContract.Read("src/HeliVMS.App/AccessWindow.xaml.cs");
        var helper = SourceContract.BodyOf(code, "ApplyEmployeeDateDefaults");
        Assert.Contains("EmpIssueDateBox.SelectedDate ??= DateTime.Today;", helper);
        Assert.Contains("EmpEnableDateBox.SelectedDate ??= DateTime.Today;", helper);
        Assert.Contains("EmpDisableDateBox.SelectedDate ??= new DateTime(2199, 12, 31);", helper);

        var extras = SourceContract.BodyOf(code, "ReloadEmployeeExtras");
        Assert.Contains("ApplyEmployeeDateDefaults();", extras);
        var selection = SourceContract.BodyOf(code, "OnGridSelectionChanged");
        Assert.Contains("ApplyEmployeeDateDefaults();", selection);
        Assert.Contains("EmpIssueDateBox.SelectedDate = employee.IssueDate?.ToDateTime(TimeOnly.MinValue);", selection);

        var add = SourceContract.BodyOf(code, "OnEmployeeAddClicked");
        Assert.Contains("PickerDate(EmpIssueDateBox),", add);
        Assert.Contains("PickerDate(EmpEnableDateBox),", add);
        Assert.Contains("PickerDate(EmpDisableDateBox));", add);

        var web = SourceContract.Read("src/HeliVMS.Web/app.js");
        Assert.Contains("const EMPLOYEE_DEFAULT_DISABLE_DATE = '2199-12-31';", web);
        Assert.Contains("function applyEmployeeDateDefaults(prefix)", web);
        Assert.Contains("applyEmployeeDateDefaults('employee-');", web);
        Assert.Contains("applyEmployeeDateDefaults('employee-edit-');", web);
        Assert.Contains("if (issue && !issue.value) issue.value = today;", web);
        Assert.Contains("if (disable && !disable.value) disable.value = EMPLOYEE_DEFAULT_DISABLE_DATE;", web);
    }
}
