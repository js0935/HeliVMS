using HeliVMS.Devices.Pongee;
using HeliVMS.Storage;

namespace HeliVMS.Alarms;

/// <summary>
/// 把 <c>io_ports</c> 的 DO 埠映射到門禁控制器的某道門（§88）：
/// 綁定寫在 <c>io_ports.terminal_token</c>＝<c>access-door:{id}</c>。
/// <para>
/// 規則引擎只看埠；綁了這個前綴的埠就送 <c>&lt;06&gt;DOaa</c>（走 §85 的開門服務），
/// 其餘照舊由 <see cref="RoutingIoOutputWriter"/> 分流到 Modbus 或攝影機繼電器。
/// </para>
/// </summary>
public sealed class PongeeIoOutputWriter : IIoOutputWriter
{
    /// <summary>綁定前綴：<c>access-door:12</c>＝開 <c>access_doors.id=12</c> 那道門。</summary>
    public const string TokenPrefix = "access-door:";

    private readonly IoPortRepository _ports;
    private readonly Func<long, CancellationToken, Task<PongeeDoorOpenResult>> _openDoor;
    private readonly Action<string>? _onFailure;
    private readonly Func<long, int?>? _doorOpenSeconds;

    public PongeeIoOutputWriter(
        IoPortRepository ports,
        Func<long, CancellationToken, Task<PongeeDoorOpenResult>> openDoor,
        Action<string>? onFailure = null,
        Func<long, int?>? doorOpenSeconds = null)
    {
        _ports = ports;
        _openDoor = openDoor;
        _onFailure = onFailure;
        _doorOpenSeconds = doorOpenSeconds;
    }

    /// <summary>
    /// 這個 DO 埠若綁了門禁（<c>access-door:{id}</c>），回傳該門的開門時間（秒）；不是門禁埠或查不到回 <c>null</c>。
    /// 規則引擎用它當「規則沒設 output_seconds 時的脈衝秒數」（§147）。
    /// </summary>
    public int? OpenSecondsFor(long outputPortId)
    {
        var port = _ports.Get(outputPortId);
        return TryParseDoorId(port?.TerminalToken, out var doorId) ? _doorOpenSeconds?.Invoke(doorId) : null;
    }

    /// <summary>最近一次輸出失敗的原因（診斷用）。</summary>
    public string? LastError { get; private set; }

    /// <summary>組出綁定到某道門的 terminal_token。</summary>
    public static string TokenFor(long accessDoorId) => $"{TokenPrefix}{accessDoorId}";

    /// <summary>從 terminal_token 解析出門的 id；不是門禁綁定就回 false。</summary>
    public static bool TryParseDoorId(string? token, out long doorId)
    {
        doorId = 0;
        if (string.IsNullOrWhiteSpace(token))
        {
            return false;
        }

        var trimmed = token.Trim();
        if (!trimmed.StartsWith(TokenPrefix, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return long.TryParse(trimmed[TokenPrefix.Length..], out doorId) && doorId > 0;
    }

    /// <inheritdoc />
    public async Task WriteAsync(long outputPortId, bool logicalOn, CancellationToken cancellationToken = default)
    {
        var port = _ports.Get(outputPortId);
        if (port is null)
        {
            Fail($"找不到輸出埠 {outputPortId}。");
            return;
        }

        if (port.Kind != IoPortKind.Do)
        {
            Fail($"埠 {outputPortId} 不是 DO 埠，不能拿來開門。");
            return;
        }

        if (!TryParseDoorId(port.TerminalToken, out var doorId))
        {
            Fail($"埠 {outputPortId} 沒有綁定門禁（terminal_token 應為 access-door:{{id}}）。");
            return;
        }

        // 開門是脈衝：規則放開（logicalOn=false）不該再送一次命令。
        if (!logicalOn)
        {
            return;
        }

        try
        {
            var result = await _openDoor(doorId, cancellationToken).ConfigureAwait(false);
            if (!result.Opened)
            {
                Fail($"門 {doorId} 開門失敗：{result.Outcome} {result.Message}");
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            Fail($"門 {doorId} 開門例外：{ex.Message}");
        }
    }

    private void Fail(string reason)
    {
        LastError = reason;
        _onFailure?.Invoke(reason);
    }
}
