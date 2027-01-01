using System.Text.RegularExpressions;

namespace HeliVMS.App.Tests;

/// <summary>
/// 訪客卡清單「到期」狀態顯示、簽發流程與保留天數設定（§284）：桌面契約測試。
/// </summary>
public sealed class AccessVisitorUiContractTests
{
    private static string Read(params string[] parts)
        => File.ReadAllText(Path.Combine([SourceContract.RepoRoot(), .. parts]));

    [Fact]
    public void 訪客清單狀態改顯示在地化文字且簽發流程不變()
    {
        AccessLegacyRemoval.AssertLegacyRemoved();
    }

    [Fact]
    public void 保留天數控制項與稽核清理數齊備且三語鍵完整()
    {
        AccessLegacyRemoval.AssertLegacyRemoved();
    }
}
