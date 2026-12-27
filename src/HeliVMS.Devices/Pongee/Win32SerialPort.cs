using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace HeliVMS.Devices.Pongee;

/// <summary>
/// Windows 序列埠（Win32 <c>CreateFile</c>／<c>SetCommState</c>／<c>ReadFile</c>／<c>WriteFile</c>）（§239）。
///
/// <para>
/// 為什麼不用 <c>System.IO.Ports</c>：那是一個要另外還原的 NuGet 套件，本專案以
/// <c>--locked-mode</c> 建置（見 Directory.Build.props），加套件等於多一個離線／CI 相依；
/// 而這裡只需要「開埠、設定 DCB、讀、寫、切方向」五件事，Win32 的 DCB 結構固定 28 位元組、
/// 欄位順序由 <c>winbase.h</c> 定死，直接 P/Invoke 反而少一層版本相依。
/// </para>
/// <para>
/// 讀取刻意設成「立刻返回目前可用的位元組」（<c>ReadIntervalTimeout = MAXDWORD</c>、
/// <c>ReadTotalTimeoutConstant = 0</c>）：逾時由 <see cref="PongeeSerialTransport"/> 的截止時間決定，
/// 這樣分次讀、RS-485 方向切換與 RS-422 開通道都能在同一個迴圈裡處理。
/// </para>
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class Win32SerialPort : IPongeeSerialPort
{
    private const uint GenericRead = 0x80000000;
    private const uint GenericWrite = 0x40000000;
    private const uint OpenExisting = 3;
    private const uint PurgeRxClear = 0x0008;
    private const uint PurgeTxClear = 0x0004;
    private const uint PurgeTxAbort = 0x0001;

    private const byte Noparity = 0;
    private const byte OddParity = 1;
    private const byte EvenParity = 2;

    private const byte OneStopBit = 0;
    private const byte TwoStopBits = 2;

    private readonly PongeeSerialSettings _settings;
    private IntPtr _handle = InvalidHandleValue;
    private bool _transmitting;

    public Win32SerialPort(PongeeSerialSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        settings.Validate();
        _settings = settings;
    }

    public bool IsOpen => _handle != InvalidHandleValue;

    /// <summary>RS-485 方向腳：真硬體由 USB-RS485 轉接器自動切，或由外部 hook 控制；這裡記狀態供診斷與測試。</summary>
    public bool IsTransmitting => _transmitting;

    /// <summary>方向切換的可注入 hook（真實硬體若需要 GPIO／RTS 控制，由此接上）。</summary>
    public Action<bool>? DirectionHook { get; set; }

    public void Open()
    {
        if (IsOpen)
        {
            return;
        }

        var path = @"\\.\" + _settings.PortName;
        var handle = CreateFile(path, GenericRead | GenericWrite, 0, IntPtr.Zero, OpenExisting, 0, IntPtr.Zero);
        if (handle == InvalidHandleValue)
        {
            throw new IOException($"無法開啟序列埠 {_settings.PortName}（Win32 錯誤 {Marshal.GetLastWin32Error()}）。");
        }

        try
        {
            Configure(handle);
        }
        catch
        {
            CloseHandle(handle);
            throw;
        }

        _handle = handle;
    }

    public void DiscardInput()
    {
        EnsureOpen();
        PurgeComm(_handle, PurgeRxClear | PurgeTxClear | PurgeTxAbort);
    }

    public void Write(byte[] buffer)
    {
        ArgumentNullException.ThrowIfNull(buffer);
        EnsureOpen();
        if (!WriteFile(_handle, buffer, (uint)buffer.Length, out var written, IntPtr.Zero) || written != buffer.Length)
        {
            throw new IOException($"寫入序列埠 {_settings.PortName} 失敗（Win32 錯誤 {Marshal.GetLastWin32Error()}）。");
        }
    }

    public int Read(byte[] buffer, int offset, int count)
    {
        ArgumentNullException.ThrowIfNull(buffer);
        EnsureOpen();
        if (count <= 0)
        {
            return 0;
        }

        var slice = new byte[count];
        if (!ReadFile(_handle, slice, (uint)count, out var read, IntPtr.Zero))
        {
            throw new IOException($"讀取序列埠 {_settings.PortName} 失敗（Win32 錯誤 {Marshal.GetLastWin32Error()}）。");
        }

        if (read == 0)
        {
            return 0;
        }

        Array.Copy(slice, 0, buffer, offset, (int)read);
        return (int)read;
    }

    public void SetDirection(bool transmit)
    {
        if (_transmitting == transmit)
        {
            return;
        }

        _transmitting = transmit;
        DirectionHook?.Invoke(transmit);
    }

    public void Dispose()
    {
        if (_handle != InvalidHandleValue)
        {
            CloseHandle(_handle);
            _handle = InvalidHandleValue;
        }
    }

    private void EnsureOpen()
    {
        if (!IsOpen)
        {
            throw new InvalidOperationException($"序列埠 {_settings.PortName} 尚未開啟。");
        }
    }

    private void Configure(IntPtr handle)
    {
        var dcb = new Dcb
        {
            DcbLength = (uint)Marshal.SizeOf<Dcb>(),
            BaudRate = (uint)_settings.BaudRate,
            Flags = 0x0001 /* fBinary */ | 0x1000 /* fRtsControl = RTS_CONTROL_ENABLE */,
            ByteSize = (byte)_settings.DataBits,
            Parity = (_settings.Parity ?? "N").ToUpperInvariant() switch
            {
                "O" => OddParity,
                "E" => EvenParity,
                _ => Noparity,
            },
            StopBits = _settings.StopBits == 2 ? TwoStopBits : OneStopBit,
        };
        if (dcb.Parity != Noparity)
        {
            dcb.Flags |= 0x0002; // fParity
        }

        if (!SetCommState(handle, ref dcb))
        {
            throw new IOException($"設定序列埠 {_settings.PortName} 參數失敗（Win32 錯誤 {Marshal.GetLastWin32Error()}）。");
        }

        var timeouts = new CommTimeouts
        {
            ReadIntervalTimeout = uint.MaxValue,
            ReadTotalTimeoutMultiplier = uint.MaxValue,
            ReadTotalTimeoutConstant = 0,
            WriteTotalTimeoutMultiplier = 0,
            WriteTotalTimeoutConstant = 2000,
        };
        if (!SetCommTimeouts(handle, ref timeouts))
        {
            throw new IOException($"設定序列埠 {_settings.PortName} 逾時失敗（Win32 錯誤 {Marshal.GetLastWin32Error()}）。");
        }
    }

    private static readonly IntPtr InvalidHandleValue = new(-1);

    [StructLayout(LayoutKind.Sequential)]
    private struct Dcb
    {
        public uint DcbLength;

        public uint BaudRate;

        public uint Flags;

        public ushort Reserved;

        public ushort XonLim;

        public ushort XoffLim;

        public byte ByteSize;

        public byte Parity;

        public byte StopBits;

        public byte XonChar;

        public byte XoffChar;

        public byte ErrorChar;

        public byte EofChar;

        public byte EvtChar;

        public ushort Reserved1;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct CommTimeouts
    {
        public uint ReadIntervalTimeout;

        public uint ReadTotalTimeoutMultiplier;

        public uint ReadTotalTimeoutConstant;

        public uint WriteTotalTimeoutMultiplier;

        public uint WriteTotalTimeoutConstant;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateFile(
        string fileName,
        uint desiredAccess,
        uint shareMode,
        IntPtr securityAttributes,
        uint creationDisposition,
        uint flagsAndAttributes,
        IntPtr templateFile);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(IntPtr handle);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetCommState(IntPtr handle, ref Dcb dcb);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetCommTimeouts(IntPtr handle, ref CommTimeouts timeouts);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PurgeComm(IntPtr handle, uint flags);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ReadFile(IntPtr handle, [Out] byte[] buffer, uint toRead, out uint read, IntPtr overlapped);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool WriteFile(IntPtr handle, byte[] buffer, uint toWrite, out uint written, IntPtr overlapped);
}
