using System.Net;
using System.Xml.Linq;
using HeliVMS.Devices.Onvif;

namespace HeliVMS.Devices.Tests;

/// <summary>
/// OnvifDeviceService 剩餘分支（§296）：認證模式建構、快照／能力探測取消、
/// 系統時間失敗容忍、SOAP 解析與 HTTP 狀態文案、串流 URI 例外與位址正規化、
/// PTZ NodeToken 被拒重試、DeviceIO 回退、HTTP 認證／時鐘偏差／逾時重試。
/// </summary>
[Collection(OnvifPtzCacheCollection.Name)]
public sealed class OnvifDeviceServiceAuthRetryTests
{
    private const string DeviceXAddr = "http://192.168.1.64/onvif/device_service";
    private const string DigestChallenge =
        "Digest realm=\"IPC-Camera\", nonce=\"abc123\", qop=\"auth\", algorithm=MD5, opaque=\"op\"";

    private static readonly OnvifClientOptions NoRetry =
        OnvifClientOptions.Default with { RetryCount = 0, RetryDelay = TimeSpan.Zero };

    public OnvifDeviceServiceAuthRetryTests()
    {
        OnvifDeviceService.ResetPtzCapabilityCacheForTests();
    }

    private static string SoapBody(XElement content) => new XDocument(
        new XElement(
            OnvifDeviceService.Env + "Envelope",
            new XElement(OnvifDeviceService.Env + "Body", content)))
        .ToString(SaveOptions.DisableFormatting);

    [Fact]
    public void 建構子認證模式與遙測重置()
    {
        OnvifDeviceService.ResetHttpClientTelemetryForTests();
        using var handler = new ScriptedHandler((_, _) => OnvifTestHttp.Soap(OnvifTestHttp.DeviceInfoXml));

        using var none = new OnvifDeviceService(
            DeviceXAddr, "admin", "secret", handler,
            OnvifClientOptions.Default with { AuthMode = OnvifAuthMode.None });
        Assert.Equal("None", none.CreateCapabilityDiagnosticsSnapshot().WsSecurityMode);

        using var text = new OnvifDeviceService(
            DeviceXAddr, "admin", "secret", handler,
            OnvifClientOptions.Default with { AuthMode = OnvifAuthMode.WsSecurityText });
        Assert.Equal("PasswordText", text.CreateCapabilityDiagnosticsSnapshot().WsSecurityMode);

        using var digest = new OnvifDeviceService(DeviceXAddr, "admin", "secret", handler, NoRetry);
        Assert.Equal("PasswordDigest", digest.CreateCapabilityDiagnosticsSnapshot().WsSecurityMode);

        using var anonymous = new OnvifDeviceService(DeviceXAddr, null, null, handler, NoRetry);
        Assert.Equal("None", anonymous.CreateCapabilityDiagnosticsSnapshot().WsSecurityMode);

        Assert.True(OnvifDeviceService.HttpClientCreatedCount >= 4);
        OnvifDeviceService.ResetHttpClientTelemetryForTests();
        Assert.Equal(0, OnvifDeviceService.HttpClientCreatedCount);
    }

    [Fact]
    public async Task 系統時間失敗回null與SOAP解析錯誤文案()
    {
        var handler = new ScriptedHandler((_, _) => OnvifTestHttp.Status(HttpStatusCode.InternalServerError));
        using var service = new OnvifDeviceService(DeviceXAddr, "admin", "secret", handler, NoRetry);
        Assert.Null(await service.GetSystemDateTimeUtcAsync());

        var empty = Assert.Throws<OnvifException>(() =>
            OnvifDeviceService.ParseSoapResponse(string.Empty, HttpStatusCode.OK));
        Assert.Equal(OnvifErrorCode.BadResponse, empty.Code);
        Assert.Contains("回應為空", empty.Message, StringComparison.Ordinal);

        var noBody = Assert.Throws<OnvifException>(() =>
            OnvifDeviceService.ParseSoapResponse(
                "<s:Envelope xmlns:s=\"http://www.w3.org/2003/05/soap-envelope\"/>",
                HttpStatusCode.OK));
        Assert.Contains("不含 SOAP Body", noBody.Message, StringComparison.Ordinal);

        var timeout408 = Assert.Throws<OnvifException>(() =>
            OnvifDeviceService.ParseSoapResponse(string.Empty, HttpStatusCode.RequestTimeout));
        Assert.Contains("408", timeout408.Message, StringComparison.Ordinal);

        var timeout504 = Assert.Throws<OnvifException>(() =>
            OnvifDeviceService.ParseSoapResponse(string.Empty, HttpStatusCode.GatewayTimeout));
        Assert.Contains("504", timeout504.Message, StringComparison.Ordinal);

        var tooMany = Assert.Throws<OnvifException>(() =>
            OnvifDeviceService.ParseSoapResponse("<x/>", (HttpStatusCode)429));
        Assert.Contains("429", tooMany.Message, StringComparison.Ordinal);

        var (body, fault) = OnvifDeviceService.ParseSoapResponse(
            OnvifTestHttp.Soap11Fault("ter:NotAuthorized"),
            HttpStatusCode.OK);
        Assert.NotNull(fault);
        Assert.Equal("Body", body.Name.LocalName);
    }

    [Fact]
    public async Task 快照與能力探測遇到取消會重拋()
    {
        using var handler = new ScriptedHandler((_, _) => OnvifTestHttp.Soap(OnvifTestHttp.DeviceInfoXml));
        using var service = new OnvifDeviceService(DeviceXAddr, "admin", "secret", handler, NoRetry);
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => service.ProbeCapabilityDiagnosticsAsync(cts.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => service.GetSnapshotUriAsync("profile-1", cts.Token));
    }

    [Fact]
    public async Task 串流URI例外回null與相對位址原樣保留()
    {
        var faultHandler = new ScriptedHandler((_, body) =>
            body.Contains("GetCapabilities", StringComparison.Ordinal)
                ? OnvifTestHttp.Soap(OnvifTestHttp.Capabilities(("Media", "http://192.168.1.64/onvif/Media")))
                : body.Contains("GetProfiles", StringComparison.Ordinal)
                    ? OnvifTestHttp.Soap(OnvifTestHttp.Profiles(("p1", "主碼流", 1920, 1080, "H264", "vs1")))
                    : OnvifTestHttp.Soap(OnvifTestHttp.Fault("ter:ActionNotSupported")));
        using var faultService = new OnvifDeviceService(DeviceXAddr, "admin", "secret", faultHandler, NoRetry);
        var profiles = await faultService.GetProfilesAsync();
        Assert.Single(profiles);
        Assert.Equal(string.Empty, profiles[0].StreamUri);

        var relativeHandler = new ScriptedHandler((_, body) =>
            body.Contains("GetCapabilities", StringComparison.Ordinal)
                ? OnvifTestHttp.Soap(OnvifTestHttp.Capabilities(("Media", "http://192.168.1.64/onvif/Media")))
                : OnvifTestHttp.Soap(OnvifTestHttp.StreamUri("relative/stream")));
        using var relativeService = new OnvifDeviceService(DeviceXAddr, "admin", "secret", relativeHandler, NoRetry);
        Assert.Equal("relative/stream", await relativeService.GetStreamUriAsync("p1"));

        using var budgetHandler = new DelayedStreamUriHandler();
        var budgetOptions = OnvifClientOptions.Default with
        {
            RetryCount = 0,
            RetryDelay = TimeSpan.Zero,
            StreamUriBudget = TimeSpan.FromMilliseconds(20),
        };
        using var budgetService = new OnvifDeviceService(DeviceXAddr, "admin", "secret", budgetHandler, budgetOptions);
        var budgetProfiles = await budgetService.GetProfilesAsync();
        Assert.Single(budgetProfiles);
        Assert.Equal(string.Empty, budgetProfiles[0].StreamUri);
    }

    [Fact]
    public async Task PTZ的NodeToken被拒後重試且空白Profile不帶NodeToken()
    {
        var handler = new ScriptedHandler((_, body) =>
        {
            if (body.Contains("GetCapabilities", StringComparison.Ordinal))
            {
                return OnvifTestHttp.Soap(OnvifTestHttp.Capabilities(
                    ("Media", "http://192.168.1.64/onvif/Media"),
                    ("PTZ", "http://192.168.1.64/onvif/ptz")));
            }

            if (body.Contains("GetProfiles", StringComparison.Ordinal))
            {
                return OnvifTestHttp.Soap(OnvifTestHttp.ProfilesWithPtzNode("p1", "node1"));
            }

            if (body.Contains("GetStreamUri", StringComparison.Ordinal))
            {
                return OnvifTestHttp.Soap(OnvifTestHttp.StreamUri("rtsp://192.168.1.64/s"));
            }

            if (body.Contains("GetNodes", StringComparison.Ordinal))
            {
                return OnvifTestHttp.Soap(SoapBody(new XElement(OnvifDeviceService.Tptz + "GetNodesResponse")));
            }

            if (body.Contains("GetStatus", StringComparison.Ordinal))
            {
                if (body.Contains("NodeToken", StringComparison.Ordinal))
                {
                    return OnvifTestHttp.Soap(OnvifTestHttp.Fault("ter:Namespace", "不支援 NodeToken"));
                }

                return OnvifTestHttp.Soap(SoapBody(new XElement(
                    OnvifDeviceService.Tptz + "GetStatusResponse",
                    new XElement(
                        OnvifDeviceService.Tptz + "PTZStatus",
                        new XElement(
                            OnvifDeviceService.Ts + "Position",
                            new XElement(
                                OnvifDeviceService.Ts + "PanTilt",
                                new XAttribute("x", "NaN"),
                                new XAttribute("y", "bad")),
                            new XElement(OnvifDeviceService.Ts + "Zoom", new XAttribute("x", "0.5")))))));
            }

            return OnvifTestHttp.Soap(OnvifTestHttp.DeviceInfoXml);
        });

        using var service = new OnvifDeviceService(DeviceXAddr, "admin", "secret", handler, NoRetry);
        _ = await service.GetProfilesAsync();
        var status = await service.GetPtzStatusAsync("p1");
        Assert.Equal(0, status.Pan);
        Assert.Equal(0, status.Tilt);
        Assert.Equal(0.5, status.Zoom);

        var statusRequests = handler.Requests
            .Where(r => r.Body.Contains("GetStatus", StringComparison.Ordinal))
            .ToList();
        Assert.Contains("NodeToken", statusRequests[0].Body);
        Assert.DoesNotContain("NodeToken", statusRequests[1].Body);

        _ = await service.GetPtzStatusAsync(string.Empty);
        Assert.Equal(3, handler.Requests.Count(r => r.Body.Contains("GetStatus", StringComparison.Ordinal)));
        Assert.DoesNotContain(
            "NodeToken",
            handler.Requests.Last(r => r.Body.Contains("GetStatus", StringComparison.Ordinal)).Body);
    }

    [Fact]
    public async Task 繼電器在Device服務不支援時回退DeviceIO()
    {
        var handler = new ScriptedHandler((request, body) =>
        {
            if (body.Contains("GetCapabilities", StringComparison.Ordinal))
            {
                return OnvifTestHttp.Soap(OnvifTestHttp.Capabilities(
                    ("DeviceIO", "http://192.168.1.64/onvif/deviceIO")));
            }

            var isIo = request.RequestUri!.AbsoluteUri.Contains("deviceIO", StringComparison.OrdinalIgnoreCase);
            if (body.Contains("GetRelayOutputs", StringComparison.Ordinal))
            {
                return isIo
                    ? OnvifTestHttp.Soap(OnvifTestHttp.RelayOutputs(("Relay_1", "Monostable")))
                    : OnvifTestHttp.Soap(OnvifTestHttp.Fault("ter:ActionNotSupported"));
            }

            if (body.Contains("SetRelayOutputState", StringComparison.Ordinal))
            {
                return isIo
                    ? OnvifTestHttp.Soap(SoapBody(new XElement(OnvifDeviceService.Tmd + "SetRelayOutputStateResponse")))
                    : OnvifTestHttp.Soap(OnvifTestHttp.Fault("ter:ActionNotSupported"));
            }

            return OnvifTestHttp.Soap(OnvifTestHttp.DeviceInfoXml);
        });

        using var service = new OnvifDeviceService(DeviceXAddr, null, null, handler, NoRetry);
        var outputs = await service.GetRelayOutputsAsync();
        var output = Assert.Single(outputs);
        Assert.Equal("Relay_1", output.Token);
        Assert.Equal("Monostable", output.Mode);

        await service.SetRelayOutputStateAsync("Relay_1", true);
        Assert.Equal("http://192.168.1.64/onvif/deviceIO", service.IoXAddr);
        Assert.Contains(handler.Requests, r => r.Url.Contains("deviceIO", StringComparison.OrdinalIgnoreCase)
            && r.Body.Contains("SetRelayOutputState", StringComparison.Ordinal));
    }

    [Fact]
    public async Task HTTP認證與時鐘偏差及逾時重試分支()
    {
        // 同一 Digest 挑戰重複出現：第一次切換認證、第二次不再重試。
        var digestHandler = new ScriptedHandler((_, _) =>
            OnvifTestHttp.Status(HttpStatusCode.Unauthorized, "<html>denied</html>", DigestChallenge));
        using var digestService = new OnvifDeviceService(DeviceXAddr, "admin", "wrong", digestHandler, NoRetry);
        var first = await Assert.ThrowsAsync<OnvifException>(() => digestService.GetInfoAsync());
        Assert.Equal(OnvifErrorCode.Unauthorized, first.Code);
        var second = await Assert.ThrowsAsync<OnvifException>(() => digestService.GetInfoAsync());
        Assert.Equal(OnvifErrorCode.Unauthorized, second.Code);
        Assert.Equal(3, digestHandler.CallCount);

        // 非 Auto 模式不允許 HTTP 認證，也不降級為明碼。
        var fixedHandler = new ScriptedHandler((_, _) =>
            OnvifTestHttp.Soap(OnvifTestHttp.Fault("ter:NotAuthorized", "認證失敗")));
        var fixedOptions = OnvifClientOptions.Default with
        {
            AuthMode = OnvifAuthMode.WsSecurityDigest,
            RetryCount = 0,
            RetryDelay = TimeSpan.Zero,
        };
        using var fixedService = new OnvifDeviceService(DeviceXAddr, "admin", "secret", fixedHandler, fixedOptions);
        var fixedError = await Assert.ThrowsAsync<OnvifException>(() => fixedService.GetInfoAsync());
        Assert.Equal(OnvifErrorCode.Unauthorized, fixedError.Code);

        // 時鐘查詢缺少 UTCDateTime：偏差量測失敗，不重試。
        var missingUtcHandler = new ScriptedHandler((_, body) =>
            body.Contains("GetSystemDateAndTime", StringComparison.Ordinal)
                ? OnvifTestHttp.Soap(OnvifTestHttp.DeviceInfoXml)
                : OnvifTestHttp.Soap(OnvifTestHttp.Fault("ter:NotAuthorized", "認證失敗")));
        using var missingUtcService = new OnvifDeviceService(DeviceXAddr, "admin", "secret", missingUtcHandler, fixedOptions);
        var missingError = await Assert.ThrowsAsync<OnvifException>(() => missingUtcService.GetInfoAsync());
        Assert.Equal(OnvifErrorCode.Unauthorized, missingError.Code);
        Assert.Contains(missingUtcHandler.Requests, r => r.Body.Contains("GetSystemDateAndTime", StringComparison.Ordinal));

        // 時鐘偏差小於 1 分鐘：不校正，交由後續流程。
        var smallSkewHandler = new ScriptedHandler((_, body) =>
            body.Contains("GetSystemDateAndTime", StringComparison.Ordinal)
                ? OnvifTestHttp.Soap(OnvifTestHttp.SystemDateAndTime(DateTimeOffset.UtcNow))
                : OnvifTestHttp.Soap(OnvifTestHttp.Fault("ter:NotAuthorized", "認證失敗")));
        using var smallSkewService = new OnvifDeviceService(DeviceXAddr, "admin", "secret", smallSkewHandler, fixedOptions);
        var smallError = await Assert.ThrowsAsync<OnvifException>(() => smallSkewService.GetInfoAsync());
        Assert.Equal(OnvifErrorCode.Unauthorized, smallError.Code);

        // 時鐘量測期間取消：OperationCanceledException 必須重拋。
        using var cts = new CancellationTokenSource();
        var call = 0;
        var cancelHandler = new ScriptedHandler((_, _) =>
        {
            call++;
            if (call == 1)
            {
                return OnvifTestHttp.Soap(OnvifTestHttp.Fault("ter:NotAuthorized", "認證失敗"));
            }

            cts.Cancel();
            throw new OperationCanceledException(cts.Token);
        });
        using var cancelService = new OnvifDeviceService(DeviceXAddr, "admin", "secret", cancelHandler, fixedOptions);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => cancelService.GetInfoAsync(cts.Token));

        // 請求本身逾時（非呼叫端取消）：先重試一次，再以 Timeout 結束。
        var timeoutHandler = new ScriptedHandler((_, _) => throw new TaskCanceledException("模擬逾時"));
        var retryOptions = OnvifClientOptions.Default with { RetryCount = 1, RetryDelay = TimeSpan.Zero };
        using var timeoutService = new OnvifDeviceService(DeviceXAddr, "admin", "secret", timeoutHandler, retryOptions);
        var timeoutError = await Assert.ThrowsAsync<OnvifException>(() => timeoutService.GetInfoAsync());
        Assert.Equal(OnvifErrorCode.Timeout, timeoutError.Code);
        Assert.Contains("逾時", timeoutError.Message, StringComparison.Ordinal);
        Assert.Equal(2, timeoutHandler.CallCount);
    }

    [Fact]
    public async Task 能力已解析時並行與後續呼叫直接返回()
    {
        var handler = new ScriptedHandler((_, body) =>
        {
            if (body.Contains("GetCapabilities", StringComparison.Ordinal))
            {
                Thread.Sleep(30);
                return OnvifTestHttp.Soap(OnvifTestHttp.Capabilities(
                    ("Imaging", "http://192.168.1.64/onvif/imaging"),
                    ("PTZ", "http://192.168.1.64/onvif/ptz"),
                    ("DeviceIO", "http://192.168.1.64/onvif/deviceIO")));
            }

            if (body.Contains("GetNodes", StringComparison.Ordinal))
            {
                return OnvifTestHttp.Soap(SoapBody(new XElement(OnvifDeviceService.Tptz + "GetNodesResponse")));
            }

            return OnvifTestHttp.Soap(OnvifTestHttp.DeviceInfoXml);
        });

        using var service = new OnvifDeviceService(DeviceXAddr, null, null, handler, NoRetry);
        await Task.WhenAll(service.EnsurePtzCapabilityAsync(), service.EnsurePtzCapabilityAsync());
        await service.EnsurePtzCapabilityAsync();
        Assert.True(service.HasPtz);

        await Task.WhenAll(service.EnsureImagingCapabilityAsync(), service.EnsureImagingCapabilityAsync());
        await service.EnsureImagingCapabilityAsync();
        Assert.True(service.HasImaging);

        await Task.WhenAll(service.EnsureIoCapabilityAsync(), service.EnsureIoCapabilityAsync());
        await service.EnsureIoCapabilityAsync();
        Assert.True(service.HasIo);
    }

    private sealed class DelayedStreamUriHandler : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            var body = request.Content is null
                ? string.Empty
                : await request.Content.ReadAsStringAsync(cancellationToken);
            if (body.Contains("GetCapabilities", StringComparison.Ordinal))
            {
                return OnvifTestHttp.Soap(OnvifTestHttp.Capabilities(("Media", "http://192.168.1.64/onvif/Media")));
            }

            if (body.Contains("GetProfiles", StringComparison.Ordinal))
            {
                return OnvifTestHttp.Soap(OnvifTestHttp.Profiles(("p1", "主碼流", 1920, 1080, "H264", "vs1")));
            }

            if (body.Contains("GetStreamUri", StringComparison.Ordinal))
            {
                await Task.Delay(200, cancellationToken);
                return OnvifTestHttp.Soap(OnvifTestHttp.StreamUri("rtsp://192.168.1.64/live"));
            }

            return OnvifTestHttp.Soap(OnvifTestHttp.DeviceInfoXml);
        }
    }
}
