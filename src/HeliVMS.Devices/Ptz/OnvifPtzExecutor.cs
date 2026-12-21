using HeliVMS.Devices.Onvif;

namespace HeliVMS.Devices.Ptz;

/// <summary>
/// M70 <see cref="IPtzExecutor"/> 之 ONVIF 實作（M71）——把巡航的「預設點名稱」解析成 ONVIF
/// PresetToken（GET Presets，惰性快取）再 GotoPreset。名稱不存在→throw。
/// </summary>
public sealed class OnvifPtzExecutor : IPtzExecutor
{
    private readonly OnvifDeviceService _device;
    private readonly string _profileToken;
    private Dictionary<string, string>? _nameToToken;

    public OnvifPtzExecutor(OnvifDeviceService device, string profileToken)
    {
        _device = device;
        _profileToken = profileToken;
    }

    public async Task GotoPresetAsync(string presetName, CancellationToken ct = default)
    {
        await _device.EnsurePtzCapabilityAsync(ct);
        if (!_device.HasPtz)
        {
            throw new InvalidOperationException("裝置不支援 PTZ（未取得 PTZ 服務位址）");
        }

        _nameToToken ??= (await _device.GetPtzPresetsAsync(_profileToken, ct))
            .ToDictionary(p => p.Name, p => p.Token, StringComparer.Ordinal);

        if (!_nameToToken.TryGetValue(presetName, out var token))
        {
            throw new InvalidOperationException($"PTZ 預設點「{presetName}」不存在於裝置");
        }

        await _device.GotoPtzPresetAsync(_profileToken, token, ct);
    }

    /// <summary>
    /// 軌跡巡航（§26）：ONVIF <c>ContinuousMove</c> → 等 <paramref name="duration"/> →
    /// <c>Stop</c>（<c>finally</c> 裡停，取消或例外都不會讓攝影機一直轉）。
    /// </summary>
    /// <remarks>
    /// 不支援 PTZ 的裝置與 <see cref="GotoPresetAsync"/> 同一條守門（丟例外，由巡航主機
    /// 記失敗並重試）。停止一律走 <c>StopPtzAsync</c>：ContinuousMove 是速度命令，
    /// 沒有後續 Stop 相機會一直動。
    /// </remarks>
    public async Task ContinuousMoveAsync(PatrolMove move, TimeSpan duration, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(move);
        if (!move.IsValid)
        {
            throw new ArgumentException("軌跡巡航的速度向量不合法（各軸 -1～1 且至少一軸非 0）。", nameof(move));
        }

        if (duration <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(duration), "軌跡巡航的移動秒數必須大於 0。");
        }

        await _device.EnsurePtzCapabilityAsync(ct);
        if (!_device.HasPtz)
        {
            throw new InvalidOperationException("裝置不支援 PTZ（未取得 PTZ 服務位址）");
        }

        try
        {
            await _device.ContinuousMoveAsync(_profileToken, move.Pan, move.Tilt, move.Zoom, ct);
            await Task.Delay(duration, ct);
        }
        finally
        {
            await _device.StopPtzAsync(_profileToken, CancellationToken.None);
        }
    }
}