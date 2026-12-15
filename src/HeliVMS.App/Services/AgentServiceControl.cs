using System.Diagnostics;
using HeliVMS.Shared;

namespace HeliVMS.App.Services;

/// <summary>
/// Windows 服務（<c>HeliVMS.Agent</c>）的安裝／卸載／啟停：透過 <c>sc.exe</c> 執行（2-2）。
/// </summary>
/// <remarks>
/// 命令的組字與輸出解析都在 <see cref="AgentServicePlan"/>（純函式、有測試）；這裡只負責跑行程。
/// <c>sc.exe</c> 用 <see cref="ProcessStartInfo.ArgumentList"/> 逐項傳參數：<c>binPath=</c> 後面
/// 那個空白是 sc 的語法，路徑含空白時又必須是獨立一個被引號包住的參數——用字串拼接很容易踩到。
/// </remarks>
internal static class AgentServiceControl
{
    /// <summary>執行一條 sc 命令，回退出碼與輸出（失敗一律轉成 (-1, 訊息)，不丟例外）。</summary>
    public static async Task<(int ExitCode, string Output)> RunAsync(IReadOnlyList<string> args)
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

    /// <summary>查服務狀態（<c>sc query HeliVMS.Agent</c>）。</summary>
    public static async Task<AgentServiceState> QueryAsync()
    {
        var (exitCode, output) = await RunAsync(AgentServicePlan.QueryArgs());
        return AgentServicePlan.ParseQuery(output, exitCode);
    }
}
