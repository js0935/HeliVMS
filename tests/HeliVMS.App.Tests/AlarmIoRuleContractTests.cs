namespace HeliVMS.App.Tests;

/// <summary>
/// IO 與警報規則的分工契約（對照 Home Assistant「裝置／實體」與「自動化」分離）。
/// </summary>
/// <remarks>
/// 現場指示：設定中心 → IO 只負責登記接點（Modbus 模組／通道、攝影機乾接點都算）；
/// DI 觸發後做什麼（產生警報事件、驅動繼電器、帶畫面、截圖、播音、地圖、復歸）
/// 在警報規則設定。把兩件事放同一頁的後果是雙頭馬車——接點頁改了行為，警報頁
/// 看起來卻像沒生效。
/// </remarks>
public sealed class AlarmIoRuleContractTests
{
    private const string RulesCode = "src/HeliVMS.App/RulesWindow.xaml.cs";
    private const string RulesXaml = "src/HeliVMS.App/RulesWindow.xaml";
    private const string SettingsCode = "src/HeliVMS.App/SettingsWindow.xaml.cs";
    private const string SettingsXaml = "src/HeliVMS.App/SettingsWindow.xaml";
    private const string Host = "src/HeliVMS.App/Services/CameraDiHost.cs";
    private const string Main = "src/HeliVMS.App/MainWindow.xaml.cs";

    [Fact]
    public void IO連動規則在設定中心IO頁設定()
    {
        // 設定中心 → IO 第 4 子頁有「連動規則」清單＋新增／啟停／刪除，輸入接點只列登記過的接點。
        var xaml = SourceContract.Read(SettingsXaml);
        Assert.Contains("x:Name=\"IoRuleList\"", xaml);
        Assert.Contains("x:Name=\"IoRulesEditPanel\"", xaml);

        var source = SourceContract.Read(SettingsCode);
        Assert.Contains("new IoRuleRepository(store)", source);
        Assert.Contains("new IoPortRepository(store)", source);
        Assert.Contains("_ioRules.SetEnabled(", source);
        Assert.Contains("_ioRules.Delete(", source);

        // 只認登記過的接點：沒登記的端子選不到，規則才不會指向不存在的硬體。
        Assert.Contains("p.Kind == IoPortKind.Di", source);
        Assert.Contains("p.Kind == IoPortKind.Do", source);
    }

    [Fact]
    public void 設定中心的IO頁設定IO連動規則而規則視窗不含()
    {
        // 接點登記與「DI 觸發後做什麼」在同一頁：IO 規則存取只在設定中心，規則視窗不可再留一份編輯器。
        var code = SourceContract.Read(SettingsCode);
        Assert.Contains("IoRuleRepository", code);
        Assert.Contains("IoActionKind", code);

        var rulesCode = SourceContract.Read(RulesCode);
        Assert.DoesNotContain("IoRuleRepository", rulesCode);
        Assert.DoesNotContain("IoActionKind", rulesCode);
        Assert.DoesNotContain("_ioRules", rulesCode);
        Assert.DoesNotContain("_ioPorts", rulesCode);

        var rulesXaml = SourceContract.Read(RulesXaml);
        Assert.DoesNotContain("IoRuleList", rulesXaml);
        Assert.DoesNotContain("IoRulesEditPanel", rulesXaml);
        Assert.DoesNotContain("RulesTabIo", rulesXaml);
    }

    [Fact]
    public void 規則變更會讓執行中的監視器立即生效()
    {
        // 設定中心已有兩個宿主，規則異動直接通知它們重建引擎；
        // 主視窗的規則視窗回呼不再經手 IO 規則。
        var settings = SourceContract.Read(SettingsCode);
        var reload = SourceContract.BodyOf(settings, "ReloadIoRuleEngines");
        Assert.Contains("_cameraDiHost?.ReloadRules()", reload);
        Assert.Contains("_ioHost?.ReloadRules()", reload);

        foreach (var method in new[] { "OnIoRuleConfirmed", "OnIoRuleToggleClicked", "OnIoRuleDeleteClicked" })
        {
            Assert.Contains("ReloadIoRuleEngines()", SourceContract.BodyOf(settings, method));
        }

        Assert.DoesNotContain("ioRulesChanged", SourceContract.BodyOf(SourceContract.Read(Main), "OpenRulesWindow"));

        var host = SourceContract.BodyOf(SourceContract.Read(Host), "ReloadRules");
        Assert.Contains("_ruleHost.Reload()", host);
    }

    /// <summary>
    /// 警報動作完整化：DI 觸發後除了事件與繼電器，還能帶畫面、截圖、播音、開地圖、復歸。
    /// </summary>
    /// <remarks>
    /// 繼電器的「輸出秒數」由宿主計時（閉合 N 秒後自動放開——現場「警報響了停不下來」
    /// 就是沒有這一段）；畫面側的動作由主視窗執行（牆、截圖、地圖都是主視窗的狀態）。
    /// </remarks>
    [Fact]
    public void 警報動作涵蓋畫面截圖播音地圖與繼電器輸出秒數()
    {
        var storage = SourceContract.Read("src/HeliVMS.Storage/IoRuleRepository.cs");
        foreach (var column in new[] { "link_channel_id", "link_fullscreen", "link_snapshot", "link_sound_path", "link_map", "reset_seconds", "output_seconds" })
        {
            Assert.Contains(column, storage);
        }

        var host = SourceContract.Read("src/HeliVMS.Alarms/IoRuleHost.cs");
        Assert.Contains("ScheduleOutputReset", host);

        var main = SourceContract.Read(Main);
        var executor = SourceContract.BodyOf(main, "ExecuteIoLinkAction");
        Assert.Contains("LinkCameraOnWall", executor);
        Assert.Contains("CaptureChannelSnapshot", executor);
        Assert.Contains("SoundPlayer", executor);
        Assert.Contains("OpenMapWindow", executor);
        Assert.Contains("ScheduleLinkReset", executor);

        // 事件怎麼到畫面層：監視器 → 宿主 → 主視窗。攝影機乾接點與 Modbus 模組都要有——
        // 只有乾接點有整套連動時，模組 DI 觸發就只是「事件有寫、畫面沒反應」的半套。
        Assert.Contains("LinkTriggered", SourceContract.Read("src/HeliVMS.Alarms/CameraDiMonitor.cs"));
        Assert.Contains("LinkTriggered", SourceContract.Read("src/HeliVMS.Alarms/IoDeviceMonitor.cs"));
        Assert.Contains("LinkTriggered", SourceContract.Read("src/HeliVMS.App/Services/IoMonitorHost.cs"));
        Assert.Contains("LinkTriggered", SourceContract.Read(Host));
        Assert.Contains("_ioHost.LinkTriggered", main);
        Assert.Contains("OnCameraDiLinkTriggered", main);
    }

    [Fact]
    public void IO連動編輯器是觸發動作輸出連動四段式()
    {
        var xaml = SourceContract.Read(SettingsXaml);

        // 四段各有小標：觸發 → 動作 → 輸出與復歸 → 連動。全塞在一行的時代，
        // 操作員分不清哪個秒數管繼電器、哪個管畫面。
        foreach (var section in new[] { "IoRuleTriggerSectionText", "IoRuleActionSectionText", "IoRuleOutputSectionText", "IoRuleLinkSectionText" })
        {
            Assert.Contains($"x:Name=\"{section}\"", xaml);
        }

        // 編輯器的欄位一個都不能少（自動化面板與既有契約都靠這些 AutomationId）。
        foreach (var field in new[] { "IoRuleInputCombo", "IoRuleActionCombo", "IoRuleOutputCombo", "IoRuleEventTypeBox", "IoRuleRetriggerBox", "IoRuleOutputSecBox", "IoRuleResetBox", "IoRuleLinkCombo", "IoRuleFullscreenBox", "IoRuleSnapshotBox", "IoRuleMapBox", "IoRuleSoundBox", "IoRuleSoundBrowseButton" })
        {
            Assert.Contains($"x:Name=\"{field}\"", xaml);
        }

        // 清單要能一眼看到整條鏈：ActionText 帶上連動與復歸的摘要。
        var code = SourceContract.Read(SettingsCode);
        var refresh = SourceContract.BodyOf(code, "RefreshIoRules");
        Assert.Contains("\"Rules.IoLinkCamera\"", refresh);
        Assert.Contains("\"Rules.IoLinkSnapshot\"", refresh);
        Assert.Contains("\"Rules.IoLinkMap\"", refresh);
        Assert.Contains("\"Rules.IoLinkReset\"", refresh);
        Assert.Contains("\"Rules.IoLinkOutput\"", refresh);
    }
}
