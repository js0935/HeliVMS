using HeliVMS.Shared;
using Xunit;

namespace HeliVMS.Shared.Tests;

/// <summary>
/// Windows 服務（<c>HeliVMS.Agent</c>）的安裝／卸載／啟停命令與狀態解析（<see cref="AgentServicePlan"/>，2-2）。
/// </summary>
/// <remarks>
/// <c>sc.exe</c> 的兩個語法坑只在字面上看得出來：<c>binPath=</c>／<c>start=</c> 後面那個空白
/// 是語法的一部分，路徑含空白時又必須是獨立一個參數。寫錯時 sc 只回一行
/// 「The option name is invalid」而服務不會建起來——所以參數清單要逐項釘住。
/// </remarks>
public class AgentServicePlanTests
{
    [Fact]
    public void 安裝命令的等號後面帶空白且路徑是獨立參數()
    {
        var args = AgentServicePlan.InstallArgs(@"C:\Program Files\HeliVMS\HeliVMS.Agent.exe");

        Assert.Equal("create", args[0]);
        Assert.Equal("HeliVMS.Agent", args[1]);
        Assert.Equal("binPath=", args[2]);
        Assert.Equal(@"C:\Program Files\HeliVMS\HeliVMS.Agent.exe", args[3]);
        Assert.Equal("start=", args[4]);
        Assert.Equal("auto", args[5]);

        // 服務名與顯示名是 sc 與 UseWindowsService() 共用的那兩個字面。
        Assert.Equal("HeliVMS.Agent", AgentServicePlan.ServiceName);
        Assert.Equal("HeliVMS.Agent", AgentServicePlan.UninstallArgs()[1]);
        Assert.Equal("HeliVMS.Agent", AgentServicePlan.StartArgs()[1]);
        Assert.Equal("HeliVMS.Agent", AgentServicePlan.StopArgs()[1]);
        Assert.Equal("HeliVMS.Agent", AgentServicePlan.QueryArgs()[1]);

        // 空路徑是呼叫端的錯，不能送出一條 sc 會亂解析的命令。
        Assert.Throws<ArgumentException>(() => AgentServicePlan.InstallArgs(" "));
    }

    /// <summary>英文與中文 Windows 的 <c>sc query</c> 輸出都要讀得懂（只看 STATE 後面的數字）。</summary>
    [Fact]
    public void 查詢輸出只看狀態碼不看英文狀態字()
    {
        const string English = """

            SERVICE_NAME: HeliVMS.Agent
                    TYPE               : 10  WIN32_OWN_PROCESS
                    STATE              : 4  RUNNING
                                            (STOPPABLE, NOT_PAUSABLE, ACCEPTS_SHUTDOWN)
                    WIN32_EXIT_CODE    : 0  (0x0)

            """;
        const string Chinese = """

            SERVICE_NAME: HeliVMS.Agent
                    TYPE               : 10  WIN32_OWN_PROCESS
                    STATE              : 1  STOPPED

            """;

        Assert.Equal(AgentServiceState.Running, AgentServicePlan.ParseQuery(English, 0));
        Assert.Equal(AgentServiceState.Stopped, AgentServicePlan.ParseQuery(Chinese, 0));

        // 啟動中／停止中／暫停中都是「狀態未定」，不是執行中也不是已停止。
        Assert.Equal(AgentServiceState.Pending, AgentServicePlan.ParseQuery("STATE : 2 START_PENDING", 0));
        Assert.Equal(AgentServiceState.Pending, AgentServicePlan.ParseQuery("STATE : 3 STOP_PENDING", 0));
        Assert.Equal(AgentServiceState.Pending, AgentServicePlan.ParseQuery("STATE : 7 PAUSED", 0));

        // 1060＝服務不存在（未安裝）；輸出讀不懂回 Unknown，不要猜成已停止。
        Assert.Equal(AgentServiceState.NotFound, AgentServicePlan.ParseQuery("", 1060));
        Assert.Equal(AgentServiceState.NotFound, AgentServicePlan.ParseQuery("The specified service does not exist as an installed service. (1060)", 1));
        Assert.Equal(AgentServiceState.Unknown, AgentServicePlan.ParseQuery("", -1));
        Assert.Equal(AgentServiceState.Unknown, AgentServicePlan.ParseQuery("STATE : x", 0));
    }

    /// <summary>退出碼換算：非管理員（5）要說「需要管理員」而不是丟一串 sc 的英文。</summary>
    [Fact]
    public void 退出碼會換算成可說明的失敗原因()
    {
        Assert.Equal(AgentServiceFailure.None, AgentServicePlan.ClassifyExitCode(0));
        Assert.Equal(AgentServiceFailure.AccessDenied, AgentServicePlan.ClassifyExitCode(5));
        Assert.Equal(AgentServiceFailure.AlreadyExists, AgentServicePlan.ClassifyExitCode(1073));
        Assert.Equal(AgentServiceFailure.NotInstalled, AgentServicePlan.ClassifyExitCode(1060));
        Assert.Equal(AgentServiceFailure.NotRunning, AgentServicePlan.ClassifyExitCode(1062));
        // 1056＝服務已經在跑：再按一次「啟動」不是失敗。
        Assert.Equal(AgentServiceFailure.AlreadyRunning, AgentServicePlan.ClassifyExitCode(1056));
        // 1223＝使用者在 UAC 按了「否」：是取消，不是失敗。
        Assert.Equal(AgentServiceFailure.Cancelled, AgentServicePlan.ClassifyExitCode(1223));
        Assert.Equal(AgentServiceFailure.Unknown, AgentServicePlan.ClassifyExitCode(87));
    }

    /// <summary>每一種狀態都對應到一個 i18n 鍵，UI 不必自己列舉狀態。</summary>
    [Fact]
    public void 每個服務狀態都有對應的文案鍵()
    {
        Assert.Equal("Settings.AgentServiceRunning", AgentServicePlan.StatusKey(AgentServiceState.Running));
        Assert.Equal("Settings.AgentServiceStopped", AgentServicePlan.StatusKey(AgentServiceState.Stopped));
        Assert.Equal("Settings.AgentServiceNotInstalled", AgentServicePlan.StatusKey(AgentServiceState.NotFound));
        Assert.Equal("Settings.AgentServiceUnknown", AgentServicePlan.StatusKey(AgentServiceState.Unknown));
        Assert.Equal("Settings.AgentServiceUnknown", AgentServicePlan.StatusKey(AgentServiceState.Pending));
    }
}
