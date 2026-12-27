using System.Text.RegularExpressions;

namespace HeliVMS.App.Tests;

/// <summary>
/// 桌面設定中心的「查詢卡機可通行卡」畫面（§246）。
///
/// <para>
/// 唯讀查詢：守門的重點是控制項都在（控制器／時間區群組下拉、卡號前綴、查詢鈕、結果清單、狀態列）、
/// 走 <see cref="HeliVMS.Storage.AccessReaderInquiryRepository"/> 的 <c>Search</c>、
/// 不呼叫任何寫入或下發，以及三語字串齊備。
/// </para>
/// </summary>
public sealed class ReaderInquiryContractTests
{
    private static string Read(params string[] parts)
        => File.ReadAllText(Path.Combine([SourceContract.RepoRoot(), .. parts]));

    [Fact]
    public void 查詢卡機可通行卡畫面的控制項齊備()
    {
        var xaml = Read("src", "HeliVMS.App", "SettingsWindow.xaml");

        foreach (var name in new[]
                 {
                     "AccessReaderInquiryHeading", "AccessReaderInquiryHint",
                     "AccessReaderInquiryDeviceLabel", "AccessReaderInquiryDeviceCombo",
                     "AccessReaderInquiryTimeGroupLabel", "AccessReaderInquiryTimeGroupCombo",
                     "AccessReaderInquiryCardLabel", "AccessReaderInquiryCardBox",
                     "AccessReaderInquiryQueryButton", "AccessReaderInquiryStatus",
                     "AccessReaderInquiryList",
                 })
        {
            Assert.Contains($"x:Name=\"{name}\"", xaml);
        }

        Assert.Contains("Click=\"OnAccessReaderInquiryQueryClicked\"", xaml);
    }

    [Fact]
    public void 查詢走唯讀倉儲且不下發()
    {
        var code = Read("src", "HeliVMS.App", "SettingsWindow.xaml.cs");

        Assert.Contains("new AccessReaderInquiryRepository(store)", code);
        Assert.Contains("_accessReaderInquiry.Search(deviceId, timeGroupId, AccessReaderInquiryCardBox.Text, 200)", code);
        Assert.Contains("void OnAccessReaderInquiryQueryClicked(", code);
        Assert.Contains("ReloadAccessReaderInquirySelects();", code);
        Assert.Contains("result.Truncated", code);
        // 唯讀：這個畫面不寫入任何資料、也不呼叫下發。
        Assert.DoesNotContain("UploadReaderInquiry", code);
    }

    [Fact]
    public void 三語都補齊查詢畫面的鍵()
    {
        var i18n = Read("src", "HeliVMS.Storage", "I18n.cs");
        foreach (var key in new[]
                 {
                     "Settings.InquiryHeading",
                     "Settings.InquiryHint",
                     "Settings.InquiryDevice",
                     "Settings.InquiryTimeGroup",
                     "Settings.InquiryCardNo",
                     "Settings.InquiryDoor",
                     "Settings.InquiryQuery",
                     "Settings.InquiryAll",
                     "Settings.InquiryLoaded",
                     "Settings.InquiryTruncated",
                 })
        {
            Assert.Equal(3, Regex.Matches(i18n, Regex.Escape($"[\"{key}\"]")).Count);
        }
    }
}
