using HeliVMS.Devices.Onvif;

namespace HeliVMS.Devices.Tests;

public class OnvifKnownDevicesTests
{
    private static DiscoveredDevice Device(string xAddr) => new()
    {
        EndpointAddress = $"urn:uuid:{Guid.NewGuid():D}",
        XAddrs = [xAddr],
    };

    [Fact]
    public void 設備IP與頻道位址都能認出已存在主機並帶出名稱()
    {
        var lookup = OnvifKnownDevices.BuildLookup([
            ("192.168.1.64", "Front Door"),
            ("192.168.1.65", "Channel 2"),
        ]);

        Assert.True(OnvifKnownDevices.IsKnown(lookup, Device("http://192.168.1.64/onvif/device_service")));
        Assert.Equal("Front Door", OnvifKnownDevices.KnownLabel(lookup, Device("http://192.168.1.64/onvif/device_service")));
        Assert.Equal("Channel 2", OnvifKnownDevices.KnownLabel(lookup, Device("http://192.168.1.65/onvif/device_service")));
        Assert.False(OnvifKnownDevices.IsKnown(lookup, Device("http://192.168.1.66/onvif/device_service")));
    }

    [Fact]
    public void 主機比對忽略埠號與前後空白()
    {
        var known = OnvifKnownDevices.BuildLookup([(" 192.168.1.64 ", "Cam"), ("cam01.local", "B")]);

        Assert.True(OnvifKnownDevices.IsKnown(known, Device("http://192.168.1.64:8000/onvif/device_service")));
        Assert.True(OnvifKnownDevices.IsKnown(known, Device("http://cam01.local/onvif/device_service")));
    }

    [Fact]
    public void 空白或無效主機不會被當成已知()
    {
        var known = OnvifKnownDevices.BuildLookup([("", "x"), ("   ", "y"), (null, "z")]);

        Assert.Empty(known);
        Assert.False(OnvifKnownDevices.IsKnown(known, Device("http://192.168.1.64/onvif/device_service")));
    }

    [Fact]
    public void 從RTSP位址擷取主機()
    {
        Assert.Equal("192.168.1.65", OnvifKnownDevices.HostOf("rtsp://admin:pass@192.168.1.65:554/Streaming/Channels/101"));
        Assert.Null(OnvifKnownDevices.HostOf("admin:pass"));
        Assert.Null(OnvifKnownDevices.HostOf(null));
    }

    /// <summary>
    /// 既有主機集合由「設備 IP」與「頻道 RTSP 位址」兩邊組出來，空值與無法解析者略過，
    /// 且大小寫不敏感（<c>CAM-01</c> 與 <c>cam-01</c> 是同一台）。
    /// </summary>
    [Fact]
    public void 既有主機集合由設備IP與RTSP位址組出並略過無效值()
    {
        var hosts = OnvifKnownDevices.Build(
            deviceIps: ["192.168.1.10", " 192.168.1.11 ", null, "   ", "CAM-01"],
            rtspUrls: [
                "rtsp://admin:pw@192.168.1.12:554/Streaming/Channels/101",
                "not a url",
                null,
                "   ",
            ]);

        Assert.Equal(4, hosts.Count);
        Assert.Contains("192.168.1.10", hosts);
        Assert.Contains("192.168.1.11", hosts);
        Assert.Contains("192.168.1.12", hosts);
        Assert.Contains("cam-01", hosts);
        Assert.DoesNotContain("not a url", hosts);
    }

    [Fact]
    public void 既有主機集合是空的也不影響比對()
    {
        var hosts = OnvifKnownDevices.Build([], []);

        Assert.Empty(hosts);
        Assert.False(OnvifKnownDevices.IsKnown(
            hosts.ToDictionary(h => h, h => h),
            Device("http://192.168.1.64/onvif/device_service")));
    }

}
