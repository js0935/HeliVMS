using System.ComponentModel;
using System.Diagnostics;
using System.Security.Principal;
using HeliVMS.Shared;

namespace HeliVMS.App.Services;

/// <summary>
/// Windows 服務（<c>HeliVMS.Agent</c>）的安裝／卸載／啟停：透過 <c>sc.exe</c> 執行（2-2）。
/// </summary>
/// <remarks>
/// <para>
/// 命令的組字與輸出解析都在 <see cref="AgentServicePlan"/>（純函式、有測試）；這裡只負責跑行程。
/// <c>sc.exe</c> 用 <see cref="ProcessStartInfo.ArgumentList"/> 逐項傳參數：<c>binPath=</c> 後面
/// 那個空白是 sc 的語法，路徑含空白時又必須是獨立一個被引號包住的參數——用字串拼接很容易踩到。
/// </para>
/// <para>
/// <b>非管理員時改用 UAC 提升</b>（<c>Verb = "runas"</c>）：以前一律直接跑，於是桌面的每一次
/// 「安裝服務」都回 <c>5（需要管理員身分執行）</c>，操作員只能自己開管理員 PowerShell。
/// 現在按下去會跳 UAC，使用者按「是」才執行（按「否」回 1223＝<see cref="AgentServiceFailure.Cancelled"/>）。
/// 查詢（<see cref="QueryAsync"/>）<b>不</b>提升：<c>sc query</c> 一般權限就讀得到，不該為它跳 UAC。
/// </para>
/// </remarks>
internal static class AgentServiceControl
{
    /// <summary>UAC 被使用者按「否」（<c>ERROR_CANCELLED</c>）。</summary>
    public const int CancelledExitCode = 1223;

    /// <summary>
    /// 執行一條 sc 命令，回退出碼與輸出。非管理員時自動改用 UAC 提升（使用者確認才跑）。
    /// </summary>
    public static Task<(int ExitCode, string Output)> RunAsync(IReadOnlyList<string> args)
    {
        ArgumentNullException.ThrowIfNull(args);
        return IsElevated() ? RunDirectAsync(args) : RunElevatedAsync(args);
    }

    /// <summary>查服務狀態（<c>sc query HeliVMS.Agent</c>）：一般權限即可，不觸發 UAC。</summary>
    public static async Task<AgentServiceState> QueryAsync()
    {
        var (exitCode, output) = await RunDirectAsync(AgentServicePlan.QueryArgs());
        return AgentServicePlan.ParseQuery(output, exitCode);
    }

    /// <summary>
    /// 查服務設定（<c>sc qc HeliVMS.Agent</c>）的執行檔路徑；查不到回 <c>null</c>。
    /// 一般權限即可，不觸發 UAC。
    /// </summary>
    public static async Task<string?> QueryBinaryPathAsync()
    {
        var (exitCode, output) = await RunDirectAsync(AgentServicePlan.ConfigArgs());
        return exitCode == 0 ? AgentServicePlan.ParseBinaryPath(output) : null;
    }

    /// <summary>目前行程是否已提升（管理員）。</summary>
    public static bool IsElevated()
    {
        try
        {
            using var identity = WindowsIdentity.GetCurrent();
            var principal = new WindowsPrincipal(identity);
            return principal.IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch (Exception)
        {
            // 判斷不了就當成沒有權限：走 UAC 提升那條路，總比直接吃一個 5 好。
            return false;
        }
    }

    private static async Task<(int ExitCode, string Output)> RunDirectAsync(IReadOnlyList<string> args)
    {
        try
        {
            var info = new ProcessStartInfo("sc.exe")
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
            };
            foreach (var arg in args)
            {
                info.ArgumentList.Add(arg);
            }

            using var process = Process.Start(info);
            if (process is null)
            {
                return (-1, "sc.exe");
            }

            var stdout = await process.StandardOutput.ReadToEndAsync();
            var stderr = await process.StandardError.ReadToEndAsync();
            await process.WaitForExitAsync();
            return (process.ExitCode, (stdout + "\n" + stderr).Trim());
        }
        catch (Exception ex)
        {
            return (-1, ex.Message);
        }
    }

    /// <summary>
    /// 以 UAC 提升執行 <c>sc.exe</c>：<see cref="ProcessStartInfo.Verb"/>＝<c>runas</c> 會跳確認視窗。
    /// 提升後的行程無法重新導向輸出，所以只回退出碼（訊息由 <see cref="AgentServicePlan.ClassifyExitCode"/> 換算）。
    /// </summary>
    private static async Task<(int ExitCode, string Output)> RunElevatedAsync(IReadOnlyList<string> args)
    {
        try
        {
            var info = new ProcessStartInfo("sc.exe")
            {
                UseShellExecute = true,
                Verb = "runas",
                WindowStyle = ProcessWindowStyle.Hidden,
                Arguments = string.Join(" ", args.Select(Quote)),
            };
            using var process = Process.Start(info);
            if (process is null)
            {
                return (-1, "sc.exe");
            }

            await process.WaitForExitAsync();
            return (process.ExitCode, string.Empty);
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == CancelledExitCode)
        {
            // 使用者在 UAC 按了「否」：這是取消，不是失敗。
            return (CancelledExitCode, string.Empty);
        }
        catch (Exception ex)
        {
            return (-1, ex.Message);
        }
    }

    /// <summary>命令列參數的引號：含空白或引號的參數才包起來（與 <c>ArgumentList</c> 同一個語意）。</summary>
    private static string Quote(string arg)
    {
        if (arg.Length == 0)
        {
            return "\"\"";
        }

        if (arg.IndexOfAny([' ', '\t', '"']) < 0)
        {
            return arg;
        }

        return "\"" + arg.Replace("\"", "\\\"") + "\"";
    }
}
