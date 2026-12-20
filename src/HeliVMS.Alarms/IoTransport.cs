namespace HeliVMS.Alarms;

/// <summary>IO 模組的讀寫傳輸面：Modbus/TCP 與 CHIYU HTTP 共用。</summary>
public interface IIoTransport
{
    Task<IReadOnlyList<bool>> ReadDiscreteInputsAsync(
        byte unitId, ushort start, ushort count, CancellationToken ct = default);

    Task<IReadOnlyList<bool>> ReadCoilsAsync(
        byte unitId, ushort start, ushort count, CancellationToken ct = default);

    Task<bool> WriteSingleCoilAsync(
        byte unitId, ushort address, bool on, CancellationToken ct = default);
}

/// <summary>Modbus/TCP 傳輸轉接（既有 IModbusTcpClient 不動，讓測試可注入假 client）。</summary>
internal sealed class ModbusIoTransport(IModbusTcpClient client) : IIoTransport
{
    public Task<IReadOnlyList<bool>> ReadDiscreteInputsAsync(
        byte unitId, ushort start, ushort count, CancellationToken ct = default)
        => client.ReadDiscreteInputsAsync(unitId, start, count, ct);

    public Task<IReadOnlyList<bool>> ReadCoilsAsync(
        byte unitId, ushort start, ushort count, CancellationToken ct = default)
        => client.ReadCoilsAsync(unitId, start, count, ct);

    public Task<bool> WriteSingleCoilAsync(
        byte unitId, ushort address, bool on, CancellationToken ct = default)
        => client.WriteSingleCoilAsync(unitId, address, on, ct);
}

/// <summary>
/// CHIYU HTTP IO 模組（CYT-133SC／BF-1010）：GET `/query.php` 讀 `DI=…` 與 `DO=…`，
/// GET `/set_relay_N.php`／`/clear_relay_N.php` 寫 DO（N 為 1-based）。
/// </summary>
public sealed class ChiyuIoTransport : IIoTransport
{
    private static readonly HttpClient SharedHttp = new() { Timeout = TimeSpan.FromSeconds(3) };

    private readonly string _baseUrl;
    private readonly HttpClient _http;

    public ChiyuIoTransport(string host, int port, HttpClient? http = null)
    {
        _baseUrl = $"http://{host}:{port}";
        _http = http ?? SharedHttp;
    }

    public async Task<IReadOnlyList<bool>> ReadDiscreteInputsAsync(
        byte unitId, ushort start, ushort count, CancellationToken ct = default)
    {
        var (di, _) = await QueryAsync(ct).ConfigureAwait(false);
        return Slice(di, start, count);
    }

    public async Task<IReadOnlyList<bool>> ReadCoilsAsync(
        byte unitId, ushort start, ushort count, CancellationToken ct = default)
    {
        var (_, doBits) = await QueryAsync(ct).ConfigureAwait(false);
        return Slice(doBits, start, count);
    }

    public async Task<bool> WriteSingleCoilAsync(
        byte unitId, ushort address, bool on, CancellationToken ct = default)
    {
        var path = on ? $"/set_relay_{address + 1}.php" : $"/clear_relay_{address + 1}.php";
        using var response = await _http.GetAsync(_baseUrl + path, ct).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            throw new HttpRequestException($"CHIYU {path} 回應 {(int)response.StatusCode}");
        }

        return true;
    }

    /// <summary>解析 `/query.php` 回應：`DI=0,1,0` 與 `DO=1,0,0`（允許有無逗號、前後雜訊）。</summary>
    public static (IReadOnlyList<bool> Di, IReadOnlyList<bool> Do) ParseStatus(string body)
        => (ParseBits(Extract(body, "DI=")), ParseBits(Extract(body, "DO=")));

    private async Task<(IReadOnlyList<bool> Di, IReadOnlyList<bool> Do)> QueryAsync(CancellationToken ct)
    {
        using var response = await _http.GetAsync(_baseUrl + "/query.php", ct).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            throw new HttpRequestException($"CHIYU /query.php 回應 {(int)response.StatusCode}");
        }

        var body = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        return ParseStatus(body);
    }

    private static string Extract(string body, string key)
    {
        var index = body.IndexOf(key, StringComparison.OrdinalIgnoreCase);
        if (index < 0)
        {
            return string.Empty;
        }

        index += key.Length;
        var end = body.IndexOf('&', index);
        return end < 0 ? body[index..] : body[index..end];
    }

    private static IReadOnlyList<bool> ParseBits(string text)
    {
        var bits = new List<bool>();
        foreach (var ch in text)
        {
            if (ch is '0' or '1')
            {
                bits.Add(ch == '1');
            }
        }

        return bits;
    }

    private static IReadOnlyList<bool> Slice(IReadOnlyList<bool> bits, ushort start, ushort count)
    {
        var result = new bool[count];
        for (var i = 0; i < count; i++)
        {
            var index = start + i;
            result[i] = index < bits.Count && bits[index];
        }

        return result;
    }
}
