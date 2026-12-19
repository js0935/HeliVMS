using HeliVMS.Storage;

namespace HeliVMS.App.Tests;

/// <summary>
/// 「新增一顆 ADAM-6250」在桌面端應該是一個動作：選機型、填位址、按下新增，
/// 然後 8 個 DI／7 個 DO 就出現在 IO 頁面上、可以掛警報規則、可以放上地圖。
/// </summary>
/// <remarks>
/// <para>
/// 為什麼要釘住這幾行：舊表單只呼叫 <c>IoRepository.AddDevice</c>，只寫 <c>io_devices</c>
/// 而沒有 <c>io_channels</c>，所以「模組加好了，接點一條都沒有」——兩張表都寫入成功，
/// 沒有任何錯誤訊息，操作員只能懷疑是不是自己少填了什麼。而且舊版還要求 DI 必須先綁攝影機，
/// 等於「想用接點掛規則，得先有一台攝影機」，與現場「一顆 ADAM 放在電箱裡」的用法相反。
/// </para>
/// <para>
/// 桌面專案沒有 WPF 執行期測試環境，這裡掃原始碼；行為本身（Enroll 建通道、Mirror 建接點、
/// 端點到規則）由 <c>IoModuleEnrollerTests</c> 與 <c>IoModuleEndToEndTests</c> 真的跑過。
/// 這一條守的是「桌面端真的接上那兩個實作」，接錯或漏接都不會有例外，只會少幾個接點。
/// </para>
/// </remarks>
public sealed class SettingsIoModuleContractTests
{
    private const string Xaml = "src/HeliVMS.App/SettingsWindow.xaml";
    private const string Code = "src/HeliVMS.App/SettingsWindow.xaml.cs";

    [Fact]
    public void IO頁可以直接選機型並覆寫DI與DO點數()
    {
        var xaml = SourceContract.Read(Xaml);

        Assert.Contains("x:Name=\"IoModelCombo\"", xaml);
        Assert.Contains("SelectionChanged=\"OnIoModelChanged\"", xaml);
        Assert.Contains("x:Name=\"IoDiCountBox\"", xaml);
        Assert.Contains("x:Name=\"IoDoCountBox\"", xaml);

        // 這一行是「DI 綁攝影機是選用的」唯一的說明處；沒有它，操作員會以為留白就建不出接點。
        Assert.Contains("x:Name=\"IoChannelHint\"", xaml);

        // XAML 不得出現中文（三語字典才是字串來源）。
        Assert.DoesNotMatch(@"[\u4e00-\u9fff]", xaml);
    }

    [Fact]
    public void 新增模組會一次建好通道並立刻登記成接點()
    {
        var body = SourceContract.BodyOf(SourceContract.Read(Code), "OnIoAddDeviceClicked");

        // 一次呼叫＝模組 ＋ 它的 DI/DO 通道；只建模組就是「接點一條都沒有」的舊缺陷。
        Assert.Contains("IoModuleEnroller.Enroll(", body);

        // 通道要立刻變成接點：警報規則與地圖只認 io_ports。
        Assert.Contains("IoPortMirror.Sync(", body);
        Assert.Contains("RefreshAndStart(", body);

        // 剛建立的模組要選取起來，否則清單列出「全部模組」的接點，剛加的 16 點混在裡面，
        // 看起來像沒有全部建立。
        Assert.Contains("SelectIoDevice(result.DeviceId)", body);
    }

    [Fact]
    public void 模組DI不必先綁攝影機()
    {
        var code = SourceContract.Read(Code);

        // 綁攝影機只決定「觸發要不要寫進事件中心」，不是新增通道的前提。
        Assert.DoesNotContain("Settings.DiNeedsCamera", code);

        // 頁面上要明講這件事，否則操作員會以為不選攝影機就建不出接點。
        var apply = SourceContract.BodyOf(code, "ApplyI18n");
        Assert.Contains("IoChannelHint.Text = Localizer.T(\"Settings.IoChannelHint\")", apply);
    }

    [Fact]
    public void 換機型會帶入該機型的連線參數與點數()
    {
        var code = SourceContract.Read(Code);
        var body = SourceContract.BodyOf(code, "ApplyIoProfileDefaults");

        Assert.Contains("profile.DefaultPort", body);
        Assert.Contains("profile.DefaultUnitId", body);
        Assert.Contains("profile.DefaultDiCount", body);
        Assert.Contains("profile.DefaultDoCount", body);

        // 程式自己重建機型下拉時不能把點數洗回預設值：那會讓「填好 16DI／0DO 再按新增」
        // 建出 8／8 的模組，而畫面一切正常。
        var reload = SourceContract.BodyOf(code, "ReloadIoModelCombo");
        Assert.Contains("_suppressIoModelChanged = true", reload);
    }

    [Fact]
    public void 點數留白用機型預設而壞字會被擋下()
    {
        var code = SourceContract.Read(Code);
        var body = SourceContract.BodyOf(code, "TryParsePointCount");

        // 留白＝null（用機型預設）；填了壞字要回 false 讓呼叫端擋下來，
        // 而不是默默建出 8 點的模組。
        Assert.Contains("count = null", body);
        Assert.Contains("return false", body);

        var add = SourceContract.BodyOf(code, "OnIoAddDeviceClicked");
        Assert.Contains("Settings.PointCountInvalid", add);
    }

    [Fact]
    public void 規則與地圖上的接點都帶上來源名稱()
    {
        // 拼字串只有一份實作（Shared.IoContactLabel）；三個畫面各自拼一份遲早漂移，
        // 症狀是同一個接點在規則裡叫 A、在地圖上叫 B，兩邊都沒有錯誤訊息。
        var rules = SourceContract.Read("src/HeliVMS.App/SettingsWindow.xaml.cs");
        Assert.Contains("IoContactLabel.ModuleChannel(", rules);
        Assert.Contains("IoContactLabel.Port(", rules);

        // 要知道接點屬於哪一顆模組／哪一台攝影機，就得查得到那兩張表。
        Assert.Contains("new IoRepository(", rules);
        Assert.Contains("_ioChannelById", rules);

        Assert.Contains(
            "IoContactLabel.ModuleChannel(",
            SourceContract.Read("src/HeliVMS.App/MapWindow.xaml.cs"));
        Assert.Contains(
            "IoContactLabel.ModuleChannel(",
            SourceContract.Read("src/HeliVMS.App/MapEditorWindow.xaml.cs"));
    }

    [Fact]
    public void IO頁有即時狀態與連線欄而且只在頁面可見時更新()
    {
        var xaml = SourceContract.Read(Xaml);
        var code = SourceContract.Read(Code);

        // 兩個新欄位：模組的「連線」（最近一次 Modbus 輪詢結果）與接點的「狀態」（目前的開關）。
        // 加了模組卻填錯 IP，症狀是「接點建好了但永遠沒有事件」——沒有這兩欄就只能在日誌裡找答案。
        Assert.Contains("x:Name=\"IoColLink\"", xaml);
        Assert.Contains("x:Name=\"IoColState\"", xaml);

        // 狀態來源是監視器（不是再開一條 Modbus 連線）：接錯來源會出現第二個輪詢者搶同一台模組。
        Assert.Contains("_ioHost?.PollStatus(", code);
        Assert.Contains("_ioHost?.States(", code);

        // 節拍只在 IO 頁可見時做事；關窗要停掉（設定中心可能開很久，計時器不留著空轉）。
        var tick = SourceContract.BodyOf(code, "OnIoStateTimerTick");
        Assert.Contains("PageIo.Visibility != Visibility.Visible", tick);
        Assert.Contains("RefreshIoLiveState()", tick);

        var closed = SourceContract.BodyOf(code, "OnClosed");
        Assert.Contains("_ioStateTimer.Stop()", closed);
    }

    [Fact]
    public void IO頁即時狀態欄沒有狀態時不會重建清單()
    {
        // 每秒重建 ItemsSource 會讓清單的選取與捲動位置每秒跳一次；
        // 狀態沒變就什麼都不做（用 record 的值相等比較當「有沒有變」的判準）。
        var refresh = SourceContract.BodyOf(SourceContract.Read(Code), "RefreshIoLiveState");

        Assert.Contains("signature == _ioStateSignature", refresh);
        Assert.Contains("with { LinkLabel =", refresh);
        Assert.Contains("with { StateLabel =", refresh);
    }

    [Fact]
    public void 修改接點是更新而不是刪除重加()
    {
        var body = SourceContract.BodyOf(SourceContract.Read(Code), "OnIoApplyChannelClicked");

        // id 不變的更新：刪除重加會讓鏡射的接點（io_ports）換 id，指向它的 io_rules 從此
        // 默默失效——症狀是「規則還在但永遠不觸發」，兩張表都寫入成功、沒有任何錯誤。
        Assert.Contains("_io.UpdateChannel(", body);
        Assert.DoesNotContain("_io.DeleteChannel(", body);
        Assert.DoesNotContain("_io.AddChannel(", body);

        // io_ports 的名稱／極性與監視器的去抖要跟上，否則規則顯示舊名、新的去抖要等重啟。
        Assert.Contains("RefreshAndStart(", body);
    }

    [Fact]
    public void IO頁分組與方向過濾()
    {
        var xaml = SourceContract.Read(Xaml);
        var code = SourceContract.Read(Code);

        // 版面對齊參考機的資訊架構：接點（Sensor/Relay）是操作員每天看的清單，放在最前面；
        // 模組清單是設定；兩個測試區在最下面。四組各是一個框，不再是一整條表單。
        Assert.Contains("x:Name=\"IoContactFilterCombo\"", xaml);
        Assert.Contains("x:Name=\"IoChannelFormLabel\"", xaml);
        Assert.Contains("x:Name=\"IoAddModuleLabel\"", xaml);
        Assert.Matches(@"IoColState[\s\S]{0,900}IoColChannelEnabled", xaml);

        // 過濾在清單查詢層做（direction 參數），不是抓回來再濾。
        var reload = SourceContract.BodyOf(code, "ReloadIoChannels");
        Assert.Contains("IoContactDirection", reload);

        // 過濾只在接點方向上生效：方向與 Index 是實體接線，表單不因過濾而改變行為。
        // （IoContactDirection 是運算式主體的屬性，BodyOf 抓不到，改用帶距離的正則。）
        Assert.Matches(@"private string\? IoContactDirection[\s\S]{0,200}1 => ""DI""", code);
        Assert.Matches(@"private string\? IoContactDirection[\s\S]{0,200}2 => ""DO""", code);
    }

    [Fact]
    public void IO頁用四個子頁且已連接設備表永遠可見()
    {
        var xaml = SourceContract.Read(Xaml);
        var code = SourceContract.Read(Code);

        // 參考機把感測器與繼電器分成兩份清單。這裡用四個子頁達成同樣的資訊架構：
        // 每天看的是輸入／輸出接點，管理設備是設定，連動規則是 DI 觸發後做什麼；
        // 底部設備表則是「現在選了哪顆、有沒有連上」的唯一答案。
        Assert.Contains("x:Name=\"IoSubDiButton\"", xaml);
        Assert.Contains("x:Name=\"IoSubDoButton\"", xaml);
        Assert.Contains("x:Name=\"IoSubManageButton\"", xaml);
        Assert.Contains("x:Name=\"IoSubRulesButton\"", xaml);
        Assert.Contains("Click=\"OnIoSubPageClicked\"", xaml);
        Assert.Contains("x:Name=\"IoDiPanel\"", xaml);
        Assert.Contains("x:Name=\"IoDoPanel\"", xaml);
        Assert.Contains("x:Name=\"IoManagePanel\"", xaml);
        Assert.Contains("x:Name=\"IoRulesPanel\"", xaml);
        Assert.Contains("x:Name=\"IoConnectedHeading\"", xaml);

        // 設備表必須在四個子頁之外：放進任一子頁，切頁後就看不到連線狀態，
        // 而操作員會以為模組離線——症狀與真的離線完全一樣。
        var deviceList = xaml.IndexOf("x:Name=\"IoDeviceList\"", StringComparison.Ordinal);
        Assert.True(deviceList > xaml.IndexOf("x:Name=\"IoDiPanel\"", StringComparison.Ordinal));
        Assert.True(deviceList > xaml.IndexOf("x:Name=\"IoDoPanel\"", StringComparison.Ordinal));
        Assert.True(deviceList > xaml.IndexOf("x:Name=\"IoManagePanel\"", StringComparison.Ordinal));
        Assert.True(deviceList > xaml.IndexOf("x:Name=\"IoRulesPanel\"", StringComparison.Ordinal));

        // XAML 的 Tag="0" 是字串；用 Tag: int 比對會讓四顆按鈕全部失效且沒有錯誤。
        var clicked = SourceContract.BodyOf(code, "OnIoSubPageClicked");
        Assert.Contains("int.TryParse(button.Tag?.ToString()", clicked);
        Assert.Contains("<= 3", clicked);

        // 子頁共用一份接點清單：切頁時改方向過濾，且 suppressing 旗標避免重載兩次。
        // 方向下拉已搬進「管理」的新增表單（類型由操作員選），切頁不再改它。
        var show = SourceContract.BodyOf(code, "ShowIoSubPage");
        Assert.Contains("IoContactGroup.Visibility = page is 0 or 1 ? Visibility.Visible : Visibility.Collapsed", show);
        Assert.Contains("IoRulesPanel.Visibility = page == 3 ? Visibility.Visible : Visibility.Collapsed", show);
        Assert.Contains("IoContactFilterCombo.SelectedIndex = page + 1", show);
        Assert.DoesNotContain("IoDirCombo", show);
        Assert.Contains("_suppressIoContactFilter = true", show);
        Assert.Contains("ReloadIoChannels();", show);

        // 連動規則子頁要重讀接點選項與規則清單；切到別頁要收起編輯面板並清掉編輯中的 Id。
        Assert.Contains("ReloadIoRuleChoices();", show);
        Assert.Contains("RefreshIoRules();", show);
        Assert.Contains("IoRulesEditPanel.Visibility = Visibility.Collapsed", show);
        Assert.Contains("_editingIoRuleId = null", show);
        Assert.Contains("IoSubRulesButton.Background", show);

        // 輸出頁才有繼電器測試（ON/OFF 打在清單選取列），清單標題跟著子頁換。
        Assert.Contains("DoOnButton.Visibility", show);
        Assert.Contains("DoOffButton.Visibility", show);
        Assert.Contains("Settings.IoSubDo", show);

        var filter = SourceContract.BodyOf(code, "OnIoContactFilterChanged");
        Assert.Contains("if (_suppressIoContactFilter", filter);

        // 點接點要把既有值帶進表單，否則「改名稱」得先手打索引，打錯就改到別的接點。
        Assert.Contains("SelectionChanged=\"OnIoChannelSelectionChanged\"", xaml);
        var selected = SourceContract.BodyOf(code, "OnIoChannelSelectionChanged");
        Assert.Contains("IoIndexBox.Text = row.IoIndex", selected);
        Assert.Contains("IoChannelNameBox.Text = row.Name", selected);
        Assert.Contains("IoDebounceBox.Text = row.DebounceMs", selected);
    }

    [Fact]
    public void 輸入與輸出清單含攝影機接點且新增表單在管理頁()
    {
        var xaml = SourceContract.Read(Xaml);
        var code = SourceContract.Read(Code);

        // 輸入／輸出清單是「該方向全部接點」：模組通道與攝影機端子接點在一起
        // （io_ports 有 terminal_token、又不屬於 io_channels 的，就是攝影機接點）。
        var reload = SourceContract.BodyOf(code, "ReloadIoChannels");
        Assert.Contains("_ports.List()", reload);
        Assert.Contains("IoChannelId is not null", reload);
        Assert.Contains("TerminalToken", reload);

        // 清單帶來源欄（模組名稱／攝影機名稱）；方向欄已移除——同一子頁內方向都一樣。
        Assert.Contains("x:Name=\"IoColSource\"", xaml);
        Assert.Contains("x:Name=\"IoColSourceKind\"", xaml);
        Assert.DoesNotContain("x:Name=\"IoColDirection\"", xaml);

        // 新增接點只在「管理」：新增按鈕位於 IoManagePanel 之後、設備表之前。
        var manageStart = xaml.IndexOf("x:Name=\"IoManagePanel\"", StringComparison.Ordinal);
        var addButton = xaml.IndexOf("x:Name=\"IoAddChannelButton\"", StringComparison.Ordinal);
        var deviceList = xaml.IndexOf("x:Name=\"IoDeviceList\"", StringComparison.Ordinal);
        Assert.True(manageStart > 0 && addButton > manageStart && addButton < deviceList,
            "新增接點表單應在管理子頁內");

        // 編輯表單的位址是唯讀（實體接線）；舊的 DO 測試雙下拉已移除（清單選取列＋ON/OFF）。
        var indexBoxAt = xaml.IndexOf("x:Name=\"IoIndexBox\"", StringComparison.Ordinal);
        Assert.Contains("IsReadOnly=\"True\"", xaml[indexBoxAt..(indexBoxAt + 200)]);
        Assert.DoesNotContain("x:Name=\"IoDoDeviceCombo\"", xaml);
        Assert.DoesNotContain("x:Name=\"IoDoChannelCombo\"", xaml);

        // 修改／啟停／刪除依來源分派：攝影機接點走 io_ports（id 不變，io_rules 參照不斷）。
        Assert.Contains("_ports.UpdatePort(", SourceContract.BodyOf(code, "OnIoApplyChannelClicked"));
        Assert.Contains("_ports.SetEnabled(", SourceContract.BodyOf(code, "OnIoToggleChannelClicked"));
        Assert.Contains("_ports.Delete(", SourceContract.BodyOf(code, "OnIoDeleteChannelClicked"));

        // DO 測試依來源分派：Modbus 線圈與攝影機繼電器都打得到。
        var doWrite = SourceContract.BodyOf(code, "OnIoDoWriteClicked");
        Assert.Contains("WriteOutputAsync(", doWrite);
        Assert.Contains("SetRelayOutputStateAsync(", doWrite);
    }

    [Fact]
    public void IO頁可以編輯Comment且電位標籤依方向切換()
    {
        var xaml = SourceContract.Read(Xaml);
        var code = SourceContract.Read(Code);

        // QCV8001 的 Sensor／Relay 清單都有 Comment 欄與電位（低／高）欄；
        // 少了這兩個欄位，操作員只能把備註塞進名稱，也分不清 NC 在 DI 是觸發電位、在 DO 是初始狀態。
        Assert.Contains("x:Name=\"IoColComment\"", xaml);
        Assert.Contains("x:Name=\"IoColPolarity\"", xaml);
        Assert.Contains("x:Name=\"IoCommentBox\"", xaml);
        Assert.Contains("x:Name=\"IoAddCommentBox\"", xaml);

        var apply = SourceContract.BodyOf(code, "ApplyI18n");
        Assert.Contains("IoCommentLabel.Text = Localizer.T(\"Settings.IoCommentLabel\")", apply);
        Assert.Contains("IoColComment.Header = Localizer.T(\"Settings.IoColComment\")", apply);

        // 新增與修改都要把 Comment 送進資料層（只改畫面不存＝重新整理就消失）。
        var add = SourceContract.BodyOf(code, "OnIoAddChannelClicked");
        Assert.Contains("IoAddCommentBox.Text", add);
        var applyChannel = SourceContract.BodyOf(code, "OnIoApplyChannelClicked");
        Assert.Contains("IoCommentBox.Text", applyChannel);
        Assert.Contains("_ports.UpdatePort(portId, name, polarity, debounce, comment)", applyChannel);
        Assert.Contains("_io.UpdateChannel(row.Id, name, debounce, IoNcBox.IsChecked == true, cameraId, comment, \"settings\")", applyChannel);

        // 選取列要帶回 Comment 與布林極性（不是靠 "NC" 字串反推）。
        var selected = SourceContract.BodyOf(code, "OnIoChannelSelectionChanged");
        Assert.Contains("IoCommentBox.Text = row.Comment", selected);
        Assert.Contains("IoNcBox.IsChecked = row.Polarity", selected);

        // 只有一個極性欄位：DI 是低電位觸發（NC），DO 是 Normal State 高（NC）。
        var label = SourceContract.BodyOf(code, "UpdateIoPolarityLabel");
        Assert.Contains("Settings.IoPolarityDo", label);
        Assert.Contains("Settings.IoPolarityDi", label);
        var reload = SourceContract.BodyOf(code, "ReloadIoChannels");
        Assert.Contains("IoPolarityLabel(", reload);
        Assert.Contains("ch.Comment", reload);
        Assert.Contains("port.Comment", reload);
    }

    [Fact]
    public void DO寫出失敗會依原因顯示可辨識的訊息()
    {
        var code = SourceContract.Read(Code);
        var doWrite = SourceContract.BodyOf(code, "OnIoDoWriteClicked");
        Assert.Contains("WriteOutputAsync(", doWrite);
        Assert.Contains("DiagnoseOutputFailure(", doWrite);
        Assert.Contains("LastOutputError(", doWrite);
        Assert.Contains("Settings.DoWriteFailedDetail", doWrite);

        var keys = new[]
        {
            "Settings.DoWriteModuleMissing", "Settings.DoWriteModuleDisabled",
            "Settings.DoWriteModuleNotRunning", "Settings.DoWriteChannelMissing",
            "Settings.DoWriteNotDo", "Settings.DoWriteModuleOffline",
            "Settings.DoWriteFailedDetail",
        };
        foreach (var key in keys)
        {
            Assert.Contains(key, doWrite);
            foreach (var lang in I18n.Languages)
            {
                Assert.NotEqual(key, I18n.Get(lang, key));
            }
        }

        var host = SourceContract.Read("src/HeliVMS.App/Services/IoMonitorHost.cs");
        Assert.Contains("DiagnoseOutputFailure(", host);
        Assert.Contains("LastOutputError(", host);
        Assert.Contains("LastPollSucceeded", host);
        foreach (var failure in new[]
                 {
                     "IoOutputWriteFailure.ModuleMissing", "IoOutputWriteFailure.ModuleDisabled",
                     "IoOutputWriteFailure.ModuleNotRunning", "IoOutputWriteFailure.ChannelMissing",
                     "IoOutputWriteFailure.NotDo", "IoOutputWriteFailure.ModuleOffline",
                     "IoOutputWriteFailure.WriteFailed",
                 })
        {
            Assert.Contains(failure, host);
        }
    }

    [Fact]
    public void 新增IO模組表單有帳號密碼欄且必填()
    {
        var xaml = SourceContract.Read(Xaml);
        var code = SourceContract.Read(Code);

        // 操作員要求新增 IO 模組要輸入帳號密碼（Modbus/TCP 無原生認證，見 QCV8001-BEHAVIOUR-SPEC §10.4）。
        Assert.Contains("x:Name=\"IoUserLabel\"", xaml);
        Assert.Contains("x:Name=\"IoUserBox\"", xaml);
        Assert.Contains("x:Name=\"IoPassLabel\"", xaml);
        Assert.Contains("<PasswordBox Grid.Row=\"4\" Grid.Column=\"3\" x:Name=\"IoPassBox\"", xaml);
        Assert.Contains("x:Name=\"IoColUser\"", xaml);
        Assert.Contains("DisplayMemberBinding=\"{Binding Username}\"", xaml);

        // 清單與 XAML 永遠拿不到密碼（只有 DPAPI 密文與解開後的明文在 repository 內）。
        Assert.DoesNotContain("PasswordEncrypted", xaml);

        var apply = SourceContract.BodyOf(code, "ApplyI18n");
        Assert.Contains("IoUserLabel.Text = Localizer.T(\"Settings.IoUserLabel\")", apply);
        Assert.Contains("IoUserBox.ToolTip = Localizer.T(\"Settings.IoUserTip\")", apply);
        Assert.Contains("IoPassLabel.Text = Localizer.T(\"Settings.IoPassLabel\")", apply);
        Assert.Contains("IoPassBox.ToolTip = Localizer.T(\"Settings.IoPassTip\")", apply);
        Assert.Contains("IoColUser.Header = Localizer.T(\"Settings.IoColUser\")", apply);

        // 缺帳號或密碼要擋下並說明，不能悄悄建出沒有憑證的模組；密碼要真的傳進 Enroll，否則只存了帳號。
        var add = SourceContract.BodyOf(code, "OnIoAddDeviceClicked");
        Assert.Contains("IoPassBox.Password", add);
        Assert.Contains("IoUserBox.Text", add);
        Assert.Contains("Settings.IoCredentialsRequired", add);
        Assert.Contains("username: username", add);
        Assert.Contains("password: password", add);
        Assert.Contains("IoPassBox.Clear()", add);
        Assert.Contains("IoUserBox.Clear()", add);

        // 模組清單只顯示帳號，不顯示密碼。
        var reload = SourceContract.BodyOf(code, "ReloadIo");
        Assert.Contains("d.Username", reload);
        Assert.DoesNotContain("PasswordEncrypted", reload);
    }

    [Fact]
    public void IO頁新增的字串三語齊備()
    {
        string[] keys =
        [
            "Settings.IoModelLabel",
            "Settings.IoModelTip",
            "Settings.IoNameLabel",
            "Settings.IoHostLabel",
            "Settings.IoPortLabel",
            "Settings.IoUnitLabel",
            "Settings.IoUnitTip",
            "Settings.IoPollLabel",
            "Settings.IoDiCountLabel",
            "Settings.IoDiCountTip",
            "Settings.IoDoCountLabel",
            "Settings.IoDoCountTip",
            "Settings.IoChannelDirLabel",
            "Settings.IoChannelIndexLabel",
            "Settings.IoChannelDebounceLabel",
            "Settings.IoChannelCameraLabel",
            "Settings.IoChannelHint",
            "Settings.ModuleEnrolled",
            "Settings.EnrollCreated",
            "Settings.EnrollToppedUp",
            "Settings.PointCountInvalid",
            "Settings.IoLinkHeader",
            "Settings.IoStateHeader",
            "Settings.IoOnline",
            "Settings.IoOffline",
            "Settings.IoPolling",
            "Settings.IoStateOn",
            "Settings.IoStateOff",
            "Settings.IoApplyChannel",
            "Settings.ChannelUpdated",
            "Settings.IoFilterAll",
            "Settings.IoContactFilterLabel",
            "Settings.IoChannelFormLabel",
            "Settings.IoAddModuleLabel",
            "Settings.IoColUser",
            "Settings.IoUserLabel",
            "Settings.IoUserTip",
            "Settings.IoPassLabel",
            "Settings.IoPassTip",
            "Settings.IoCredentialsRequired",
            "Settings.IoSubDi",
            "Settings.IoSubDo",
            "Settings.IoSubManage",
            "Settings.IoSubRules",
            "Settings.IoDiHint",
            "Settings.IoConnectedHeading",
            "Settings.IoAddHeading",
            "Settings.IoAddGroupHint",
            "Settings.IoTargetModuleLabel",
            "Settings.IoSourceKindHeader",
            "Settings.IoSourceHeader",
            "Settings.IoSourceKindModule",
            "Settings.IoNoContacts",
            "Settings.IoIndexLocked",
            "Settings.IoColComment",
            "Settings.IoColPolarity",
            "Settings.IoCommentLabel",
            "Settings.IoCommentTip",
            "Settings.IoPolarityDi",
            "Settings.IoPolarityDo",
            "Settings.IoPolarityHigh",
            "Settings.IoPolarityLow",
            "Settings.IoPolarityNcFormat",
        ];

        // 不靠 I18n.Get 的繁中 fallback：那會讓「英文缺鍵」看起來有翻譯。
        foreach (var lang in I18n.Languages)
        {
            var table = I18n.ForLang(lang);
            foreach (var key in keys)
            {
                Assert.True(table.ContainsKey(key), $"{lang} 缺 {key}");
                Assert.False(string.IsNullOrWhiteSpace(table[key]), $"{lang} 的 {key} 是空白");
            }
        }
    }
}
