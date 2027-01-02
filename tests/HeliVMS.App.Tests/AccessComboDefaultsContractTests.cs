using System.Text.RegularExpressions;

namespace HeliVMS.App.Tests;

/// <summary>
/// §422 門禁視窗下拉預設：所有可下拉選擇的欄位在載入頁面時都要先選好預設值，
/// 不能留空白讓操作員多點一次（沒有資料時才允許空）。
/// </summary>
public sealed class AccessComboDefaultsContractTests
{
    private const string AccessXaml = "src/HeliVMS.App/AccessWindow.xaml";
    private const string AccessCode = "src/HeliVMS.App/AccessWindow.xaml.cs";

    [Fact]
    public void 門禁視窗下拉欄位都預設選好數值()
    {
        var xaml = SourceContract.Read(AccessXaml);
        var code = SourceContract.Read(AccessCode);

        Assert.Contains("private static void EnsureComboSelection(ComboBox box)", code);
        Assert.Contains("box.SelectedIndex = 0;", SourceContract.BodyOf(code, "EnsureComboSelection"));

        // 逐一確認每個具名下拉都有預設（XAML 直接 SelectedIndex，或頁面載入／重載函式內的預設指派）。
        var scopeText = string.Concat(new[]
        {
            SourceContract.BodyOf(code, "UpdateEditors"),
            SourceContract.BodyOf(code, "ReloadDeviceExtras"),
            SourceContract.BodyOf(code, "ReloadReaderExtras"),
            SourceContract.BodyOf(code, "ReloadToolExtras"),
            SourceContract.BodyOf(code, "ReloadCardFloor"),
            SourceContract.BodyOf(code, "ReloadMaintExtras"),
            SourceContract.BodyOf(code, "ReloadMaintSnapshots"),
            SourceContract.BodyOf(code, "ReloadDoorIoExtras"),
        });
        var compact = Regex.Replace(scopeText, @"\s+", string.Empty);
        var combos = Regex.Matches(xaml, "<ComboBox\\b[^>]*x:Name=\"([A-Za-z0-9_]+)\"[^>]*?(/>|>)", RegexOptions.Singleline);
        Assert.True(combos.Count >= 40, $"預期 40 個以上具名下拉，實際 {combos.Count}");
        foreach (Match m in combos)
        {
            var name = m.Groups[1].Value;
            var tag = m.Value;
            var xamlDefault = tag.Contains("SelectedIndex=\"0\"", StringComparison.Ordinal)
                || tag.Contains("SelectedValue=", StringComparison.Ordinal)
                || tag.Contains("SelectedItem=", StringComparison.Ordinal);
            var codeDefault = compact.Contains($"EnsureComboSelection({name})", StringComparison.Ordinal)
                || compact.Contains($"SelectComboTag({name},", StringComparison.Ordinal)
                || compact.Contains($"FillTimeCombo({name},", StringComparison.Ordinal)
                || compact.Contains($"{name}.SelectedIndex", StringComparison.Ordinal)
                || compact.Contains($"{name}.SelectedValue=", StringComparison.Ordinal)
                || compact.Contains($"{name}.SelectedItem=", StringComparison.Ordinal)
                || compact.Contains($"{name}.Text=", StringComparison.Ordinal);
            Assert.True(xamlDefault || codeDefault, $"下拉 {name} 沒有任何預設選取");
        }

        // 序列埠／鮑率／介面與讀卡機參數的預設值。
        Assert.Contains("SelectComboTag(DeviceTransportBox, AccessDeviceRepository.TransportTcp)", code);
        Assert.Contains("SelectComboTag(DeviceBaudBox, AccessDeviceRepository.DefaultBaudRate", code);
        Assert.Contains("SelectComboTag(DeviceInterfaceBox, AccessDeviceRepository.InterfaceRs232)", code);
        Assert.Contains("SelectComboTag(RpOpCardBox, \"card_only\")", code);
        Assert.Contains("SelectComboTag(RpPollingBox, \"0\")", code);
        Assert.Contains("SelectComboTag(RpConnectModeBox, \"online\")", code);
        Assert.Contains("EnsureComboSelection(RpReaderTypeBox)", code);

        // 讀卡機型號下拉有 14 個可選型號（可編輯保留自訂）。
        foreach (var type in new[] { "3750", "3760", "6730", "6750", "2750", "PG2750", "PR3762", "6750V", "1074", "370/377", "3790", "PP6750VX", "PP56", "3760v" })
        {
            Assert.Contains($"Content=\"{type}\" Tag=\"{type}\"", xaml);
        }

        // 讀卡機頁：先填門下拉並預設選第一扇門，再載入參數與門密碼。
        var editors = SourceContract.BodyOf(code, "UpdateEditors");
        var doorSourceAt = editors.IndexOf("ReaderDoorBox.ItemsSource =", StringComparison.Ordinal);
        var reloadAt = editors.IndexOf("ReloadReaderExtras();", StringComparison.Ordinal);
        Assert.True(doorSourceAt >= 0 && reloadAt > doorSourceAt, "ReaderDoorBox 必須先填清單並選預設，再呼叫 ReloadReaderExtras");
        Assert.Contains("EnsureComboSelection(ReaderDoorBox);", editors);

        // 文件同步。
        var redesign = SourceContract.Read("docs/ACCESS-REDESIGN.md");
        var architecture = SourceContract.Read("docs/ARCHITECTURE.md");
        var readme = SourceContract.Read("README.md");
        var changelog = SourceContract.Read("CHANGELOG.md");
        var qcv = SourceContract.Read("docs/QCV8001-BEHAVIOUR-SPEC.md");
        var remaining = SourceContract.Read("docs/REMAINING-WORK.md");
        foreach (var doc in new[] { redesign, architecture, readme, changelog, qcv, remaining })
        {
            Assert.Contains("7,813", doc);
            Assert.Contains("App 1,404", doc);
            Assert.Contains("§422", doc);
        }
        Assert.Contains("### 12.23 門禁下拉欄位預設選取（§422）", redesign);
        Assert.Contains("| 測試 | .NET **7,941**（App 1,427）＋ vitest **116 檔 786** | §470 |", redesign);
        Assert.Contains("§422 門禁下拉欄位預設選取", architecture);
        Assert.Contains("## 422. 門禁下拉欄位預設選取（schema 維持 v92，2027-01-01）", qcv);
        Assert.Contains("門禁下拉欄位預設選取（§422）", readme);
        Assert.Contains("門禁下拉欄位預設選取（§422）", changelog);
        Assert.Contains("門禁下拉欄位預設選取（§422）", remaining);
    }
}
