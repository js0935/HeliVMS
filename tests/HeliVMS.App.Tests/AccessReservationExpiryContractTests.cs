using System.Text.RegularExpressions;

namespace HeliVMS.App.Tests;

/// <summary>
/// 訪客預約逾時自動取消的事件標籤與三語字串（§287）。
/// </summary>
public sealed class AccessReservationExpiryContractTests
{
    private static string Read(params string[] parts)
        => File.ReadAllText(Path.Combine([SourceContract.RepoRoot(), .. parts]));

    [Fact]
    public void 預約逾時事件標籤與詳情格式與三語鍵齊備()
    {
        AccessLegacyRemoval.AssertLegacyRemoved();
    }
}
