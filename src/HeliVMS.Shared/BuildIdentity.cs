using System.Diagnostics;
using System.Globalization;
using System.Reflection;

namespace HeliVMS.Shared;

/// <summary>
/// 這個行程的身分：版本、建置時刻、啟動時刻。
/// </summary>
/// <remarks>
/// <para>
/// 為什麼需要它：磁碟上的發行檔會<b>默默變舊</b>，而它的行為看起來完全一樣。實測
/// （2026-11-06）發布目錄裡那一份落後 main 十一輪；直接執行它只是「再開一次」，
/// 單一實例喚醒的氣泡不會亮（那條路徑只有<b>第二次</b>啟動才會走到），所以沒有任何
/// 東西告訴操作員「你的更新沒有生效」。桌面版因此把建置時刻寫進系統匣提示
/// （<c>Main.TrayTooltipBuilt</c>）與喚醒氣泡；<b>遠端主機沒有系統匣</b>，
/// 只能靠一條線路命令問（NEMO 的 <c>HELIVMS_BUILD</c>，見
/// <c>HeliVMS.Qctek.Nemo.QctekCommandHandler</c>）。
/// </para>
/// <para>
/// 建置時刻取自<b>進入點組件自己的檔案時間</b>，不是組譯版本：版本在同一條
/// <c>Directory.Build.props</c> 下永遠是 <c>0.1.0</c>，十幾個內容完全不同的建置
/// 都一樣，拿它握手等於每次都回答「沒變」。版本仍然要回，因為它回答的是另一個問題
/// （「這台機器有沒有被換成別的產品線」）。
/// </para>
/// </remarks>
public static class BuildIdentity
{
    /// <summary>讀不到時間時的字面（不猜、也不寫成 1970）。</summary>
    public const string UnknownTime = "-";

    /// <summary>產品版本（與桌面 App／Web API 共用同一條 <c>Directory.Build.props</c>）。</summary>
    public static string Version { get; } = ResolveVersion();

    /// <summary>建置時刻（UTC）；讀不到時 <c>null</c>。</summary>
    public static DateTime? BuiltUtc { get; } = ResolveBuiltUtc();

    /// <summary>
    /// 這個行程的啟動時刻（UTC）；作業系統不給時 <c>null</c>。
    /// <para>
    /// 同一份建置可以被重開很多次（更新後、當掉後、排程重啟），所以「建置」與
    /// 「啟動」是兩個不同的問題：前者回答「換版了沒」，後者回答「這個記憶體裡的
    /// 是不是剛啟動的那一個」。
    /// </para>
    /// </summary>
    public static DateTime? StartedUtc { get; } = ResolveStartedUtc();

    /// <summary>單行、空白分隔的身分字串（版本 建置 啟動）；線路與日誌共用同一份格式。</summary>
    public static string Describe() => $"{Version} {FormatUtc(BuiltUtc)} {FormatUtc(StartedUtc)}";

    /// <summary>
    /// 建置時刻的在地顯示（<c>MM-dd HH:mm</c>）；讀不到回 <c>null</c>。
    /// <para>
    /// 系統匣提示與喚醒氣泡用它；遠端主機沒有系統匣，改用 <see cref="Describe"/> 走線路。
    /// 兩種呈現都從 <see cref="BuiltUtc"/> 出來，才不會出現「系統匣說 11-06、握手說 11-12」。
    /// </para>
    /// </summary>
    public static string? BuiltLabel =>
        BuiltUtc?.ToLocalTime().ToString("MM-dd HH:mm", CultureInfo.InvariantCulture);

    /// <summary>UTC 時刻的線路格式（<c>yyyy-MM-ddTHH:mm:ssZ</c>）；<c>null</c> 寫成 <see cref="UnknownTime"/>。</summary>
    public static string FormatUtc(DateTime? value)
        => value is null
            ? UnknownTime
            : value.Value.ToUniversalTime()
                .ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);

    private static string ResolveVersion()
    {
        // 刻意取共享組件自己的版本而不是進入點組件的：同一次建置裡每一顆都是
        // Directory.Build.props 的版本，而測試宿主（testhost）的版本是 .NET 的，
        // 取進入點會讓同一份程式在不同宿主下回報不同的產品版本。
        var version = typeof(BuildIdentity).Assembly.GetName().Version;
        return version?.ToString(3) ?? "0.0.0";
    }

    private static DateTime? ResolveBuiltUtc()
    {
        // 進入點組件優先：`dotnet run` 時 ProcessPath 是 dotnet.exe（時間是 SDK 的），
        // 而單檔發行時 Location 是空字串、ProcessPath 才是那個 exe。
        var path = Assembly.GetEntryAssembly()?.Location;
        if (string.IsNullOrEmpty(path))
        {
            path = Environment.ProcessPath;
        }

        if (string.IsNullOrEmpty(path))
        {
            return null;
        }

        try
        {
            return File.Exists(path) ? File.GetLastWriteTimeUtc(path) : null;
        }
        catch (Exception)
        {
            // 讀不到時間不是錯誤：身分是輔助資訊，任何一步失敗都只讓它變成「-」。
            return null;
        }
    }

    private static DateTime? ResolveStartedUtc()
    {
        try
        {
            return Process.GetCurrentProcess().StartTime.ToUniversalTime();
        }
        catch (Exception)
        {
            return null;
        }
    }
}
