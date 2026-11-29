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
}
