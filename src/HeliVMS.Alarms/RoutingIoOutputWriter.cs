using HeliVMS.Storage;

namespace HeliVMS.Alarms;

/// <summary>
/// 依接點來源路由 DO 輸出：<c>io_ports.io_channel_id</c> 有值 → Modbus 線圈；
/// 沒有 → 攝影機繼電器（ONVIF）。
/// </summary>
/// <remarks>
/// 接點統一登記在 <c>io_ports</c>，連動規則只看埠；實際打到哪種硬體由這裡決定。
/// 沒有路由時，Modbus 接點的輸出會被誤送到攝影機繼電器（或反之）——症狀是
/// 「規則觸發了，閘門不動」，而且日誌乾淨。
/// </remarks>
public sealed class RoutingIoOutputWriter : IIoOutputWriter
{
    private readonly IoPortRepository _ports;
    private readonly IIoOutputWriter _cameraWriter;
    private readonly IIoOutputWriter _modbusWriter;
    private readonly IIoOutputWriter? _accessWriter;

    public RoutingIoOutputWriter(
        IoPortRepository ports,
        IIoOutputWriter cameraWriter,
        IIoOutputWriter modbusWriter,
        IIoOutputWriter? accessWriter = null)
    {
        _ports = ports;
        _cameraWriter = cameraWriter;
        _modbusWriter = modbusWriter;
        _accessWriter = accessWriter;
    }

    /// <inheritdoc />
    public async Task WriteAsync(long outputPortId, bool logicalOn, CancellationToken cancellationToken = default)
    {
        var port = _ports.Get(outputPortId);
        // 門禁（§88）：綁了 access-door:{id} 的 DO 埠走門禁控制器，不是 Modbus 線圈也不是攝影機繼電器。
        if (_accessWriter is not null && PongeeIoOutputWriter.TryParseDoorId(port?.TerminalToken, out _))
        {
            await _accessWriter.WriteAsync(outputPortId, logicalOn, cancellationToken).ConfigureAwait(false);
            return;
        }

        if (port?.IoChannelId is not null)
        {
            await _modbusWriter.WriteAsync(outputPortId, logicalOn, cancellationToken).ConfigureAwait(false);
            return;
        }

        await _cameraWriter.WriteAsync(outputPortId, logicalOn, cancellationToken).ConfigureAwait(false);
    }
}
