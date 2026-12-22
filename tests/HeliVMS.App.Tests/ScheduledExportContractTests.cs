using HeliVMS.Storage;

namespace HeliVMS.App.Tests;

/// <summary>
/// §42 排程匯出（新的排程任務種類 Export）：到點把「上次執行到現在」之間的錄影排進匯出中心佇列；
/// 目標頻道必填；規則視窗的任務種類下拉有這個選項。
/// </summary>
public sealed class ScheduledExportContractTests
{
    private const string Host = "src/HeliVMS.App/Services/MaintenanceTaskHost.cs";
    private const string RulesXaml = "src/HeliVMS.App/RulesWindow.xaml";
    private const string RulesCode = "src/HeliVMS.App/RulesWindow.xaml.cs";

    [Fact]
    public void 排程匯出到點會把上次執行到現在的區間排進匯出中心()
    {
        var host = SourceContract.Read(Host);

        var run = SourceContract.BodyOf(host, "RunTaskAsync");
        Assert.Contains("case MaintenanceTaskKind.Export:", run);
        Assert.Contains("RunExport(task);", run);

        var export = SourceContract.BodyOf(host, "RunExport");
        Assert.Contains("task.ChannelId is not int channelId", export);
        Assert.Contains("MaintenanceTaskPlanner.ExportRange(task.LastRunUtc, now)", export);
        Assert.Contains("new ExportJobRepository(_store).Enqueue(channelId, \"main\", range.FromUtc, range.ToUtc)", export);
        Assert.Contains("task.export", export);
    }

    [Fact]
    public void 規則視窗任務種類下拉有排程匯出()
    {
        var xaml = SourceContract.Read(RulesXaml);
        Assert.Contains("x:Name=\"TaskKindExportItem\"", xaml);

        var code = SourceContract.Read(RulesCode);
        Assert.Contains("TaskKindExportItem.Content = Localizer.T(\"Tasks.KindExport\");", code);
        Assert.Contains("MaintenanceTaskKind.Export => TaskKindExportItem,", code);
        Assert.Contains("ReferenceEquals(TaskKindCombo.SelectedItem, TaskKindExportItem) ? MaintenanceTaskKind.Export", code);
        Assert.Contains("MaintenanceTaskKind.Export => Localizer.T(\"Tasks.KindExport\"),", code);

        foreach (var lang in I18n.Languages)
        {
            Assert.NotEqual("Tasks.KindExport", I18n.Get(lang, "Tasks.KindExport"));
        }
    }
}
