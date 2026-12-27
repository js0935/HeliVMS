using System.Text.RegularExpressions;

namespace HeliVMS.App.Tests;

/// <summary>
/// 桌面設定中心的人員基本資料與部門表單（§242）。
///
/// <para>
/// 這一塊目前只存與顯示（下發等實機封包），守門的重點是：控制項都在（部門清單＋新增／刪除、
/// 人員清單、卡號／密碼／人員編號／姓名／部門／時間區群組／三個日期／相片／ESD、儲存鈕、刪除鈕、狀態列）、
/// 走 <see cref="HeliVMS.Storage.AccessEmployeeRepository"/>、日期驗證失敗顯示在狀態列、
/// 不呼叫任何下發，以及三語字串齊備。
/// </para>
/// </summary>
public sealed class EmployeeContractTests
{
    private static string Read(params string[] parts)
        => File.ReadAllText(Path.Combine([SourceContract.RepoRoot(), .. parts]));

    [Fact]
    public void 人員與部門表單的控制項齊備()
    {
        var xaml = Read("src", "HeliVMS.App", "SettingsWindow.xaml");

        foreach (var name in new[]
                 {
                     "AccessEmployeeHeading", "AccessEmployeeHint", "AccessEmployeeList",
                     "AccessDepartmentNameLabel", "AccessDepartmentNameBox",
                     "AccessDepartmentAddButton", "AccessDepartmentDeleteButton", "AccessDepartmentStatus",
                     "AccessDepartmentList",
                     "AccessEmployeeCardNoLabel", "AccessEmployeeCardNoBox",
                     "AccessEmployeePasswordLabel", "AccessEmployeePasswordBox",
                     "AccessEmployeeEmpIdLabel", "AccessEmployeeEmpIdBox",
                     "AccessEmployeeNameLabel", "AccessEmployeeNameBox",
                     "AccessEmployeeDepartmentLabel", "AccessEmployeeDepartmentCombo",
                     "AccessEmployeeTimeGroupLabel", "AccessEmployeeTimeGroupCombo",
                     "AccessEmployeeIssueDateLabel", "AccessEmployeeIssueDateBox",
                     "AccessEmployeeEnableDateLabel", "AccessEmployeeEnableDateBox",
                     "AccessEmployeeDisableDateLabel", "AccessEmployeeDisableDateBox",
                     "AccessEmployeePhotoLabel", "AccessEmployeePhotoBox",
                     "AccessEmployeeEsdLabel", "AccessEmployeeEsdBox",
                     "AccessEmployeeSaveButton", "AccessEmployeeDeleteButton", "AccessEmployeeStatus",
                 })
        {
            Assert.Contains($"x:Name=\"{name}\"", xaml);
        }

        Assert.Contains("Click=\"OnAccessDepartmentAddClicked\"", xaml);
        Assert.Contains("Click=\"OnAccessDepartmentDeleteClicked\"", xaml);
        Assert.Contains("Click=\"OnAccessEmployeeSaveClicked\"", xaml);
        Assert.Contains("Click=\"OnAccessEmployeeDeleteClicked\"", xaml);
        Assert.Contains("SelectionChanged=\"OnAccessEmployeeSelectionChanged\"", xaml);
    }

    [Fact]
    public void 人員與部門走倉儲且驗證失敗顯示在狀態列()
    {
        var code = Read("src", "HeliVMS.App", "SettingsWindow.xaml.cs");

        Assert.Contains("new AccessEmployeeRepository(store)", code);
        Assert.Contains("_accessEmployees.AddDepartment(", code);
        Assert.Contains("_accessEmployees.DeleteDepartment(", code);
        Assert.Contains("_accessEmployees.Add(", code);
        Assert.Contains("_accessEmployees.Update(", code);
        Assert.Contains("_accessEmployees.Delete(", code);
        Assert.Contains("void OnAccessDepartmentAddClicked(", code);
        Assert.Contains("void OnAccessDepartmentDeleteClicked(", code);
        Assert.Contains("void OnAccessEmployeeSaveClicked(", code);
        Assert.Contains("void OnAccessEmployeeDeleteClicked(", code);
        Assert.Contains("catch (ArgumentException ex)", code);
        Assert.Contains("AccessEmployeeStatus.Text = ex.Message;", code);
        Assert.Contains("AccessDepartmentStatus.Text = ex.Message;", code);
        Assert.Contains("ReloadAccessEmployees();", code);
        // 不下發：這一頁不應呼叫任何上傳人員資料的服務。
        Assert.DoesNotContain("UploadEmployee", code);
        Assert.DoesNotContain("EncodeAll(", code);
    }

    [Fact]
    public void 三語都補齊人員與部門表單的鍵()
    {
        var i18n = Read("src", "HeliVMS.Storage", "I18n.cs");
        foreach (var key in new[]
                 {
                     "Settings.EmployeeHeading",
                     "Settings.EmployeeHint",
                     "Settings.DepartmentName",
                     "Settings.DepartmentAdd",
                     "Settings.DepartmentDelete",
                     "Settings.DepartmentAdded",
                     "Settings.DepartmentDeleted",
                     "Settings.EmployeeCardNo",
                     "Settings.EmployeePassword",
                     "Settings.EmployeeEmpId",
                     "Settings.EmployeeName",
                     "Settings.EmployeeDepartment",
                     "Settings.EmployeeTimeGroup",
                     "Settings.EmployeeIssueDate",
                     "Settings.EmployeeEnableDate",
                     "Settings.EmployeeDisableDate",
                     "Settings.EmployeePhoto",
                     "Settings.EmployeeEsd",
                     "Settings.EmployeeSave",
                     "Settings.EmployeeDelete",
                     "Settings.EmployeeNone",
                     "Settings.EmployeeLoaded",
                     "Settings.EmployeeAdded",
                     "Settings.EmployeeUpdated",
                     "Settings.EmployeeDeleted",
                     "Settings.EmployeeNeedSelect",
                     "Settings.EmployeeBadDate",
                 })
        {
            Assert.Equal(3, Regex.Matches(i18n, Regex.Escape($"[\"{key}\"]")).Count);
        }
    }
}
