using System.Text.RegularExpressions;
using HeliVMS.Storage;

namespace HeliVMS.App.Tests;

/// <summary>
/// §469 事件中心「類型」與「說明」欄在地化：稽核列（<c>recording.start</c>／<c>settings.set</c>／
/// <c>access.card.expiry_check</c>…）的類型改走 <c>EventTypeText</c> 的稽核動作代碼對照，
/// 詳情改走 <c>EventDetailText</c> 的新格式（錄影閘門、卡片到期檢查、設定鍵、key=value），
/// 且原始碼裡每一個稽核動作代碼都要能被 <see cref="IdentifierText"/> 翻譯（新增動作忘了加字就會紅）。
/// </summary>
public sealed class EventCenterLocalizationContractTests
{
    [Fact]
    public void 事件中心類型與說明欄顯示在地化文字且所有稽核動作都認得()
    {
        var center = SourceContract.Read("src/HeliVMS.App/EventCenterWindow.xaml.cs");
        Assert.Contains("public string TypeLabel => EventTypeText.Label(EventType);", center);
        Assert.DoesNotContain("IsAudit ? EventType :", center);
        var types = SourceContract.BodyOf(center, "RefreshTypes");
        Assert.Contains("Content = EventTypeText.Label(t), Tag = t", types);

        var alertText = SourceContract.Read("src/HeliVMS.App/Services/AlertText.cs");
        Assert.Contains("IdentifierText.TryLabel(Localizer.Lang, eventType, out var translated)", alertText);
        Assert.Contains("_ => null,", alertText);

        var detail = SourceContract.Read("src/HeliVMS.Alarms/EventDetailText.cs");
        foreach (var needle in new[]
                 {
                     "EventCenter.DetailCardExpiryCheck",
                     "EventCenter.DetailRecordingStart",
                     "EventCenter.DetailRecordingStop",
                     "EventCenter.DetailSettingKey",
                     "EventCenter.DetailKeyValue",
                     "IdentifierText.TryLabel(lang, detail, out var settingLabel)",
                 })
        {
            Assert.Contains(needle, detail);
        }

        var i18n = SourceContract.Read("src/HeliVMS.Storage/I18n.cs");
        Assert.Contains("事件清單（動態／離線／AI 人員／AI 車輛…）", i18n);
        Assert.Contains("Event list (motion / offline / ai_person / ai_vehicle…)", i18n);
        foreach (var key in new[]
                 {
                     "EventCenter.DetailCardExpiryCheck",
                     "EventCenter.DetailRecordingStart",
                     "EventCenter.DetailSettingKey",
                     "EventCenter.RecordingSourceAlways",
                     "EventCenter.RecordingModeAlways",
                     "EventCenter.RecordingStreamMain",
                 })
        {
            Assert.Equal(3, Regex.Matches(i18n, $"\\[\"{key}\"\\]").Count);
        }

        // 掃描原始碼裡所有稽核動作代碼（Record(...) 的第一個帶點字串），每一個都要能翻譯。
        var root = Path.Combine(SourceContract.RepoRoot(), "src");
        var actionRegex = new Regex("\"([a-z][a-z0-9_]*(?:\\.[a-z0-9_]+)+)\"");
        var recordRegex = new Regex("(?:Record|Audit)\\s*\\(([^;]{0,400}?)\\)\\s*;", RegexOptions.Singleline);
        var missing = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var file in Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories))
        {
            if (file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")
                || file.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}"))
            {
                continue;
            }

            var text = File.ReadAllText(file);
            foreach (Match record in recordRegex.Matches(text))
            {
                var action = actionRegex.Match(record.Groups[1].Value);
                if (!action.Success || !seen.Add(action.Groups[1].Value))
                {
                    continue;
                }

                if (!IdentifierText.TryLabel("zh-Hant", action.Groups[1].Value, out _))
                {
                    missing.Add(action.Groups[1].Value);
                }
            }
        }

        Assert.True(seen.Count >= 100, $"只掃到 {seen.Count} 個稽核動作代碼，掃描規則可能失效");
        Assert.True(missing.Count == 0, "以下稽核動作代碼翻不出來：" + string.Join("、", missing));
    }
}
