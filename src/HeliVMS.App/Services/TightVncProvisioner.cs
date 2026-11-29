using System.Diagnostics;
using System.IO;
using System.Net.NetworkInformation;
using Microsoft.Win32;

namespace HeliVMS.App.Services;

/// <summary>
/// 內建 TightVNC（GPL）供 QCC 遠端主機連線使用：安裝/啟動服務，並確保 RFB 埠可連。
/// 不複製 QC8001 檔案；隨 HeliVMS 帶官方 TightVNC GPL 安裝包與授權文件。
/// </summary>
internal sealed class TightVncProvisioner
{
    public const string ServiceName = "tvnserver";
    // QC8001/QCC 相容預設（REA 證據：C:\QCTek\QCV8001\bin_release\InstallService.exe、
    // C:\QCTek\QCC\bin_release\InstallService.exe 的 FUN_140001010 寫入 TightVNC\Server）。
    // TightVNC registry Password/ControlPassword 為 VNC-DES 加密後的 8 bytes；此處直接使用 QC 證據值，
    // 不猜明文，避免 QCC 驗證失敗。
    private static readonly byte[] QcManagedPassword = [0x37, 0x18, 0x07, 0x51, 0x5A, 0xBF, 0x1E, 0xFE];
    private static readonly byte[] QcManagedViewOnlyPassword = [0x49, 0x40, 0x15, 0xF9, 0xA3, 0x5E, 0x8B, 0x22];
    public const int DefaultPort = 5555;

    public static string BundledMsiPath => Path.Combine(AppContext.BaseDirectory, "Vnc", "tightvnc-2.8.23-gpl-setup-64bit.msi");
    public static string BundledDir => Path.Combine(AppContext.BaseDirectory, "Vnc", "TightVNC");
    public static string BundledServerExe => Path.Combine(BundledDir, "tvnserver.exe");
    public static string InstallDir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "TightVNC");

    public static bool IsServiceInstalled()
    {
        try
        {
            using var p = Process.Start(new ProcessStartInfo("sc.exe", $"query {ServiceName}") { UseShellExecute = false, RedirectStandardOutput = true, CreateNoWindow = true });
            if (p is null) return false;
            var o = p.StandardOutput.ReadToEnd();
            p.WaitForExit(10000);
            return o.Contains("SERVICE_NAME", StringComparison.OrdinalIgnoreCase);
        }
        catch { return false; }
    }

    public static bool IsListening(int port)
    {
        try
        {
            return IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners().Any(ep => ep.Port == port);
        }
        catch { return false; }
    }

    public static int GetConfiguredPort()
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\TightVNC\Server");
            var raw = key?.GetValue("RfbPort");
            return raw switch { int i => i, string s when int.TryParse(s, out var p) => p, _ => DefaultPort };
        }
        catch { return DefaultPort; }
    }

    public static bool EnsureReady(Action<string>? log = null)
    {
        var port = GetConfiguredPort();
        if (IsServiceInstalled() && IsListening(port))
        {
            EnsureLoopbackAllowed(log);
            log?.Invoke($"TightVNC ready on {port}");
            return true;
        }

        if (!File.Exists(BundledMsiPath))
        {
            log?.Invoke($"Bundled TightVNC MSI missing: {BundledMsiPath}");
            EnsureLoopbackAllowed(log);
            return IsServiceInstalled() && IsListening(GetConfiguredPort());
        }

        InstallOrRepair(BundledMsiPath, log);
        EnsureLoopbackAllowed(log);
        TryStartService(log);
        port = GetConfiguredPort();
        var ok = IsListening(port);
        log?.Invoke(ok ? $"TightVNC ready on {port}" : $"TightVNC not listening on {port}");
        return ok;
    }

    /// <summary>
    /// 安裝程式/部署用：確保 TightVNC 服務使用 HeliVMS 預設埠 5555 並可接受連線。
    /// 優先使用隨包解開的 TightVNC 檔案（避免 msiexec 靜默安裝卡住）；缺少時才退回 MSI。
    /// </summary>
    public static bool EnsureConfigured(Action<string>? log = null)
    {
        var installedNow = false;
        if (!IsServiceInstalled())
        {
            if (File.Exists(BundledServerExe))
                installedNow = InstallFromBundledFiles(log);
            else if (File.Exists(BundledMsiPath))
            {
                InstallOrRepair(BundledMsiPath, log);
                installedNow = IsServiceInstalled();
            }
            else
            {
                log?.Invoke($"Bundled TightVNC missing: {BundledServerExe}");
                return false;
            }
        }

        var portChanged = EnsureConfiguredPort(log);
        var loopbackChanged = EnsureLoopbackAllowed(log, restartNow: false);
        var passwordChanged = EnsureManagedPassword(log);
        EnsureFirewallRule(log);

        if (installedNow || portChanged || loopbackChanged || passwordChanged)
            RestartService(log);
        else
            TryStartService(log);

        SuppressTrayIcon(log);

        var port = GetConfiguredPort();
        var ok = WaitForListening(port, TimeSpan.FromSeconds(15), log);
        log?.Invoke(ok ? $"TightVNC ready on {port}" : $"TightVNC not listening on {port}");
        return ok;
    }

    private static bool InstallFromBundledFiles(Action<string>? log)
    {
        try
        {
            Directory.CreateDirectory(InstallDir);
            foreach (var file in Directory.GetFiles(BundledDir))
            {
                var dest = Path.Combine(InstallDir, Path.GetFileName(file));
                File.Copy(file, dest, overwrite: true);
            }

            var serverExe = Path.Combine(InstallDir, "tvnserver.exe");
            var installRc = Run(serverExe, "-install -silent", 30000, log);
            log?.Invoke($"TightVNC installed from bundled files to {InstallDir}");
            return installRc == 0 || IsServiceInstalled();
        }
        catch (Exception ex)
        {
            log?.Invoke($"TightVNC bundled install error: {ex.Message}");
            return false;
        }
    }

    private static void InstallOrRepair(string msi, Action<string>? log)
    {
        // MSI fallback: 不透過明文密碼參數設定 VNC 密碼。QC 相容密碼由 EnsureManagedPassword
        // 寫入 registry 的 VNC-DES bytes（有 REA 證據），避免猜測明文。
        var args = "/i \"" + msi + "\" /quiet /norestart " +
                   "ADDLOCAL=Server SERVER_REGISTER_AS_SERVICE=1 SERVER_ADD_FIREWALL_EXCEPTION=1 " +
                   "SET_RFBPORT=1 VALUE_OF_RFBPORT=" + DefaultPort + " " +
                   "SET_USEVNCAUTHENTICATION=1 VALUE_OF_USEVNCAUTHENTICATION=1 " +
                   "SET_ALLOWLOOPBACK=1 VALUE_OF_ALLOWLOOPBACK=1 " +
                   "SET_LOOPBACKONLY=1 VALUE_OF_LOOPBACKONLY=0";
        RunMsiexec(args, log);
    }

    private static void RunMsiexec(string args, Action<string>? log)
    {
        try
        {
            using var p = Process.Start(new ProcessStartInfo
            {
                FileName = "msiexec.exe",
                Arguments = args,
                UseShellExecute = false,
                CreateNoWindow = true,
            });
            if (p is null) { log?.Invoke("msiexec failed to start"); return; }
            p.WaitForExit(180000);
            log?.Invoke($"msiexec exit {p.ExitCode}");
        }
        catch (Exception ex) { log?.Invoke($"msiexec error: {ex.Message}"); }
    }

    private static void TryStartService(Action<string>? log)
    {
        try
        {
            var rc = RunSc($"start {ServiceName}", 30000, log);
            // 1056 = service already running; 1060 = not installed as service.
            if (rc != 0 && rc != 1056)
            {
                RunSc($"qc {ServiceName}", 15000, log);
                RunSc($"query {ServiceName}", 15000, log);
            }
        }
        catch (Exception ex) { log?.Invoke($"tvnserver start error: {ex.Message}"); }
    }

    private static bool EnsureLoopbackAllowed(Action<string>? log, bool restartNow = true)
    {
        try
        {
            using var key = Registry.LocalMachine.CreateSubKey(@"SOFTWARE\TightVNC\Server");
            var changed = false;
            changed |= EnsureDword(key, "AllowLoopback", 1);
            changed |= EnsureDword(key, "LoopbackOnly", 0);
            if (!changed) return false;
            log?.Invoke("TightVNC loopback enabled for QCC remote desktop");
            if (restartNow) RestartService(log);
            return true;
        }
        catch (Exception ex) { log?.Invoke($"TightVNC loopback config error: {ex.Message}"); return false; }
    }

    private static bool EnsureConfiguredPort(Action<string>? log)
    {
        try
        {
            using var key = Registry.LocalMachine.CreateSubKey(@"SOFTWARE\TightVNC\Server");
            var changed = false;
            changed |= EnsureDword(key, "RfbPort", DefaultPort);
            changed |= EnsureDword(key, "AcceptRfbConnections", 1);
            changed |= EnsureDword(key, "UseVncAuthentication", 1);
            changed |= EnsureDword(key, "RunControlInterface", 0);
            if (changed)
                log?.Invoke($"TightVNC configured: port={DefaultPort}");
            return changed;
        }
        catch (Exception ex) { log?.Invoke($"TightVNC port config error: {ex.Message}"); return false; }
    }

    private static void EnsureFirewallRule(Action<string>? log)
    {
        try
        {
            var rule = "HeliVMS TightVNC (TCP 5555)";
            Run("netsh.exe", $"advfirewall firewall delete rule name=\"{rule}\"", 15000, log);
            Run("netsh.exe", $"advfirewall firewall add rule name=\"{rule}\" dir=in action=allow protocol=TCP localport={DefaultPort}", 15000, log);
        }
        catch (Exception ex) { log?.Invoke($"TightVNC firewall rule error: {ex.Message}"); }
    }

    private static bool WaitForListening(int port, TimeSpan timeout, Action<string>? log)
    {
        var sw = Stopwatch.StartNew();
        while (sw.Elapsed < timeout)
        {
            if (IsListening(port)) return true;
            Thread.Sleep(500);
        }
        if (IsListening(port)) return true;
        try
        {
            var listeners = IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners()
                .Where(ep => ep.Port == port)
                .Select(ep => ep.ToString())
                .ToArray();
            log?.Invoke(listeners.Length == 0 ? $"port {port} listeners: none" : $"port {port} listeners: {string.Join(", ", listeners)}");
        }
        catch (Exception ex) { log?.Invoke($"port {port} listener query error: {ex.Message}"); }
        return false;
    }

    private static void SuppressTrayIcon(Action<string>? log)
    {
        try
        {
            // TightVNC's tray icon is a per-session control interface. For a headless VNC host we disable it.
            // RunControlInterface is the supported registry setting; killing any leftover tray process is a best-effort cleanup.
            using var key = Registry.LocalMachine.CreateSubKey(@"SOFTWARE\TightVNC\Server");
            EnsureDword(key, "RunControlInterface", 0);
            foreach (var proc in Process.GetProcessesByName("tvnserver"))
            {
                try
                {
                    // Do not kill the service process; only the interactive control/tray instances.
                    if (proc.SessionId == 0) continue;
                    proc.Kill(entireProcessTree: false);
                    log?.Invoke($"TightVNC tray process stopped: pid={proc.Id} session={proc.SessionId}");
                }
                catch (Exception ex) { log?.Invoke($"TightVNC tray stop skipped pid={proc.Id}: {ex.Message}"); }
                finally { proc.Dispose(); }
            }
        }
        catch (Exception ex) { log?.Invoke($"TightVNC tray suppress error: {ex.Message}"); }
    }

    private static bool EnsureManagedPassword(Action<string>? log)
    {
        try
        {
            using var key = Registry.LocalMachine.CreateSubKey(@"SOFTWARE\TightVNC\Server");
            var expected = QcManagedPassword;
            var expectedViewOnly = QcManagedViewOnlyPassword;
            var pwOk = IsBinary(key.GetValue("Password"), expected);
            var ctrlOk = IsBinary(key.GetValue("ControlPassword"), expected);
            var viewOk = IsBinary(key.GetValue("PasswordViewOnly"), expectedViewOnly);
            if (pwOk && ctrlOk && viewOk)
            {
                log?.Invoke("TightVNC QC password verified");
                return true; // restart so running service reloads the managed password
            }

            // TightVNC stores VNC DES-encrypted password in registry; writing plaintext is wrong.
            // Value comes from QC InstallService.exe (REA evidence), not guessed plaintext.
            key.SetValue("Password", expected, RegistryValueKind.Binary);
            key.SetValue("ControlPassword", expected, RegistryValueKind.Binary);
            key.SetValue("PasswordViewOnly", expectedViewOnly, RegistryValueKind.Binary);
            log?.Invoke("TightVNC QC password configured");
            return true;
        }
        catch (Exception ex) { log?.Invoke($"TightVNC password config error: {ex.Message}"); return false; }
    }

    private static bool IsBinary(object? raw, byte[] expected)
        => raw is byte[] b && b.Length == expected.Length && b.SequenceEqual(expected);



    private static bool EnsureDword(RegistryKey key, string name, int expected)
    {
        var raw = key.GetValue(name);
        var ok = raw switch { int i => i == expected, string s when int.TryParse(s, out var p) => p == expected, _ => false };
        if (ok) return false;
        key.SetValue(name, expected, RegistryValueKind.DWord);
        return true;
    }

    private static int Run(string file, string args, int timeoutMs, Action<string>? log = null)
    {
        try
        {
            using var p = Process.Start(new ProcessStartInfo(file, args)
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            });
            if (p is null) { log?.Invoke($"{Path.GetFileName(file)} {args}: failed to start"); return -1; }
            var stdout = p.StandardOutput.ReadToEnd();
            var stderr = p.StandardError.ReadToEnd();
            p.WaitForExit(timeoutMs);
            log?.Invoke($"{Path.GetFileName(file)} {args}: exit={p.ExitCode} out={stdout.Trim()} err={stderr.Trim()}");
            return p.ExitCode;
        }
        catch (Exception ex) { log?.Invoke($"{Path.GetFileName(file)} {args} error: {ex.Message}"); return -1; }
    }

    private static void RestartService(Action<string>? log)
    {
        RunSc($"stop {ServiceName}", 30000, log);
        WaitForServiceState("STOPPED", TimeSpan.FromSeconds(30), log);
        RunSc($"start {ServiceName}", 30000, log);
        WaitForServiceState("RUNNING", TimeSpan.FromSeconds(30), log);
    }

    private static void WaitForServiceState(string desiredState, TimeSpan timeout, Action<string>? log)
    {
        var sw = Stopwatch.StartNew();
        string last = "";
        while (sw.Elapsed < timeout)
        {
            last = QueryServiceState(log, verbose: false);
            if (last.Contains(desiredState, StringComparison.OrdinalIgnoreCase))
            {
                log?.Invoke($"sc query {ServiceName}: {desiredState}");
                return;
            }
            Thread.Sleep(500);
        }
        log?.Invoke($"sc query {ServiceName}: timed out waiting for {desiredState}, last={last}");
        QueryServiceState(log, verbose: true);
    }

    private static string QueryServiceState(Action<string>? log, bool verbose)
    {
        try
        {
            using var p = Process.Start(new ProcessStartInfo("sc.exe", $"query {ServiceName}")
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            });
            if (p is null) return "";
            var stdout = p.StandardOutput.ReadToEnd();
            var stderr = p.StandardError.ReadToEnd();
            p.WaitForExit(10000);
            var text = (stdout + "\n" + stderr).Trim();
            if (verbose) log?.Invoke($"sc query {ServiceName}: {text}");
            return text;
        }
        catch (Exception ex) { if (verbose) log?.Invoke($"sc query {ServiceName} error: {ex.Message}"); return ""; }
    }

    private static int RunSc(string args, int timeoutMs, Action<string>? log)
    {
        try
        {
            using var p = Process.Start(new ProcessStartInfo("sc.exe", args)
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            });
            if (p is null) { log?.Invoke($"sc {args}: failed to start"); return -1; }
            var stdout = p.StandardOutput.ReadToEnd();
            var stderr = p.StandardError.ReadToEnd();
            p.WaitForExit(timeoutMs);
            log?.Invoke($"sc {args}: exit={p.ExitCode} out={stdout.Trim()} err={stderr.Trim()}");
            return p.ExitCode;
        }
        catch (Exception ex) { log?.Invoke($"sc {args} error: {ex.Message}"); return -1; }
    }
}
