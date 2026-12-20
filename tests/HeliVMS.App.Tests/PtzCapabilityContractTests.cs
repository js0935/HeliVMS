using HeliVMS.Storage;

namespace HeliVMS.App.Tests;

/// <summary>
/// PTZ 巡航／巡檢排程與動作序列的能力對照契約：巡航真的有執行主機，
/// PTZ 動作序列靠有序多動作＋延遲依序等待，文件與提示字串不誇大也不漏報。
/// </summary>
public sealed class PtzCapabilityContractTests
{
    private const string Main = "src/HeliVMS.App/MainWindow.xaml.cs";
    private const string Executor = "src/HeliVMS.Alarms/IoRuleExecutor.cs";
    private const string PatrolHost = "src/HeliVMS.App/Services/PatrolHostService.cs";

    [Fact]
    public void 巡航排程有執行主機並接到主視窗()
    {
        var main = SourceContract.Read(Main);
        Assert.Contains("_patrolHost = new PatrolHostService(_store);", main);
        Assert.Contains("_patrolHost.Start();", main);
        Assert.Contains("new PatrolWindow(_store!, _patrolHost)", main);

        var host = SourceContract.Read(PatrolHost);
        Assert.Contains("new PatrolRunner(entry.Controller, new OnvifPtzExecutor(service, profiles[0].Token))", host);
    }

    [Fact]
    public void PTZ動作序列在執行器內依序等待()
    {
        var executor = SourceContract.Read(Executor);
        var dispatch = SourceContract.BodyOf(executor, "DispatchAsync");
        Assert.Contains("case IoActionKind.PtzPreset:", dispatch);
        Assert.Contains("await _hostAction(action, cancellationToken)", dispatch);

        var main = SourceContract.Read(Main);
        var hostAction = SourceContract.BodyOf(main, "OnIoRuleHostActionAsync");
        Assert.Contains("return ExecutePtzPresetActionAsync(action, cancellationToken);", hostAction);
    }

    [Fact]
    public void PTZ能力標示三語一致()
    {
        Assert.Contains("PTZ 巡航排程", I18n.Get("zh-Hant", "Rules.SupportHint"));
        Assert.Contains("軌跡巡航", I18n.Get("zh-Hant", "Rules.SupportHint"));
        Assert.Contains("PTZ 巡航排程", I18n.Get("zh-Hans", "Rules.SupportHint"));
        Assert.Contains("轨迹巡航", I18n.Get("zh-Hans", "Rules.SupportHint"));
        Assert.Contains("PTZ patrol schedule", I18n.Get("en", "Rules.SupportHint"));
        Assert.Contains("path tour", I18n.Get("en", "Rules.SupportHint"));
    }
}
