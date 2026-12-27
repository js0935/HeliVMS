using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace HeliVMS.Shared;

/// <summary>
/// 清掉沒有父行程的 ffmpeg／ffprobe（前一個行程被硬砍時留下的孤兒）。
/// </summary>
/// <remarks>
/// <para>
/// 不能「按名字全殺」：桌面 App 與 <c>HeliVMS.Agent</c> 服務各自有自己的 ffmpeg。服務錄影中
/// 開啟桌面或關閉桌面時把服務的 ffmpeg 一起砍掉，服務的錄影會斷段（現場 2026-12-16）。
/// 這裡只砍兩種：父行程已經不存在的（真正的孤兒），以及父行程就是本行程的（自己的子行程）。
/// 父行程還活著的（服務正在錄的、另一個行程正在用的）一律不動。
/// </para>
/// <para>
/// 服務被 SCM 逾時終止或程式被硬砍時，子行程不會跟著死；新行程啟動時呼叫這支把它們收掉，
/// 否則它們會繼續寫 <c>.tmp</c>、繼續佔磁碟（現場 2026-12-16：服務停止後留下 13 個孤兒）。
/// </para>
/// </remarks>
public static class OrphanProcessCleanup
{
    /// <summary>
    /// 這個子行程該不該被清掉（純函式，供測試）。
    /// </summary>
    /// <param name="parentPid">子行程的父 PID（Toolhelp32 的 <c>th32ParentProcessID</c>）。</param>
    /// <param name="currentPid">本行程 PID。</param>
    /// <param name="alivePids">目前還活著的 PID 集合。</param>
    public static bool ShouldKill(int parentPid, int currentPid, IReadOnlySet<int> alivePids)
    {
        ArgumentNullException.ThrowIfNull(alivePids);

        // 自己的直接子行程：本行程要結束了（啟動時不可能有），收掉。
        if (parentPid == currentPid)
        {
            return true;
        }

        // 父行程已經不存在（或 PID 0）＝孤兒。
        return parentPid <= 0 || !alivePids.Contains(parentPid);
    }

    /// <summary>
    /// 清掉 <paramref name="names"/>（例如 <c>ffmpeg</c>／<c>ffprobe</c>）裡父行程已不存在的孤兒；
    /// 父行程還活著的（服務錄影中的、其他行程正在用的）一律不動。
    /// </summary>
    /// <returns>實際終止的行程數。</returns>
    public static int KillOrphans(params string[] names)
    {
        if (names is null || names.Length == 0 || !OperatingSystem.IsWindows())
        {
            return 0;
        }

        var wanted = NormalizeNames(names);
        if (wanted.Count == 0)
        {
            return 0;
        }

        var entries = Snapshot()
            .Select(e => (e.Pid, e.ParentPid, e.Name))
            .ToList();
        if (entries.Count == 0)
        {
            return 0;
        }

        return KillOrphansFromSnapshot(
            entries,
            Environment.ProcessId,
            wanted,
            static pid =>
            {
                using var process = Process.GetProcessById(pid);
                process.Kill(entireProcessTree: true);
            });
    }

    /// <summary>
    /// 孤兒清掃的核心（可注入行程快照與終止動作，供測試）：只砍名稱在 <paramref name="wantedNames"/> 內、
    /// 且 <see cref="ShouldKill"/> 判為該砍的行程；終止失敗（行程已結束、權限不足）不影響其他行程。
    /// </summary>
    /// <param name="entries">行程快照（PID、父 PID、執行檔名）。</param>
    /// <param name="currentPid">本行程 PID。</param>
    /// <param name="wantedNames">要比對的行程名稱（已去掉目錄與副檔名）。</param>
    /// <param name="kill">實際終止一個行程的動作。</param>
    /// <returns>實際終止的行程數。</returns>
    public static int KillOrphansFromSnapshot(
        IReadOnlyList<(int Pid, int ParentPid, string Name)> entries,
        int currentPid,
        IReadOnlyCollection<string> wantedNames,
        Action<int> kill)
    {
        ArgumentNullException.ThrowIfNull(entries);
        ArgumentNullException.ThrowIfNull(wantedNames);
        ArgumentNullException.ThrowIfNull(kill);

        var alive = entries.Select(e => e.Pid).ToHashSet();
        var killed = 0;
        foreach (var entry in entries)
        {
            if (entry.Pid == currentPid || !wantedNames.Contains(Path.GetFileNameWithoutExtension(entry.Name)))
            {
                continue;
            }

            if (!ShouldKill(entry.ParentPid, currentPid, alive))
            {
                continue;
            }

            try
            {
                kill(entry.Pid);
                killed++;
            }
            catch (Exception)
            {
                // 行程在列舉與砍殺之間自己結束，或權限不足（別人的行程）：不影響其他行程。
            }
        }

        return killed;
    }

    /// <summary>把呼叫端給的名稱正規化成「去目錄、去副檔名、不分大小寫」的集合。</summary>
    public static HashSet<string> NormalizeNames(IEnumerable<string>? names)
        => new(
            (names ?? [])
                .Where(n => !string.IsNullOrWhiteSpace(n))
                .Select(n => Path.GetFileNameWithoutExtension(n.Trim())),
            StringComparer.OrdinalIgnoreCase);

    private readonly record struct ProcessEntry(int Pid, int ParentPid, string Name);

    [SupportedOSPlatform("windows")]
    private static List<ProcessEntry> Snapshot()
    {
        var list = new List<ProcessEntry>();
        var snapshot = CreateToolhelp32Snapshot(Th32csSnapProcess, 0);
        if (snapshot == InvalidHandleValue)
        {
            return list;
        }

        try
        {
            var entry = new ProcessEntry32 { Size = (uint)Marshal.SizeOf<ProcessEntry32>() };
            if (!Process32FirstW(snapshot, ref entry))
            {
                return list;
            }

            do
            {
                list.Add(new ProcessEntry((int)entry.ProcessId, (int)entry.ParentProcessId, entry.ExeFile ?? string.Empty));
                entry.Size = (uint)Marshal.SizeOf<ProcessEntry32>();
            }
            while (Process32NextW(snapshot, ref entry));
        }
        finally
        {
            CloseHandle(snapshot);
        }

        return list;
    }

    private const uint Th32csSnapProcess = 0x00000002;
    private static readonly IntPtr InvalidHandleValue = new(-1);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ProcessEntry32
    {
        public uint Size;
        public uint Usage;
        public uint ProcessId;
        public IntPtr DefaultHeapId;
        public uint ModuleId;
        public uint Threads;
        public uint ParentProcessId;
        public int BasePriority;
        public uint Flags;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
        public string ExeFile;
    }

    [SupportedOSPlatform("windows")]
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr CreateToolhelp32Snapshot(uint flags, uint processId);

    [SupportedOSPlatform("windows")]
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool Process32FirstW(IntPtr snapshot, ref ProcessEntry32 entry);

    [SupportedOSPlatform("windows")]
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool Process32NextW(IntPtr snapshot, ref ProcessEntry32 entry);

    [SupportedOSPlatform("windows")]
    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(IntPtr handle);
}
