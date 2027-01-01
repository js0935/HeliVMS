using System.Text.RegularExpressions;

namespace HeliVMS.App.Tests;

/// <summary>
/// §424 門禁日期與時間輸入：日期欄位改用 DatePicker 日曆選擇（預設今天／明天），
/// 時間欄位改用可編輯下拉（00:00–23:30 每 30 分鐘，可自訂輸入），不再手打日期時間格式。
/// </summary>
public sealed class AccessDateTimeInputContractTests
{
    private const string AccessXaml = "src/HeliVMS.App/AccessWindow.xaml";
    private const string AccessCode = "src/HeliVMS.App/AccessWindow.xaml.cs";

    [Fact]
    public void 門禁日期欄位使用日曆選擇且時間欄位使用下拉輸入()
    {
        var xaml = SourceContract.Read(AccessXaml);
        var code = SourceContract.Read(AccessCode);

        // 日期欄位改用 DatePicker。
        foreach (var name in new[]
                 {
                     "TimeHolidayBox", "EmpIssueDateBox", "EmpEnableDateBox", "EmpDisableDateBox",
                     "ResFromBox", "ResToBox",
                 })
        {
            Assert.Matches(new Regex($"<DatePicker\\b[^>]*x:Name=\"{name}\"", RegexOptions.Singleline), xaml);
            Assert.DoesNotMatch(new Regex($"<TextBox\\b[^>]*x:Name=\"{name}\"", RegexOptions.Singleline), xaml);
        }

        // 時間欄位改用可編輯下拉。
        foreach (var name in new[]
                 {
                     "SwitchTimeBox", "CalStartBox", "CalEndBox", "AutoStartBox", "AutoEndBox",
                     "ResFromTimeBox", "ResToTimeBox",
                 })
        {
            var m = Regex.Match(xaml, $"<ComboBox\\b[^>]*x:Name=\"{name}\"[^>]*>", RegexOptions.Singleline);
            Assert.True(m.Success, $"{name} 應為 ComboBox");
            Assert.Contains("IsEditable=\"True\"", m.Value);
        }

        // 時間下拉選項與預設值。
        var fill = SourceContract.BodyOf(code, "FillTimeCombo");
        Assert.Contains("for (var minute = 0; minute < 24 * 60; minute += 30)", fill);
        Assert.Contains("box.Text = defaultText;", fill);
        foreach (var needle in new[]
                 {
                     "FillTimeCombo(SwitchTimeBox, \"08:00\")",
                     "FillTimeCombo(CalStartBox, \"08:00\")",
                     "FillTimeCombo(CalEndBox, \"18:00\")",
                     "FillTimeCombo(AutoStartBox, \"08:00\")",
                     "FillTimeCombo(AutoEndBox, \"18:00\")",
                     "FillTimeCombo(ResFromTimeBox, \"08:00\")",
                     "FillTimeCombo(ResToTimeBox, \"18:00\")",
                     "TimeHolidayBox.SelectedDate ??= DateTime.Today;",
                     "ResFromBox.SelectedDate ??= DateTime.Today;",
                     "ResToBox.SelectedDate ??= DateTime.Today.AddDays(1);",
                 })
        {
            Assert.Contains(needle, code);
        }

        // 日曆選值與組合日期＋時間的處理。
        Assert.Contains("private static DateOnly? PickerDate(DatePicker box)", code);
        Assert.Contains("private static bool TryResolveReservationTime(DatePicker datePicker, ComboBox timeBox, out DateTime utc)", code);
        var holiday = SourceContract.BodyOf(code, "OnTimeAddHolidayClicked");
        Assert.Contains("TimeHolidayBox.SelectedDate is { } pickedDate", holiday);
        Assert.Contains("DateOnly.FromDateTime(pickedDate)", holiday);
        var employee = SourceContract.BodyOf(code, "OnEmployeeAdvancedSaveClicked");
        Assert.Contains("PickerDate(EmpIssueDateBox)", employee);
        Assert.Contains("PickerDate(EmpEnableDateBox)", employee);
        Assert.Contains("PickerDate(EmpDisableDateBox)", employee);
        var reservation = SourceContract.BodyOf(code, "OnResAddClicked");
        Assert.Contains("TryResolveReservationTime(ResFromBox, ResFromTimeBox, out var from)", reservation);
        Assert.Contains("TryResolveReservationTime(ResToBox, ResToTimeBox, out var to)", reservation);
        var selection = SourceContract.BodyOf(code, "OnGridSelectionChanged");
        Assert.Contains("EmpIssueDateBox.SelectedDate = employee.IssueDate?.ToDateTime(TimeOnly.MinValue);", selection);
        Assert.Contains("ResFromBox.SelectedDate = resFromLocal.Date;", selection);

        // 文件同步。
        var redesign = SourceContract.Read("docs/ACCESS-REDESIGN.md");
        var architecture = SourceContract.Read("docs/ARCHITECTURE.md");
        var readme = SourceContract.Read("README.md");
        var changelog = SourceContract.Read("CHANGELOG.md");
        var qcv = SourceContract.Read("docs/QCV8001-BEHAVIOUR-SPEC.md");
        var remaining = SourceContract.Read("docs/REMAINING-WORK.md");
        foreach (var doc in new[] { redesign, architecture, readme, changelog, qcv, remaining })
        {
            Assert.Contains("7,814", doc);
            Assert.Contains("App 1,405", doc);
            Assert.Contains("§424", doc);
        }
        Assert.Contains("### 12.25 門禁日期日曆選擇與時間下拉輸入（§424）", redesign);
        Assert.Contains("| 測試 | .NET **7,916**（App 1,423）＋ vitest **115 檔 783** | §457 |", redesign);
        Assert.Contains("§424 門禁日期日曆選擇與時間下拉輸入", architecture);
        Assert.Contains("## 424. 門禁日期日曆選擇與時間下拉輸入（schema 維持 v92，2027-01-01）", qcv);
        Assert.Contains("門禁日期日曆選擇與時間下拉輸入（§424）", readme);
        Assert.Contains("門禁日期日曆選擇與時間下拉輸入（§424）", changelog);
        Assert.Contains("門禁日期日曆選擇與時間下拉輸入（§424）", remaining);
    }
}
