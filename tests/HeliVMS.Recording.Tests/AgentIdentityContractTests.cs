namespace HeliVMS.Recording.Tests;

/// <summary>
/// Headless Agent 的版本握手：服務啟動時必須說出自己跑的是哪一輪建置。
/// </summary>
/// <remarks>
/// <para>
/// 為什麼要釘這一條：發佈副本會默默變舊，而它的行為看起來完全一樣。實測（2026-11-06）
/// 發行目錄裡那一份落後 main 十一輪，直接執行它只是「再開一次」——沒有任何東西告訴
/// 操作員更新沒有生效。桌面版把建置時刻寫進系統匣，遠端站台改用 NEMO 的
/// <c>HELIVMS_BUILD</c>，而 Windows 服務兩種都沒有：更新桌面、忘了重裝服務時，
/// 唯一的痕跡就是啟動那一行日誌。
/// </para>
/// <para>
/// 身分必須來自共用的 <c>BuildIdentity</c>：三處各讀一次檔案時間，遲早有一處寫出舊的
/// （或有人把「版本」當成「建置」，而版本在同一條 Directory.Build.props 下永遠是 0.1.0）。
/// </para>
/// </remarks>
public sealed class AgentIdentityContractTests
{
    private const string ProgramCode = "src/HeliVMS.Agent/Program.cs";

    [Fact]
    public void Agent啟動時把建置身分寫進日誌()
    {
        var program = Read(ProgramCode);

        // 錨在行首：單純 Contains 會被一行註解蒙混過關。
        Assert.Matches(@"BuildIdentity\.Describe\(\)", program);
        Assert.Matches(@"(?m)^\s*\.LogInformation\(", program);

        // 先講身分再開始跑：服務一啟動就當掉時，日誌裡至少要留下「哪一版當的」。
        var logAt = program.IndexOf(".LogInformation(", StringComparison.Ordinal);
        var runAt = program.IndexOf("host.Run();", StringComparison.Ordinal);
        Assert.True(logAt >= 0 && runAt > logAt, "身分日誌必須在 host.Run() 之前寫出");
    }

    private static string Read(string relativePath)
        => File.ReadAllText(Path.Combine(RepoRoot(), relativePath));

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "HeliVMS.slnx")))
        {
            dir = dir.Parent;
        }

        return dir?.FullName
            ?? throw new InvalidOperationException("自測試輸出往上找不到 HeliVMS.slnx，無法驗證 Agent 契約。");
    }
}
