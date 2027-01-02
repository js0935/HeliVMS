namespace HeliVMS.App.Tests;

/// <summary>
/// §473 人員基本資料匯入／匯出（相容原廠 Pongee 匯出格式）：<c>AccessWindow</c> 人員編輯區有
/// <c>EmployeeImportButton</c>／<c>EmployeeExportButton</c>，匯入走 <c>AccessEmployeeCsv.ParseFile</c>（同卡號更新、
/// 部門不存在自動建立、ClassID 對不到時間區群組留未指定），匯出走 <c>AccessEmployeeCsv.WriteFile</c>（Big5、原廠表頭）。
/// </summary>
public sealed class AccessEmployeeCsvContractTests
{
    [Fact]
    public void 門禁人員基本資料可匯入匯出且相容原廠格式()
    {
        var xaml = SourceContract.Read("src/HeliVMS.App/AccessWindow.xaml");
        foreach (var needle in new[]
                 {
                     "x:Name=\"EmployeeImportButton\" AutomationProperties.AutomationId=\"EmployeeImportButton\" Click=\"OnEmployeeImportClicked\"",
                     "x:Name=\"EmployeeExportButton\" AutomationProperties.AutomationId=\"EmployeeExportButton\" Click=\"OnEmployeeExportClicked\"",
                 })
        {
            Assert.Contains(needle, xaml);
        }

        var code = SourceContract.Read("src/HeliVMS.App/AccessWindow.xaml.cs");
        Assert.Contains("EmployeeImportButton.Content = Localizer.T(\"Access.EmployeeCsvImport\");", code);
        Assert.Contains("EmployeeExportButton.Content = Localizer.T(\"Access.EmployeeCsvExport\");", code);

        var import = SourceContract.BodyOf(code, "OnEmployeeImportClicked");
        foreach (var needle in new[]
                 {
                     "AccessEmployeeCsv.ParseFile(dialog.FileName)",
                     "repo.AddDepartment(row.Department)",
                     "repo.Update(",
                     "repo.Add(",
                     "new AccessTimeRepository(_store).ListGroups().Select(g => g.Id).ToHashSet()",
                     "Localizer.T(\"Access.EmployeeCsvImported\")",
                 })
        {
            Assert.Contains(needle, import);
        }

        var export = SourceContract.BodyOf(code, "OnEmployeeExportClicked");
        Assert.Contains("AccessEmployeeCsv.WriteFile(dialog.FileName, new AccessEmployeeRepository(_store).List())", export);
        Assert.Contains("Localizer.T(\"Access.EmployeeCsvExported\")", export);

        var storage = SourceContract.Read("src/HeliVMS.Storage/AccessEmployeeCsv.cs");
        Assert.Contains("public const string VendorHeader = \"Name,ID,Password,EmpID,Department,PhotoPath,CarNo,CarPosition,Address,Startdate,EnableDate,DisableDate,ClassID,\";", storage);
        Assert.Contains("Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);", storage);
        Assert.Contains("return Encoding.GetEncoding(950);", storage);

        var i18n = SourceContract.Read("src/HeliVMS.Storage/I18n.cs");
        foreach (var key in new[]
                 {
                     "Access.EmployeeCsvImport",
                     "Access.EmployeeCsvImportTip",
                     "Access.EmployeeCsvExport",
                     "Access.EmployeeCsvExportTip",
                     "Access.EmployeeCsvImported",
                     "Access.EmployeeCsvExported",
                 })
        {
            Assert.Equal(3, System.Text.RegularExpressions.Regex.Matches(i18n, $"\\[\"{key}\"\\]").Count);
        }
    }
}
