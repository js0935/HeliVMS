namespace HeliVMS.Shared;

/// <summary>Windows 服務（<c>HeliVMS.Agent</c>）目前的狀態（<c>sc query</c> 的 STATE 換算）。</summary>
public enum AgentServiceState
{
    /// <summary>查不到或輸出讀不懂（<c>sc</c> 不在 PATH、權限不足、非 Windows）。</summary>
    Unknown = 0,

    /// <summary>尚未安裝（<c>sc</c> 回 1060）。</summary>
    NotFound = 1,

    /// <summary>已停止（桌面在錄影）。</summary>
    Stopped = 2,

    /// <summary>執行中（服務在錄影；優先序高於桌面）。</summary>
    Running = 3,

    /// <summary>啟動中／停止中／暫停中（狀態未定，稍後再查）。</summary>
    Pending = 4,
}

/// <summary><c>sc.exe</c> 失敗時最常見的幾種原因（依退出碼換算）。</summary>
public enum AgentServiceFailure
{
    None = 0,
    AccessDenied = 1,
    AlreadyExists = 2,
    NotInstalled = 3,
    NotRunning = 4,
    Unknown = 5,

    /// <summary>使用者在 UAC 視窗按了「否」（<c>ERROR_CANCELLED</c>＝1223）：不是失敗，是取消。</summary>
    Cancelled = 6,

    /// <summary>服務已經在執行中（<c>ERROR_SERVICE_ALREADY_RUNNING</c>＝1056）：不是失敗。</summary>
    AlreadyRunning = 7,
}

/// <summary>
/// Windows 服務（<c>HeliVMS.Agent</c>）的安裝／卸載／啟停命令與輸出解析（2-2；純 BCL，不執行任何東西）。
/// </summary>
/// <remarks>
/// <para>
/// 桌面 App 與背景服務共用同一個資料庫與錄影根目錄，錄影由 <c>RecordingOwnershipCoordinator</c>
/// 的單列租約仲裁（服務優先序 2 會搶下桌面 1）：<b>「切換誰錄」就是啟動／停止服務</b>，
/// 不是另一個設定開關。所以這一層只需要四條命令與一個狀態查詢。
/// </para>
/// <para>
/// 為什麼命令要放進純函式：<c>sc.exe</c> 的語法有兩個只能靠字面守住的坑——
/// <c>binPath=</c> 與 <c>start=</c> 後面的<b>空白是語法的一部分</b>（少了它 sc 會回
/// 「The option name is invalid」），以及路徑含空白時必須是一個被引號包住的參數。
/// 用 <c>ProcessStartInfo.ArgumentList</c> 逐項傳（`"binPath="`、路徑、`"start="`、`"auto"`）
/// 剛好同時滿足兩者，所以這裡回的是「參數清單」而不是一行字串。
/// </para>
/// </remarks>
public static class AgentServicePlan
{
    /// <summary>服務名稱（<c>sc</c> 與 <c>UseWindowsService()</c> 預設讀的服務名）。</summary>
    public const string ServiceName = "HeliVMS.Agent";

    /// <summary>服務顯示名稱。</summary>
    public const string DisplayName = "HeliVMS Agent";

    /// <summary>服務說明（事件檢視簿與 <c>sc qc</c> 看得到）。</summary>
    public const string Description = "HeliVMS background recording agent (single recording owner lease).";

    /// <summary><c>sc create</c> 的參數：自動啟動、指向給定的執行檔。</summary>
    /// <param name="exePath">服務執行檔（<c>HeliVMS.Agent.exe</c>）的完整路徑。</param>
    public static IReadOnlyList<string> InstallArgs(string exePath)
    {
        if (string.IsNullOrWhiteSpace(exePath))
        {
            throw new ArgumentException("服務執行檔路徑不可為空白。", nameof(exePath));
        }

        return ["create", ServiceName, "binPath=", exePath, "start=", "auto", "DisplayName=", DisplayName];
    }

    /// <summary>服務說明（<c>sc description</c>；安裝後另外設，與 <c>create</c> 分開是 sc 的語法）。</summary>
    public static IReadOnlyList<string> DescribeArgs() => ["description", ServiceName, Description];

    /// <summary><c>sc delete</c> 的參數。</summary>
    public static IReadOnlyList<string> UninstallArgs() => ["delete", ServiceName];

    /// <summary><c>sc start</c> 的參數（服務啟動後會搶下桌面持有的租約 → 改由服務錄影）。</summary>
    public static IReadOnlyList<string> StartArgs() => ["start", ServiceName];

    /// <summary><c>sc stop</c> 的參數（服務停止後租約過期，桌面下一輪調和就會接管 → 改由桌面錄影）。</summary>
    public static IReadOnlyList<string> StopArgs() => ["stop", ServiceName];

    /// <summary><c>sc query</c> 的參數。</summary>
    public static IReadOnlyList<string> QueryArgs() => ["query", ServiceName];

    /// <summary><c>sc qc</c> 的參數（查服務設定，讀出 <c>BINARY_PATH_NAME</c>）。</summary>
    public static IReadOnlyList<string> ConfigArgs() => ["qc", ServiceName];

    /// <summary>
    /// 解析 <c>sc qc HeliVMS.Agent</c> 的輸出，取出 <c>BINARY_PATH_NAME</c>（服務執行檔路徑）；讀不到回 <c>null</c>。
    /// 路徑可能被引號包住（含空白時 <c>sc</c> 會加引號），一併去掉。
    /// </summary>
    /// <param name="output">標準輸出（可為 null）。</param>
    public static string? ParseBinaryPath(string? output)
    {
        if (string.IsNullOrWhiteSpace(output))
        {
            return null;
        }

        foreach (var line in output.Split('\n'))
        {
            var trimmed = line.Trim();
            if (!trimmed.StartsWith("BINARY_PATH_NAME", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var colon = trimmed.IndexOf(':');
            if (colon < 0)
            {
                continue;
            }

            var path = trimmed[(colon + 1)..].Trim().Trim('"').Trim();
            return path.Length == 0 ? null : path;
        }

        return null;
    }

    /// <summary>
    /// 已安裝服務的執行檔與目前程式附的 Agent 是否不同（例如服務還指到舊目錄的副本、換過發佈位置）。
    /// 任一路徑為空時回 <c>false</c>（無從比較，不誤報）。
    /// </summary>
    public static bool IsDifferentExecutable(string? installedPath, string? expectedPath)
    {
        if (string.IsNullOrWhiteSpace(installedPath) || string.IsNullOrWhiteSpace(expectedPath))
        {
            return false;
        }

        return !string.Equals(
            installedPath.Trim().Trim('"'),
            expectedPath.Trim().Trim('"'),
            StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// 解析 <c>sc query HeliVMS.Agent</c> 的輸出（中英文 Windows 都適用：只看 <c>STATE</c> 後面的數字）。
    /// </summary>
    /// <param name="output">標準輸出（可為 null）。</param>
    /// <param name="exitCode">退出碼；1060＝服務不存在。</param>
    public static AgentServiceState ParseQuery(string? output, int exitCode)
    {
        if (exitCode == 1060 || (output is not null && output.Contains("1060", StringComparison.Ordinal)))
        {
            return AgentServiceState.NotFound;
        }

        if (string.IsNullOrWhiteSpace(output))
        {
            return AgentServiceState.Unknown;
        }

        // 狀態碼是 STATE 那一行冒號後的第一個整數：
        // 1 STOPPED、2 START_PENDING、3 STOP_PENDING、4 RUNNING、5 CONTINUE_PENDING、
        // 6 PAUSE_PENDING、7 PAUSED。只看數字，不看英文狀態字（中文 Windows 會翻）。
        foreach (var line in output.Split('\n'))
        {
            var trimmed = line.Trim();
            if (!trimmed.StartsWith("STATE", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var colon = trimmed.IndexOf(':');
            if (colon < 0)
            {
                continue;
            }

            var rest = trimmed[(colon + 1)..].TrimStart();
            var digits = new string(rest.TakeWhile(char.IsDigit).ToArray());
            if (!int.TryParse(digits, out var code))
            {
                return AgentServiceState.Unknown;
            }

            return code switch
            {
                1 => AgentServiceState.Stopped,
                4 => AgentServiceState.Running,
                2 or 3 or 5 or 6 or 7 => AgentServiceState.Pending,
                _ => AgentServiceState.Unknown,
            };
        }

        return AgentServiceState.Unknown;
    }

    /// <summary>依 <c>sc.exe</c> 退出碼換算最常見的失敗原因（成功＝<see cref="AgentServiceFailure.None"/>）。</summary>
    public static AgentServiceFailure ClassifyExitCode(int exitCode) => exitCode switch
    {
        0 => AgentServiceFailure.None,
        5 => AgentServiceFailure.AccessDenied,      // ERROR_ACCESS_DENIED：非管理員
        1073 => AgentServiceFailure.AlreadyExists,  // ERROR_SERVICE_EXISTS
        1060 => AgentServiceFailure.NotInstalled,   // ERROR_SERVICE_DOES_NOT_EXIST
        1062 => AgentServiceFailure.NotRunning,     // ERROR_SERVICE_NOT_ACTIVE
        1056 => AgentServiceFailure.AlreadyRunning, // ERROR_SERVICE_ALREADY_RUNNING：再按一次「啟動」
        1223 => AgentServiceFailure.Cancelled,      // ERROR_CANCELLED：UAC 按了「否」
        _ => AgentServiceFailure.Unknown,
    };

    /// <summary>狀態的人類可讀鍵（i18n）：讓 UI 不必自己列舉 <see cref="AgentServiceState"/>。</summary>
    public static string StatusKey(AgentServiceState state) => state switch
    {
        AgentServiceState.Running => "Settings.AgentServiceRunning",
        AgentServiceState.Stopped => "Settings.AgentServiceStopped",
        AgentServiceState.NotFound => "Settings.AgentServiceNotInstalled",
        _ => "Settings.AgentServiceUnknown",
    };
}
