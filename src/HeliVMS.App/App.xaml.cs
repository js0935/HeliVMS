using System.Globalization;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using HeliVMS.Shared;
using HeliVMS.Storage;

namespace HeliVMS.App;

/// <summary>
/// 應用程式進入點：顯示啟動畫面 → 1200ms → 需要時登入（M42）→ 開啟主視窗並淡出啟動畫面。
/// 任何啟動例外寫入 %TEMP%\helivms-startup.log 後重新擲出。
/// </summary>
public partial class App : Application
{
    /// <summary>
    /// 診斷日誌大小上限。
    ///
    /// 崩潰記錄是無條件附加的，而有兩種狀況會讓它每秒寫一次：啟動失敗的迴圈、
    /// 或某個計時器不斷丟出同一個例外。沒有上限時 %TEMP% 會被一個純文字檔灌滿，
    /// 連帶影響錄影（磁碟寫滿時 ffmpeg 寫不出分段）。5 MB 足夠看完最近幾次崩潰。
    /// </summary>
    private const long MaxDiagnosticLogBytes = 5 * 1024 * 1024;

    /// <summary>單一實例守衛；null 表示本行程是重複啟動、正在結束自己。</summary>
    private SingleInstanceGuard? _singleInstance;

    /// <summary>
    /// 設定匯入後要求重啟。<see cref="OnExit"/> 會在釋放單一實體守衛<b>之後</b>拉起新行程：
    /// 太早拉的話，新行程會被守衛當成重複啟動、喚醒一個正在關閉的舊行程，結果兩邊都不在。
    /// </summary>
    internal static bool RestartOnExit;

    /// <summary>
    /// 重複啟動的當下主視窗還沒建立（仍在啟動畫面或登入），喚醒請求先記著，
    /// 等視窗顯示後補做。沒有這個旗標，操作員在啟動過程中再點一次捷徑就會被忽略。
    /// </summary>
    private bool _activateWhenReady;

    protected override async void OnStartup(StartupEventArgs e)
    {
        if (e.Args.Any(a => string.Equals(a, "--configure-vnc", StringComparison.OrdinalIgnoreCase)))
        {
            try
            {
                var ok = HeliVMS.App.Services.TightVncProvisioner.EnsureConfigured(
                    msg => BoundedFileLog.Append(
                        Path.Combine(Path.GetTempPath(), "helivms-vnc-setup.log"),
                        $"{DateTime.UtcNow:O} {msg}\n",
                        MaxDiagnosticLogBytes));
                Environment.ExitCode = ok ? 0 : 1;
            }
            catch (Exception ex)
            {
                BoundedFileLog.Append(
                    Path.Combine(Path.GetTempPath(), "helivms-vnc-setup.log"),
                    $"{DateTime.UtcNow:O} {ex}\n",
                    MaxDiagnosticLogBytes);
                Environment.ExitCode = 1;
            }

            Shutdown();
            return;
        }

        // 單一實例判斷必須在啟動畫面之前：先開 splash／登入再退出，使用者會看到閃一下的
        // 假啟動，而第二個行程早已開始搶同一顆 index.db 與同一批 ffmpeg 子行程。
        _singleInstance = SingleInstanceGuard.TryAcquire(ActivateExistingWindow);
        if (_singleInstance is null)
        {
            Shutdown();
            return;
        }

        KillOrphanChildren();
        base.OnStartup(e);

        // 執行緒池下限一次抬足：這台機器同時跑錄影、監看解碼與 Web，執行緒池的
        // 工作佇列常年非空，新工作項（含 QCTek 相容層的每個 await 延續）的喚醒會被
        // 排到幾十毫秒之外——實測 NEMO 回應 20–90ms，而 QCC 的即時影像狀態機以
        // 33ms 為週期，回應跨過一個週期它就在授權成功後立刻關線（永遠黑屏）。
        // 相容層啟用時的回應時效是協定行為的一部分，不是最佳化。
        ThreadPool.SetMinThreads(workerThreads: 96, completionPortThreads: 96);

        DispatcherUnhandledException += (_, args) =>
        {
            WriteCrash(args.Exception);
            args.Handled = true;
        };
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
            WriteCrash(args.ExceptionObject as Exception);

        try
        {
            var splash = new SplashWindow();
            splash.Show();

            await Task.Delay(1200);

            if (!PerformLogin())
            {
                Shutdown(1);
                return;
            }

            var main = new MainWindow();
            main.Show();

            // 開發用：把設定中心渲染成 PNG 後結束（WPF 走 DirectX，外部抓不到畫面；
            // 這是唯一能「看到」設定中心實際長相的辦法，UI 改版時用來前後對照）。
            var shotIndex = Array.FindIndex(e.Args, a => string.Equals(a, "--snapshot-settings", StringComparison.OrdinalIgnoreCase));
            if (shotIndex >= 0 && shotIndex + 1 < e.Args.Length)
            {
                var navIndex = 0;
                if (shotIndex + 2 < e.Args.Length && int.TryParse(e.Args[shotIndex + 2], out var parsed))
                {
                    navIndex = parsed;
                }

                // 第三個參數是內容區的捲動比例（0＝頂端、1＝底部），
                // 一頁比視窗高時用它確認下面幾張卡片。
                var scroll = 0d;
                if (shotIndex + 3 < e.Args.Length &&
                    double.TryParse(e.Args[shotIndex + 3], NumberStyles.Float, CultureInfo.InvariantCulture, out var parsedScroll))
                {
                    scroll = parsedScroll;
                }

                // 第五個參數是 IO 頁的子頁（0＝DI、1＝DO、2＝管理設備）。IO 頁把三件事
                // 分成三個子頁，只截第一屏永遠看不到「管理設備」那兩張表單。
                var ioSubPage = -1;
                if (shotIndex + 4 < e.Args.Length && int.TryParse(e.Args[shotIndex + 4], out var parsedIo))
                {
                    ioSubPage = parsedIo;
                }

                main.SnapshotSettingsTo(e.Args[shotIndex + 1], navIndex, scroll, ioSubPage);
            }

            // 啟動過程中（splash／登入）如果有人再點一次捷徑，喚醒請求會被記在這裡；
            // 視窗一顯示就立刻滿足它，否則那次點擊等於被吞掉。
            if (_activateWhenReady)
            {
                _activateWhenReady = false;
                main.BringToFront(maximize: true);
            }

            await splash.FadeOutAsync();
        }
        catch (Exception ex)
        {
            var path = Path.Combine(Path.GetTempPath(), "helivms-startup.log");
            File.WriteAllText(
                path,
                $"{DateTime.UtcNow:O}\n{ex}\n");
            try
            {
                MessageBox.Show(
                    $"Startup failed. See log: {path}\n\n" +
                    "Check if index.db is corrupted or paths/permissions are valid.",
                    "HeliVMS - Startup failed",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
            catch
            {
                // 如果 MessageBox 因為無法建立視窗而失敗，就不要再重擲造成完全無訊息的卡住。
            }

            Shutdown(1);
            return;
        }
    }

    /// <summary>
    /// 依 <c>auth.enabled</c> 決定是否要求登入（M42）。未啟用時視為 admin、直接放行。
    /// </summary>
    /// <summary>執行期中未處理例外寫入 %TEMP%\helivms-crash.log（已處理，避免整份應用閃退）。</summary>
    private static void WriteCrash(Exception? ex)
    {
        if (ex is null)
        {
            return;
        }

        BoundedFileLog.Append(
            Path.Combine(Path.GetTempPath(), "helivms-crash.log"),
            $"{DateTime.UtcNow:O}\n{ex}\n",
            MaxDiagnosticLogBytes);
    }

    /// <summary>
    /// 登入驗證已開但找不到任何啟用中的 admin 時，寫下警告再安全開機。
    /// 與 crash log 分開，避免營運人員誤以為程式崩潰。
    /// </summary>
    private static void WriteAuthBootstrapWarning()
    {
        BoundedFileLog.Append(
            Path.Combine(Path.GetTempPath(), "helivms-auth-bootstrap.log"),
            $"{DateTime.UtcNow:O} auth.enabled=1 但沒有任何啟用中的 admin；"
            + "已略過登入以允許復原，請進設定新增 admin 或停用登入驗證。\n",
            MaxDiagnosticLogBytes);
    }

    private static bool PerformLogin()
    {
        var dbPath = Path.Combine(HeliVMS.App.MainWindow.ResolveDataRoot(), "index.db");
        using var store = new SqliteStore(dbPath);
        store.Initialize();

        var auth = new AuthService(store);
        if (!auth.IsAuthEnabled)
        {
            return true;
        }

        // 登入驗證已開，卻沒有任何啟用中的 admin（例如舊資料、或繞過 UI 直接改 DB）：
        // 若照常開 LoginWindow，畫面會卡在無法登入的登入框，使用者永遠進不了程式。
        // 這裡安全開機（bootstrap fail-open，以未登入＝admin 放行）並留下警告，
        // 讓操作者能進去補一個 admin；正常 UI 路徑已被 SettingsWindow 的守衛擋住。
        if (!auth.HasEnabledAdmin())
        {
            WriteAuthBootstrapWarning();
            return true;
        }

        return new LoginWindow(auth, store).ShowDialog() == true;
    }

    /// <summary>全域輸入框載入：掛接右側「螢幕虛擬鍵盤」呼叫按鈕（M163）。</summary>
    private void OnInputLoaded(object sender, RoutedEventArgs e)
    {
        if (sender is not Control c || c.Template?.FindName("PART_OskCall", c) is not Button call)
        {
            return;
        }

        call.Tag = c;
        call.Click += OnOskCallClicked;
        call.ToolTip = Localizer.T("Osk.CallTip");
        Osk.RegisterCallButton(call);
    }

    private void OnInputUnloaded(object sender, RoutedEventArgs e)
    {
        if (sender is not Control c || c.Template?.FindName("PART_OskCall", c) is not Button call)
        {
            return;
        }

        call.Click -= OnOskCallClicked;
        Osk.UnregisterCallButton(call);
    }

    private void OnOskCallClicked(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: Control target })
        {
            return;
        }

        switch (target)
        {
            case TextBox tb: Osk.Toggle(tb); break;
            case PasswordBox pb: Osk.Toggle(pb); break;
        }
    }

    /// <summary>
    /// 第二個實例按下啟動時，把既有主視窗最大化並帶到前景。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 由 <see cref="SingleInstanceGuard"/> 的背景等待執行緒呼叫；直接碰視窗會擲跨執行緒例外，
    /// 因此一律經 <see cref="System.Windows.Threading.Dispatcher"/> 轉回 UI 執行緒。
    /// </para>
    /// <para>
    /// 刻意用 <see cref="HeliVMS.App.MainWindow.Current"/> 而不是 <c>Application.MainWindow</c>：
    /// 後者指向第一個建立的視窗（啟動畫面），splash 關閉後就找不到監控中心，重複啟動等於
    /// 什麼都沒發生。主視窗可能還沒建立（仍在啟動畫面或登入），那就先記下來，
    /// 由 <see cref="OnStartup"/> 在視窗顯示後補做。
    /// </para>
    /// </remarks>
    private void ActivateExistingWindow()
    {
        Dispatcher.BeginInvoke(new Action(() =>
        {
            _activateWhenReady = true;
            if (HeliVMS.App.MainWindow.Current is { } main)
            {
                _activateWhenReady = false;
                main.BringToFront(maximize: true);
            }
        }));
    }

    protected override void OnExit(ExitEventArgs e)
    {
        // 先記下「本行程是否真的擁有單一實例」再釋放守衛。重複啟動的第二個行程
        // （TryAcquire 失敗，_singleInstance 為 null）也會走到 OnExit：它如果照舊清掃，
        // 殺掉的是第一個實例正在使用的 ffmpeg 解碼器與錄影寫入器——操作員看到的正是
        // 「重複執行程式後攝影機全部斷線重連、正在錄的那段被記成損毀」。
        // 只有擁有實例的行程結束時，機器上殘留的子行程才真的是孤兒。
        var ownedSingleInstance = _singleInstance is not null;

        try
        {
            _singleInstance?.Dispose();
        }
        catch
        {
            // 關閉路徑不該因釋放守衛失敗而中斷（例如互斥鎖已被系統回收）。
        }

        _singleInstance = null;

        if (ownedSingleInstance)
        {
            try
            {
                KillOrphanChildren();
            }
            catch
            {
                // 關閉路徑不該因清掃子行程失敗而中斷。
            }
        }

        // 設定匯入後的重啟：守衛已釋放、孤兒清掃已做完（新行程還沒有自己的子行程），
        // 這裡才拉起新行程，順序顛倒會讓新舊行程互相干擾。
        if (RestartOnExit)
        {
            RestartOnExit = false;
            try
            {
                if (!string.IsNullOrEmpty(Environment.ProcessPath))
                {
                    System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                    {
                        FileName = Environment.ProcessPath,
                        UseShellExecute = true,
                    });
                }
            }
            catch
            {
                // 重啟失敗不攔關機：設定已經寫進資料庫，操作員自己再開一次即可。
            }
        }

        base.OnExit(e);
    }

    /// <summary>
    /// 收掉前一輪執行遺留的子行程：<c>ffmpeg</c> 與 <c>ffprobe</c>。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 啟動時掃一次是為了「上次沒有正常結束」的殘骸：程式被工作管理員砍掉、當機、斷電，
    /// 子行程都不會跟著死，它們繼續吃攝影機的 RTSP 連線與磁碟寫入，而新的行程又開一批新的，
    /// 於是每一次當機都讓負載往上疊一層。
    /// </para>
    /// <para>
    /// 結束時再掃一次是兜底：正常路徑會先請 ffmpeg 收尾（見 <c>SegmentRecorder.StopAsync</c>），
    /// 會留在這裡代表收尾逾時或流程根本沒跑到，此時硬砍是唯一的選擇。關機看門狗
    /// （<c>MainWindow.ForceExit</c>）也呼叫這裡，因為被它強制結束的路徑不會經過
    /// <see cref="OnExit"/>。
    /// </para>
    /// <para>
    /// <c>ffprobe</c> 必須一起收：它比 ffmpeg 更隱形——健康檢查與完整性抽查會短暫啟動它，
    /// 使用者在工作管理員裡看到的正是「關掉程式之後還有一排 FFPROBE.exe」。
    /// </para>
    /// </remarks>
    internal static void KillOrphanChildren()
    {
        foreach (var name in OrphanChildNames)
        {
            try
            {
                foreach (var p in System.Diagnostics.Process.GetProcessesByName(name))
                {
                    try
                    {
                        using (p)
                        {
                            if (p.Id == System.Diagnostics.Process.GetCurrentProcess().Id)
                            {
                                continue;
                            }

                            try { p.Kill(entireProcessTree: true); } catch { }
                            try { p.Kill(); } catch { }
                        }
                    }
                    catch
                    {
                        // 行程在列舉與砍殺之間自己結束：正常，繼續下一個。
                    }
                }
            }
            catch
            {
                // 列舉失敗（權限、WMI 不可用）不該影響啟動或關閉。
            }
        }
    }

    /// <summary>本程式會直接啟動的子行程名稱（不含 <c>.exe</c>）。</summary>
    private static readonly string[] OrphanChildNames = ["ffmpeg", "ffprobe"];
}
