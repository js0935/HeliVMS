namespace HeliVMS.App.Tests;

/// <summary>
/// §426 門禁欄位配色與預設帶入：下拉／日期／核取方塊改深色主題（不再白底白字看不清），
/// 卡機表單欄位有預設值，選擇控制器後自動帶入下一個可用位址與其餘預設。
/// </summary>
public sealed class AccessThemeDarkInputsContractTests
{
    [Fact]
    public void 門禁下拉與日期欄位使用深色樣式且選擇控制器帶入預設值()
    {
        var theme = SourceContract.Read("src/HeliVMS.App/AccessTheme.xaml");
        foreach (var needle in new[]
                 {
                     "x:Key=\"Access.ComboItem\"",
                     "<ControlTemplate TargetType=\"ComboBox\">",
                     "x:Name=\"PART_EditableTextBox\"",
                     "x:Name=\"PART_Popup\"",
                     "x:Key=\"Access.DatePicker\"",
                     "TargetType=\"DatePickerTextBox\"",
                     "<ControlTemplate TargetType=\"CheckBox\">",
                     "x:Name=\"Box\" Width=\"14\" Height=\"14\" Background=\"{StaticResource Access.InputBg}\"",
                     "<Setter Property=\"ItemContainerStyle\" Value=\"{StaticResource Access.ComboItem}\"/>",
                 })
        {
            Assert.Contains(needle, theme);
        }

        var xaml = SourceContract.Read("src/HeliVMS.App/AccessWindow.xaml");
        Assert.Contains("x:Name=\"DoorDeviceBox\"", xaml);
        Assert.Contains("SelectionChanged=\"OnDoorDeviceChanged\"", xaml);
        foreach (var name in new[] { "TimeHolidayBox", "ResFromBox", "ResToBox", "EmpIssueDateBox", "EmpEnableDateBox", "EmpDisableDateBox" })
        {
            Assert.Matches(new System.Text.RegularExpressions.Regex($"<DatePicker\\b[^>]*x:Name=\"{name}\"[^>]*Style=\"\\{{StaticResource Access\\.DatePicker\\}}\""), xaml);
        }

        var code = SourceContract.Read("src/HeliVMS.App/AccessWindow.xaml.cs");
        Assert.Contains("private bool _suppressDoorDefaults;", code);
        var handler = SourceContract.BodyOf(code, "OnDoorDeviceChanged");
        Assert.False(string.IsNullOrWhiteSpace(handler), "找不到 OnDoorDeviceChanged");
        foreach (var needle in new[]
                 {
                     "_suppressDoorDefaults",
                     "DoorDeviceBox.SelectedItem is not AccessDevice device",
                     "Math.Min(99, doors.Max(d => d.Address) + 1)",
                     "DoorAddressBox.Text = nextAddress.ToString(CultureInfo.InvariantCulture);",
                     "DoorNameBox.Text = $\"{device.Name}-{nextAddress:00}\";",
                     "DoorOpenSecondsBox.Text = AccessDoorRepository.DefaultOpenSeconds.ToString(CultureInfo.InvariantCulture);",
                     "DoorCameraBox.SelectedValue = 0L;",
                     "DoorTimeGroupBox.SelectedValue = 0L;",
                     "DoorFreeAccessBox.SelectedValue = 0L;",
                     "DoorAutoOpenBox.SelectedValue = 0L;",
                     "DoorAntiPassbackBox.SelectedValue = \"off\";",
                     "DoorRepeatCardBox.Text = \"0\";",
                 })
        {
            Assert.Contains(needle, handler);
        }
        var selection = SourceContract.BodyOf(code, "OnGridSelectionChanged");
        Assert.Contains("_suppressDoorDefaults = true;", selection);
        Assert.Contains("finally", selection);

        var redesign = SourceContract.Read("docs/ACCESS-REDESIGN.md");
        var architecture = SourceContract.Read("docs/ARCHITECTURE.md");
        var readme = SourceContract.Read("README.md");
        var changelog = SourceContract.Read("CHANGELOG.md");
        var qcv = SourceContract.Read("docs/QCV8001-BEHAVIOUR-SPEC.md");
        var remaining = SourceContract.Read("docs/REMAINING-WORK.md");
        foreach (var doc in new[] { redesign, architecture, readme, changelog, qcv, remaining })
        {
            Assert.Contains("7,815", doc);
            Assert.Contains("App 1,406", doc);
            Assert.Contains("§426", doc);
        }
        Assert.Contains("### 12.27 門禁欄位深色配色與控制器預設帶入（§426）", redesign);
        Assert.Contains("| 測試 | .NET **7,823**（App 1,414）＋ vitest **114 檔 779** | §437 |", redesign);
        Assert.Contains("§426 門禁欄位深色配色與控制器預設帶入", architecture);
        Assert.Contains("## 426. 門禁欄位深色配色與控制器預設帶入（schema 維持 v92，2027-01-01）", qcv);
        Assert.Contains("門禁欄位深色配色與控制器預設帶入（§426）", readme);
        Assert.Contains("門禁欄位深色配色與控制器預設帶入（§426）", changelog);
        Assert.Contains("門禁欄位深色配色與控制器預設帶入（§426）", remaining);
    }
}
