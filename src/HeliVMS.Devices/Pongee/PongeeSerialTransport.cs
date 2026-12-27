namespace HeliVMS.Devices.Pongee;

/// <summary>
/// Pongee 控制器的序列埠傳輸（RS-232／RS-422／RS-485，§239）。
///
/// <para>
/// 與 <see cref="PongeeTcpTransport"/> 同一個 <see cref="IPongeeTransport"/> 介面（一問一答、
/// 回傳已去掉 CR LF 的一行），差別只在底層是 COM 埠：
/// </para>
/// <list type="bullet">
/// <item><b>RS-232</b>：點對點直連，送命令、等回應。</item>
/// <item><b>RS-422</b>：經 PCP832-X 多卡機，開埠後要先開通道 <c>&lt;06&gt;A0n&lt;CR&gt;</c>（A00–A15），
/// 之後才送命令；通道號由站號推得（<see cref="PongeeSerialSettings.Rs422Channel"/>）。</item>
/// <item><b>RS-485</b>：半雙工，送出前切到發送、送出後切回接收（<see cref="IPongeeSerialPort.SetDirection"/>）。</item>
/// </list>
/// <para>
/// 逾時與任何例外都直接關埠（連線狀態未知時留著用只會讓下一筆問答對到上一筆的回應），下一次自動重開。
/// 讀取是迴圈直到截止時間，所以「分次讀」（一次只來幾個位元組）不會被當成逾時。
/// </para>
/// </summary>
public sealed class PongeeSerialTransport : IPongeeTransport
{
    private readonly PongeeSerialSettings _settings;
    private readonly Func<IPongeeSerialPort> _portFactory;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private IPongeeSerialPort? _port;
    private bool _channelOpened;
    private bool _disposed;

    /// <summary>RS-422 開通道的等待上限（開通道只是轉接器回應，不該等太久）。</summary>
    public static readonly TimeSpan ChannelOpenTimeout = TimeSpan.FromSeconds(3);

    public PongeeSerialTransport(PongeeSerialSettings settings, Func<IPongeeSerialPort>? portFactory = null)
    {
        ArgumentNullException.ThrowIfNull(settings);
        settings.Validate();
        _settings = settings;
        _portFactory = portFactory ?? (() =>
        {
            if (!OperatingSystem.IsWindows())
            {
                throw new PlatformNotSupportedException("序列埠傳輸（Win32 COM 埠）僅支援 Windows。");
            }

            return new Win32SerialPort(settings);
        });
    }

    /// <inheritdoc />
    public Task<string> ExchangeAsync(byte[] request, TimeSpan timeout, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (timeout <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(timeout), timeout, "逾時必須大於 0。");
        }

        ObjectDisposedException.ThrowIf(_disposed, this);
        return Task.Run(() => ExchangeCore(request, timeout, cancellationToken), cancellationToken);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Reset();
    }

    private string ExchangeCore(byte[] request, TimeSpan timeout, CancellationToken cancellationToken)
    {
        _gate.Wait(cancellationToken);
        try
        {
            var deadline = DateTime.UtcNow + timeout;
            EnsureOpen(cancellationToken);
            if (_settings.IsRs422 && !_channelOpened)
            {
                OpenRs422Channel(cancellationToken);
            }

            _port!.DiscardInput();
            if (_settings.IsRs485)
            {
                _port.SetDirection(true);
            }

            try
            {
                _port.Write(request);
            }
            finally
            {
                if (_settings.IsRs485)
                {
                    _port.SetDirection(false);
                }
            }

            var reader = new PongeeResponseReader();
            var buffer = new byte[512];
            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var read = _port.Read(buffer, 0, buffer.Length);
                if (read > 0)
                {
                    var lines = reader.Append(buffer.AsSpan(0, read));
                    if (lines.Count > 0)
                    {
                        return lines[0];
                    }
                }

                if (DateTime.UtcNow >= deadline)
                {
                    Reset();
                    throw new TimeoutException($"Pongee 控制器在 {timeout.TotalMilliseconds:0} 毫秒內沒有回應。");
                }
            }
        }
        catch (TimeoutException)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            Reset();
            throw;
        }
        catch (Exception)
        {
            Reset();
            throw;
        }
        finally
        {
            _gate.Release();
        }
    }

    private void EnsureOpen(CancellationToken cancellationToken)
    {
        if (_port is { IsOpen: true })
        {
            return;
        }

        Reset();
        var port = _portFactory();
        port.Open();
        _port = port;
        _channelOpened = false;
        cancellationToken.ThrowIfCancellationRequested();
    }

    /// <summary>
    /// RS-422 多卡機（PCP832-X）開通道：<c>&lt;06&gt;A0n&lt;CR&gt;</c>，n＝通道號 00–15。
    /// 回應同樣是 <c>&lt;06&gt;A0n&lt;CR&gt;</c>；等不到就把埠關掉並丟逾時（下一輪重開會再開一次通道）。
    /// </summary>
    private void OpenRs422Channel(CancellationToken cancellationToken)
    {
        var channel = _settings.Rs422Channel.ToString("00", System.Globalization.CultureInfo.InvariantCulture);
        var request = new byte[6];
        request[0] = 0x06;
        request[1] = (byte)'A';
        request[2] = (byte)'0';
        request[3] = (byte)channel[0];
        request[4] = (byte)channel[1];
        request[5] = 0x0D;

        _port!.DiscardInput();
        if (_settings.IsRs485)
        {
            _port.SetDirection(true);
        }

        try
        {
            _port.Write(request);
        }
        finally
        {
            if (_settings.IsRs485)
            {
                _port.SetDirection(false);
            }
        }

        // 開通道的回應是 <06>A0n<CR>（只有 CR，沒有 LF；SDK §8），所以不能等 CRLF，
        // 看到 CR 就算完成。
        var deadline = DateTime.UtcNow + ChannelOpenTimeout;
        var buffer = new byte[64];
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var read = _port.Read(buffer, 0, buffer.Length);
            if (read > 0 && buffer.AsSpan(0, read).IndexOf((byte)0x0D) >= 0)
            {
                _channelOpened = true;
                return;
            }

            if (DateTime.UtcNow >= deadline)
            {
                Reset();
                throw new TimeoutException($"RS-422 通道 {channel} 開啟沒有回應（{ChannelOpenTimeout.TotalSeconds:0} 秒）。");
            }
        }
    }

    private void Reset()
    {
        try
        {
            _port?.Dispose();
        }
        catch (Exception)
        {
            // 關埠失敗不影響下一輪重開。
        }

        _port = null;
        _channelOpened = false;
    }
}
