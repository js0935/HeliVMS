namespace HeliVMS.App.Tests;

/// <summary>
/// QCTek CMS 相容服務契約（M2c）。
/// </summary>
/// <remarks>
/// <para>
/// 這條接線斷掉的症狀與內嵌 Web 服務同一類：設定頁勾了啟用、狀態文字顯示執行中，
/// 實際上 NEMO 伺服器從沒被拉起，QCC 加裝置永遠失敗——桌面端沒有 WPF 執行期測試，
/// 因此用來源契約把 SettingsWindow ↔ <c>QctekCompatHost</c> ↔ MainWindow 三段釘住。
/// </para>
/// <para>
/// 另一條不能省的是「憑證跟隨本機登入驗證」：相容層如果自己發明一套驗證
/// （或反過來完全不驗），就會與操作員在設定頁看到的政策不一致。
/// </para>
/// </remarks>
public sealed class QctekCompatContractTests
{
    private const string SettingsCode = "src/HeliVMS.App/SettingsWindow.xaml.cs";
    private const string SettingsXaml = "src/HeliVMS.App/SettingsWindow.xaml";
    private const string MainWindow = "src/HeliVMS.App/MainWindow.xaml.cs";
    private const string Host = "src/HeliVMS.App/Services/QctekCompatHost.cs";

    [Fact]
    public void 設定中心有可啟停QCTek相容服務的欄位與按鈕()
    {
        var xaml = SourceContract.Read(SettingsXaml);
        // 設定頁後來整併：警報 CMS 的三個欄位不再是本頁的輸入框（警報回報設定
        // 改由設定儲存值直接套用，狀態併進 QctekStatusText——見 OnApplyQctekClicked
        // 的「alarm status merged」三處），所以這裡只鎖本頁真的存在的欄位。
        // QctekModelBox／QctekModelDescText 曾在清單裡，但沒有任何程式讀過它們
        // （沒有機型設定這件事），只是一個按了也不會生效的下拉選單——已移除，
        // 不再要求它存在。
        foreach (var element in new[]
                 {
                     "QctekSectionTitle", "QctekIntroText", "QctekEnabledBox", "QctekPortBox",
                     "QctekApplyButton", "QctekStatusText",
                 })
        {
            Assert.Contains($"x:Name=\"{element}\"", xaml);
        }

        Assert.Contains("Click=\"OnApplyQctekClicked\"", xaml);
    }

    [Fact]
    public void 網路頁會把QCTek設定寫進共用設定並即時套用()
    {
        var handler = SourceContract.BodyOf(SourceContract.Read(SettingsCode), "OnApplyQctekClicked");
        Assert.NotEqual(string.Empty, handler);
        Assert.Contains("QctekCompatHost.EnabledKey", handler);
        Assert.Contains("QctekCompatHost.PortKey", handler);
        Assert.Contains("_qctekHost.ApplySettings", handler);

        // 有協調者時走它：QCC 連的是 Web 埠，相容服務要改成多工器，
        // 而「誰先讓出公開埠」只有協調者知道。
        Assert.Contains("_network.Apply(_settings)", handler);

        // M3b：警報回報的三個設定鍵也必須由同一顆「套用」寫入（沒有套用＝永遠不生效）。
        Assert.Contains("QctekCompatHost.AlarmEnabledKey", handler);
        Assert.Contains("QctekCompatHost.AlarmHostKey", handler);
        Assert.Contains("QctekCompatHost.AlarmPortKey", handler);
    }

    [Fact]
    public void 主視窗啟動時會依設定拉起QCTek相容服務並於關閉時停掉()
    {
        var code = SourceContract.Read(MainWindow);

        var onLoaded = SourceContract.BodyOf(code, "OnLoaded");
        Assert.NotEqual(string.Empty, onLoaded);
        Assert.Contains("_qctekHost = new QctekCompatHost(", onLoaded);

        // 與 Web 服務同一個協調者：相容服務一律在 Web 埠走多工器（QCC 連的是 Web 埠，
        // 沒有地方填 NEMO 埠），不同埠再另開獨立 NemoServer；順序錯了就是
        // 「連接埠已被占用」。
        Assert.Contains("_networkHost = new NetworkPortCoordinator(_webHost, _qctekHost)", onLoaded);
        Assert.Contains("_networkHost.Apply(new SettingsRepository(_store))", onLoaded);

        // 關閉時一定要把 listener 收掉；否則程序結束後連接埠仍被占用，下次啟動直接失敗。
        // 收尾一律先換成本地變數再丟進 RunShutdownStep（與網頁主機同一條序列）。
        Assert.Contains("RunShutdownStep(\"關閉 QCTek 相容服務\", () => DisposeSync(qctekHost)", code);
    }

    [Fact]
    public void 相容服務憑證跟隨本機登入驗證且宣告相容產品名()
    {
        var host = SourceContract.Read(Host);

        // auth.enabled=1 → 走 AuthService（含鎖定與稽核）；未啟用 → 不驗密碼。
        Assert.Contains("_auth.IsAuthEnabled", host);
        Assert.Contains("_auth.Authenticate(user, password).Succeeded", host);

        // 宣告 QCV8001 讓 QCC 走相容路徑；沒有 VNC 時誠實回 FAIL
        // （回 OK 會讓 CMS 去連一個不存在的 RFB 埠）。
        Assert.Contains("\"QCV8001\"", host);
        Assert.Contains("HasVnc => VncServerAvailable()", host);
        Assert.Contains("TryDetectListeningVncPort", host);
    }

    [Fact]
    public void 回放查詢會補入正在錄的tmp段()
    {
        // 實測（2026-11-28 18:07）：QCC 的矩陣把「當下小時」塗藍，點它送的
        // OPENSECOND hour=18 落在 tmp 段；final-only 查詢讓全部頻道 FAIL，
        // QCC 再前掃 hour=19 也 FAIL——畫面不會出現且兩邊日誌乾淨。
        // host 必須把範圍重疊的 tmp 段（main stream）補進查詢，並以現在時刻
        // 當結束（tmp 列的 end_time/duration 都是空，60 秒 fallback 會把
        // 20 分鐘的現場段截成 1 分鐘）。
        var host = SourceContract.Read(Host);

        Assert.Contains("AppendTemporarySegments", host);
        Assert.Contains("_segments.ListTemporary(64)", host);
        // tmp 的結束時刻以檔案最後寫入時刻計算（見下一條），不是 60 秒 fallback。
        Assert.Contains("QctekPlaybackSegmentVisibility.ResolveTemporaryEnd(", host);
        // 只補 main 串流（QCC 走主碼流）。
        Assert.Contains("tmp.Stream != \"main\"", host);

        // 2026-11-29：id=41228 的 tmp 列沒有對應檔案，OPENFILE 回 OK 後緊接 NO DATA，
        // QCC 同一毫秒記 L:536 program fail!。暫存段必須先過共用可見性判斷。
        Assert.Contains("QctekPlaybackSegmentVisibility.CanExposeTemporary(", host);
        // 同日再查：索引記的是 formal path，ffmpeg 正在寫的是 formal + ".tmp"。
        // 只查 formal 會把每一個正在錄的段都當成缺檔，當下小時就永遠沒有 FRAM。
        Assert.Contains("var tempPath = formalPath + \".tmp\";", host);
        Assert.Contains("QctekPlaybackSegmentVisibility.ResolveTemporaryPath(", host);
        Assert.Contains("FilePath = playablePath", host);

        // 2026-11-29：不回 OK 之後不能連一行痕跡都沒有。QCC 會反覆問同一格，
        // 所以走共用的一次性閘門；每問一次就寫會把診斷日誌裡真正有用的
        // 「其他通道有 FRAM、只有這格跳過」對照沖掉。
        Assert.Contains("DiagnosticKeyGate<long> ReportedMissingTemporary", host);
        Assert.Contains("if (!ReportedMissingTemporary.TryEnter(tmp.Id))", host);
        Assert.Contains("if (playablePath is null && tmp.StartUtc <= nowUtc)", host);
        Assert.Contains("略過缺檔tmp", host);

        // OPENFILE 的 size 來自檔案當下長度（tmp 列的 size_bytes 是 0），
        // 回 0 會讓 QCC 的進度條失去依據。
        Assert.Contains("new FileInfo(segment.FilePath).Length", host);
    }

    [Fact]
    public void 停止成長的舊tmp段段尾取檔案時間而不是現在()
    {
        // 2026-12-17 現場：ch02 id=70595（seg-061004）、ch03 id=70600（seg-061009）
        // 的 .tmp mtime 停在 06:15，索引列仍是 tmp；舊寫法把段尾合成 nowUtc，
        // 讓 06:10 的舊檔在 10:00 仍宣稱覆蓋現在。ListTemporary 由舊至新，
        // FindSegmentCovering 取 FirstOrDefault 時先命中這筆舊檔而不是當下正在錄的新段，
        // QCC 回放當下時段播到幾小時前的畫面，兩邊日誌乾淨。
        var host = SourceContract.Read(Host);
        var append = SourceContract.BodyOf(host, "AppendTemporarySegments");
        Assert.NotEqual(string.Empty, append);

        Assert.Contains("new FileInfo(playablePath).LastWriteTimeUtc", append);
        Assert.Contains("QctekPlaybackSegmentVisibility.ResolveTemporaryEnd(", append);
        Assert.Contains("tmp.StartUtc, lastWriteUtc, nowUtc", append);
        Assert.DoesNotContain("nowUtc > tmp.StartUtc ? nowUtc", append);

        // 換算本身只能有一份，住在 Shared（行為測試在 QctekPlaybackSegmentVisibilityTests）。
        var visibility = SourceContract.Read("src/HeliVMS.Shared/QctekPlaybackSegmentVisibility.cs");
        Assert.Contains("public static DateTime ResolveTemporaryEnd(", visibility);
        Assert.Contains("public const int TemporaryWriteGraceSeconds = 360;", visibility);
    }

    [Fact]
    public void 事件會從主視窗一路回報到QCTek警報客戶端()
    {
        // 這條接線斷掉的症狀：CMS 看得到 HeliVMS 上線（HELLO），但永遠收不到事件，
        // 而日誌乾淨——三個環節（主視窗路由 → 宿主轉發 → 客戶端佇列）缺一不可。
        var code = SourceContract.Read(MainWindow);
        var route = SourceContract.BodyOf(code, "RouteAlarm");
        Assert.NotEqual(string.Empty, route);
        Assert.Contains("_qctekHost?.ReportEvent", route);

        var host = SourceContract.Read(Host);
        Assert.Contains("public void ReportEvent(", host);
        Assert.Contains("new QctekAlarmEvent(", host);
        Assert.Contains("_alarmClient?.Report", host);
    }

    [Fact]
    public void 相容服務與警報回報都接上診斷日誌()
    {
        // QCC 實測失敗時（連不上、命令不認識、密碼錯，畫面上長得一樣）診斷日誌
        // 是唯一的線索——兩個方向都要接；漏接的症狀是「什麼都查不到」。
        var host = SourceContract.Read(Host);
        Assert.Contains("helivms-qctek.log", host);
        Assert.Contains("log: Diag", host);  // NEMO 伺服器
        Assert.Contains("Log = Diag", host); // 警報回報
    }

    [Fact]
    public void 警報回報由同一顆套用啟停且Dispose會停止()
    {
        var host = SourceContract.Read(Host);

        // 設定套用時要真的啟停 QctekAlarmClient（只寫設定不啟停＝回報永遠不會動）。
        Assert.Contains("ApplyAlarmSettings(settings)", host);
        Assert.Contains("new QctekAlarmClient(", host);
        Assert.Contains("IsAlarmReporting", host);

        // 關閉程式時一定要停掉回報（背景連線不關，行程結束前會多送殘留訊息）。
        var dispose = SourceContract.BodyOf(host, "Dispose");
        Assert.NotEqual(string.Empty, dispose);
        Assert.Contains("StopAlarm()", dispose);
    }

    [Fact]
    public void 相容服務文案三語都在且帶參數的保留格式()
    {
        var i18n = SourceContract.Read("src/HeliVMS.Storage/I18n.cs");
        foreach (var key in new[]
                 {
                     "Settings.QctekSectionTitle", "Settings.QctekIntroText", "Settings.QctekEnabled",
                     "Settings.QctekPortLabel", "Settings.QctekStopped", "Settings.QctekRunning",
                     "Settings.QctekStartFailed", "Settings.QctekPortInvalid",
                     "Settings.QctekSavedNextStart", "Settings.QctekApplyTip",
                     "Settings.QctekAlarmEnabled", "Settings.QctekAlarmHostLabel",
                     "Settings.QctekAlarmPortLabel", "Settings.QctekAlarmStopped",
                     "Settings.QctekAlarmRunning", "Settings.QctekAlarmInvalid",
                 })
        {
            var count = i18n.Split('\n').Count(line => line.Contains($"\"{key}\"", StringComparison.Ordinal));
            Assert.True(count == 3, $"{key} 應該有三語，實際 {count}");
        }

        // 帶參數的文案必須保留 {0}，否則 string.Format 會拋例外或吃掉目標位址。
        foreach (var key in new[] { "Settings.QctekRunning", "Settings.QctekStartFailed", "Settings.QctekAlarmRunning" })
        {
            var lines = i18n.Split('\n').Where(line => line.Contains($"\"{key}\"", StringComparison.Ordinal)).ToList();
            Assert.All(lines, line => Assert.Contains("{0}", line));
        }

        // QCC 的即時影像槽位一旦卡住，重開畫面不會恢復（只有重啟 QCC 或移除裝置重新加入才行）。
        // 這個處置只有設定頁這一行字會告訴操作員，所以三語都必須帶到；少了它，現場只能靠猜。
        var intro = i18n.Split('\n')
            .Where(line => line.Contains("\"Settings.QctekIntroText\"", StringComparison.Ordinal))
            .ToList();
        Assert.Equal(3, intro.Count);
        Assert.All(intro, line => Assert.Contains("QCC", line));
        Assert.All(intro, line => Assert.True(
            line.Contains("重新啟動 QCC", StringComparison.Ordinal) ||
            line.Contains("重新启动 QCC", StringComparison.Ordinal) ||
            line.Contains("restart QCC", StringComparison.Ordinal),
            "設定頁文案要說明啟用或變更連接埠後需重啟 QCC：" + line));
    }

    [Fact]
    public void 相容服務的即時影像來源會補上攝影機憑證()
    {
        // 少了這一步的症狀（實測）：攝影機對裸位址回 401 Unauthorized，ffmpeg 啟動後
        // 立刻退出、stdout 一片空白，QCC 只收到 0x8004 狀態幀——「有連線、沒畫面」，
        // 而日誌裡只有「來源已啟動」。channels.main_rtsp 存的是裸位址，憑證必須在
        // 拉流當下由 RtspStreamResolver 補（與 ChannelManager.ResolveStreamUrl 同一規則）。
        var code = SourceContract.Read(Host);
        var create = SourceContract.BodyOf(code, "CreateLiveSource");
        Assert.NotEqual(string.Empty, create);
        Assert.Contains("StreamRouting.DisplayUrl(", create);
        Assert.Contains("RtspStreamResolver.Resolve(", create);
        Assert.Contains("GetRtspCredentials", create);

        // 交給 ffmpeg 的必須是補完憑證的位址，不是資料庫裡的裸位址。
        Assert.Contains("QctekLiveStreamSource.TryOpen(", create);
        Assert.Contains("resolved,", create);
    }

    [Fact]
    public void 遠端回放的段會帶上段長檔案時間戳與關鍵影格時刻()
    {
        // 三種缺口的症狀都不會報錯：
        // ①沒有段長——QCC 每播完一段就從「五分鐘後」接（分段設 60 秒時跳過四分鐘的錄影，
        //   看起來像時間軸破洞）；②沒有檔案時間戳——FRAM 時戳退回 33ms/幀，
        //   實測宣稱 15fps、實際 12.5fps 的檔案會讓進度條與 OSD 慢 2.4 倍；
        //   ③沒有關鍵影格時刻——SEEKFILE 之後 ffmpeg 從「落點前最後一個關鍵影格」開始
        //   輸出（實測 2026-11-29：-ss 256.1 得到 749 包＝封包總數 − 關鍵影格索引
        //   250.130222），時戳若以跳轉目標為基準，第一格恰好等於目標，QCC 的預捲
        //   （FUN_180002800 要求「更早的一格」）永遠啟動不了，全黑且日誌只有 L:75。
        // 三者都必須由裝置端（這裡）填，因為 HeliVMS.Qctek 是純專案、不引用 Media/Recording。
        var code = SourceContract.Read(Host);
        var to = SourceContract.BodyOf(code, "ToPlaybackSegment");
        Assert.NotEqual(string.Empty, to);
        Assert.Contains("SegmentEnd(segment)", to);
        Assert.Contains("PlaybackSession.FrameTimes(segment.FilePath)", to);
        Assert.Contains("PlaybackSession.KeyframeTimes(segment.FilePath)", to);
    }

    [Fact]
    public void 遠端回放會把縮小高度設定一路帶進ffmpeg引數()
    {
        // 2026-12-16 現場：QCC 十格同時回放平均 2.8 幀/秒、每 10 秒卡 45 秒；同一時間
        // scripts/qcc-playback-probe.py 以同一協定拉同十格是 15.4 幀/秒 → 慢的是 QCC 的
        // 解碼（1080p 解碼＋色轉 28.7 ms/幀 × 十格 = 3.5 幀/秒）。解法是把解碼成本留在
        // 伺服器：設定 qctek.playback_max_height（預設 288）→ CreatePlaybackSource →
        // TryOpen → Build。三處接線缺一不可：只改純函式會全綠但成品仍然送 1080p。
        var host = SourceContract.Read(Host);
        var create = SourceContract.BodyOf(host, "CreatePlaybackSource");
        Assert.NotEqual(string.Empty, create);
        Assert.Contains("QctekPlaybackQuality.ResolveMaxHeight(", create);
        Assert.Contains("QctekPlaybackQuality.MaxHeightKey", create);
        Assert.Contains("maxHeight: maxHeight", create);

        // 即時影像不套這個設定：QCC 即時走的是攝影機的 sub stream，縮小只會多花伺服器 CPU。
        var live = SourceContract.BodyOf(host, "CreateLiveSource");
        Assert.NotEqual(string.Empty, live);
        Assert.DoesNotContain("maxHeight", live);
    }

    [Fact]
    public void PTZ接線走桌面端裝置出口且有短逾時()
    {
        // PTZ 是 QCC 唯一會「連續送命令」的功能：搖桿按住時每秒十幾條，而每一條都要換成
        // 一次 ONVIF 往返。接線斷掉或逾時太長的症狀都一樣——面板連得上、按了卻沒反應，
        // 兩邊日誌乾淨。這條契約把「誰把控制器接上相容層」與「裝置出口的形狀」釘住：
        //  ① QctekCompatHost 必須建立長生命週期控制器（速度／自動巡航要跨連線）；
        //  ② 裝置出口必須查頻道→攝影機（ChannelRepository.List），並用短逾時，
        //     否則一台失聯攝影機會讓 QCC 的 PTZ 面板整個卡住；
        //  ③ 動作要真的落到 ONVIF（ContinuousMove／GotoPreset），AutoPan 則明確回 false。
        var host = SourceContract.Read(Host);
        Assert.Contains("_ptz = new QctekPtzController(new QctekPtzDevice(store, Diag));", host);
        Assert.Contains("public QctekPtzController? Ptz => _ptz;", host);

        var device = SourceContract.Read("src/HeliVMS.App/Services/QctekPtzDevice.cs");
        Assert.Contains("CommandTimeout", device);
        Assert.Contains("ProbeTimeout", device);
        Assert.Contains("TimeSpan.FromSeconds(5)", device);
        Assert.Contains("_channels.List()", device);
        Assert.Contains("ContinuousMoveAsync", device);
        Assert.Contains("GotoPresetAsync", device);

        // ONVIF 沒有自動巡航與對焦的連續移動：硬送會變成「面板顯示在動、畫面不動」，
        // 因此這幾個動作明確回 false（仍是已知命令，不可落到 unknown）。
        Assert.Contains("case QctekPtzAction.AutoPan:", device);
    }

    [Fact]
    public void 即時影像來源的ffmpeg錯誤會留在診斷日誌()
    {
        // 攝影機層的失敗只出現在 ffmpeg stderr。先前只把 stderr 讀掉不記錄，
        // 401 因此完全隱形，只能從「狀態幀 0x8004」反推——這一條就是那個缺口。
        var code = SourceContract.Read("src/HeliVMS.App/Services/QctekLiveStreamSource.cs");
        Assert.Contains("ReadLineAsync", code);
        Assert.Contains("RtspUri.RedactText(line)", code);
        Assert.Contains("QCTEK live：ffmpeg：", code);
        Assert.Contains("DiagnosticDetail", code);
        Assert.Contains("RecordStderr", code);
    }

    [Fact]
    public void 只有打開收音且探測到音軌的頻道才會掛音訊輸出()
    {
        // 對沒有音軌的來源下 `-map 0:a:0`，ffmpeg 會以「輸出檔沒有任何串流」直接結束，
        // 整個頻道連**畫面**都沒有，而兩端日誌只有一行 ffmpeg 錯誤。所以「收音」
        // 這個開關之外還要先探測；探測失敗一律當沒有音訊（少聲音看得出來，黑屏看不出原因）。
        var host = SourceContract.Read(Host);
        var create = SourceContract.BodyOf(host, "CreateLiveSource");
        Assert.NotEqual(string.Empty, create);
        Assert.Contains("channel.ListenEnabled", create);
        Assert.Contains("ProbeStream(channel.Id, channel.Name, subStream, resolved, channel.ListenEnabled)", create);
        Assert.Contains("QctekLiveStreamSource.TryOpen(", create);

        Assert.Contains("StreamProbe.Probe(", host);
        Assert.Contains("QctekAudioArguments.ShouldAttach(", host);
        Assert.Contains("StreamProbeTtl", host); // 10 分鐘快取：開流不該每次多花一條 RTSP 工作階段

        // 探測結果要留一行：操作員打開了「收音」卻沒聲音時，這是唯一能分辨
        // 「沒有音軌／編碼不在白名單／探測失敗」的證據。
        Assert.Contains("音訊探測：", host);
        Assert.Contains("沒有可轉譯的音軌", host);

        // 診斷行寫攝影機名稱而不是資料庫 id：「頻道 127」在現場對不出任何一台
        //（127 是 channels.id，QCC 介面顯示的是名稱），而這幾行是「哪一台沒聲音／
        // 哪一台探測失敗」唯一的證據。
        Assert.Contains("var label = ChannelLabelOf(channelName, channelId);", host);
        Assert.Contains("QCTEK live：{label} 串流探測失敗", host);
        Assert.DoesNotContain("QCTEK live：頻道 {channelId}", host);

        // 埠要在行程啟動前綁好（埠號是 ffmpeg 的引數），而且音訊輸出必須由共用引數函式組出。
        var source = SourceContract.Read("src/HeliVMS.App/Services/QctekLiveStreamSource.cs");
        Assert.Contains("QctekUdpAudio", source);
        Assert.Contains("QctekSourceArguments.Build(url, audio?.Port ?? 0, videoCodec, seekSeconds, maxHeight)", source);
        Assert.Contains("double seekSeconds = 0,", source);
        Assert.Contains("int maxHeight = 0)", source);
        Assert.Contains("public IQctekLiveAudio? Audio => _audio;", source);
    }

    [Fact]
    public void 非H264來源的影像編碼會一路帶到ffmpeg引數而不是被丟掉()
    {
        // 現場故障：MJPEG 來源下 -c:v copy -f h264，ffmpeg 以「h264 muxer supports only
        // codec h264」結束、stdout 零位元組，該頻道每 5 秒重連且 CMS 永遠只有狀態幀。
        // 三處接線缺一不可：探測到 VideoCodec → 傳進 TryOpen → 傳進 Build 改成即時轉碼。
        // 只改 QctekSourceArguments 而漏掉任一處，純函式測試會全綠但成品仍然黑屏。
        var host = SourceContract.Read(Host);
        var create = SourceContract.BodyOf(host, "CreateLiveSource");
        Assert.NotEqual(string.Empty, create);
        // 探測要不要等由 QctekLiveProbePlanner 決定（2026-12-03：沒開收音時 fail-open
        // 先開流、背景補探測，第一次開流不再每路多花 1–3 秒與一條探測工作階段）；
        // BlockAndProbe 分支保留同一個前景探測呼叫（收音必須等答案，答錯整路黑屏）。
        Assert.Contains("QctekLiveProbePlanner.Resolve(", create);
        Assert.Contains("ProbeStream(channel.Id, channel.Name, subStream, resolved, channel.ListenEnabled)", create);
        Assert.Contains("TriggerProbeInBackground(", create);
        Assert.Contains("probed.VideoCodec", create);

        var probe = SourceContract.BodyOf(host, "ProbeStream");
        Assert.NotEqual(string.Empty, probe);
        Assert.Contains("videoCodec = probe.VideoCodec", probe);
        Assert.Contains("new StreamProbeResult(hasAudio, audioCodec, videoCodec, now)", probe);

        var source = SourceContract.Read("src/HeliVMS.App/Services/QctekLiveStreamSource.cs");
        Assert.Contains("string? videoCodec = null,", source);
        Assert.Contains("QctekSourceArguments.CanRemux(videoCodec)", source);
        Assert.Contains("QctekSourceArguments.Build(url, audio?.Port ?? 0, videoCodec, seekSeconds, maxHeight)", source);

        var arguments = SourceContract.Read("src/HeliVMS.Qctek/Live/QctekSourceArguments.cs");
        Assert.Contains("public static bool CanRemux(string? videoCodec)", arguments);
        Assert.Contains("TranscodeVideoArguments", arguments);
    }

    [Fact]
    public void 回放開檔會跳過索引段尾越界但內容已播完的上一段()
    {
        // 2026-12-04 現場（攝影機10，本地 12 時＝04:00Z）：該小時索引有 14 段 final、
        // 檔案都在，QCC 的 OPENSECOND 卻回 "FAIL "——目錄是藍色方格，點下去永遠黑屏，
        // 兩邊日誌乾淨。原因是「含蓋整點的那一段」只是索引段尾越界：
        // seg-035526980 索引 end 04:00:00.056，檔案最後一格 03:59:59.989。
        // 裝置端必須列出「起點在整點之前」的候選段，交給共用規則
        // （QctekPlaybackWindow.FirstInHour，行為測試在 HeliVMS.Qctek.Tests）以檔案的
        // 內容終點逐一判定，而不是只問「哪一段含蓋整點」。
        var host = SourceContract.Read(Host);
        var findInHour = SourceContract.BodyOf(host, "FindSegmentInHour");
        Assert.NotEqual(string.Empty, findInHour);
        Assert.Contains("QctekPlaybackWindow.FirstInHour(", findInHour);
        // 查詢視窗往前多留一秒，否則「起點在整點之前、索引段尾越界」的那一段根本不會
        // 被列出來，規則再正確也看不到它。
        Assert.Contains("hourStart.AddSeconds(-1)", findInHour);

        // 開檔命令只能問這一個入口；問 FindSegmentCovering 就等於回到舊行為。
        var openFile = SourceContract.BodyOf(
            SourceContract.Read("src/HeliVMS.Qctek/Nemo/QctekCommandHandler.cs"), "HandleOpenFile");
        Assert.NotEqual(string.Empty, openFile);
        Assert.Contains("context.FindSegmentInHour(query.ChannelIndex, hourStart)", openFile);
        Assert.Contains("QctekPlaybackWindow.IntersectsHour(segment, hourStart)", openFile);
    }

    [Fact]
    public void 回放診斷有獨立配額不會被鬧鈴重連洗掉()
    {
        var code = SourceContract.Read(Host);

        // 共用 512 KB 的 helivms-qctek.log 會被 alarm 重連（每 ~7 秒一筆）洗到只剩
        // 連線訊息：2026-12-03 01:42 實測 SEEKFILE/OPENFILE/FRAM 全部 0 筆，隔夜
        // 無人值守時完全沒有回放證據可查。回放行要另外寫一份、配額獨立。
        Assert.Contains("helivms-qctek-playback.log", code);
        Assert.Contains("IsPlaybackDiagnostic", code);

        var predicate = SourceContract.BodyOf(code, "IsPlaybackDiagnostic");
        Assert.NotEqual(string.Empty, predicate);
        foreach (var token in new[]
                 {
                     "PB", "OPENFILE", "OPENSECOND", "SEEKFILE", "CLOSEFILE",
                     "CATALOG", "GET_MONTH_DATE", "FRAM", "READFILE",
                 })
        {
            Assert.Contains($"\"{token}\"", predicate);
        }
    }

    /// <summary>
    /// 版本握手（<c>HELIVMS_BUILD</c>）回答的是共用身分，不是另一個版本號。
    /// </summary>
    /// <remarks>
    /// 遠端站台只開 5170：磁碟上那一份發行檔是不是最新建置，只能靠這條命令問。它若自己
    /// 組一個字串（或改回只回版本），就會與系統匣提示說不同的話，而版本在同一條
    /// Directory.Build.props 下永遠是 0.1.0——那種握手每次都回答「沒變」。
    /// </remarks>
    [Fact]
    public void 版本握手由共用身分回答()
    {
        // BodyOf 抓不到運算式主體的屬性（簽名後面沒有括號），所以用帶距離的正則。
        var context = SourceContract.Read(Host);
        Assert.Matches(
            @"BuildInfo\s*=>\s*BuildIdentity\.Describe\(\)",
            context);

        // 純函式派送器那一端：命令存在、回的是 context.BuildInfo（沒接上時回 FAIL）。
        var handler = SourceContract.Read("src/HeliVMS.Qctek/Nemo/QctekCommandHandler.cs");
        Assert.Contains("\"HELIVMS_BUILD\"", handler);
        Assert.Contains("context.BuildInfo", handler);
    }
}
