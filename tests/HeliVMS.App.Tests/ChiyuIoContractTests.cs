namespace HeliVMS.App.Tests;

/// <summary>CHIYU HTTP IO 在桌面宿主與監視器的接線契約。</summary>
public sealed class ChiyuIoContractTests
{
    [Fact]
    public void CHIYU裝置由HTTP傳輸接入監視器()
    {
        var host = SourceContract.Read("src/HeliVMS.App/Services/IoMonitorHost.cs");
        Assert.Contains("chiyu_http", host);
        Assert.Contains("new ChiyuIoTransport(", host);
        Assert.Contains("transport: transport", host);

        var monitor = SourceContract.Read("src/HeliVMS.Alarms/IoDeviceMonitor.cs");
        Assert.Contains("IIoTransport? transport = null", monitor);
        Assert.Contains("_transport.WriteSingleCoilAsync(", monitor);
        Assert.Contains("_transport.ReadDiscreteInputsAsync(", monitor);

        var profile = SourceContract.Read("src/HeliVMS.Shared/IoModuleProfile.cs");
        Assert.Contains("chiyu_cyt133sc", profile);
        Assert.Contains("chiyu_bf1010", profile);
        Assert.Contains("chiyu_http", profile);
    }
}
