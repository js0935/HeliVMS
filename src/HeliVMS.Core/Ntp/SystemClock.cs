using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace HeliVMS.Core.Ntp;

/// <summary>
/// 校正 Windows 系統時鐘（M305 起放在此，供桌面與 <c>HeliVMS.Agent</c> 服務共用；校時引擎搭配 <see cref="NtpClient"/>）。
///
/// <para>
/// 錄影時間戳一律取系統 UTC 牆鐘，所以「NTP 對時」若不真的調整系統時間，對證據時序就沒有意義。
/// 但 <c>SetSystemTime</c> 需要 <c>SeSystemtimePrivilege</c>，一般使用者權杖預設沒有這個權限，
/// 因此這裡是盡力而為：得不到權限時回傳失敗與原因（通常是需要以系統管理員身分執行），
/// 由呼叫端決定是顯示偏移量、或改用有權限的服務代為校時，而不是靜默地什麼都沒發生。
/// </para>
/// <para>
/// 用 UTC 的 <c>SetSystemTime</c>（不是設定本地時間的 <c>SetLocalTime</c>）：本程式內部時序全部是 UTC。
/// </para>
/// </summary>
[SupportedOSPlatform("windows")]
public static class SystemClock
{
    private const uint TokenAdjustPrivileges = 0x0020;
    private const uint TokenQuery = 0x0008;
    private const uint SePrivilegeEnabled = 0x0002;
    private const string SeSystemtimePrivilege = "SeSystemtimePrivilege";

    /// <summary>把系統 UTC 時間設為 <paramref name="utc"/>；失敗時回傳 false 並帶出原因。</summary>
    public static bool TrySetUtcNow(DateTime utc, out string? error)
    {
        error = null;
        try
        {
            // 權杖預設「持有但停用」此權限，必須先啟用；取得權限失敗就讓 SetSystemTime 回報真正原因。
            EnablePrivilege(SeSystemtimePrivilege);

            var st = ToSystemTime(utc);
            if (!SetSystemTime(ref st))
            {
                error = new Win32Exception(Marshal.GetLastWin32Error()).Message;
                return false;
            }

            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    private static void EnablePrivilege(string name)
    {
        if (!OpenProcessToken(GetCurrentProcess(), TokenAdjustPrivileges | TokenQuery, out var token))
        {
            return;
        }

        try
        {
            if (!LookupPrivilegeValue(null, name, out var luid))
            {
                return;
            }

            var tp = new TokenPrivileges
            {
                PrivilegeCount = 1,
                Privileges = new LuidAndAttributes { Luid = luid, Attributes = SePrivilegeEnabled },
            };
            AdjustTokenPrivileges(token, false, ref tp, 0, IntPtr.Zero, IntPtr.Zero);
        }
        finally
        {
            CloseHandle(token);
        }
    }

    /// <summary>
    /// 把 UTC 時間轉成 Win32 <c>SYSTEMTIME</c>。
    /// </summary>
    /// <remarks>
    /// 欄位順序與 Windows 定義逐位元組相同：<c>wYear, wMonth, wDayOfWeek, wDay, wHour, wMinute,
    /// wSecond, wMilliseconds</c>（16 位元組）。這裡少任何一個欄位（曾經漏掉 <c>Day</c>）都會讓
    /// <see cref="SetSystemTime"/> 收到整排位移的欄位：時鐘被設成錯的時間，或直接回「參數錯誤」。
    /// </remarks>
    public static SystemTime ToSystemTime(DateTime utc) => new()
    {
        Year = (ushort)utc.Year,
        Month = (ushort)utc.Month,
        DayOfWeek = (ushort)utc.DayOfWeek,
        Day = (ushort)utc.Day,
        Hour = (ushort)utc.Hour,
        Minute = (ushort)utc.Minute,
        Second = (ushort)utc.Second,
        Milliseconds = (ushort)utc.Millisecond,
    };

    /// <summary>Win32 <c>SYSTEMTIME</c>（UTC 用；16 位元組，欄位順序與 Windows 相同）。</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct SystemTime
    {
        /// <summary>年（1601–30827）。</summary>
        public ushort Year;

        /// <summary>月（1–12）。</summary>
        public ushort Month;

        /// <summary>星期（0＝星期日）。</summary>
        public ushort DayOfWeek;

        /// <summary>日（1–31）。</summary>
        public ushort Day;

        /// <summary>時（0–23）。</summary>
        public ushort Hour;

        /// <summary>分（0–59）。</summary>
        public ushort Minute;

        /// <summary>秒（0–59）。</summary>
        public ushort Second;

        /// <summary>毫秒（0–999）。</summary>
        public ushort Milliseconds;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Luid
    {
        public uint LowPart;
        public int HighPart;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct LuidAndAttributes
    {
        public Luid Luid;
        public uint Attributes;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct TokenPrivileges
    {
        public uint PrivilegeCount;
        public LuidAndAttributes Privileges;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetSystemTime(ref SystemTime time);

    [DllImport("kernel32.dll")]
    private static extern IntPtr GetCurrentProcess();

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(IntPtr handle);

    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool OpenProcessToken(IntPtr process, uint desiredAccess, out IntPtr token);

    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool LookupPrivilegeValue(string? system, string name, out Luid luid);

    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AdjustTokenPrivileges(
        IntPtr token,
        [MarshalAs(UnmanagedType.Bool)] bool disableAll,
        ref TokenPrivileges newState,
        uint bufferLength,
        IntPtr previousState,
        IntPtr returnLength);
}
