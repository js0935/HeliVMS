namespace HeliVMS.Recording.Tests;

/// <summary>
/// §29 服務端事件偵測的接線契約：Agent 要註冊 <c>DetectionWorker</c>，worker 只挑 Event 模式的頻道、
/// 用 <c>MotionEventEngine</c> 產生事件，並在事件寫入後呼叫 <c>RecordingScheduler.RegisterEvent</c>
/// ——少了最後這一行，Event 模式在服務接管錄影時一段都不會錄。
/// </summary>
public sealed class AgentDetectionContractTests
{
    private const string ProgramCode = "src/HeliVMS.Agent/Program.cs";
    private const string WorkerCode = "src/HeliVMS.Agent/DetectionWorker.cs";

    private static string Read(string relative)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "HeliVMS.slnx")))
        {
            dir = dir.Parent;
        }

        Assert.NotNull(dir);
        return File.ReadAllText(Path.Combine(dir!.FullName, relative));
    }

    [Fact]
    public void Agent會註冊事件偵測背景服務()
    {
        var program = Read(ProgramCode);
        Assert.Matches(@"(?m)^\s*services\.AddHostedService\(sp => sp\.GetRequiredService<DetectionWorker>\(\)\);", program);
        Assert.Contains("Path.Combine(dataRoot, \"snapshots\")", program);
    }

    [Fact]
    public void 服務端偵測只挑事件模式頻道並用移動偵測引擎()
    {
        var worker = Read(WorkerCode);

        Assert.Contains("EventDetectionPlan.ChannelsToWatch(channels)", worker);
        Assert.Contains("new MotionEventEngine(channel.Id, new AlarmEventRepository(_store), _snapshotsRoot)", worker);
        Assert.Contains("new RtspClient(url, hwAccel: ReadHwAccel())", worker);
        Assert.Contains("SetDecodeWidthAsync(DecodeWidth)", worker);
    }

    [Fact]
    public void 服務端偵測事件寫入後會通知錄影排程器開錄()
    {
        var worker = Read(WorkerCode);

        Assert.Contains("engine.EventInserted +=", worker);
        Assert.Contains("_scheduler.RegisterEvent(channel.Id, record.StartUtc);", worker);
        // 事件要送進偵測引擎（經節流），否則引擎永遠看不到影格。
        Assert.Contains("engine.OnFrame(frame);", worker);
    }
}
