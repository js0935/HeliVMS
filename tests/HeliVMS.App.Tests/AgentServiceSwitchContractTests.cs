using HeliVMS.Storage;
using Xunit;

namespace HeliVMS.App.Tests;

/// <summary>
/// Windows 服務錄影切換的接線契約（2-2）：設定中心有「安裝／卸載服務＋啟動／停止」的入口，
/// 而「切換誰錄」就是啟動／停止服務（租約仲裁：服務優先序 2 搶下桌面 1）。
/// </summary>
/// <remarks>
/// 桌面沒有 WPF 執行期測試環境，而安裝服務需要管理員權限、也動到機器狀態，所以這裡只釘
/// 「入口存在且走同一條 sc 命令組字」：命令本身在 <c>AgentServicePlanTests</c> 逐項驗過。
/// </remarks>
public sealed class AgentServiceSwitchContractTests
{
    private const string SettingsXaml = "src/HeliVMS.App/SettingsWindow.xaml";
    private const string SettingsCode = "src/HeliVMS.App/SettingsWindow.xaml.cs";
    private const string Control = "src/HeliVMS.App/Services/AgentServiceControl.cs";

    [Fact]
    public void 設定中心有服務安裝卸載與啟停的入口()
    {
        var xaml = SourceContract.Read(SettingsXaml);

        Assert.Contains("x:Name=\"AgentServiceInstallButton\"", xaml);
        Assert.Contains("Click=\"OnInstallAgentServiceClicked\"", xaml);
        Assert.Contains("x:Name=\"AgentServiceUninstallButton\"", xaml);
        Assert.Contains("Click=\"OnUninstallAgentServiceClicked\"", xaml);
        Assert.Contains("x:Name=\"AgentServiceStartButton\"", xaml);
        Assert.Contains("Click=\"OnStartAgentServiceClicked\"", xaml);
        Assert.Contains("x:Name=\"AgentServiceStopButton\"", xaml);
        Assert.Contains("Click=\"OnStopAgentServiceClicked\"", xaml);
        Assert.Contains("x:Name=\"AgentServiceStatusText\"", xaml);

        var code = SourceContract.Read(SettingsCode);
        Assert.Contains("AgentServicePlan.InstallArgs(", code);
        Assert.Contains("AgentServicePlan.UninstallArgs(", code);
        Assert.Contains("AgentServicePlan.StartArgs(", code);
        Assert.Contains("AgentServicePlan.StopArgs(", code);
        Assert.Contains("AgentServiceControl.QueryAsync(", code);
        Assert.Contains("AgentServiceControl.RunAsync(", code);

        // 沒有 HeliVMS.Agent.exe 就別建服務：sc create 會成功，啟動時才回「檔案不存在」（error 2）。
        var install = SourceContract.BodyOf(code, "OnInstallAgentServiceClicked");
        Assert.Contains("File.Exists(exe)", install);
        Assert.Contains("Settings.AgentServiceAgentMissing", install);
    }

    /// <summary>
    /// 服務執行檔的位置：桌面同目錄，或發佈腳本放在 <c>agent\</c> 子資料夾的那一份；
    /// 發佈腳本也要把 Agent 一起發佈（桌面發佈不含它）。
    /// </summary>
    [Fact]
    public void 服務執行檔會找agent子資料夾且發佈腳本會發佈Agent()
    {
        var code = SourceContract.Read(SettingsCode);
        var path = SourceContract.BodyOf(code, "AgentServiceExecutablePath");
        Assert.Contains("\"HeliVMS.Agent.exe\"", path);
        Assert.Contains("\"agent\"", path);
        Assert.Contains("File.Exists(", path);

        var publish = SourceContract.Read("scripts/publish-desktop.ps1");
        Assert.Contains("src/HeliVMS.Agent", publish);
        Assert.Contains("agent", publish);
        // Agent 跑在 LocalSystem（PATH 與登入使用者不同）：發佈腳本要把 ffmpeg\ 也放進 agent\。
        Assert.Contains("Join-Path $agentOutput 'ffmpeg'", publish);
    }

    /// <summary>
    /// 命令走 <c>sc.exe</c> 且參數逐項加入（<c>binPath=</c> 後的空白與含空白的路徑都靠 ArgumentList）。
    /// </summary>
    [Fact]
    public void sc命令用ArgumentList逐項傳參數()
    {
        var control = SourceContract.Read(Control);

        Assert.Contains("\"sc.exe\"", control);
        Assert.Contains("ArgumentList.Add(", control);
        Assert.Contains("AgentServicePlan.QueryArgs()", control);
    }

    /// <summary>
    /// 非管理員時改用 UAC 提升（<c>Verb = "runas"</c>）：按下去跳確認視窗，使用者按「是」才跑 sc；
    /// 按「否」是取消（1223）不是失敗；查詢（<c>sc query</c>）不提升，不該為它跳 UAC。
    /// </summary>
    [Fact]
    public void 非管理員時用UAC提升且查詢不跳UAC()
    {
        var control = SourceContract.Read(Control);

        // 比對整句指派：只比對 `Verb = "runas"` 會被說明註解的 <c>Verb = "runas"</c> 滿足。
        Assert.Contains("Verb = \"runas\",", control);
        Assert.Contains("IsElevated()", control);
        Assert.Contains("CancelledExitCode", control);
        Assert.Contains("RunElevatedAsync(", control);
        Assert.Contains("RunDirectAsync(", control);

        // QueryAsync 走不提升的那一條（sc query 一般權限就讀得到）。
        var query = SourceContract.BodyOf(control, "QueryAsync");
        Assert.Contains("RunDirectAsync(", query);
        Assert.DoesNotContain("RunAsync(", query);

        var settings = SourceContract.Read(SettingsCode);
        Assert.Contains("AgentServiceFailure.Cancelled", settings);
        Assert.Contains("Settings.AgentServiceCancelled", settings);
        // 1056（已在執行中）／1062（已停止）是狀態本來就那樣，不是失敗。
        Assert.Contains("AgentServiceFailure.AlreadyRunning", settings);
        Assert.Contains("Settings.AgentServiceAlreadyRunning", settings);
        Assert.Contains("AgentServiceFailure.NotRunning", settings);
        Assert.Contains("Settings.AgentServiceAlreadyStopped", settings);
    }

    /// <summary>
    /// 服務指到不同執行檔（例如舊目錄的副本）時，狀態列要說出來並提示重新安裝；
    /// 查詢走不提升的 <c>sc qc</c>，不該為它跳 UAC。
    /// </summary>
    [Fact]
    public void 服務指向不同執行檔時會提示重新安裝()
    {
        var code = SourceContract.Read(SettingsCode);
        var refresh = SourceContract.BodyOf(code, "RefreshAgentServiceStatusAsync");
        Assert.Contains("QueryBinaryPathAsync", refresh);
        Assert.Contains("AgentServicePlan.IsDifferentExecutable", refresh);
        Assert.Contains("Settings.AgentServicePathMismatch", refresh);

        var control = SourceContract.Read(Control);
        var query = SourceContract.BodyOf(control, "QueryBinaryPathAsync");
        Assert.Contains("AgentServicePlan.ConfigArgs()", query);
        Assert.Contains("RunDirectAsync(", query);
        Assert.DoesNotContain("RunAsync(", query);
    }

    /// <summary>
    /// 卸載前要先停止服務：對執行中的服務直接 <c>sc delete</c> 只會標記為刪除，服務其實還在跑，
    /// 而 <c>sc query</c> 已回 1060（設定中心再也停不掉它；現場 2026-12-16）。
    /// </summary>
    [Fact]
    public void 卸載服務前會先停止執行中的服務()
    {
        var code = SourceContract.Read(SettingsCode);
        var body = SourceContract.BodyOf(code, "OnUninstallAgentServiceClicked");
        Assert.NotEqual(string.Empty, body);
        Assert.Contains("AgentServiceControl.QueryAsync(", body);
        Assert.Contains("AgentServicePlan.StopArgs()", body);
        Assert.Contains("AgentServicePlan.UninstallArgs()", body);

        var stop = body.IndexOf("StopArgs()", StringComparison.Ordinal);
        var delete = body.IndexOf("UninstallArgs()", StringComparison.Ordinal);
        Assert.True(stop >= 0 && delete > stop, "要先要求停止服務，再刪除");
    }

    /// <summary>服務文案三語齊備（狀態、動作、結果與需要管理員的提示）。</summary>
    [Fact]
    public void 服務文案三語齊備()
    {
        string[] keys =
        [
            "Settings.AgentServiceTitle",
            "Settings.AgentServiceIntro",
            "Settings.AgentServiceInstall",
            "Settings.AgentServiceUninstall",
            "Settings.AgentServiceStart",
            "Settings.AgentServiceStop",
            "Settings.AgentServiceRefresh",
            "Settings.AgentServiceRunning",
            "Settings.AgentServiceStopped",
            "Settings.AgentServiceNotInstalled",
            "Settings.AgentServiceUnknown",
            "Settings.AgentServiceInstalled",
            "Settings.AgentServiceUninstalled",
            "Settings.AgentServiceStarted",
            "Settings.AgentServiceStopDone",
            "Settings.AgentServiceFailed",
            "Settings.AgentServiceNeedAdmin",
            "Settings.AgentServiceAgentMissing",
            "Settings.AgentServiceCancelled",
            "Settings.AgentServiceAlreadyRunning",
            "Settings.AgentServiceAlreadyStopped",
            "Settings.AgentServiceFailedNoDetail",
            "Settings.AgentServicePathMismatch",
        ];

        foreach (var lang in I18n.Languages)
        {
            foreach (var key in keys)
            {
                Assert.NotEqual(key, I18n.Get(lang, key));
            }
        }
    }
}
