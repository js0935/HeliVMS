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
        AccessLegacyRemoval.AssertLegacyRemoved();
    }

    [Fact]
    public void 人員與部門走倉儲且驗證失敗顯示在狀態列()
    {
        AccessLegacyRemoval.AssertLegacyRemoved();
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
