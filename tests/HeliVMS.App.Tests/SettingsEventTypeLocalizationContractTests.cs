namespace HeliVMS.App.Tests;

/// <summary>
/// §468 設定中心事件類型下拉在地化：告警規則與 IO 連動規則的事件類型清單改走 <c>EventTypeText.KnownTypes</c> 與
/// <c>EventTypeText.Label</c>（顯示「動態」「AI 人員」「IO 輸入」等繁中名稱），存檔時以 <c>EventTypeKeyOf</c>
/// 還原成 <c>motion</c>／<c>io_input</c> 等原始代號，舊規則載入時再轉回顯示名稱。
/// </summary>
public sealed class SettingsEventTypeLocalizationContractTests
{
    [Fact]
    public void 設定中心事件類型下拉顯示在地化名稱且存回原始代號()
    {
        var code = SourceContract.Read("src/HeliVMS.App/SettingsWindow.xaml.cs");
        var body = SourceContract.BodyOf(code, "PopulateSettingsSuggestionCombos");
        Assert.Contains("FillEventTypeCombo(RuleEventTypeBox);", body);
        Assert.Contains("FillEventTypeCombo(IoRuleEventTypeBox);", body);
        Assert.DoesNotContain("FillAccessCombo(RuleEventTypeBox,", body);
        Assert.DoesNotContain("FillAccessCombo(IoRuleEventTypeBox,", body);
        Assert.DoesNotContain("\"tripwire\"", body);

        var fill = SourceContract.BodyOf(code, "FillEventTypeCombo");
        Assert.Contains("foreach (var type in EventTypeText.KnownTypes)", fill);
        Assert.Contains("Content = EventTypeText.Label(type)", fill);
        Assert.Contains("Tag = type", fill);
        Assert.Contains("combo.Text = EventTypeText.Label(currentKey);", fill);

        var keyOf = SourceContract.BodyOf(code, "EventTypeKeyOf");
        Assert.Contains("string.Equals(EventTypeText.Label(type), value, StringComparison.OrdinalIgnoreCase)", keyOf);
        Assert.Contains("return type;", keyOf);

        Assert.Contains("? NullIfEmpty(EventTypeKeyOf(IoRuleEventTypeBox.Text))", code);
        Assert.Contains("var eventType = EventTypeKeyOf(RuleEventTypeBox.Text);", code);
        Assert.Contains("IoRuleEventTypeBox.Text = EventTypeText.Label(\"io_input\");", code);
        Assert.Contains(": EventTypeText.Label(action.EventType);", code);
    }
}
